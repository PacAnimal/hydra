using System.Runtime.InteropServices;
using Hydra.FileTransfer;
using Microsoft.Extensions.Logging;
using static Hydra.Platform.Linux.Wayland.WaylandProtocols;

namespace Hydra.Platform.Linux.Wayland;

// the transfer panel on a Wayland compositor: an xdg toplevel of a fixed size, titled and named after Hydra's desktop
// entry, placed by the compositor. decorated by the compositor where it offers xdg-decoration and agrees to (KDE),
// else with a title bar of our own (GNOME), dragged through xdg_toplevel.move. its button and Escape dismiss it, as
// does the compositor's close. hidden by destroying the toplevel; the next view maps a new one. drawn at the largest
// output scale. its own connection, so a lost one only drops this window
internal sealed class WaylandTransferPanel : ITransferPanelWindow
{
    private const uint CompositorVersion = 4;
    private const uint ShmVersion = 1;
    private const uint WmBaseVersion = 1;
    private const uint DecorationVersion = 1;
    private const uint SeatVersion = 5;
    // the shown frame and the next, so a new view never waits on the compositor reading the last
    private const int BufferCount = 2;
    private const uint KeyEscape = 1;
    private const uint ButtonLeft = 0x110;
    private const uint Pressed = 1;
    private static readonly nint TitleUtf8 = Marshal.StringToCoTaskMemUTF8(TransferFormat.WindowTitle);
    private static readonly nint AppIdUtf8 = Marshal.StringToCoTaskMemUTF8(WaylandSession.AppId);

    private readonly WaylandClient _client;
    private readonly WaylandOutputs _outputs;
    private readonly Action _dismiss;
    private readonly nint _compositor, _shm, _wmBase, _decorations, _seat;

    // what the dispatch thread defers runs once the event lock is let go, so it may meet the panel disposed: it checks
    // _closed under _gate, which teardown holds, always taken before the client's lock
    private readonly Lock _gate = new();
    private bool _closed;
    private nint _pointer, _keyboard;

    // the dispatch thread's: where the pointer and the keyboard are
    private nint _pointerOn, _keyboardOn;
    private double _pointerX, _pointerY;

    // made and torn down on the dialog's thread, read on the dispatch thread
    private volatile Toplevel? _shown;

    // for tests: each toplevel as the compositor configured it, raised on the dialog's thread; the keyboard coming to
    // it, raised off the dispatch
    internal event Action<WaylandPanelShown>? Shown;
    internal event Action? KeyboardEntered;

    private WaylandTransferPanel(WaylandClient client, Action dismiss, ILogger log)
    {
        _client = client;
        _dismiss = dismiss;
        _compositor = client.Bind(client.Find(Compositor)!, Compositor, CompositorVersion);
        _shm = client.Bind(client.Find(Shm)!, Shm, ShmVersion);
        _wmBase = client.Bind(client.Find(WmBase)!, WmBase, WmBaseVersion, OnWmBase);
        _decorations = client.Find(DecorationManager) is { } decorations ? client.Bind(decorations, DecorationManager, DecorationVersion) : 0;
        _seat = client.Find(Seat) is { } seat ? client.Bind(seat, Seat, SeatVersion, OnSeat) : 0;
        _outputs = new WaylandOutputs(client, log);
    }

    public TimeSpan PumpEvery => Timeout.InfiniteTimeSpan;

    // throws with what it lacks: the display, xdg-shell or cairo
    internal static WaylandTransferPanel Open(Action dismiss, ILogger log)
    {
        var client = WaylandClient.Connect(log);
        try
        {
            if (client.Find(WmBase) == null || client.Find(Compositor) == null || client.Find(Shm) == null)
                throw new InvalidOperationException("the compositor has no xdg-shell");
            if (CairoImage.Missing() is { } missing) throw new InvalidOperationException(missing);
            var panel = new WaylandTransferPanel(client, dismiss, log);
            client.Roundtrip();
            return panel;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public void Show(TransferPanelView view)
    {
        if (_client.IsDisconnected) throw new InvalidOperationException("the Wayland display connection was lost");
        var shown = _shown ?? Map();
        shown.Draw(view);
    }

    public void Hide()
    {
        if (_shown is not { } shown) return;
        _shown = null;
        shown.Dispose();
        if (!_client.IsDisconnected) _client.Roundtrip();
    }

    // events come on the client's dispatch thread
    public void Pump() { }

    public void Dispose()
    {
        Hide();
        lock (_gate)
        {
            _closed = true;
            // a lost connection still frees the proxies: libwayland frees a destroyed proxy without sending it
            if (_pointer != 0) _client.Destroy(_pointer, WlPointerRelease);
            if (_keyboard != 0) _client.Destroy(_keyboard, WlKeyboardRelease);
            if (_seat != 0) _client.Destroy(_seat, WlSeatRelease);
            if (_decorations != 0) _client.Destroy(_decorations, DecorationManagerDestroy);
            _client.Destroy(_wmBase, WmBaseDestroy);
        }
        _outputs.Dispose();
        _client.Dispose();
    }

    // a toplevel made, configured, and fitted to the decorations the compositor agreed to
    private Toplevel Map()
    {
        var all = _outputs.Outputs;
        var scale = all.Count > 0 ? all.Max(o => o.Scale) : 1;
        var toplevel = new Toplevel(_client, scale, _dismiss);
        try
        {
            toplevel.Surface = _client.Create(_compositor, CompositorCreateSurface, Surface, null, WaylandArgs.NewId());
            if (_client.Version(toplevel.Surface) >= 3) _client.Marshal(toplevel.Surface, SurfaceSetBufferScale, WaylandArgs.Int(scale));
            toplevel.XdgSurface = _client.Create(_wmBase, WmBaseGetXdgSurface, XdgSurface, toplevel.OnXdgSurface, WaylandArgs.NewId(),
                WaylandArgs.Object(toplevel.Surface));
            toplevel.Window = _client.Create(toplevel.XdgSurface, XdgSurfaceGetToplevel, XdgToplevel, toplevel.OnToplevel, WaylandArgs.NewId());
            _client.Marshal(toplevel.Window, ToplevelSetTitle, WaylandArgs.String(TitleUtf8));
            _client.Marshal(toplevel.Window, ToplevelSetAppId, WaylandArgs.String(AppIdUtf8));
            if (_decorations != 0)
            {
                toplevel.Decoration = _client.Create(_decorations, DecorationManagerGetToplevelDecoration, ToplevelDecoration, toplevel.OnDecoration,
                    WaylandArgs.NewId(), WaylandArgs.Object(toplevel.Window));
                _client.Marshal(toplevel.Decoration, ToplevelDecorationSetMode, WaylandArgs.UInt(DecorationServerSide));
            }
            // the first commit carries no buffer: the compositor answers it with the configure a buffer must follow
            _client.Marshal(toplevel.Surface, SurfaceCommit);
            if (!_client.Roundtrip() || !toplevel.Ack()) throw new InvalidOperationException("the compositor did not configure the transfer panel");

            toplevel.TitleBar = toplevel.DecorationMode != DecorationServerSide;
            var (width, height) = (TransferPanelRenderer.Width, TransferPanelRenderer.Height(toplevel.TitleBar));
            _client.Marshal(toplevel.Window, ToplevelSetMinSize, WaylandArgs.Int(width), WaylandArgs.Int(height));
            _client.Marshal(toplevel.Window, ToplevelSetMaxSize, WaylandArgs.Int(width), WaylandArgs.Int(height));
            toplevel.Buffers = WaylandShmBuffers.Create(_client, _shm, width * scale, height * scale, BufferCount);
        }
        catch
        {
            toplevel.Dispose();
            throw;
        }
        _shown = toplevel;
        Shown?.Invoke(new WaylandPanelShown(!toplevel.TitleBar, TransferPanelRenderer.Width, TransferPanelRenderer.Height(toplevel.TitleBar), scale));
        return toplevel;
    }

    private void OnWmBase(uint opcode, WaylandEventArgs args)
    {
        if (opcode != WmBasePing) return;
        var serial = args.UInt(0);
        _client.Defer(() =>
        {
            lock (_gate)
                if (!_closed) _client.Marshal(_wmBase, WmBasePong, WaylandArgs.UInt(serial));
        });
    }

    // the seat's pointer and keyboard, each asked for once the seat has it, off the dispatch
    private void OnSeat(uint opcode, WaylandEventArgs args)
    {
        if (opcode != WlSeatCapabilities) return;
        var capabilities = args.UInt(0);
        _client.Defer(() => Devices(capabilities));
    }

    private void Devices(uint capabilities)
    {
        lock (_gate)
        {
            if (_closed) return;
            if ((capabilities & WlSeatCapabilityPointer) != 0 && _pointer == 0)
                _pointer = _client.Create(_seat, WlSeatGetPointer, WaylandProtocols.Pointer, OnPointer, WaylandArgs.NewId());
            if ((capabilities & WlSeatCapabilityKeyboard) != 0 && _keyboard == 0)
                _keyboard = _client.Create(_seat, WlSeatGetKeyboard, WaylandProtocols.Keyboard, OnKeyboard, WaylandArgs.NewId());
        }
    }

    private void OnPointer(uint opcode, WaylandEventArgs args)
    {
        switch (opcode)
        {
            case WlPointerEnter:
                _pointerOn = args.Object(1);
                (_pointerX, _pointerY) = (WaylandArgs.FromFixed(args.Int(2)), WaylandArgs.FromFixed(args.Int(3)));
                break;
            case WlPointerLeave:
                _pointerOn = 0;
                break;
            case WlPointerMotion:
                (_pointerX, _pointerY) = (WaylandArgs.FromFixed(args.Int(1)), WaylandArgs.FromFixed(args.Int(2)));
                break;
            case WlPointerButton when args.UInt(2) == ButtonLeft && args.UInt(3) == Pressed:
                Clicked(args.UInt(0));
                break;
        }
    }

    private void Clicked(uint serial)
    {
        if (_shown is not { View: { } view } shown || _pointerOn != shown.Surface) return;
        switch (TransferPanelRenderer.At(view, shown.TitleBar, _pointerX, _pointerY))
        {
            case TransferPanelPart.Button:
                _dismiss();
                break;
            case TransferPanelPart.TitleBar:
                _client.Defer(() => shown.Move(_seat, serial));
                break;
        }
    }

    private void OnKeyboard(uint opcode, WaylandEventArgs args)
    {
        switch (opcode)
        {
            case WlKeyboardKeymap:
                _ = EvdevNativeMethods.Close(args.Fd(1));
                break;
            case WlKeyboardEnter:
                _keyboardOn = args.Object(1);
                if (_shown is { } entered && _keyboardOn == entered.Surface) _client.Defer(() => KeyboardEntered?.Invoke());
                break;
            case WlKeyboardLeave:
                _keyboardOn = 0;
                break;
            case WlKeyboardKey when args.UInt(2) == KeyEscape && args.UInt(3) == Pressed && _shown is { } shown && _keyboardOn == shown.Surface:
                _dismiss();
                break;
        }
    }

    // one shown toplevel's objects and buffers. torn down on the dialog's thread, while what the dispatch thread
    // deferred may still ack a configure or move it: those run under its lock and skip a toplevel already torn down
    private sealed class Toplevel(WaylandClient client, int scale, Action dismiss) : IDisposable
    {
        private const long NoSerial = -1;

        private readonly Lock _lock = new();
        private bool _disposed;
        private long _configured = NoSerial;
        private long _acked = NoSerial;

        internal nint Surface { get; set; }
        internal nint XdgSurface { get; set; }
        internal nint Window { get; set; }
        internal nint Decoration { get; set; }
        internal uint DecorationMode { get; private set; }
        internal bool TitleBar { get; set; }
        internal WaylandShmBuffers? Buffers { get; set; }
        // read on the dispatch thread
        internal volatile TransferPanelView? View;

        // each configure recorded and acked, the newest only, off the dispatch
        internal void OnXdgSurface(uint opcode, WaylandEventArgs args)
        {
            if (opcode != XdgSurfaceConfigure) return;
            Interlocked.Exchange(ref _configured, args.UInt(0));
            client.Defer(() => Ack());
        }

        internal void OnToplevel(uint opcode, WaylandEventArgs _)
        {
            if (opcode == ToplevelClose) dismiss();
        }

        internal void OnDecoration(uint opcode, WaylandEventArgs args)
        {
            if (opcode == ToplevelDecorationConfigure) DecorationMode = args.UInt(0);
        }

        // the newest configure acked and committed, unless it was already; false while none came
        internal bool Ack()
        {
            lock (_lock)
            {
                var serial = Interlocked.Read(ref _configured);
                if (serial == NoSerial) return false;
                if (_disposed || serial == _acked) return true;
                _acked = serial;
                client.Marshal(XdgSurface, XdgSurfaceAckConfigure, WaylandArgs.UInt((uint)serial));
                if (View != null) client.Marshal(Surface, SurfaceCommit);
                client.Flush();
                return true;
            }
        }

        // the user's drag of our title bar, handed to the compositor; nothing once torn down
        internal void Move(nint seat, uint serial)
        {
            lock (_lock)
                if (!_disposed) client.Marshal(Window, ToplevelMove, WaylandArgs.Object(seat), WaylandArgs.UInt(serial));
        }

        // the view into a free buffer, attached and committed; with every buffer still busy after a roundtrip it is
        // left undrawn, the next view drawn in its place
        internal void Draw(TransferPanelView view)
        {
            View = view;
            if (Buffers is not { } buffers) return;
            using var image = TransferPanelRenderer.Render(view, TitleBar, scale);
            // a roundtrip lets the compositor release one
            if ((buffers.Take() ?? (client.Roundtrip() ? buffers.Take() : null)) is not { } buffer) return;
            lock (_lock)
            {
                if (_disposed) return;
                image.PaintInto(buffer.Pixels, buffers.Stride, alpha: 1);
                client.Marshal(Surface, SurfaceAttach, WaylandArgs.Object(buffer.Proxy), WaylandArgs.Int(0), WaylandArgs.Int(0));
                client.Marshal(Surface, SurfaceDamage, WaylandArgs.Int(0), WaylandArgs.Int(0),
                    WaylandArgs.Int(TransferPanelRenderer.Width), WaylandArgs.Int(TransferPanelRenderer.Height(TitleBar)));
                client.Marshal(Surface, SurfaceCommit);
                client.Flush();
            }
        }

        // a lost connection still frees the proxies and the shm memory: libwayland frees a destroyed proxy without
        // sending it
        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                if (Decoration != 0) client.Destroy(Decoration, ToplevelDecorationDestroy);
                if (Window != 0) client.Destroy(Window, ToplevelDestroy);
                if (XdgSurface != 0) client.Destroy(XdgSurface, XdgSurfaceDestroy);
                if (Surface != 0) client.Destroy(Surface, SurfaceDestroy);
                Buffers?.Dispose();
                client.Flush();
            }
        }
    }
}

// a panel as the compositor configured it: decorated by the compositor or by its own title bar, its logical size and
// the scale its buffers are drawn at
internal sealed record WaylandPanelShown(bool ServerDecorated, int Width, int Height, int Scale);
