using Hydra.Platform.Linux;
using Hydra.Platform.Linux.Wayland;
using Microsoft.Extensions.Logging.Abstractions;
using Tests.Setup;

namespace Tests.Platform.Wayland;

// a Wayland master's Ctrl shortcut at home, on a keyboard opened for the press and the compositor's keymap. Needs
// libxkbcommon, so it self-skips off Linux
[TestFixture]
[Category("Linux")]
public class WaylandShortcutInjectorTests
{
    private const uint KeyLeftCtrl = 29, KeyC = 46, KeyI = 23, KeyJ = 36, KeyV = 47;

    private FakeWaylandSession _session = null!;
    private StartedTimers _time = null!;
    private RecordingOsd _osd = null!;
    private readonly List<RecordingDevice> _opened = [];
    private bool _held;
    private bool _runOnPortal;

    [OneTimeSetUp]
    public void RequireLinux()
    {
        if (!OperatingSystem.IsLinux())
            Assert.Ignore("Requires Linux with libxkbcommon (run ./run-tests.sh linux)");
    }

    [SetUp]
    public void SetUp()
    {
        _session = new FakeWaylandSession();
        _time = new StartedTimers();
        _osd = new RecordingOsd();
        _opened.Clear();
        _held = false;
        _runOnPortal = false;
    }

    [TearDown]
    public void TearDown() => _session.Dispose();

    private WaylandShortcutInjector Injector => new(_session, () => _held, () => _runOnPortal, _osd, NullLogger.Instance, _time);

    private static string Keymap(string layout, string? variant = null) =>
        XkbKeymapLookup.KeymapTextFromNames(new LinuxInputConfig.XkbNames(layout, "pc105", variant, null));

    private static string[] CtrlOn(uint key) =>
        ["start", $"key {KeyLeftCtrl} down", "frame", $"key {key} down", "frame", $"key {key} up", "frame", $"key {KeyLeftCtrl} up", "frame", "stop"];

    // each open hands out a new keyboard on the layout
    private void Keyboards(string keymap, uint group = 0, bool selects = false) => _session.HomeKeyboard = () =>
    {
        var device = new RecordingDevice(keymap: keymap, group: group, selects: selects);
        _opened.Add(device);
        return device;
    };

    // the press, past the keyboard's settle
    private async Task<ShortcutPress> Press(char key, Func<CancellationToken, Task<bool>>? landed = null)
    {
        var pressing = Injector.PressControl(key, landed, CancellationToken.None);
        await Task.WhenAny(_time.Started.Next("the settle"), pressing).WaitAsync(Bound);
        _time.Advance(WaylandShortcutInjector.Settle);
        return await pressing.WaitAsync(Bound);
    }

    // a GNOME or KDE master at home borrows its keyboard session's clipboard, let go of before the keyboard
    [Test]
    public async Task TheKeyboardSessionsClipboard_IsLent_AndLetGoOfBeforeTheKeyboard()
    {
        Keyboards(Keymap("us"));
        List<string> order = [];
        var portal = new SilentPortalClipboard(order);
        _session.KeysClipboard = () => portal;

        await using (var keys = await Injector.Open(CancellationToken.None))
        {
            Assert.That(keys.Clipboard, Is.InstanceOf<PortalClipboardSync>());
            keys.Clipboard!.ReadAll();
            Assert.That(portal.Listened, Is.True, "the sync took the session's clipboard");
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(order, Is.EqualTo(["clipboard, listened to: False"]), "the sync let go of it first");
            Assert.That(_opened.Single().Disposed, Is.True);
        }
    }

    // where the portal enabled no clipboard for the keyboard's session, the run's own is borrowed
    [Test]
    public async Task AKeyboardWithoutAClipboard_LendsNone()
    {
        Keyboards(Keymap("us"));

        await using var keys = await Injector.Open(CancellationToken.None);

        Assert.That(keys.Clipboard, Is.Null);
    }

    // a run whose clipboard is the capture's portal one may not touch it at home, so keys that bring none press nothing
    [Test]
    public async Task OnAPortalRun_AKeyboardWithoutAClipboard_IsUnavailable_AndClosed()
    {
        Keyboards(Keymap("us"));
        _runOnPortal = true;

        Assert.That(await Injector.PressControl('c', null, CancellationToken.None), Is.EqualTo(ShortcutPress.Unavailable));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_opened.Single().Sent, Is.Empty);
            Assert.That(_opened.Single().Disposed, Is.True);
        }
    }

    // with its session's clipboard, a portal run's keys press as any
    [Test]
    public async Task OnAPortalRun_AKeyboardWithAClipboard_Presses()
    {
        Keyboards(Keymap("us"));
        _runOnPortal = true;
        _session.KeysClipboard = () => new SilentPortalClipboard([]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Press('c'), Is.EqualTo(ShortcutPress.Pressed));

            Assert.That(_opened.Single().Sent, Is.EqualTo(CtrlOn(KeyC)));
        }
    }

    [Test]
    public async Task OnUs_CtrlC_IsCtrlAndTheCKey_OnAKeyboardClosedAfter()
    {
        Keyboards(Keymap("us"));

        Assert.That(await Press('c'), Is.EqualTo(ShortcutPress.Pressed));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_opened.Single().Sent, Is.EqualTo(CtrlOn(KeyC)));
            Assert.That(_opened.Single().Disposed, Is.True, "no keyboard, and no remote control indicator, stands between presses");
        }
    }

    // each press on a keyboard of its own, settled before it types
    [Test]
    public async Task EachPress_OpensAKeyboardOfItsOwn()
    {
        Keyboards(Keymap("us"));

        await Press('c');
        await Press('v');

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_session.Opens, Is.EqualTo(2));
            Assert.That(_opened.Select(d => d.Sent), Is.EqualTo([CtrlOn(KeyC), CtrlOn(KeyV)]));
            Assert.That(_opened.All(d => d.Disposed), Is.True);
        }
    }

    // nothing typed until the keyboard has settled, as mutter 50 drops a new keyboard's first keys
    [Test]
    public async Task AKeyboardJustOpened_TypesOnlyOnceSettled()
    {
        Keyboards(Keymap("us"));

        var pressing = Injector.PressControl('c', null, CancellationToken.None);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _time.Started.Next("the settle"), Is.EqualTo(WaylandShortcutInjector.Settle));
            Assert.That(_opened.Single().Sent, Is.Empty);
        }
        _time.Advance(WaylandShortcutInjector.Settle);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await pressing.WaitAsync(Bound), Is.EqualTo(ShortcutPress.Pressed));
            Assert.That(_opened.Single().Sent, Is.EqualTo(CtrlOn(KeyC)));
        }
    }

    [Test]
    public async Task APressThatDidNotLand_IsPressedOnceMore_OnTheSameKeyboard()
    {
        Keyboards(Keymap("us"));
        var asked = 0;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Press('c', _ => Task.FromResult(++asked == 2)), Is.EqualTo(ShortcutPress.Pressed));

            Assert.That(_opened.Single().Sent, Is.EqualTo(CtrlOn(KeyC).Concat(CtrlOn(KeyC))));
        }
    }

    [Test]
    public async Task APressThatNeverLanded_IsNotLanded_AndItsKeyboardClosed()
    {
        Keyboards(Keymap("us"));

        Assert.That(await Press('c', _ => Task.FromResult(false)), Is.EqualTo(ShortcutPress.NotLanded));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_opened.Single().Sent, Is.EqualTo(CtrlOn(KeyC).Concat(CtrlOn(KeyC))));
            Assert.That(_opened.Single().Disposed, Is.True);
        }
    }

    // a refusal is shown, and the keyboard asked for again at every press: nothing remembers it
    [Test]
    public async Task ARefusedKeyboard_IsShown_AndAskedForAgainAtEveryPress()
    {
        Keyboards(Keymap("us"));
        _session.Denies = true;

        var first = await Injector.PressControl('c', null, CancellationToken.None);
        var second = await Injector.PressControl('c', null, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(new[] { first, second }, Is.All.EqualTo(ShortcutPress.Denied));
            Assert.That(_session.Opens, Is.EqualTo(2), "asked again");
            Assert.That(await _osd.Shown.Next("the first refusal"), Is.EqualTo(WaylandShortcutInjector.DeniedOsd));
            Assert.That(await _osd.Shown.Next("the second refusal"), Is.EqualTo(WaylandShortcutInjector.DeniedOsd));
        }

        _session.Denies = false;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Press('c'), Is.EqualTo(ShortcutPress.Pressed), "granted the next time it is asked");
            Assert.That(_session.Opens, Is.EqualTo(3));
        }
    }

    // the layout's own c, as the desktop there matches the shortcut
    [Test]
    public async Task OnDvorak_CtrlC_IsTheKeyTypingC()
    {
        Keyboards(Keymap("us", "dvorak"));

        await Press('c');

        Assert.That(_opened.Single().Sent, Is.EqualTo(CtrlOn(KeyI)));
    }

    // no Latin group: the key at c's place on a us keyboard, which apps match as Ctrl+C
    [Test]
    public async Task OnRu_CtrlC_IsTheUsKeyOfC()
    {
        Keyboards(Keymap("ru"));

        await Press('c');

        Assert.That(_opened.Single().Sent, Is.EqualTo(CtrlOn(KeyC)));
    }

    // ru in effect on us,ru: the Latin group's key, pressed under the effective group, as Ctrl+С is matched as Ctrl+C
    [Test]
    public async Task OnUsRu_UnderRu_CtrlC_IsTheLatinKey()
    {
        Keyboards(Keymap("us,ru"), group: 1);

        await Press('c');

        Assert.That(_opened.Single().Sent, Is.EqualTo(CtrlOn(KeyC)));
    }

    // a device that selects groups (the wlroots keyboard) selects the Latin key's group around it, and lets go after
    [Test]
    public async Task OnAGroupSelectingKeyboard_UnderRu_SelectsTheLatinGroupAroundTheKey()
    {
        Keyboards(Keymap("us,ru"), group: 1, selects: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Press('j'), Is.EqualTo(ShortcutPress.Pressed));

            Assert.That(_opened.Single().Sent, Is.EqualTo(
            [
                "start", "group 0", $"key {KeyLeftCtrl} down", "frame", $"key {KeyJ} down", "frame", $"key {KeyJ} up", "frame", $"key {KeyLeftCtrl} up", "frame",
            "group none", "stop",
        ]));
        }
    }

    // no keyboard is opened under the hotkey's chord, so no permission dialog comes up while the user still holds it
    [Test]
    public async Task WaitsForTheHotkeysChord_ToBeLetGo_BeforeOpeningAKeyboard()
    {
        Keyboards(Keymap("us"));
        _held = true;

        var pressing = Injector.PressControl('v', null, CancellationToken.None);
        await _time.Started.Next("the poll");
        Assert.That(_session.Opens, Is.Zero, "nothing opened under the chord");
        _held = false;
        _time.Advance(Polling.Interval);
        await _time.Started.Next("the settle");
        _time.Advance(WaylandShortcutInjector.Settle);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await pressing.WaitAsync(Bound), Is.EqualTo(ShortcutPress.Pressed));
            Assert.That(_opened.Single().Sent, Is.EqualTo(CtrlOn(KeyV)));
        }
    }

    [Test]
    public async Task AChordHeldPastTheBound_IsKeysHeld_AndOpensNothing()
    {
        Keyboards(Keymap("us"));
        _held = true;

        var pressing = Injector.PressControl('c', null, CancellationToken.None);
        while (!pressing.IsCompleted)
        {
            await Task.WhenAny(_time.Started.Next("a poll"), pressing).WaitAsync(Bound);
            _time.Advance(Polling.Interval);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await pressing, Is.EqualTo(ShortcutPress.KeysHeld));
            Assert.That(_session.Opens, Is.Zero);
        }
    }

    [Test]
    public async Task NoKeyboard_IsUnavailable() =>
        Assert.That(await Injector.PressControl('c', null, CancellationToken.None), Is.EqualTo(ShortcutPress.Unavailable));

    [Test]
    public async Task AKeyboardWithNoKeymap_IsUnavailable_AndClosed()
    {
        var device = new RecordingDevice();
        _session.HomeKeyboard = () => device;

        Assert.That(await Injector.PressControl('c', null, CancellationToken.None), Is.EqualTo(ShortcutPress.Unavailable));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(device.Sent, Is.Empty);
            Assert.That(device.Disposed, Is.True);
        }
    }
}
