using Hydra.FileTransfer;
using Microsoft.Extensions.Logging;

namespace Hydra.Platform.Linux;

// The file manager's selection, as its own Ctrl+C copies it: the clipboard is borrowed and cleared, Ctrl+C pressed, and
// what lands read as files, then the clipboard is put back (the keys' own clipboard, a GNOME or KDE master's at home, is
// not: the copy stays). Nothing landing, or a copy that is not files, is nothing selected; the files there before are
// never taken for the selection. A cut is read as a copy, so the source stays. Linux cannot tell which app has the
// keyboard, so whatever does is asked
internal sealed class LinuxFileSelectionDetector(BorrowableClipboard clipboard, IShortcutInjector injector, TimeProvider time, ILogger log)
    : IFileSelectionDetector
{
    // how long a press waits for the copy to land
    internal static readonly TimeSpan CopyWait = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(15);

    public string FileManagerName => "file manager";
    public bool IsFileTransferSupported => true;

    public FileSelectionResult GetSelectedPaths(CancellationToken cancel) => Select(cancel).GetAwaiter().GetResult();

    private async Task<FileSelectionResult> Select(CancellationToken cancel)
    {
        try
        {
            var copied = await clipboard.Borrow(injector, async (keys, os) =>
            {
                // cleared first, so a copy landing is one that moved it off Hydra's write
                if (!os.ClearClipboard()) return Copied.Failed;
                var press = await keys.PressControl('c', landed => Landed(os, landed), cancel);
                if (press == ShortcutPress.NotLanded) return Copied.Nothing;
                if (press != ShortcutPress.Pressed) return Copied.Failed;
                return new Copied(true, true, os.ReadFiles(), os.ChangeCount());
            }, (os, copied) => copied.StillThere(os), _ => Copied.Failed, cancel);
            return copied.Result(log);
        }
        catch (ClipboardUnreadableException ex)
        {
            log.LogWarning(ex, "Copy hotkey: the clipboard could not be read");
            return FileSelectionResult.Failure;
        }
    }

    // a copy moved the clipboard off Hydra's write within CopyWait
    private async Task<bool> Landed(ILinuxClipboard os, CancellationToken cancel)
    {
        var until = time.GetUtcNow() + CopyWait;
        while (os.CanUseEchoFallback())
        {
            if (time.GetUtcNow() >= until) return false;
            await Task.Delay(Poll, time, cancel);
        }
        return true;
    }

    // what the press left: whether it got an answer, whether a copy landed, the files read, and the counter then
    private sealed record Copied(bool Read, bool Landed, CopiedFiles? Files, long? At)
    {
        internal static readonly Copied Failed = new(false, false, null, null);
        internal static readonly Copied Nothing = new(true, false, null, null);

        // what the borrow left still on the clipboard, so it is put back: Hydra's clear when nothing landed, else the copy
        // with the counter where the read left it, else (no counter) the same files; a text copy, unseen, is taken as there
        internal bool StillThere(ILinuxClipboard os) =>
            !Landed ? os.CanUseEchoFallback() :
            At != null ? os.ChangeCount() == At :
            Files == null || os.ReadFiles()?.Paths.SequenceEqual(Files.Paths) == true;

        internal FileSelectionResult Result(ILogger log)
        {
            if (!Read) return FileSelectionResult.Failure;
            if (Files == null) return new FileSelectionResult(true, null);
            if (Files.NotLocal != null)
            {
                if (log.IsEnabled(LogLevel.Warning)) log.LogWarning("Copy hotkey: the selection is not on this machine ({Scheme})", Files.NotLocal);
                return FileSelectionResult.Failure;
            }
            return new FileSelectionResult(true, [.. Files.Paths]);
        }
    }
}
