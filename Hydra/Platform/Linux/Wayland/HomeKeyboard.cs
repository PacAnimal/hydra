namespace Hydra.Platform.Linux.Wayland;

// a master's keyboard at home, opened for one shortcut (IWaylandSession.OpenKeyboard), and what it runs on, let go of in
// order: its parts, then its portal session if any, each even when one before it throws, so no remote control session
// outlives its press
internal sealed class HomeKeyboard(IInjectionDevice device, IReadOnlyList<IDisposable> parts, IAsyncDisposable? session = null) : IAsyncDisposable
{
    internal IInjectionDevice Device { get; } = device;

    public async ValueTask DisposeAsync()
    {
        try
        {
            DisposeParts(0);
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
