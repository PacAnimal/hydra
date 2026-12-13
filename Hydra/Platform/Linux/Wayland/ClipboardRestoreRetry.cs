using System.Collections.Concurrent;

namespace Hydra.Platform.Linux.Wayland;

// Some portal backends restore a session from its token without the clipboard. Such a start is retried once a run
// without the token, so the user grants the clipboard again, as Deskflow does: once for each kind of session, since a
// home keyboard's grant is not the capture's.
internal sealed class ClipboardRestoreRetry
{
    private readonly ConcurrentDictionary<string, bool> _retried = new();

    // whether this start of a kind is retried, which spends that kind's retry
    internal bool Take(string kind, bool usedToken, bool clipboardSupported, bool clipboardEnabled) =>
        ShouldRetry(usedToken, askedClipboard: true, clipboardSupported, clipboardEnabled, _retried.ContainsKey(kind)) && _retried.TryAdd(kind, true);

    internal static bool ShouldRetry(bool usedToken, bool askedClipboard, bool clipboardSupported, bool clipboardEnabled, bool alreadyRetried) =>
        usedToken && askedClipboard && clipboardSupported && !clipboardEnabled && !alreadyRetried;
}
