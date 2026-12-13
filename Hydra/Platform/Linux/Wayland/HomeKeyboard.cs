namespace Hydra.Platform.Linux.Wayland;

// a master's keyboard at home, opened for one borrow (IWaylandSession.OpenKeyboard), and what it runs on, let go of in
// order: its clipboard, its parts, then its portal session if any, each even when one before it throws, so no remote
// control session outlives its borrow
internal sealed class HomeKeyboard(IInjectionDevice device, IReadOnlyList<IDisposable> parts, IAsyncDisposable? session = null) : IAsyncDisposable
{
    internal IInjectionDevice Device { get; } = device;
    // the session's clipboard, where the portal enabled one: a GNOME or KDE master's clipboard at home
    internal IPortalClipboard? Clipboard { get; init; }

    public async ValueTask DisposeAsync()
    {
        try
        {
            try
            {
                if (Clipboard is IAsyncDisposable clipboard) await clipboard.DisposeAsync();
            }
            finally
            {
                DisposeParts(0);
            }
        }
        finally
        {
            if (session != null) await session.DisposeAsync();
        }
    }

    private void DisposeParts(int from)
    {
        if (from == parts.Count) return;
        try
        {
            parts[from].Dispose();
        }
        finally
        {
            DisposeParts(from + 1);
        }
    }
}
