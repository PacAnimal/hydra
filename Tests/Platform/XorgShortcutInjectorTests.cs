using Hydra.Platform.Linux;
using Tests.Setup;

namespace Tests.Platform;

// the X11 master's Ctrl shortcut at home, pressed through XTest against Xvfb into a focused window of the test's
[TestFixture]
[Category("Linux")]
[NonParallelizable]
public class XorgShortcutInjectorTests
{
    private const ulong ShiftL = 0xFFE1;

    private nint _display;
    private nint _window;
    private StartedTimers _time = null!;

    [OneTimeSetUp]
    public void RequireX11() => X11Required.OrIgnore();

    [SetUp]
    public void SetUp()
    {
        _time = new StartedTimers();
        _display = XlibRuntime.OpenDisplayOrThrow("shortcut injector tests");
        _window = NativeMethods.XCreateSimpleWindow(_display, NativeMethods.XDefaultRootWindow(_display), 0, 0, 200, 200, 0, 0, 0);
        _ = NativeMethods.XSelectInput(_display, _window, NativeMethods.KeyPressMask | NativeMethods.KeyReleaseMask);
        _ = NativeMethods.XMapWindow(_display, _window);
        _ = NativeMethods.XSync(_display, false);
        _ = NativeMethods.XSetInputFocus(_display, _window, NativeMethods.RevertToParent, NativeMethods.CurrentTime);
        _ = NativeMethods.XSync(_display, false);
    }

    [TearDown]
    public void TearDown()
    {
        if (_display == nint.Zero) return;
        _ = NativeMethods.XDestroyWindow(_display, _window);
        _ = NativeMethods.XCloseDisplay(_display);
        _display = nint.Zero;
    }

    [Test]
    public async Task CtrlC_ReachesTheFocusedWindow()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await new XorgShortcutInjector(_time).PressControl('c', null, CancellationToken.None), Is.EqualTo(ShortcutPress.Pressed));

            Assert.That(Keys(), Is.EqualTo(["down Control_L", "down c", "up c", "up Control_L"]));
        }
    }

    [Test]
    public async Task APressThatDidNotLand_IsPressedOnceMore()
    {
        var asked = 0;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await new XorgShortcutInjector(_time).PressControl('c', _ => Task.FromResult(++asked == 2), CancellationToken.None),
                    Is.EqualTo(ShortcutPress.Pressed));

            Assert.That(Keys(), Is.EqualTo(["down Control_L", "down c", "up c", "up Control_L", "down Control_L", "down c", "up c", "up Control_L"]));
        }
    }

    [Test]
    public async Task AKeyHeld_IsWaitedFor()
    {
        var shift = NativeMethods.XKeysymToKeycode(_display, ShiftL);
        Fake(shift, true);

        var pressing = new XorgShortcutInjector(_time).PressControl('v', null, CancellationToken.None);
        await _time.Started.Next("the poll");
        Fake(shift, false);
        _time.Advance(Polling.Interval);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await pressing.WaitAsync(TestBound.Bound), Is.EqualTo(ShortcutPress.Pressed));
            Assert.That(Keys(), Is.EqualTo(["down Shift_L", "up Shift_L", "down Control_L", "down v", "up v", "up Control_L"]));
        }
    }

    [Test]
    public async Task AKeyHeldPastTheBound_PressesNothing()
    {
        var shift = NativeMethods.XKeysymToKeycode(_display, ShiftL);
        Fake(shift, true);
        try
        {
            var pressing = new XorgShortcutInjector(_time).PressControl('c', null, CancellationToken.None);
            while (!pressing.IsCompleted)
            {
                await Task.WhenAny(_time.Started.Next("a poll"), pressing).WaitAsync(TestBound.Bound);
                _time.Advance(Polling.Interval);
            }

            Assert.That(await pressing, Is.EqualTo(ShortcutPress.KeysHeld));
        }
        finally
        {
            Fake(shift, false);
        }
        Assert.That(Keys(), Is.EqualTo(["down Shift_L", "up Shift_L"]));
    }

    private void Fake(uint keycode, bool down)
    {
        _ = NativeMethods.XTestFakeKeyEvent(_display, keycode, down, 0);
        _ = NativeMethods.XSync(_display, false);
    }

    // the window's key events so far, as "down c"
    private List<string> Keys()
    {
        _ = NativeMethods.XSync(_display, false);
        var keys = new List<string>();
        while (NativeMethods.XPending(_display) > 0)
        {
            _ = NativeMethods.XNextEvent(_display, out var ev);
            if (ev.Type is not (NativeMethods.KeyPress or NativeMethods.KeyRelease)) continue;
            var keysym = NativeMethods.XkbKeycodeToKeysym(_display, ev.XKeyKeycode, 0, 0);
            keys.Add($"{(ev.Type == NativeMethods.KeyPress ? "down" : "up")} {Name(keysym)}");
        }
        return keys;
    }

    private static string Name(ulong keysym) => keysym switch
    {
        0xFFE3 => "Control_L",
        ShiftL => "Shift_L",
        < 0x80 => ((char)keysym).ToString(),
        _ => $"0x{keysym:x}",
    };
}
