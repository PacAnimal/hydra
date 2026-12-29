using System.Runtime.InteropServices;
using Hydra.Screen;
using Microsoft.Extensions.Logging;
using static Hydra.Platform.Linux.Wayland.WaylandProtocols;

namespace Hydra.Platform.Linux.Wayland;

// the OSD on a Wayland compositor with the wlroots layer shell (KDE, Hyprland, Sway), the same picture as X11's
// (CairoImage, to OsdStyle): a layer surface on the overlay layer, anchored to the bottom of its output and centred,
// OsdStyle's 10% of the output's height above its bottom, with an empty input region so the pointer clicks through
// and no keyboard focus. it fades by drawing the picture again at a lower alpha into a free shm buffer each tick.
// the output is the one holding Hydra's own cursor where it drives one (a slave); with none, the compositor's choice
// (its focused output), whose height is only known once the surface enters it, so the margin follows the enter.
// buffers are drawn at the output's integer scale (the largest of them all while the output is the compositor's
// choice). its own connection, so a lost one only silences the OSD
internal sealed class WaylandOsdNotification : OsdPresenter
{
    // the layer surface's namespace, which compositors' rules and tools (hyprctl layers) name it by
    internal const string Namespace = "hydra-osd";
    private static readonly nint NamespaceUtf8 = Marshal.StringToCoTaskMemUTF8(Namespace);
    private const uint LayerOverlay = 3;
    private const uint AnchorBottom = 2;
    private const uint KeyboardInteractivityNone = 0;
    private const uint CompositorVersion = 4;
    private const uint ShmVersion = 1;
    private const uint LayerShellVersion = 4;
    // the shown frame and the next fade step, so a step never waits on the compositor reading the last
    private const int BufferCount = 2;

    private readonly ILogger<WaylandOsdNotification> _log;
    private readonly Func<ScreenPoint?>? _pointer;
    private readonly bool _clickThrough;

    // OSD thread only, bar the proxies' events: those come on the client's dispatch thread
    private WaylandClient? _client;
    private WaylandOutputs? _outputs;
    private nint _compositor, _shm, _layerShell;
    private Notice? _notice;

    // for tests: each notice as the compositor configured it, each frame's alpha once committed, each notice taken
    // down; raised on the OSD thread
    internal event Action<WaylandOsdShown>? Shown;
    internal event Action<double>? Frame;
    internal event Action? Hidden;

    public WaylandOsdNotification(ILogger<WaylandOsdNotification> log, Func<ScreenPoint?>? pointer = null)
        : this(log, OsdStyle.ShowFor, OsdStyle.FadeFor, pointer) { }

    // clickThrough false (tests only) gives the notice the pointer, so a test can tell it is where it says
    internal WaylandOsdNotification(ILogger<WaylandOsdNotification> log, TimeSpan showFor, TimeSpan fadeFor, Func<ScreenPoint?>? pointer = null,
        bool clickThrough = true)
        : base(log, showFor, fadeFor)
    {
        _log = log;
        _pointer = pointer;
        _clickThrough = clickThrough;
        Start();
    }

    // whether the compositor offers what this OSD draws with; a client to ask is the caller's
    internal static bool Supported(WaylandClient client) =>
        client.Find(LayerShell) != null && client.Find(Compositor) != null && client.Find(Shm) != null;

    // a lost connection only silences the OSD; the client logs it, under this OSD's category
    protected override string? Open()
    {
        WaylandClient client;
        try { client = WaylandClient.Connect(_log); }
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException) { return $"the Wayland display could not be reached ({ex.Message})"; }
        _client = client;
        if (!Supported(client)) return "the compositor has no layer shell";
        if (CairoImage.Missing() is { } missing) return missing;
        _compositor = client.Bind(client.Find(Compositor)!, Compositor, CompositorVersion);
        _shm = client.Bind(client.Find(Shm)!, Shm, ShmVersion);
        _layerShell = client.Bind(client.Find(LayerShell)!, LayerShell, LayerShellVersion);
        _outputs = new WaylandOutputs(client, _log);
        return null;
    }

    protected override void Close()
    {
        TakeDown();
        _outputs?.Dispose();
        if (_client is not { } client) return;
        if (!client.IsDisconnected && _layerShell != 0 && client.Version(_layerShell) >= 3) client.Destroy(_layerShell, LayerShellDestroy);
        client.Dispose();
        _client = null;
    }

    protected override bool ShowNotice(string text)
    {
        TakeDown();
        if (_client is not { } client || _outputs is not { } outputs || client.IsDisconnected) return false;

        var all = outputs.Outputs;
        var output = _pointer?.Invoke() is { } at && OsdLayout.ScreenAt([.. all.Select(o => o.Screen.Bounds)], at) is { } bounds
            ? all.FirstOrDefault(o => o.Screen.Bounds == bounds)
            : null;
        var scale = output?.Scale ?? (all.Count > 0 ? all.Max(o => o.Scale) : 1);
        // the compositor's choice until it says which: the first output's height stands in for the margin meanwhile
        var height = output?.Screen.Height ?? (all.Count > 0 ? all[0].Screen.Height : 0);

        var image = CairoImage.Osd(text, OsdStyle.EmSize * scale);
        if (image == null) return false;
        var notice = new Notice(client, image, scale);
        _notice = notice;
        if (Map(client, outputs, notice, output, height))
        {
            if (_log.IsEnabled(LogLevel.Debug))
                _log.LogDebug("OSD shown on {Output}: {Width}x{Height}, {Margin} px above its bottom, at scale {Scale}",
                    output?.Screen.OutputName ?? "the compositor's choice of output", notice.Width, notice.Height, notice.Margin, scale);
            Shown?.Invoke(new WaylandOsdShown(output?.Screen.OutputName, notice.Width, notice.Height, notice.Margin, scale));
            Frame?.Invoke(1);
            return true;
        }
        TakeDown();
        return false;
    }

    protected override void SetOpacity(double opacity)
    {
        if (_notice?.Draw(opacity) == true) Frame?.Invoke(opacity);
    }

    protected override void HideNotice()
    {
        if (TakeDown()) Hidden?.Invoke();
    }

    // the notice's surfaces made, configured and its first frame committed; false when it cannot show
    private bool Map(WaylandClient client, WaylandOutputs outputs, Notice notice, WaylandOutput? output, int height)
    {
        notice.Surface = client.Create(_compositor, CompositorCreateSurface, Surface, (opcode, args) =>
        {
            if (opcode != SurfaceEnter) return;
            var entered = args.Object(0);
            client.Defer(() => Entered(notice, entered));
        }, WaylandArgs.NewId());
        if (_clickThrough) ClickThrough(client, notice.Surface);
        if (client.Version(notice.Surface) >= 3) client.Marshal(notice.Surface, SurfaceSetBufferScale, WaylandArgs.Int(notice.Scale));
        // an output still listed under the client's lock is live: its removal unlists it before freeing its proxy, which
        // takes that lock
        notice.Layer = client.Locked(() => client.Create(_layerShell, LayerShellGetLayerSurface, LayerSurface, (opcode, args) => OnLayer(notice, opcode, args),
            WaylandArgs.NewId(), WaylandArgs.Object(notice.Surface),
            WaylandArgs.Object(output != null && outputs.Outputs.Any(o => o.Proxy == output.Proxy) ? output.Proxy : 0),
            WaylandArgs.UInt(LayerOverlay), WaylandArgs.String(NamespaceUtf8)));
        client.Marshal(notice.Layer, LayerSurfaceSetSize, WaylandArgs.UInt((uint)notice.Width), WaylandArgs.UInt((uint)notice.Height));
        client.Marshal(notice.Layer, LayerSurfaceSetAnchor, WaylandArgs.UInt(AnchorBottom));
        notice.SetMargin(OsdStyle.BottomMargin(height));
        client.Marshal(notice.Layer, LayerSurfaceSetKeyboardInteractivity, WaylandArgs.UInt(KeyboardInteractivityNone));
        // the first commit carries no buffer: the compositor answers it with the configure a buffer must follow
        client.Marshal(notice.Surface, SurfaceCommit);
        if (!client.Roundtrip() || !notice.Ack()) return false;

        // a buffer's size is a whole number of logical pixels at the scale; the picture fills its top left
        notice.Buffers = WaylandShmBuffers.Create(client, _shm, notice.Width * notice.Scale, notice.Height * notice.Scale, BufferCount);
        return notice.Draw(1);
    }

    // the notice showing taken down, once the compositor has handled it; false when none was
    private bool TakeDown()
    {
        if (_notice is not { } notice) return false;
        _notice = null;
        notice.Dispose();
        if (_client is { IsDisconnected: false } client) client.Roundtrip();
        return true;
    }

    // an empty input region: every click reaches what is under the notice
    private void ClickThrough(WaylandClient client, nint surface)
    {
        var region = client.Create(_compositor, CompositorCreateRegion, Region, null, WaylandArgs.NewId());
        client.Marshal(surface, SurfaceSetInputRegion, WaylandArgs.Object(region));
        client.Destroy(region, RegionDestroy);
    }

    // a notice placed by the compositor moves its margin to the height of the output it entered
    private void Entered(Notice notice, nint output)
    {
        if (_outputs?.Outputs.FirstOrDefault(o => o.Proxy == output) is not { } entered) return;
        if (notice.SetMargin(OsdStyle.BottomMargin(entered.Screen.Height)) && _log.IsEnabled(LogLevel.Debug))
            _log.LogDebug("OSD entered {Output}: now {Margin} px above its bottom", entered.Screen.OutputName, notice.Margin);
    }

    // each configure is recorded and acked, the newest only, off the dispatch thread; a closed surface (its output gone)
    // shows nothing more
    private static void OnLayer(Notice notice, uint opcode, WaylandEventArgs args)
    {
        switch (opcode)
        {
            case LayerSurfaceConfigure:
                notice.Configured(args.UInt(0));
                notice.Client.Defer(() => notice.Ack());
                break;
            case LayerSurfaceClosed:
                notice.Close();
                break;
        }
    }

    // one notice's surface, layer surface and buffers. torn down on the OSD thread, while the dispatch thread may still
    // move its margin or ack a configure: those run under its lock and skip a notice already torn down
    private sealed class Notice : IDisposable
    {
        private const long NoSerial = -1;

        private readonly Lock _lock = new();
        private readonly CairoImage _image;
        private bool _disposed;
        private volatile bool _closed;
        // the newest configure's serial, set on the dispatch thread; the newest acked, under the lock
        private long _configured = NoSerial;
        private long _acked = NoSerial;

        internal Notice(WaylandClient client, CairoImage image, int scale)
        {
            Client = client;
            _image = image;
            Scale = scale;
            Width = (image.Width + scale - 1) / scale;
            Height = (image.Height + scale - 1) / scale;
        }

        internal WaylandClient Client { get; }
        internal int Scale { get; }
        // the surface's size in logical pixels, the buffer's over the scale
        internal int Width { get; }
        internal int Height { get; }
        internal nint Surface { get; set; }
        internal nint Layer { get; set; }
        internal WaylandShmBuffers? Buffers { get; set; }
        internal int Margin { get; private set; } = -1;

        internal void Configured(uint serial) => Interlocked.Exchange(ref _configured, serial);

        // the newest configure acked, unless it was already: acking an older serial than one acked, or one twice, is
        // a protocol error. false while none came
        internal bool Ack()
        {
            lock (_lock)
            {
                var serial = Interlocked.Read(ref _configured);
                if (serial == NoSerial) return false;
                if (_disposed || serial == _acked) return true;
                _acked = serial;
                Client.Marshal(Layer, LayerSurfaceAckConfigure, WaylandArgs.UInt((uint)serial));
                Client.Flush();
                return true;
            }
        }

        // the picture at the alpha into a free buffer, attached and committed; false when it cannot show
        internal bool Draw(double alpha)
        {
            lock (_lock)
            {
                if (_disposed || _closed || Buffers?.Take() is not { } buffer) return false;
                _image.PaintInto(buffer.Pixels, Buffers.Stride, alpha);
                Client.Marshal(Surface, SurfaceAttach, WaylandArgs.Object(buffer.Proxy), WaylandArgs.Int(0), WaylandArgs.Int(0));
                Client.Marshal(Surface, SurfaceDamage, WaylandArgs.Int(0), WaylandArgs.Int(0), WaylandArgs.Int(Width), WaylandArgs.Int(Height));
                Client.Marshal(Surface, SurfaceCommit);
                Client.Flush();
                return true;
            }
        }

        // the bottom margin, committed once the surface is configured; false when it was that already or the notice is gone
        internal bool SetMargin(int margin)
        {
            lock (_lock)
            {
                if (_disposed || margin == Margin) return false;
                Margin = margin;
                Client.Marshal(Layer, LayerSurfaceSetMargin, WaylandArgs.Int(0), WaylandArgs.Int(0), WaylandArgs.Int(margin), WaylandArgs.Int(0));
                if (_acked != NoSerial)
                {
                    Client.Marshal(Surface, SurfaceCommit);
                    Client.Flush();
                }
                return true;
            }
        }

        // the compositor closed the layer surface (its output went): it shows nothing more
        internal void Close() => _closed = true;

        // a lost connection still frees the proxies and the shm memory: libwayland frees a destroyed proxy without
        // sending it
        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                if (Layer != 0) Client.Destroy(Layer, LayerSurfaceDestroy);
                if (Surface != 0) Client.Destroy(Surface, SurfaceDestroy);
                Buffers?.Dispose();
                Client.Flush();
                _image.Dispose();
            }
        }
    }
}

// a notice as the compositor configured it: the output asked for (null: the compositor's choice), its logical size,
// its margin above the output's bottom, and the scale its buffers were drawn at
internal sealed record WaylandOsdShown(string? Output, int Width, int Height, int Margin, int Scale);
