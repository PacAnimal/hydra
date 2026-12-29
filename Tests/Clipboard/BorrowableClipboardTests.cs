using System.Text;
using Hydra.Platform;
using Hydra.Platform.Linux;
using Hydra.Relay;
using Microsoft.Extensions.Logging;
using Tests.Setup;

namespace Tests.Clipboard;

// Hydra borrowing a Linux clipboard (files written, or a file manager's Ctrl+C) and putting it back: the sync sees the
// clipboard as it was throughout, unless a copy or a peer's write landed meanwhile
[TestFixture]
public class BorrowableClipboardTests
{
    private static readonly string[] Paths = ["/home/u/a.txt"];

    private FakeLinuxClipboard _os = null!;
    private CapturingLog<BorrowableClipboard> _log = null!;
    private BorrowableClipboard _clipboard = null!;

    [SetUp]
    public void SetUp() => Use(new FakeLinuxClipboard());

    private void Use(FakeLinuxClipboard os)
    {
        _os = os;
        _log = new CapturingLog<BorrowableClipboard>();
        _clipboard = new BorrowableClipboard(os, _log);
    }

    // the sync's whole view of the clipboard
    private Seen Look() =>
        new(_clipboard.ChangeCount(), _clipboard.WroteAt(), ReadOrNull(), _clipboard.CanUseEchoFallback(), _clipboard.HasFileClipboard());

    // the sync sees the clipboard as it saw it before
    private void Unchanged(Seen before, string when = "")
    {
        var now = Look();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(now.Count, Is.EqualTo(before.Count), $"the counter {when}");
            Assert.That(now.WroteAt, Is.EqualTo(before.WroteAt), $"Hydra's own last write {when}");
            Assert.That(now.Read, Is.EqualTo(before.Read), $"the read {when}");
            Assert.That(now.EchoFallback, Is.EqualTo(before.EchoFallback), $"the echo fallback {when}");
            Assert.That(now.HasFiles, Is.EqualTo(before.HasFiles), $"the files {when}");
        }
    }

    private ClipboardRead? ReadOrNull()
    {
        try
        {
            return _clipboard.ReadAll();
        }
        catch (ClipboardUnreadableException)
        {
            return null;
        }
    }

    // writes files, as a paste does, then takes them back if they are still there
    private Task<bool> LendForFiles(Action? meanwhile = null) =>
        _clipboard.Borrow(async os =>
        {
            await Task.CompletedTask;
            var wrote = os.WriteFiles(Paths, cut: false);
            meanwhile?.Invoke();
            return wrote;
        }, (os, _) => os.CanUseEchoFallback());

    private string ServedText => Encoding.UTF8.GetString(_os.Served["text/plain;charset=utf-8"]);

    // writes files on the keys' own clipboard, as a GNOME or KDE master's paste at home does
    private Task<bool> LendTheKeys(FakeShortcutInjector keys, Action? meanwhile = null) =>
        _clipboard.Borrow(keys, async (_, os) =>
        {
            await Task.CompletedTask;
            var wrote = os.WriteFiles(Paths, cut: false);
            meanwhile?.Invoke();
            return wrote;
        }, (os, _) => os.CanUseEchoFallback(), _ => false, CancellationToken.None);

    [Test]
    public async Task AnotherClientsCopy_IsPutBack_AndTheSyncSawNothing()
    {
        _os.Copy("mine");
        var before = Look();

        Assert.That(await LendForFiles(() => Unchanged(before, "while borrowed")), Is.True);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files", "restore"]));
            Assert.That(ServedText, Is.EqualTo("mine"), "an app pasting gets the copy back");
            Unchanged(before, "after");
        }
    }

    [Test]
    public async Task HydrasOwnWrite_IsPutBack_StillReadAsHydrasOwn()
    {
        _os.Copy("theirs");
        var changes = ClipboardChanges.Of(_clipboard);
        changes.Write(() => _clipboard.SetClipboard(new ClipboardSnapshot("relayed", null, null)), w => w != null);
        var before = Look();

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ServedText, Is.EqualTo("relayed"));
            Unchanged(before);
            Assert.That(changes.StillOwnWrite(), Is.True, "a later pull still answers Unchanged");
        }
    }

    [Test]
    public async Task ACopyOfFiles_IsPutBack_StillFiles()
    {
        _os.CopyFiles("/home/u/b");
        var before = Look();

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(FileClipboard.ParseGnome(_os.Served[FileClipboard.Gnome])!.Paths, Is.EqualTo(["/home/u/b"]));
            Unchanged(before);
        }
    }

    [Test]
    public async Task AnEmptyClipboard_IsLeftEmpty()
    {
        var before = Look();

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files", "clear"]), "put back by a clear, since an empty offer serves nothing");
            Assert.That(_os.Served.Keys, Has.None.EqualTo(FileClipboard.Gnome), "the borrowed files are gone");
            Unchanged(before);
        }
    }

    [Test]
    public async Task AConcealedCopy_IsNeverPutBack_AndTheSyncSeesACopy()
    {
        _os.CopyConcealed("hunter2");
        var before = Look();

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files"]), "the secret is not served again past its owner");
            Assert.That(_clipboard.ChangeCount(), Is.EqualTo(before.Count + 1), "what stays is a copy");
            Assert.That(_clipboard.HasFileClipboard(), Is.True);
            Assert.That(_log.Messages, Has.Some.Contains("concealed"));
        }
    }

    [Test]
    public async Task AnUnreadableClipboard_IsNotPutBack_AndIsWarnedAbout()
    {
        _os.BecomeUnreadable();
        var before = Look();

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files"]));
            Assert.That(_clipboard.ChangeCount(), Is.EqualTo(before.Count + 1));
            Assert.That(_log.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message), Has.Some.Contains("cannot be put back"));
        }
    }

    [Test]
    public async Task AUserCopyDuringTheBorrow_Stays_AndCountsAsACopy()
    {
        _os.Copy("mine");
        var before = Look();

        await LendForFiles(() => _os.Copy("newer"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files"]), "the user's copy is never overwritten");
            Assert.That(ServedText, Is.EqualTo("newer"));
            Assert.That(ClipboardChanges.Of(_clipboard).CopiedSince(before.Count), Is.True);
            Assert.That(_clipboard.ReadAll().Text, Is.EqualTo("newer"));
        }
    }

    [Test]
    public async Task AFileManagersCtrlC_ReadsTheFiles_ThenPutsTheClipboardBack()
    {
        _os.Copy("mine");
        var before = Look();

        var read = await _clipboard.Borrow(async os =>
        {
            os.ClearClipboard();
            var cleared = os.ChangeCount();
            await Task.CompletedTask;
            _os.CopyFiles("/home/u/selected");
            return new Copied(os.ReadFiles(), cleared);
        }, (os, copied) => os.ChangeCount() == copied.Cleared + 1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.Files!.Paths, Is.EqualTo(["/home/u/selected"]));
            Assert.That(ServedText, Is.EqualTo("mine"));
            Unchanged(before, "the file manager's copy was never the user's");
        }
    }

    [Test]
    public async Task ACtrlCThatCopiedNothing_StillPutsTheClipboardBack()
    {
        _os.Copy("mine");
        var before = Look();

        var read = await _clipboard.Borrow(async os =>
        {
            os.ClearClipboard();
            await Task.CompletedTask;
            return os.ReadFiles();
        }, (os, _) => os.CanUseEchoFallback());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read, Is.Null);
            Assert.That(ServedText, Is.EqualTo("mine"));
            Unchanged(before);
        }
    }

    [Test]
    public async Task APeersWriteDuringTheBorrow_LandsAfterIt_InPlaceOfWhatWasThere()
    {
        _os.Copy("mine");
        var before = Look();
        var changes = ClipboardChanges.Of(_clipboard);

        await LendForFiles(() =>
        {
            changes.Write(() => _clipboard.SetClipboard(new ClipboardSnapshot("from peer", "selected", null)), w => w != null);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(_os.Primary, Is.EqualTo("selected"), "the selection is set at once");
                Assert.That(_os.Writes, Is.EqualTo(["files"]), "the clipboard waits for the borrow");
                Assert.That(_clipboard.ReadAll(), Is.EqualTo(ClipboardRead.Empty), "the sync reads Hydra's own write");
                Assert.That(changes.StillOwnWrite(), Is.True);
            }
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files", "text:from peer"]));
            Assert.That(ServedText, Is.EqualTo("from peer"));
            Assert.That(_clipboard.ChangeCount(), Is.EqualTo(before.Count + 1));
            Assert.That(changes.StillOwnWrite(), Is.True, "the peer's write is Hydra's own, never the user's copy");
            Assert.That(_clipboard.CanUseEchoFallback(), Is.True);
        }
    }

    [Test]
    public async Task AClearDuringTheBorrow_LandsAfterIt()
    {
        _os.Copy("mine");

        await LendForFiles(() => Assert.That(_clipboard.ClearClipboard(), Is.True));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files", "clear"]), "a visit's end or dormancy still empties it");
            Assert.That(_clipboard.ReadAll(), Is.EqualTo(ClipboardRead.Empty));
        }
    }

    [Test]
    public async Task APeersWriteDuringTheRestore_ReplacesIt()
    {
        _os.Copy("mine");
        _os.DuringRestore = () =>
        {
            _os.DuringRestore = null;
            _clipboard.SetClipboard(new ClipboardSnapshot("late", null, null));
        };

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files", "restore", "text:late"]));
            Assert.That(ServedText, Is.EqualTo("late"));
        }
    }

    [Test]
    public async Task ARefusedRestore_IsWarned_AndWhatStaysCountsAsACopy()
    {
        _os.Copy("mine");
        _os.RefusesRestore = true;
        var before = Look();

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_clipboard.ChangeCount(), Is.EqualTo(before.Count + 1));
            Assert.That(_log.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message), Has.Some.Contains("could not be put back"));
        }
    }

    [Test]
    public async Task ABorrowThatThrows_StillPutsTheClipboardBack()
    {
        _os.Copy("mine");
        var before = Look();

        await Assert.ThatAsync(() => _clipboard.Borrow<bool>(async os =>
        {
            await Task.CompletedTask;
            os.WriteFiles(Paths, cut: false);
            throw new InvalidOperationException("injection failed");
        }, (_, _) => true), Throws.InvalidOperationException);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ServedText, Is.EqualTo("mine"));
            Unchanged(before);
        }
    }

    [Test]
    public async Task AfterTheRestore_ACopyOrAWrite_IsSeenAsUsual()
    {
        _os.Copy("mine");
        var before = Look();
        await LendForFiles();

        _os.Copy("later");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_clipboard.ChangeCount(), Is.EqualTo(before.Count + 1));
            Assert.That(_clipboard.ReadAll().Text, Is.EqualTo("later"));
            Assert.That(_clipboard.CanUseEchoFallback(), Is.False);
        }

        _clipboard.SetClipboard(new ClipboardSnapshot("relayed", null, null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_clipboard.ChangeCount(), Is.EqualTo(before.Count + 2));
            Assert.That(_clipboard.WroteAt(), Is.EqualTo(before.Count + 2));
            Assert.That(_clipboard.ReadAll(), Is.EqualTo(ClipboardRead.Empty));
        }
    }

    [Test]
    public async Task AWriteAfterTheRestore_EndsIt()
    {
        _os.Copy("mine");
        await LendForFiles();

        _clipboard.SetClipboard(new ClipboardSnapshot("relayed", null, null));

        Assert.That(_clipboard.ReadAll(), Is.EqualTo(ClipboardRead.Empty), "no longer the restored copy");
    }

    [Test]
    public async Task ABorrowOfARestore_PutsBackTheSameCopy()
    {
        _os.Copy("mine");
        var before = Look();

        await LendForFiles();
        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ServedText, Is.EqualTo("mine"));
            Unchanged(before);
        }
    }

    [Test]
    public async Task WithoutACounter_TheSyncStillSeesNoChange()
    {
        Use(new FakeLinuxClipboard(counter: false));
        _os.Copy("mine");
        var before = Look();

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ServedText, Is.EqualTo("mine"));
            Unchanged(before);
        }
    }

    // the run's clipboard is neither read nor put back: what the keys' clipboard served goes with it, and the sync sees
    // one copy, as it would of the file manager's
    [Test]
    public async Task TheKeysOwnClipboard_IsLent_AndTheRunsIsNeitherReadNorPutBack()
    {
        _os.Copy("mine");
        var before = Look();
        var offersTaken = 0;
        _os.DuringTakeOffer = () => offersTaken++;
        var theirs = new FakeLinuxClipboard();
        var keys = new FakeShortcutInjector { Clipboard = theirs };

        await LendTheKeys(keys, () =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(ReadOrNull(), Is.Null, "the run's clipboard is unknown while lent, as it was never read");
                Assert.That(_clipboard.HasFileClipboard(), Is.False);
                Assert.That(keys.Closed, Is.Zero, "the keys stay open through the borrow");
            }
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(theirs.Writes, Is.EqualTo(["files"]), "the keys' clipboard took the files, and nothing put back there");
            Assert.That(_os.Writes, Is.Empty, "the run's clipboard is left as it is");
            Assert.That(offersTaken, Is.Zero, "nor its offer read");
            Assert.That(_os.PassedOver, Is.Empty);
            Assert.That(_clipboard.ChangeCount(), Is.EqualTo(before.Count + 1), "one copy, as a file manager's would be");
            Assert.That(keys.Closed, Is.EqualTo(1));
        }
    }

    // keys refused touch nothing: the run's clipboard is neither read, written nor put back, and the borrow answers the
    // refusal's result
    [Test]
    public async Task RefusedKeys_AreLentNothing()
    {
        _os.Copy("mine");
        var before = Look();
        var offersTaken = 0;
        _os.DuringTakeOffer = () => offersTaken++;
        var lent = false;

        var result = await _clipboard.Borrow(new RefusingKeys(), async (_, _) =>
        {
            await Task.CompletedTask;
            lent = true;
            return ShortcutPress.Pressed;
        }, (_, _) => true, why => why, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(ShortcutPress.Unavailable));
            Assert.That(lent, Is.False);
            Assert.That(_os.Writes, Is.Empty);
            Assert.That(offersTaken, Is.Zero);
            Assert.That(_os.PassedOver, Is.Empty);
        }
        Unchanged(before, "after a refused borrow");
    }

    private sealed class RefusingKeys : IShortcutInjector
    {
        public async Task<IShortcutKeys> Open(CancellationToken cancel)
        {
            await Task.CompletedTask;
            return new RefusedKeys(ShortcutPress.Unavailable);
        }
    }

    // a peer's write deferred while the keys' clipboard was lent still lands on the run's
    [Test]
    public async Task APeersWriteWhileTheKeysClipboardIsLent_LandsOnTheRunsAfterIt()
    {
        _os.Copy("mine");
        var keys = new FakeShortcutInjector { Clipboard = new FakeLinuxClipboard() };

        await LendTheKeys(keys, () => _clipboard.SetClipboard(new ClipboardSnapshot("from peer", null, null)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["text:from peer"]));
            Assert.That(ServedText, Is.EqualTo("from peer"));
        }
    }

    // a borrow's keys are opened in its turn, so a second borrow opens none while the first's stand
    [Test]
    public async Task KeysAreOpenedInTheBorrowsTurn_NeverTwoAtOnce()
    {
        _os.Copy("mine");
        var keys = new FakeShortcutInjector();
        var held = new TaskCompletionSource();
        var firstIn = new TaskCompletionSource();

        var first = _clipboard.Borrow(keys, async (_, os) =>
        {
            os.WriteFiles(Paths, cut: false);
            firstIn.SetResult();
            await held.Task;
            return true;
        }, (os, _) => os.CanUseEchoFallback(), _ => false, CancellationToken.None);
        await firstIn.Task;
        var second = LendTheKeys(keys);

        Assert.That(keys.Opened, Is.EqualTo(1), "the second's keys wait for the first's borrow");
        held.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TestBound.Bound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(keys.Opened, Is.EqualTo(2));
            Assert.That(keys.Closed, Is.EqualTo(2));
        }
    }

    // keys that come on the thread that completed their open (a portal bus's read loop) are never borrowed on it: the
    // borrow's synchronous clipboard calls would wait on that very thread
    [Test]
    public async Task ABorrow_NeverRunsOnTheThreadThatOpenedItsKeys()
    {
        // started with no context, as its callers run on the pool, so nothing but the borrow moves it off the thread
        var opened = new TaskCompletionSource<IShortcutKeys>();
        var keys = await new FakeShortcutInjector().Open(CancellationToken.None);
        int? openedOn = null, borrowedOn = null;
        Task<bool> borrowing;
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            borrowing = _clipboard.Borrow(new HandedKeys(opened.Task), async (_, _) =>
            {
                await Task.CompletedTask;
                borrowedOn = Environment.CurrentManagedThreadId;
                return true;
            }, (_, _) => true, _ => false, CancellationToken.None);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }

        // completed inline, as Tmds.DBus completes a reply on its read loop
        var loop = new Thread(() =>
        {
            openedOn = Environment.CurrentManagedThreadId;
            opened.SetResult(keys);
        });
        loop.Start();
        loop.Join();
        await borrowing.WaitAsync(TestBound.Bound);

        Assert.That(borrowedOn, Is.Not.EqualTo(openedOn));
    }

    // keys handed over when the test says
    private sealed class HandedKeys(Task<IShortcutKeys> keys) : IShortcutInjector
    {
        public async Task<IShortcutKeys> Open(CancellationToken cancel) => await keys;
    }

    [Test]
    public async Task Borrows_TakeTurns()
    {
        _os.Copy("mine");
        var held = new TaskCompletionSource();
        var firstIn = new TaskCompletionSource();
        var secondIn = false;

        var first = _clipboard.Borrow(async os =>
        {
            os.WriteFiles(Paths, cut: false);
            firstIn.SetResult();
            await held.Task;
            return true;
        }, (os, _) => os.CanUseEchoFallback());
        await firstIn.Task;
        var second = _clipboard.Borrow(async _ =>
        {
            await Task.CompletedTask;
            secondIn = true;
            return true;
        }, (_, _) => true);

        Assert.That(secondIn, Is.False, "the second waits for the first's restore");
        held.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TestBound.Bound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(secondIn, Is.True);
            Assert.That(ServedText, Is.EqualTo("mine"));
        }
    }

    [Test]
    public async Task APeersWriteThatFailsAfterTheBorrow_IsWarned_AndWhatStaysCountsAsACopy()
    {
        _os.Copy("mine");
        var before = Look();

        await LendForFiles(() =>
        {
            _clipboard.SetClipboard(new ClipboardSnapshot("from peer", null, null));
            _os.RefusesWrites = true;
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files"]));
            Assert.That(_clipboard.ChangeCount(), Is.EqualTo(before.Count + 2), "the peer's write, then a copy");
            Assert.That(_log.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message), Has.Some.Contains("could not be written"));
        }
    }

    [Test]
    public async Task APeersWriteAndAUserCopyDuringTheBorrow_TheCopyWins()
    {
        _os.Copy("mine");
        var changes = ClipboardChanges.Of(_clipboard);
        var before = Look();

        await LendForFiles(() =>
        {
            changes.Write(() => _clipboard.SetClipboard(new ClipboardSnapshot("from peer", null, null)), w => w != null);
            _os.Copy("newer");
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files"]), "the user's copy is never overwritten");
            Assert.That(ServedText, Is.EqualTo("newer"));
            Assert.That(changes.CopiedSince(before.Count), Is.True);
            Assert.That(changes.StillOwnWrite(), Is.False);
        }
    }

    [Test]
    public async Task AUserCopyAsTheOfferIsRead_IsWhatIsPutBack()
    {
        _os.Copy("mine");
        var before = Look();
        _os.DuringTakeOffer = () =>
        {
            _os.DuringTakeOffer = null;
            _os.Copy("newer");
        };

        await LendForFiles(() => Assert.That(_clipboard.ChangeCount(), Is.EqualTo(before.Count + 1), "the copy is seen"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ServedText, Is.EqualTo("newer"));
            Assert.That(_clipboard.ChangeCount(), Is.EqualTo(before.Count + 1));
            Assert.That(_clipboard.ReadAll().Text, Is.EqualTo("newer"), "as the user's copy");
            Assert.That(_clipboard.CanUseEchoFallback(), Is.False);
        }
    }

    // the portal keeps a text copy as the selection once it is read, so the retry reads the selection again
    [Test]
    public async Task AUserCopyAsTheOfferIsRead_IsTheSelectionWhileBorrowed()
    {
        _os.Copy("mine");
        _os.DuringTakeOffer = () =>
        {
            _os.DuringTakeOffer = null;
            _os.Copy("newer");
            _os.SetPrimaryText("newer");
        };

        await LendForFiles(() => Assert.That(_clipboard.GetPrimaryText(), Is.EqualTo("newer")));
    }

    [Test]
    public async Task AClipboardThatKeepsChangingAsTheOfferIsRead_IsNotPutBack()
    {
        _os.Copy("mine");
        var copies = 0;
        _os.DuringTakeOffer = () => _os.Copy($"copy {++copies}");

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files"]));
            Assert.That(_log.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message), Has.Some.Contains("kept changing"));
        }
    }

    // the copy outranks the peer's write deferred before it, as it would with no borrow
    [Test]
    public async Task APeersWriteThenAUserCopyAsTheOfferIsRead_TheCopyIsPutBack()
    {
        _os.Copy("mine");
        var changes = ClipboardChanges.Of(_clipboard);
        _os.DuringTakeOffer = () =>
        {
            _os.DuringTakeOffer = null;
            changes.Write(() => _clipboard.SetClipboard(new ClipboardSnapshot("from peer", null, null)), w => w != null);
            _os.Copy("newer");
        };

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files", "restore"]));
            Assert.That(ServedText, Is.EqualTo("newer"));
            Assert.That(changes.StillOwnWrite(), Is.False, "the user's copy, not Hydra's write");
            Assert.That(_clipboard.ReadAll().Text, Is.EqualTo("newer"));
        }
    }

    [Test]
    public async Task APeersWriteAsTheOfferIsRead_IsDeferred()
    {
        _os.Copy("mine");
        _os.DuringTakeOffer = () =>
        {
            _os.DuringTakeOffer = null;
            _clipboard.SetClipboard(new ClipboardSnapshot("from peer", null, null));
        };

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["files", "text:from peer"]));
            Assert.That(ServedText, Is.EqualTo("from peer"));
        }
    }

    [Test]
    public async Task AWriteUnderWayWhenABorrowStarts_LandsBeforeIt_AndIsWhatIsPutBack()
    {
        _os.Copy("mine");
        var opening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _clipboard = new BorrowableClipboard(_os, _log) { Opening = () => opening.TrySetResult() };
        var changes = ClipboardChanges.Of(_clipboard);
        _os.WriteGate.Hold();
        var write = Task.Run(() => changes.Write(() => _clipboard.SetClipboard(new ClipboardSnapshot("from peer", null, null)), w => w != null));
        await _os.WriteEntered.WaitAsync(TestBound.Bound);

        var borrow = Task.Run(() => LendForFiles());
        await opening.Task.WaitAsync(TestBound.Bound);
        _os.WriteGate.Release();
        await Task.WhenAll(write, borrow).WaitAsync(TestBound.Bound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Is.EqualTo(["text:from peer", "files", "restore"]));
            Assert.That(ServedText, Is.EqualTo("from peer"));
            Assert.That(changes.StillOwnWrite(), Is.True, "Hydra's own write, never the user's copy");
            Assert.That(_clipboard.ReadAll(), Is.EqualTo(ClipboardRead.Empty));
        }
    }

    [Test]
    public async Task AUserCopyJustAfterTheRestore_IsSeen()
    {
        _os.Copy("mine");
        var before = Look();
        _os.AfterRestore = () => _os.Copy("newer");

        await LendForFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ClipboardChanges.Of(_clipboard).CopiedSince(before.Count), Is.True);
            Assert.That(_clipboard.ReadAll().Text, Is.EqualTo("newer"));
        }
    }

    // the portal's selection adopts a text copy as it is read: a borrow's never is
    [Test]
    public async Task TheSelection_IsAsItWas_WhileBorrowed()
    {
        _os.SetPrimaryText("selected");

        await LendForFiles(() =>
        {
            _os.SetPrimaryText("the borrow's");
            Assert.That(_clipboard.GetPrimaryText(), Is.EqualTo("selected"));
            _clipboard.SetClipboard(new ClipboardSnapshot("from peer", "a peer's", null));
            Assert.That(_clipboard.GetPrimaryText(), Is.EqualTo("a peer's"), "a peer's selection is set at once");
        });
    }

    // what the borrow left is passed over before anything is put back, so it never becomes the kept selection
    [TestCase(true)]
    [TestCase(false)]
    public async Task WhatTheBorrowLeft_IsPassedOver_BeforeTheRestore(bool peerWrites)
    {
        _os.Copy("mine");

        await LendForFiles(() =>
        {
            if (peerWrites) _clipboard.SetClipboard(new ClipboardSnapshot("from peer", null, null));
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_os.Writes, Has.Count.EqualTo(2), "the files, then the restore");
            Assert.That(_os.PassedOver, Is.EqualTo([1]), "after the files, before the restore");
        }
    }

    [Test]
    public async Task ACopyMadeOutsideTheBorrow_IsNeverPassedOver()
    {
        _os.Copy("mine");

        await LendForFiles(() => _os.Copy("newer"));

        Assert.That(_os.PassedOver, Is.Empty);
    }

    [Test]
    public void AnOffer_KeepsItsTypesWithinTheCap()
    {
        var cap = (int)ClipboardUtils.MaxClipboardBytes;
        var offer = ClipboardOffer.Of([new("image/png", new byte[cap - 10]), new("text/html", new byte[20]), new("text/plain", new byte[10]), new("empty", [])]);

        Assert.That(offer.Types.Keys, Is.EquivalentTo((string[])["image/png", "text/plain"]), "a type past the cap and an empty one are dropped");
    }

    [Test]
    public void APullObserver_IsToldThroughIt()
    {
        var settled = Task.CompletedTask;
        var observer = new ObservingClipboard();
        _clipboard = new BorrowableClipboard(observer, _log);

        _clipboard.PullSent(settled);

        Assert.That(observer.Pulls, Is.EqualTo([settled]));
    }

    private sealed record Seen(long? Count, long? WroteAt, ClipboardRead? Read, bool EchoFallback, bool HasFiles);

    private sealed record Copied(CopiedFiles? Files, long? Cleared);

    private sealed class ObservingClipboard : IPullObserver, ILinuxClipboard
    {
        private readonly FakeLinuxClipboard _inner = new();
        public List<Task> Pulls { get; } = [];
        public void PullSent(Task settled) => Pulls.Add(settled);
        public ClipboardRead ReadAll() => _inner.ReadAll();
        public ClipboardSnapshot? SetClipboard(ClipboardSnapshot contents) => _inner.SetClipboard(contents);
        public CopiedFiles? ReadFiles() => _inner.ReadFiles();
        public bool WriteFiles(IReadOnlyList<string> paths, bool cut) => _inner.WriteFiles(paths, cut);
        public ClipboardOffer TakeOffer() => _inner.TakeOffer();
        public bool RestoreOffer(ClipboardOffer offer) => _inner.RestoreOffer(offer);
    }
}
