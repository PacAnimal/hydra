using Hydra.Relay;
using Microsoft.Extensions.Logging;

namespace Hydra.Platform.Linux;

// A Linux clipboard Hydra can borrow: to put files there for a paste, or to let a file manager copy its selection there,
// and then put back what was there. While borrowed, and after the restore for as long as it stands, the sync sees the
// clipboard as it was: the same read, counter, own write, echo fallback and selection, so a borrow is never taken for a
// copy and never syncs. A peer's write during a borrow is deferred, its selection set at once, and put back in place of
// what was there, as the newer clipboard; a write the borrow's start overtakes waits for that start alone.
internal sealed class BorrowableClipboard(ILinuxClipboard inner, ILogger log) : IClipboardSync, IPullObserver
{
    // a borrow's start reads this often at most while copies keep landing, then puts nothing back
    private const int OpenAttempts = 3;

    private readonly SemaphoreSlim _borrowing = new(1, 1);
    // a write outside a borrow and a borrow's start, one at a time, so a write is either before the borrow or deferred
    private readonly Lock _writeGate = new();
    private readonly Lock _lock = new();
    // a borrow's start, about to wait for a write under way; for tests
    internal Action? Opening { get; init; }
    // the inner counter less the one the sync sees
    private long _offset;
    // the clipboard as it was, while borrowed
    private Before? _bracket;
    private string? _selection;
    // the newest of a peer's writes during the borrow, and how many there were
    private Func<bool>? _deferred;
    private int _deferredWrites;
    // the clipboard as it was, while its restore stands
    private Restored? _restored;

    // The clipboard lent to during, then put back when stillOurs says what during left is still there (a failed during:
    // when the clipboard is still Hydra's own write): a peer's write during the borrow, else what was there, never a
    // concealed copy or one that could not be read. Anything else there is a copy, which stays and counts as one
    public async Task<T> Borrow<T>(Func<ILinuxClipboard, Task<T>> during, Func<ILinuxClipboard, T, bool> stillOurs)
    {
        await _borrowing.WaitAsync();
        try
        {
            return await Lend(during, stillOurs, instead: null);
        }
        finally
        {
            _borrowing.Release();
        }
    }

    // A borrow pressing its shortcut on keys opened in its turn and closed after it, so no two borrows' keys stand at
    // once (a Wayland master's is a portal session). The keys' own clipboard, when they have one, is lent in place of
    // the run's, and nothing is put back but a peer's write: what that clipboard serves goes with the keys. Keys refused
    // are lent nothing, the borrow answering refused's result untouched
    public async Task<T> Borrow<T>(IShortcutInjector injector, Func<IShortcutKeys, ILinuxClipboard, Task<T>> during, Func<ILinuxClipboard, T, bool> stillOurs,
        Func<ShortcutPress, T> refused, CancellationToken cancel)
    {
        await _borrowing.WaitAsync(cancel);
        try
        {
            await using var keys = await injector.Open(cancel);
            // an open may complete on a portal bus's read loop, which the borrow's synchronous clipboard calls would block
            await Task.Yield();
            if (keys.Refused is { } why) return refused(why);
            return await Lend(os => during(keys, os), stillOurs, keys.Clipboard);
        }
        finally
        {
            _borrowing.Release();
        }
    }

    private async Task<T> Lend<T>(Func<ILinuxClipboard, Task<T>> during, Func<ILinuxClipboard, T, bool> stillOurs, ILinuxClipboard? instead)
    {
        var opened = Open(putBack: instead == null);
        var lent = instead ?? inner;
        var ours = false;
        try
        {
            var result = await during(lent);
            ours = ClipboardUtils.Known(() => stillOurs(lent, result));
            return result;
        }
        catch
        {
            ours = ClipboardUtils.Known(lent.CanUseEchoFallback);
            throw;
        }
        finally
        {
            End(opened, ours);
        }
    }

    public ClipboardRead ReadAll()
    {
        if (Bracket(out var writes) is { } bracket) return writes > 0 ? ClipboardRead.Empty : bracket.Read ?? throw Unknown();
        return Standing() is { } restored ? restored.Before.Read ?? throw Unknown() : inner.ReadAll();
    }

    public long? ChangeCount()
    {
        if (Bracket(out var writes) is { } bracket) return bracket.Count + writes;
        var raw = inner.ChangeCount();
        lock (_lock) return raw - _offset;
    }

    public long? WroteAt()
    {
        if (Bracket(out var writes) is { } bracket) return writes > 0 ? bracket.Count + writes : bracket.WroteAt;
        if (Standing() is { } restored) return restored.Before.WroteAt;
        var raw = inner.WroteAt();
        lock (_lock) return raw - _offset;
    }

    public bool CanUseEchoFallback()
    {
        if (Bracket(out var writes) is { } bracket) return writes > 0 || bracket.EchoFallback;
        return Standing() is { } restored ? restored.Before.EchoFallback : inner.CanUseEchoFallback();
    }

    public bool HasFileClipboard()
    {
        if (Bracket(out var writes) is { } bracket) return writes == 0 && bracket.HasFiles;
        return Standing() is { } restored ? restored.Before.HasFiles : inner.HasFileClipboard();
    }

    // a deferred write is answered as written whole, which X11 and the portal answer for any write they take; one that
    // then fails is warned about and counted as a copy
    public ClipboardSnapshot? SetClipboard(ClipboardSnapshot contents) =>
        WriteOrDefer(() => inner.SetClipboard(contents), () => inner.SetClipboard(contents with { PrimaryText = null }) != null, contents.PrimaryText,
            contents);

    public bool ClearClipboard() => WriteOrDefer(inner.ClearClipboard, inner.ClearClipboard, null, true);

    public string? GetPrimaryText()
    {
        lock (_lock)
            if (_bracket != null)
                return _selection;
        return inner.GetPrimaryText();
    }

    public bool SetPrimaryText(string text)
    {
        var kept = inner.SetPrimaryText(text);
        if (kept) Select(text);
        return kept;
    }

    public void PullSent(Task settled) => (inner as IPullObserver)?.PullSent(settled);

    private Before? Bracket(out int writes)
    {
        lock (_lock)
        {
            writes = _deferredWrites;
            return _bracket;
        }
    }

    // a peer's write during a borrow waits for its end, its selection set now; any write outside one ends a restore
    private T WriteOrDefer<T>(Func<T> write, Func<bool> later, string? selection, T deferred)
    {
        lock (_writeGate)
        {
            bool borrowed;
            lock (_lock)
            {
                borrowed = _bracket != null;
                if (!borrowed) _restored = null;
                else
                {
                    _deferred = later;
                    _deferredWrites++;
                }
            }
            if (!borrowed) return write();
        }
        if (selection != null && inner.SetPrimaryText(selection)) Select(selection);
        return deferred;
    }

    private void Select(string selection)
    {
        lock (_lock)
            if (_bracket != null)
                _selection = selection;
    }

    // the bracket over the clipboard as the sync sees it, and its offer to put back, taken again while a copy lands meanwhile
    private Opened Open(bool putBack)
    {
        for (var attempt = 1; ; attempt++)
        {
            long? raw;
            Before before;
            Opening?.Invoke();
            lock (_writeGate)
            {
                raw = inner.ChangeCount();
                before = View(read: putBack);
                var selection = inner.GetPrimaryText();
                lock (_lock)
                {
                    _bracket = before;
                    _selection = selection;
                    // a copy landing as the offer was read may be newer than a peer's write deferred meanwhile: dropped, still counted
                    _deferred = null;
                    if (attempt == 1) _deferredWrites = 0;
                }
            }
            var offer = !putBack || before.Read is { Concealed: true } ? null : Offer();
            if (raw == null || inner.ChangeCount() == raw) return new Opened(before, offer, putBack);
            if (attempt == OpenAttempts)
            {
                log.LogWarning("The clipboard kept changing as Hydra borrowed it, so it will not be put back");
                return new Opened(before, null, putBack);
            }
        }
    }

    // the clipboard as the sync sees it outside a borrow, unknown unless read: what is never put back is never read
    private Before View(bool read)
    {
        if (Standing() is { } restored) return restored.Before;
        ClipboardRead? contents;
        try
        {
            contents = read ? inner.ReadAll() : null;
        }
        catch (ClipboardUnreadableException)
        {
            contents = null;
        }
        var raw = inner.ChangeCount();
        var wrote = inner.WroteAt();
        long offset;
        lock (_lock) offset = _offset;
        return new Before(raw - offset, wrote - offset, contents, inner.CanUseEchoFallback(), read && inner.HasFileClipboard());
    }

    private ClipboardOffer? Offer()
    {
        try
        {
            return inner.TakeOffer();
        }
        catch (ClipboardUnreadableException e)
        {
            log.LogWarning(e, "The clipboard could not be read before Hydra borrowed it, so it cannot be put back");
            return null;
        }
    }

    // puts back the newest peer's write, else what was there, until no newer write lands meanwhile, then shows the sync
    // the clipboard as it was (restored), as that write (a peer's), or as a copy made since (not put back). A restore's
    // count is the one its write left, so a copy landing just after it is seen
    private void End(Opened opened, bool ours)
    {
        var before = opened.Before;
        while (true)
        {
            Func<bool>? deferred;
            int writes;
            lock (_lock)
            {
                deferred = _deferred;
                writes = _deferredWrites;
            }
            if (ours && opened.PutBack) inner.PassOver();
            var restored = ours && Restore(before, opened, deferred);
            var raw = restored ? inner.WroteAt() ?? inner.ChangeCount() : inner.ChangeCount();
            lock (_lock)
            {
                if (_deferredWrites != writes) continue;
                _bracket = null;
                var copied = restored ? 0 : 1;
                if (raw is { } now && before.Count is { } count) _offset = now - (count + writes + copied);
                _restored = restored && deferred == null ? new Restored(raw, before) : null;
                return;
            }
        }
    }

    private bool Restore(Before before, Opened opened, Func<bool>? deferred)
    {
        var offer = opened.Offer;
        try
        {
            if (deferred != null)
            {
                if (deferred()) return true;
                log.LogWarning("The clipboard a peer sent while Hydra borrowed it could not be written");
                return false;
            }
            if (before.Read is { Concealed: true })
            {
                log.LogInformation("The clipboard held a concealed copy, which Hydra does not put back after borrowing it");
                return false;
            }
            if (!opened.PutBack)
            {
                log.LogInformation("The clipboard Hydra borrowed is not put back here, as only the press's own session could serve it");
                return false;
            }
            if (offer == null) return false;
            if (inner.RestoreOffer(offer)) return true;
            log.LogWarning("The clipboard could not be put back after Hydra borrowed it");
            return false;
        }
        catch (Exception e)
        {
            log.LogWarning(e, "The clipboard could not be put back after Hydra borrowed it");
            return false;
        }
    }

    // the restore, while the clipboard is still that write: Hydra's own, at the count it left
    private Restored? Standing()
    {
        Restored? restored;
        lock (_lock) restored = _restored;
        if (restored == null) return null;
        var stands = inner.CanUseEchoFallback() && (restored.RawAt == null || inner.ChangeCount() == restored.RawAt);
        lock (_lock)
        {
            if (!ReferenceEquals(_restored, restored)) return null;
            if (!stands) _restored = null;
            return _restored;
        }
    }

    private static ClipboardUnreadableException Unknown() => new("the clipboard could not be read before Hydra borrowed it");

    // the clipboard as the sync saw it when a borrow began: Read null when it could not be read
    private sealed record Before(long? Count, long? WroteAt, ClipboardRead? Read, bool EchoFallback, bool HasFiles);

    // a borrow's start: the clipboard as it was, and its offer, null when it cannot be put back; PutBack false when the
    // clipboard lent was another's
    private sealed record Opened(Before Before, ClipboardOffer? Offer, bool PutBack);

    // a restore of what was there, at the inner count it left
    private sealed record Restored(long? RawAt, Before Before);
}
