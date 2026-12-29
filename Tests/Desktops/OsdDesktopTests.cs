using System.Text.Json;
using Hydra.Platform.Linux;
using Hydra.Platform.Linux.Wayland;
using Hydra.Screen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tests.Setup;

namespace Tests.Desktops;

// each desktop's OSD on the real desktop, driven in this process: the layer shell's where the compositor has one
// (KDE, Hyprland), the X11 one on X11 and on GNOME's XWayland. it shows centred a tenth of the screen's height above
// its bottom, fades and goes, and the pointer clicks through it to the app under it
[Category("Desktops")]
[TestFixture(DesktopKind.Gnome)]
[TestFixture(DesktopKind.Kde)]
[TestFixture(DesktopKind.Hyprland)]
[TestFixture(DesktopKind.Openbox)]
[TestFixture(DesktopKind.KdeX11)]
[NonParallelizable]
public sealed class OsdDesktopTests(DesktopKind kind)
{
    private const string Script = "/usr/local/bin/desktop.sh";
    // long enough that a stalled runner never sees the notice go while a test reads it; Dispose takes it down
    private static readonly TimeSpan Held = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ShowFor = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan FadeFor = TimeSpan.FromSeconds(1);
    // the most moves a click-through test takes to put the pointer on the notice: a compositor's acceleration can fall
    // short of or overshoot a move
    private const int MaxSteers = 10;
    // between hyprctl's answers while waiting for a layer to be listed or to go
    private static readonly TimeSpan HyprctlPoll = TimeSpan.FromMilliseconds(20);

    private Desktop? _desktop;
    private Probe? _probe;
    private UserHands? _hands;
    private NativeEnvironment? _environment;

    private bool LayerShell => kind is DesktopKind.Kde or DesktopKind.Hyprland;

    [OneTimeSetUp]
    public async Task StartDesktop()
    {
        if (!File.Exists(Script)) Assert.Ignore($"{Script} is not installed; the desktop tests run in the desktop lane's container");
        if (!Desktop.Available(kind)) Assert.Ignore($"this lane has no {Desktop.Arg(kind)} desktop");
        _desktop = await Desktop.Start(kind, "osd-" + Desktop.Arg(kind));
        _probe = await Probe.Input(_desktop);
        _hands = await UserHands.Attach(_desktop, TestLog.Factory.CreateLogger<UserHands>());
        // only the desktop's own display: a client must never reach another through one left in the runner's env
        _environment = NativeEnvironment.Swap(_desktop.Env, "DISPLAY", "WAYLAND_DISPLAY", "XAUTHORITY", "HYPRLAND_INSTANCE_SIGNATURE");
    }

    [OneTimeTearDown]
    public async Task StopDesktop()
    {
        _environment?.Dispose();
        if (_hands != null) await _hands.DisposeAsync();
        if (_probe != null) await _probe.DisposeAsync();
        if (_desktop != null) await _desktop.DisposeAsync();
    }

    [Test]
    public void TheOsd_IsTheDesktopsOwn()
    {
        var wayland = _desktop!.IsWayland;
        var chosen = LinuxOsd.Choose(wayland, wayland && LinuxOsd.CompositorHasLayerShell(), _desktop.Env.ContainsKey("DISPLAY"));

        Assert.That(chosen, Is.EqualTo(LayerShell ? LinuxOsdKind.LayerShell : LinuxOsdKind.Xorg));
    }

    // where the desktop put it: hyprland's report, or the X11 window's geometry. kwin cannot be asked, so there the
    // click control below finds the notice where it reports itself
    [Test]
    public async Task ANotice_ShowsCentred_ATenthAboveTheBottom()
    {
        if (kind == DesktopKind.Kde) Assert.Ignore("kwin reports no layer's place; ALayerNoticeTakingThePointer covers it");
        await using var osd = Osd(Held);

        osd.Show("Cursor lock: On");
        var shown = await Placed(await osd.Shown.Task.WaitAsync(Bound));

        var screen = Screen();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown.Width, Is.Positive);
            Assert.That(shown.Height, Is.Positive);
            Assert.That(shown.X, Is.EqualTo((screen.Width - shown.Width) / 2).Within(1), "centred across the screen");
            Assert.That(screen.Height - shown.Bottom, Is.EqualTo(screen.Height / 10).Within(1), "a tenth of the screen's height above its bottom");
        }
    }

    [Test]
    public async Task ANotice_FadesDown_ThenGoes()
    {
        await using var osd = Osd(ShowFor);

        osd.Show("Cursor lock: On");
        await osd.Shown.Task.WaitAsync(Bound);
        await osd.Hidden.Task.WaitAsync(Bound);

        Assert.That(osd.Fades, Is.Not.Empty, "it went without a fade");
        Assert.That(osd.Fades, Is.Ordered.Descending);
    }

    [Test]
    public async Task ANewNotice_ReplacesTheOneShowing()
    {
        await using var osd = Osd(Held);

        osd.Show("one");
        await osd.Shown.Task.WaitAsync(Bound);
        var second = osd.NextShown();
        osd.Show("a much longer second notice");
        var replaced = await second.WaitAsync(Bound);

        Assert.That(replaced.Width, Is.GreaterThan((await osd.Shown.Task).Width), "the second notice is the one showing");
    }

    [Test]
    public async Task ThePointer_ClicksThroughTheNotice_ToTheAppUnderIt()
    {
        await using var osd = Osd(Held);
        osd.Show("Cursor lock: On");
        var shown = await Placed(await osd.Shown.Task.WaitAsync(Bound));

        var at = await SteerOnto(shown);

        Assert.That(shown.Contains(at), Is.True, $"the app took no click inside the notice {shown}: last at {at}");
    }

    // the control for the test above on the layer shell, whose placement only hyprland reports: the same notice made to
    // take the pointer swallows a click where the click-through one let it pass, so that is where it shows
    [Test]
    public async Task ALayerNoticeTakingThePointer_SwallowsAClickWhereItShows()
    {
        if (!LayerShell) Assert.Ignore("the X11 OSD's place is its window's own geometry");
        ShownRect shown;
        await using (var through = Osd(Held))
        {
            through.Show("Cursor lock: On");
            shown = await Placed(await through.Shown.Task.WaitAsync(Bound));
            Assert.That(shown.Contains(await SteerOnto(shown)), Is.True, $"the pointer never reached the notice {shown}");
        }

        await using var taking = Osd(Held, clickThrough: false);
        taking.Show("Cursor lock: On");
        Assert.That(await Placed(await taking.Shown.Task.WaitAsync(Bound)), Is.EqualTo(shown), "the second notice shows where the first did");
        _probe!.Drain();
        await PressAndRelease();
        // the sentinel: a click above the notice, the first the app may see
        await _hands!.MoveBy(0, -(shown.Height + 40));
        await PressAndRelease();
        var first = await NextPress();

        Assert.That(first.Y, Is.LessThan(shown.Y), $"the app took a click on the notice {shown}, at {first}");
    }

    // hyprland's own account of its layers: the notice on the overlay layer while it shows, and gone once it is
    [Test]
    public async Task Hyprland_ListsTheNotice_OnTheOverlayLayer_WhileItShows()
    {
        if (kind != DesktopKind.Hyprland) Assert.Ignore("hyprctl is Hyprland's");
        await using (var osd = Osd(Held))
        {
            osd.Show("Cursor lock: On");
            await osd.Shown.Task.WaitAsync(Bound);
            Assert.That(await HyprlandOverlay(listed: true), Is.Not.Null);
        }
        Assert.That(await HyprlandOverlay(listed: false), Is.Null, "the notice is still listed once taken down");
    }

    // the screen the probe fills
    private ScreenBounds Screen() =>
        new(0, 0, _probe!.Ready.GetProperty("width").GetInt32(), _probe.Ready.GetProperty("height").GetInt32());

    // the desktop's OSD, recording where it showed and every fade step
    private ShownOsd Osd(TimeSpan showFor, bool clickThrough = true) =>
        LayerShell
            ? new ShownOsd.Layer(new WaylandOsdNotification(NullLogger<WaylandOsdNotification>.Instance, showFor, FadeFor, clickThrough: clickThrough), Screen())
            : new ShownOsd.X11(new XorgOsdNotification(NullLogger<XorgOsdNotification>.Instance, showFor, FadeFor));

    // where the notice is: hyprland's own report of the layer, else where the OSD says it put it
    private async Task<ShownRect> Placed(ShownRect reported) =>
        kind == DesktopKind.Hyprland ? await HyprlandOverlay(listed: true) ?? throw new InvalidOperationException("no hydra-osd layer") : reported;

    // the pointer steered onto the notice, clicking to find where it is; the click that landed last
    private async Task<ClickedAt> SteerOnto(ShownRect shown)
    {
        var at = await Click();
        for (var i = 0; i < MaxSteers && !shown.Contains(at); i++)
        {
            await _hands!.MoveBy((int)Math.Round(shown.CentreX - at.X), (int)Math.Round(shown.CentreY - at.Y));
            at = await Click();
        }
        return at;
    }

    // a click where the pointer is, and where the app under it took it: the probe's own account of the pointer, since
    // GTK reports no motion for KWin's EIS moves
    private async Task<ClickedAt> Click()
    {
        _probe!.Drain();
        await PressAndRelease();
        return await NextPress();
    }

    private async Task PressAndRelease()
    {
        await _hands!.Button(Keys.BtnLeft, true);
        await _hands.Button(Keys.BtnLeft, false);
    }

    // the next press the app took, in the order it took them
    private async Task<ClickedAt> NextPress()
    {
        var press = await _probe!.WaitFor(e => Probe.Has(e, "button") && e.GetProperty("pressed").GetBoolean());
        var at = press.GetProperty("at");
        return new ClickedAt(at[0].GetDouble(), at[1].GetDouble());
    }

    // the notice's layer on hyprland's overlay, once it is listed (or once it is not), within the bound: hyprland
    // handles a layer's requests and hyprctl's query on separate sockets, and a layer going may first fade
    private async Task<ShownRect?> HyprlandOverlay(bool listed)
    {
        var deadline = DateTime.UtcNow + Bound;
        while (true)
        {
            var layer = await HyprlandOverlayNow();
            if (layer != null == listed) return layer;
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"hyprctl still {(listed ? "lists no" : "lists the")} {WaylandOsdNotification.Namespace} layer after {Bound}");
            await Task.Delay(HyprctlPoll);
        }
    }

    private async Task<ShownRect?> HyprlandOverlayNow()
    {
        using var process = System.Diagnostics.Process.Start(_desktop!.Process("hyprctl", "layers", "-j"))!;
        var json = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        foreach (var monitor in JsonDocument.Parse(json).RootElement.EnumerateObject())
        {
            // levels "0" to "3": background, bottom, top, overlay
            if (!monitor.Value.GetProperty("levels").TryGetProperty("3", out var overlay)) continue;
            foreach (var layer in overlay.EnumerateArray().Where(l => l.GetProperty("namespace").GetString() == WaylandOsdNotification.Namespace))
            {
                return new ShownRect(layer.GetProperty("x").GetInt32(), layer.GetProperty("y").GetInt32(),
                    layer.GetProperty("w").GetInt32(), layer.GetProperty("h").GetInt32());
            }
        }
        return null;
    }

    // where a notice showed on the screen, in its logical pixels
    private sealed record ShownRect(int X, int Y, int Width, int Height)
    {
        internal int Bottom => Y + Height;
        internal double CentreX => X + Width / 2.0;
        internal double CentreY => Y + Height / 2.0;
        internal bool Contains(ClickedAt at) => at.X >= X && at.X < X + Width && at.Y >= Y && at.Y < Y + Height;
    }

    // where the app under the pointer took a click, in its logical pixels
    private sealed record ClickedAt(double X, double Y);

    // either OSD behind the same record of where it showed, its fade steps and its end
    private abstract class ShownOsd : IAsyncDisposable
    {
        private readonly List<TaskCompletionSource<ShownRect>> _next = [];

        internal TaskCompletionSource<ShownRect> Shown { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Hidden { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal List<double> Fades { get; } = [];

        internal abstract void Show(string text);

        // the notice after the one showing
        internal Task<ShownRect> NextShown()
        {
            var next = new TaskCompletionSource<ShownRect>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_next) _next.Add(next);
            return next.Task;
        }

        protected void OnShown(ShownRect rect)
        {
            if (Shown.TrySetResult(rect)) return;
            lock (_next)
            {
                foreach (var next in _next) next.TrySetResult(rect);
                _next.Clear();
            }
        }

        protected void OnFrame(double opacity)
        {
            if (opacity < 1) lock (Fades) Fades.Add(opacity);
        }

        public abstract ValueTask DisposeAsync();

        internal sealed class Layer : ShownOsd
        {
            private readonly WaylandOsdNotification _osd;

            internal Layer(WaylandOsdNotification osd, ScreenBounds screen)
            {
                _osd = osd;
                osd.Shown += s => OnShown(new ShownRect((screen.Width - s.Width) / 2, screen.Height - s.Margin - s.Height, s.Width, s.Height));
                osd.Frame += OnFrame;
                osd.Hidden += () => Hidden.TrySetResult();
            }

            internal override void Show(string text) => _osd.Show(text);

            public override ValueTask DisposeAsync()
            {
                _osd.Dispose();
                return ValueTask.CompletedTask;
            }
        }

        internal sealed class X11 : ShownOsd
        {
            private readonly XorgOsdNotification _osd;

            // the window's geometry read on the OSD's own thread, from its own display, as it maps
            internal X11(XorgOsdNotification osd)
            {
                _osd = osd;
                var display = XlibRuntime.OpenDisplayOrThrow("OSD desktop tests");
                osd.Shown += window =>
                {
                    _ = NativeMethods.XGetWindowAttributes(display, window, out var a);
                    OnShown(new ShownRect(a.X, a.Y, a.Width, a.Height));
                };
                osd.Frame += f => OnFrame(f.Opacity);
                osd.Hidden += _ => Hidden.TrySetResult();
                Display = display;
            }

            private nint Display { get; }

            internal override void Show(string text) => _osd.Show(text);

            public override ValueTask DisposeAsync()
            {
                _osd.Dispose();
                _ = NativeMethods.XCloseDisplay(Display);
                return ValueTask.CompletedTask;
            }
        }
    }
}
