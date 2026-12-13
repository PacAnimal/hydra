using Hydra.FileTransfer;
using Hydra.Screen;

namespace Hydra.Platform.Linux;

// the transfer panel on an X11 display: a fixed-size dialog, kept above, of class hydra, placed at the top centre of
// the screen the pointer is on each time it maps. like macOS's, it never takes the keyboard (WM_HINTS input false),
// so keys typed after a paste stay with the app they were meant for. hidden by unmapping it, so the next transfer
// shows the same window. its button dismisses it, as do the window manager's close (WM_DELETE_WINDOW) and Escape
// where something gave it the keyboard. its own connection, read every PumpEvery
internal sealed class XorgTransferPanel : ITransferPanelWindow
{
    private const int TopMargin = 60;
    private const uint LeftButton = 1;

    private readonly nint _display;
    private readonly Action _dismiss;
    private readonly int _scale;
    private readonly uint _escape;
    private readonly nint _deleteWindow;
    private nint _window;
    private TransferPanelView? _view;
    private bool _mapped;

    // for tests: each view once painted, and the window once unmapped
    internal event Action<nint>? Painted;
    internal event Action<nint>? Hidden;

    private XorgTransferPanel(nint display, Action dismiss)
    {
        _display = display;
        _dismiss = dismiss;
        _scale = Math.Max(1, (int)Math.Round(XorgDisplayHelper.DpiScale(display)));
        _escape = NativeMethods.XKeysymToKeycode(display, NativeMethods.XK_Escape);
        _deleteWindow = NativeMethods.XInternAtom(display, "WM_DELETE_WINDOW", false);
    }

    public TimeSpan PumpEvery { get; } = TimeSpan.FromMilliseconds(50);

    // throws with what it lacks: the display or cairo
    internal static XorgTransferPanel Open(Action dismiss)
    {
        var display = XlibRuntime.TryOpenDisplay();
        if (display == nint.Zero) throw new InvalidOperationException("the X11 display could not be opened");
        if (CairoImage.Missing() is { } missing)
        {
            _ = NativeMethods.XCloseDisplay(display);
            throw new InvalidOperationException(missing);
        }
        return new XorgTransferPanel(display, dismiss);
    }

    public void Show(TransferPanelView view)
    {
        _view = view;
        if (_window == nint.Zero) Create();
        if (!_mapped)
        {
            Place();
            _ = NativeMethods.XMapWindow(_display, _window);
            _ = NativeMethods.XRaiseWindow(_display, _window);
            _mapped = true;
        }
        Paint();
    }

    public void Hide()
    {
        if (!_mapped) return;
        _mapped = false;
        _ = NativeMethods.XUnmapWindow(_display, _window);
        _ = NativeMethods.XSync(_display, false);
        Hidden?.Invoke(_window);
    }

    public void Pump()
    {
        while (NativeMethods.XPending(_display) > 0)
        {
            _ = NativeMethods.XNextEvent(_display, out var ev);
            if (ev.EventWindow != _window) continue;
            switch (ev.Type)
            {
                case NativeMethods.Expose:
                    if (_mapped) Paint();
                    break;
                case NativeMethods.ButtonPress when ev.XButtonButton == LeftButton && _view is { } view:
                    if (TransferPanelRenderer.At(view, titleBar: false, (double)ev.XButtonX / _scale, (double)ev.XButtonY / _scale) == TransferPanelPart.Button)
                        _dismiss();
                    break;
                case NativeMethods.KeyPress when ev.XKeyKeycode == _escape:
                    _dismiss();
                    break;
                case NativeMethods.ClientMessage when ev.ClientMessageData0 == _deleteWindow:
                    _dismiss();
                    break;
            }
        }
    }

    public void Dispose()
    {
        if (_window != nint.Zero) _ = NativeMethods.XDestroyWindow(_display, _window);
        _window = nint.Zero;
        _ = NativeMethods.XCloseDisplay(_display);
    }

    private int Width => TransferPanelRenderer.Width * _scale;

    private int Height => TransferPanelRenderer.Height(titleBar: false) * _scale;

    private void Create()
    {
        var root = NativeMethods.XDefaultRootWindow(_display);
        _window = NativeMethods.XCreateSimpleWindow(_display, root, 0, 0, (uint)Width, (uint)Height, 0, 0, 0);
        if (_window == nint.Zero) throw new InvalidOperationException("the transfer panel's window could not be made");
        _ = NativeMethods.XStoreName(_display, _window, TransferFormat.WindowTitle);
        _ = NativeMethods.XChangeProperty(_display, _window, NativeMethods.XA_WM_CLASS, NativeMethods.XA_STRING, 8, NativeMethods.PropModeReplace,
            WmClass, WmClass.Length);
        Atoms("_NET_WM_WINDOW_TYPE", "_NET_WM_WINDOW_TYPE_DIALOG");
        Atoms("_NET_WM_STATE", "_NET_WM_STATE_ABOVE");
        Atoms("WM_PROTOCOLS", "WM_DELETE_WINDOW");
        // never the keyboard: input false, and no user time, so no window manager focuses it on map
        var hints = new nint[NativeMethods.XWMHintsLength];
        hints[0] = NativeMethods.InputHint;
        _ = NativeMethods.XChangeProperty(_display, _window, NativeMethods.XA_WM_HINTS, NativeMethods.XA_WM_HINTS, 32, NativeMethods.PropModeReplace,
            hints, hints.Length);
        _ = NativeMethods.XChangeProperty(_display, _window, NativeMethods.XInternAtom(_display, "_NET_WM_USER_TIME", false), NativeMethods.XA_CARDINAL, 32,
            NativeMethods.PropModeReplace, [0], 1);
        _ = NativeMethods.XSelectInput(_display, _window,
            NativeMethods.ExposureMask | NativeMethods.KeyPressMask | (nint)NativeMethods.ButtonPressMask | NativeMethods.StructureNotifyMask);
    }

    // the top centre of the screen the pointer is on now, asked of the window manager through the size hints as well
    private void Place()
    {
        var root = NativeMethods.XDefaultRootWindow(_display);
        var screen = NativeMethods.XDefaultScreen(_display);
        var pointer = XorgDisplayHelper.CursorPosition(_display, root) ?? new ScreenPoint(0, 0);
        var screens = XorgDisplayHelper.GetAllScreens(_display, root).Select(s => s.Bounds).ToList();
        var bounds = OsdLayout.ScreenAt(screens, pointer) ?? new ScreenBounds(0, 0, NativeMethods.XDisplayWidth(_display, screen), NativeMethods.XDisplayHeight(_display, screen));
        var (x, y) = (bounds.X + (bounds.Width - Width) / 2, bounds.Y + TopMargin * _scale);

        // a position and a fixed size
        var hints = new nint[NativeMethods.XSizeHintsLength];
        hints[0] = NativeMethods.USPosition | NativeMethods.PMinSize | NativeMethods.PMaxSize;
        (hints[1], hints[2]) = (x, y);
        (hints[3], hints[4]) = (Width, Height);
        (hints[5], hints[6], hints[7], hints[8]) = (Width, Height, Width, Height);
        _ = NativeMethods.XChangeProperty(_display, _window, NativeMethods.XA_WM_NORMAL_HINTS, NativeMethods.XA_WM_SIZE_HINTS, 32, NativeMethods.PropModeReplace,
            hints, hints.Length);
        _ = NativeMethods.XMoveWindow(_display, _window, x, y);
    }

    // WM_CLASS: the instance's name, then the class's, each NUL-terminated
    private static readonly byte[] WmClass = "hydra\0Hydra\0"u8.ToArray();

    private void Atoms(string property, string value) =>
        _ = NativeMethods.XChangeProperty(_display, _window, NativeMethods.XInternAtom(_display, property, false), NativeMethods.XA_ATOM, 32,
            NativeMethods.PropModeReplace, [NativeMethods.XInternAtom(_display, value, false)], 1);

    private void Paint()
    {
        if (_view is not { } view) return;
        using var image = TransferPanelRenderer.Render(view, titleBar: false, _scale);
        var screen = NativeMethods.XDefaultScreen(_display);
        image.PaintOnto(_display, _window, NativeMethods.XDefaultVisual(_display, screen), under: nint.Zero, alpha: 1);
        _ = NativeMethods.XSync(_display, false);
        Painted?.Invoke(_window);
    }
}
