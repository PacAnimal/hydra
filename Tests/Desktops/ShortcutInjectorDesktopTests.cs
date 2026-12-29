using System.Text.Json;
using Hydra.Config;
using Hydra.Management;
using Hydra.Platform.Linux;
using Hydra.Platform.Linux.Wayland;
using Tests.Setup;

namespace Tests.Desktops;

// a master's Ctrl shortcut at home reaching the focused app of a real desktop: XTest on X11, a keyboard opened for the
// press on Wayland (a RemoteDesktop session on GNOME and KDE, the wlroots virtual keyboard on Hyprland)
[Category("Desktops")]
[TestFixture(DesktopKind.Openbox)]
[TestFixture(DesktopKind.KdeX11)]
[TestFixture(DesktopKind.Gnome)]
[TestFixture(DesktopKind.Kde)]
[TestFixture(DesktopKind.Hyprland)]
public sealed class ShortcutInjectorDesktopTests(DesktopKind kind)
{
    private const string Script = "/usr/local/bin/desktop.sh";
    // while this file is in the desktop's runtime directory, the fake portal refuses a RemoteDesktop dialog
    private const string DenyRemoteDesktop = "hydratest-deny-remote-desktop";
    private const int CXkbKeycode = 54;
    // how long a press is given to reach the app before it is pressed once more
    private static readonly TimeSpan LandWait = TimeSpan.FromSeconds(2);

    private Desktop? _desktop;
    private Probe? _probe;
    private NativeEnvironment? _environment;
    private WaylandSession? _session;
    private CapturingLog<WaylandSession> _log = null!;
    private RecordingOsd _osd = null!;
    private JsonElement? _landed;

    [SetUp]
    public void RequireDesktop()
    {
        if (!File.Exists(Script)) Assert.Ignore($"{Script} is not installed; the desktop tests run in the desktop lane's container");
        if (!Desktop.Available(kind)) Assert.Ignore($"this lane has no {Desktop.Arg(kind)} desktop");
        _log = new CapturingLog<WaylandSession>();
        _osd = new RecordingOsd();
        _landed = null;
    }

    [TearDown]
    public async Task StopDesktop()
    {
        if (_session != null) await _session.DisposeAsync();
        _session = null;
        _environment?.Dispose();
        _environment = null;
        if (_probe != null) await _probe.DisposeAsync();
        _probe = null;
        if (_desktop != null) await _desktop.DisposeAsync();
        _desktop = null;
    }

    [Test]
    public async Task CtrlC_ReachesTheFocusedApp()
    {
        var injector = await Start(layout: null);

        Assert.That(await injector.PressControl('c', Landed, CancellationToken.None), Is.EqualTo(ShortcutPress.Pressed), Logged());

        var key = _landed!.Value;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(key.GetProperty("key").GetString(), Is.EqualTo("c"), key.ToString());
            Assert.That(Mods(key), Does.Contain("control"), key.ToString());
        }
    }

    // ru has no c: the C key, which the app matches as Ctrl+C. Only openbox and hyprland start on a layout
    [Test]
    public async Task OnRu_CtrlC_IsTheCKey()
    {
        if (kind is not (DesktopKind.Openbox or DesktopKind.Hyprland)) Assert.Ignore($"{Desktop.Arg(kind)} starts on us only");
        var injector = await Start(layout: "ru");

        Assert.That(await injector.PressControl('c', Landed, CancellationToken.None), Is.EqualTo(ShortcutPress.Pressed), Logged());

        var key = _landed!.Value;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(key.GetProperty("code").GetInt32(), Is.EqualTo(CXkbKeycode), key.ToString());
            Assert.That(Mods(key), Does.Contain("control"), key.ToString());
        }
    }

    // a refused keyboard is shown and asked for again at the next press, which the user grants
    [Test]
    public async Task ARefusedKeyboard_IsShown_AndAskedForAgainAtEveryPress()
    {
        if (kind is not (DesktopKind.Gnome or DesktopKind.Kde)) Assert.Ignore($"{Desktop.Arg(kind)} asks for no keyboard permission");
        var injector = await Start(layout: null);
        var deny = Path.Combine(_desktop!.Env["XDG_RUNTIME_DIR"], DenyRemoteDesktop);
        await File.WriteAllTextAsync(deny, "");

        var first = await injector.PressControl('c', Landed, CancellationToken.None);
        var second = await injector.PressControl('c', Landed, CancellationToken.None);
        File.Delete(deny);
        var granted = await injector.PressControl('c', Landed, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(new[] { first, second }, Is.All.EqualTo(ShortcutPress.Denied), Logged());
            Assert.That(await _osd.Shown.Next("the first refusal"), Is.EqualTo(WaylandShortcutInjector.DeniedOsd));
            Assert.That(await _osd.Shown.Next("the second refusal"), Is.EqualTo(WaylandShortcutInjector.DeniedOsd));
            Assert.That(granted, Is.EqualTo(ShortcutPress.Pressed), Logged());
            Assert.That(_landed?.GetProperty("key").GetString(), Is.EqualTo("c"));
        }
    }

    private async Task<IShortcutInjector> Start(string? layout)
    {
        _desktop = await Desktop.Start(kind, "shortcut-injector", layout);
        _probe = await Probe.Input(_desktop);
        _environment = NativeEnvironment.Swap(_desktop.Env, _desktop.IsWayland ? ["DISPLAY"] : ["WAYLAND_DISPLAY"]);
        if (!_desktop.IsWayland) return new XorgShortcutInjector(TimeProvider.System);
        _session = new WaylandSession(Mode.Master, new ConfigDir(Path.Combine(TestPaths.FreshFixtureRoot(nameof(ShortcutInjectorDesktopTests)), "hydra.conf")),
            _log, TimeProvider.System);
        return new WaylandShortcutInjector(_session, () => false, () => false, _osd, _log, TimeProvider.System);
    }

    // whether the app saw a key that is no modifier pressed, kept as _landed
    private async Task<bool> Landed(CancellationToken cancel)
    {
        _landed = await _probe!.Next(e => Probe.Has(e, "key") && e.GetProperty("pressed").GetBoolean()
                                          && !(e.GetProperty("key").GetString() ?? "").StartsWith("Control")
                                          && !(e.GetProperty("key").GetString() ?? "").StartsWith("Shift"), LandWait);
        return _landed != null;
    }

    private string Logged() => $"the session logged:\n{string.Join('\n', _log.Messages)}";

    private static string[] Mods(JsonElement key) => [.. key.GetProperty("mods").EnumerateArray().Select(m => m.GetString() ?? "")];
}
