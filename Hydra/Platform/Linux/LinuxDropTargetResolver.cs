using System.Runtime.Versioning;
using Hydra.FileTransfer;
using Microsoft.Extensions.Logging;

namespace Hydra.Platform.Linux;

// A paste on a Linux desktop, as its file manager's own: the files land in a staging folder of Hydra's (owner-only, one
// per transfer, under $XDG_CACHE_HOME/hydra/incoming), go on the borrowed clipboard as a cut, and a Ctrl+V has whatever
// has the keyboard move them where it shows, its own dialog asking about a name taken. Pressed only with the cursor
// home (a master's grab would take it to the remote), waiting HomeWait for it; a press not made (the cursor away, a
// key held, the keyboard refused) keeps the files and says so.
// The files stay on the clipboard PasteWait after the press, whoever fetched them meanwhile (a clipboard manager
// fetches too), then it is put back. Files nothing fetched are deleted, where a fetch can be seen (not wl-clipboard),
// and staging folders older than KeptFor are swept. Refused before the transfer where the clipboard cannot be set
// (refused: a master's portal at home)
[UnsupportedOSPlatform("windows")]
internal sealed class LinuxDropTargetResolver(
    BorrowableClipboard clipboard,
    IShortcutInjector injector,
    IOsdNotification osd,
    Func<bool> home,
    Func<bool> refused,
    string stagingRoot,
    TimeProvider time,
    ILogger log) : IDropTargetResolver
{
    internal const string NotTakenOsd = "Nothing Took the Files";
    internal const string KeptOsd = "Files Kept, Not Pasted";
    internal static readonly TimeSpan PasteWait = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan HomeWait = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(15);
    internal static readonly TimeSpan KeptFor = TimeSpan.FromHours(24);
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly Lock _lock = new();
    // staging folders handed out and not yet pasted, which a sweep leaves alone
    private readonly HashSet<string> _inUse = [];

    // the latest paste's press and restore, which run off the caller (the relay's receive path); for tests
    internal Task Pasting { get; private set; } = Task.CompletedTask;

    internal static string DefaultStagingRoot()
    {
        var cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (string.IsNullOrEmpty(cache)) cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        return Path.Combine(cache, "hydra", "incoming");
    }

    public string? GetPasteDirectory()
    {
        if (refused())
        {
            log.LogInformation("Paste: this desktop's portal sets the clipboard only while the cursor is away, so nothing can be pasted here");
            return null;
        }
        Directory.CreateDirectory(stagingRoot, OwnerOnly);
        File.SetUnixFileMode(stagingRoot, OwnerOnly);
        Sweep();
        var staging = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging, OwnerOnly);
        lock (_lock) _inUse.Add(staging);
        return staging;
    }

    public void MoveToDestination(string tempDir, string destDir)
    {
        FileUtils.MoveTo(tempDir, destDir);
        string[] items = Directory.GetFileSystemEntries(destDir);
        lock (_lock) Pasting = Task.Run(() => Paste(destDir, items));
    }

    public void Discard(string destDir)
    {
        lock (_lock)
            if (!_inUse.Remove(destDir))
                return;
        try
        {
            Directory.Delete(destDir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (log.IsEnabled(LogLevel.Debug)) log.LogDebug(ex, "Paste: an unused staging folder could not be deleted");
        }
    }

    private async Task Paste(string staging, string[] items)
    {
        try
        {
            var taken = await Home()
                ? await clipboard.Borrow(async os =>
                {
                    if (!home() || !os.WriteFiles(items, cut: true)) return Taken.Kept;
                    var before = os.FileFetches();
                    // pressed again only when nothing fetched them, as a second Ctrl+V that landed pastes twice
                    var press = await injector.PressControl('v', before is { } at ? landed => Fetched(os, at, landed) : null, CancellationToken.None);
                    if (press == ShortcutPress.NotLanded) return Taken.No;
                    if (press != ShortcutPress.Pressed) return Taken.Kept;
                    await Task.Delay(PasteWait, time);
                    return before == null ? Taken.Unseen : Taken.Yes;
                }, (os, _) => os.CanUseEchoFallback())
                : Taken.Kept;
            if (taken == Taken.Kept)
            {
                // no press made is no sign that nothing wanted them
                if (log.IsEnabled(LogLevel.Warning)) log.LogWarning(LogEvents.FilePaths, "Paste: Ctrl+V could not be pressed, so the files are kept in {Staging}", staging);
                osd.Show(KeptOsd);
            }
            if (taken != Taken.No) return;
            log.LogWarning("Paste: nothing took the files, so they are deleted");
            Directory.Delete(staging, recursive: true);
            osd.Show(NotTakenOsd);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Paste: the files could not be handed to the file manager");
        }
        finally
        {
            lock (_lock) _inUse.Remove(staging);
        }
    }

    // the cursor home, within HomeWait
    private async Task<bool> Home()
    {
        var until = time.GetUtcNow() + HomeWait;
        while (!home())
        {
            if (time.GetUtcNow() >= until) return false;
            await Task.Delay(Poll, time);
        }
        return true;
    }

    // an app fetched the files within PasteWait
    private async Task<bool> Fetched(ILinuxClipboard os, long before, CancellationToken cancel)
    {
        var until = time.GetUtcNow() + PasteWait;
        while (os.FileFetches() == before)
        {
            if (time.GetUtcNow() >= until) return false;
            await Task.Delay(Poll, time, cancel);
        }
        return true;
    }

    // staging folders left over KeptFor, never one in use; a link is removed, never followed
    private void Sweep()
    {
        var cutoff = time.GetUtcNow().UtcDateTime - KeptFor;
        foreach (var entry in new DirectoryInfo(stagingRoot).EnumerateFileSystemInfos())
        {
            try
            {
                lock (_lock)
                    if (_inUse.Contains(entry.FullName))
                        continue;
                if (entry.LastWriteTimeUtc > cutoff) continue;
                if (entry is DirectoryInfo { LinkTarget: null } folder) folder.Delete(recursive: true);
                else entry.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (log.IsEnabled(LogLevel.Debug)) log.LogDebug(ex, "Paste: an old staging folder could not be swept");
            }
        }
    }

    private enum Taken
    {
        Yes,
        Unseen,
        No,
        Kept,
    }
}
