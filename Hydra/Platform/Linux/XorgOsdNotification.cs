using System.Globalization;
using System.Runtime.InteropServices;
using Hydra.Screen;
using Microsoft.Extensions.Logging;

namespace Hydra.Platform.Linux;

// the OSD on an X11 display, to OsdStyle as macOS and Windows show it: outlined text, centred on the screen the pointer
// is on, 10% of its height from the bottom, shown then faded, with or without a compositor. a borderless
// override-redirect window the pointer clicks through (an empty input shape), its picture in its background pixmap,
// so the server repaints it with no help. where a compositor runs (a _NET_WM_CM_Sn owner) it is a 32-bit ARGB window,
// faded by the compositor through _NET_WM_WINDOW_OPACITY. with none, the server blends nothing: the window is shaped
// to the text's inked pixels, and each frame of the show and the fade is the text blended by cairo over a copy of the
// screen taken under it before it was mapped (where a notice replaces one still showing, the old one's own copy fills
// in what it covered). what changes under the text while it shows is not seen through it.
// it is also GNOME's OSD under Wayland, where mutter has no layer shell: an override-redirect window on XWayland is
// placed where it asks. XWayland's pointer stops where it last left an X window, so there the pointer comes from
// Hydra's own cursor where it drives one (a slave), else from XWayland as on X11.
// every X call runs on the OSD's thread and its own connection (OsdPresenter); a display that cannot be opened, or no
// cairo, XFIXES or SHAPE, leaves the OSD silent
internal sealed class XorgOsdNotification : OsdPresenter
{
    private const string WindowName = "Hydra OSD";

    private readonly Func<ScreenPoint?>? _pointer;

    // OSD thread only
    private nint _display;
    private nint _window;
    private nint _pixmap;
    private nint _colormap;
    // no compositor: the screen under the window, the window's visual, and the picture it shows
    private nint _under, _visual;
    private ScreenPoint _at;
    private OsdImage? _image;
    private bool _composited;
    private nint _windowType, _notificationType, _opacity;

    // for tests: the window just mapped, and the window just hidden; raised on the OSD thread
    internal event Action<nint>? Shown;
    internal event Action<nint>? Hidden;
    // for tests: each opacity the window is shown at, 0 to 1, once the server has the request that shows it; raised on
    // the OSD thread, with the window and (no compositor) the pixmap holding the screen under it
    internal event Action<OsdFrame>? Frame;

    // pointer: where the cursor is when the X server cannot say (XWayland); null asks the server
    public XorgOsdNotification(ILogger<XorgOsdNotification> log, Func<ScreenPoint?>? pointer = null)
        : this(log, OsdStyle.ShowFor, OsdStyle.FadeFor, pointer) { }

    internal XorgOsdNotification(ILogger<XorgOsdNotification> log, TimeSpan showFor, TimeSpan fadeFor, Func<ScreenPoint?>? pointer = null)
        : base(log, showFor, fadeFor)
    {
        _pointer = pointer;
        Start();
    }

    // what the OSD lacks to show anything: the display, cairo, or the X server's XFIXES and SHAPE (click-through, and
    // the shape that keeps an uncomposited window to its text); null when it has them all
    protected override string? Open()
    {
        _display = XlibRuntime.TryOpenDisplay();
        if (_display == nint.Zero) return "the X11 display could not be opened";
        if (OsdImage.Missing() is { } missing) return missing;
        if (!NativeMethods.XFixesQueryExtension(_display, out _, out _)) return "it needs the X server's XFIXES extension";
        if (!NativeMethods.XQueryExtension(_display, "SHAPE", out _, out _, out _)) return "it needs the X server's SHAPE extension";
        _windowType = NativeMethods.XInternAtom(_display, "_NET_WM_WINDOW_TYPE", false);
        _notificationType = NativeMethods.XInternAtom(_display, "_NET_WM_WINDOW_TYPE_NOTIFICATION", false);
        _opacity = NativeMethods.XInternAtom(_display, "_NET_WM_WINDOW_OPACITY", false);
        return null;
    }

    protected override void Close()
    {
        if (_display == nint.Zero) return;
        DestroyWindow();
        _ = NativeMethods.XCloseDisplay(_display);
        _display = nint.Zero;
    }

    // with a compositor, the window's opacity property; without, the frame drawn again at that alpha over the copy of
    // the screen, set as the background again and the window repainted from it
    protected override void SetOpacity(double opacity)
    {
        if (_composited) SetOpacityProperty(opacity);
        else if (_image != null)
        {
            _image.PaintOnto(_display, _pixmap, _visual, _under, opacity);
            _ = NativeMethods.XSetWindowBackgroundPixmap(_display, _window, _pixmap);
            _ = NativeMethods.XClearWindow(_display, _window);
        }
        _ = NativeMethods.XSync(_display, false);
        Frame?.Invoke(new OsdFrame(_window, _under, opacity));
    }

    protected override void HideNotice()
    {
        var window = _window;
        DestroyWindow();
        if (_display != nint.Zero) _ = NativeMethods.XSync(_display, false);
        if (window != nint.Zero) Hidden?.Invoke(window);
    }

    protected override bool ShowNotice(string text)
    {
        var screenNumber = NativeMethods.XDefaultScreen(_display);
        var root = NativeMethods.XDefaultRootWindow(_display);
        // pixels at 96 dpi, scaled by Xft.dpi
        using var image = OsdImage.Render(text, OsdStyle.EmSize * DpiScale());
        // a notice that cannot show still takes down the one it replaces
        if (image == null) { DestroyWindow(); return false; }

        var pointer = _pointer?.Invoke() ?? XorgDisplayHelper.CursorPosition(_display, root) ?? new ScreenPoint(0, 0);
        var screens = XorgDisplayHelper.GetAllScreens(_display, root).Select(s => s.Bounds).ToList();
        if (OsdLayout.ScreenAt(screens, pointer) is not { } screen) { DestroyWindow(); return false; }
        var at = OsdStyle.Place(screen, image.Width, image.Height);

        var hasArgb = NativeMethods.XMatchVisualInfo(_display, screenNumber, 32, NativeMethods.TrueColor, out var argb) != 0;
        var composited = hasArgb && Composited(screenNumber);
        var depth = composited ? 32 : NativeMethods.XDefaultDepth(_display, screenNumber);
        var (width, height) = ((uint)image.Width, (uint)image.Height);

        // the screen under the new window, taken while a notice it replaces still covers its part of it: its pixels
        // there come from that notice's own copy, since the clients under it have not yet repainted what it hid
        var under = composited ? nint.Zero : ScreenUnder(root, at, width, height, (uint)depth);
        DestroyWindow();

        _composited = composited;
        _visual = composited ? argb.Visual : NativeMethods.XDefaultVisual(_display, screenNumber);
        _under = under;
        _at = at;
        // the ARGB visual needs its own colormap; the default visual takes the screen's
        if (composited) _colormap = NativeMethods.XCreateColormap(_display, root, _visual, NativeMethods.AllocNone);
        var attributes = new XSetWindowAttributes { OverrideRedirect = 1, Colormap = composited ? _colormap : NativeMethods.XDefaultColormap(_display, screenNumber) };
        _window = NativeMethods.XCreateWindow(_display, root, at.X, at.Y, width, height, 0, depth,
            NativeMethods.InputOutput, _visual,
            NativeMethods.CWOverrideRedirect | NativeMethods.CWColormap | NativeMethods.CWBorderPixel | NativeMethods.CWBackPixel,
            ref attributes);
        if (_window == nint.Zero) return false;
        _ = NativeMethods.XStoreName(_display, _window, WindowName);
        SetWindowType();
        SetShape(NativeMethods.ShapeInput, []);
        _pixmap = NativeMethods.XCreatePixmap(_display, _window, width, height, (uint)depth);

        // the first frame is drawn before the pixmap becomes the background: drawing into a background pixmap after
        // it is set is undefined (the server may have copied it)
        if (composited) image.PaintOnto(_display, _pixmap, _visual, under: nint.Zero, alpha: 1);
        else
        {
            SetShape(NativeMethods.ShapeBounding, [.. OsdLayout.InkRuns(image.Pixels(), image.Width, image.Height, image.Stride)]);
            _image = image.Keep();
            _image.PaintOnto(_display, _pixmap, _visual, _under, 1);
        }
        _ = NativeMethods.XSetWindowBackgroundPixmap(_display, _window, _pixmap);
        if (composited) SetOpacityProperty(1);

        _ = NativeMethods.XMapWindow(_display, _window);
        _ = NativeMethods.XRaiseWindow(_display, _window);
        _ = NativeMethods.XSync(_display, false);
        Frame?.Invoke(new OsdFrame(_window, _under, 1));
        Shown?.Invoke(_window);
        return true;
    }

    // a new pixmap holding the screen at the rectangle, with what a showing uncomposited notice covers taken from its
    // copy of the screen
    private nint ScreenUnder(nint root, ScreenPoint at, uint width, uint height, uint depth)
    {
        var under = NativeMethods.XCreatePixmap(_display, root, width, height, depth);
        var gc = NativeMethods.XCreateGC(_display, root, 0, nint.Zero);
        try
        {
            // no GraphicsExpose/NoExpose events: this connection never reads them, and they would pile up in its queue
            _ = NativeMethods.XSetGraphicsExposures(_display, gc, false);
            _ = NativeMethods.XSetSubwindowMode(_display, gc, NativeMethods.IncludeInferiors);
            _ = NativeMethods.XCopyArea(_display, root, under, gc, at.X, at.Y, width, height, 0, 0);
            // a source rectangle past the old copy's edges copies only the part inside it
            if (_window != nint.Zero && _under != nint.Zero)
                _ = NativeMethods.XCopyArea(_display, _under, under, gc, at.X - _at.X, at.Y - _at.Y, width, height, 0, 0);
        }
        finally
        {
            _ = NativeMethods.XFreeGC(_display, gc);
        }
        return under;
    }

    private void DestroyWindow()
    {
        if (_window != nint.Zero) _ = NativeMethods.XDestroyWindow(_display, _window);
        if (_pixmap != nint.Zero) _ = NativeMethods.XFreePixmap(_display, _pixmap);
        if (_colormap != nint.Zero) _ = NativeMethods.XFreeColormap(_display, _colormap);
        if (_under != nint.Zero) _ = NativeMethods.XFreePixmap(_display, _under);
        _image?.Dispose();
        _image = null;
        _window = _pixmap = _colormap = _under = nint.Zero;
    }

    // a compositor owns _NET_WM_CM_S<screen> while it runs (EWMH)
    private bool Composited(int screenNumber)
    {
        var selection = NativeMethods.XInternAtom(_display, $"_NET_WM_CM_S{screenNumber}", false);
        return NativeMethods.XGetSelectionOwner(_display, selection) != nint.Zero;
    }

    // Xft.dpi, as the desktop had it when this connection first read its resources, over 96; 1 when unset or
    // unreadable. Xlib keeps that first read, so a later change to Xft.dpi takes a Hydra restart
    private double DpiScale()
    {
        var value = NativeMethods.XGetDefault(_display, "Xft", "dpi");
        return value != nint.Zero
               && double.TryParse(Marshal.PtrToStringUTF8(value), NumberStyles.Float, CultureInfo.InvariantCulture, out var dpi)
               && dpi > 0
            ? dpi / 96
            : 1;
    }

    // a notification, so compositors and their rules treat it as one
    private void SetWindowType() =>
        _ = NativeMethods.XChangeProperty(_display, _window, _windowType, NativeMethods.XA_ATOM, 32, NativeMethods.PropModeReplace, [_notificationType], 1);

    private void SetOpacityProperty(double opacity)
    {
        var value = (nint)(uint)Math.Round(opacity * uint.MaxValue);
        _ = NativeMethods.XChangeProperty(_display, _window, _opacity, NativeMethods.XA_CARDINAL, 32, NativeMethods.PropModeReplace, [value], 1);
    }

    private void SetShape(int kind, XRectangle[] rectangles)
    {
        var region = NativeMethods.XFixesCreateRegion(_display, rectangles, rectangles.Length);
        NativeMethods.XFixesSetWindowShapeRegion(_display, _window, kind, 0, 0, region);
        NativeMethods.XFixesDestroyRegion(_display, region);
    }
}

// one frame the OSD showed: its window, the pixmap with the screen under it (zero with a compositor) and the opacity
internal readonly record struct OsdFrame(nint Window, nint Under, double Opacity);
