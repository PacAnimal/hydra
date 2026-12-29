using Hydra.Keyboard;
using Hydra.Platform;
using Hydra.Platform.Linux;
using Hydra.Relay;
using Tests.Setup;

namespace Tests.Platform;

// the wait for the user's keys before a shortcut is pressed, and a slave's press through its output
[TestFixture]
public class ShortcutInjectorTests
{
    private StartedTimers _time = null!;
    private bool _held;

    [SetUp]
    public void SetUp()
    {
        _time = new StartedTimers();
        _held = true;
    }

    [Test]
    public async Task KeysUp_NoKeyHeld_IsAtOnce()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await KeysUp.Wait(() => false, _time, CancellationToken.None), Is.True);
            Assert.That(_time.Started.Count, Is.Zero, "no wait");
        }
    }

    [Test]
    public async Task KeysUp_WaitsForTheRelease()
    {
        var waiting = KeysUp.Wait(() => _held, _time, CancellationToken.None);

        await _time.Started.Next("the first poll");
        _time.Advance(Polling.Interval);
        await _time.Started.Next("the second poll");
        Assert.That(waiting.IsCompleted, Is.False, "still held");
        _held = false;
        _time.Advance(Polling.Interval);

        Assert.That(await waiting.WaitAsync(TestBound.Bound), Is.True);
    }

    [Test]
    public async Task KeysUp_HeldPastTheBound_IsFalse()
    {
        var waiting = KeysUp.Wait(() => true, _time, CancellationToken.None);

        while (!waiting.IsCompleted)
        {
            await Task.WhenAny(_time.Started.Next("a poll"), waiting).WaitAsync(TestBound.Bound);
            _time.Advance(Polling.Interval);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await waiting, Is.False);
            Assert.That(_time.GetUtcNow() - _time.Start, Is.GreaterThanOrEqualTo(KeysUp.Bound));
        }
    }

    [Test]
    public void KeysUp_Cancelled_Throws()
    {
        using var cancel = new CancellationTokenSource();
        var waiting = KeysUp.Wait(() => true, _time, cancel.Token);

        cancel.Cancel();

        Assert.That(async () => await waiting.WaitAsync(TestBound.Bound), Throws.InstanceOf<OperationCanceledException>());
    }

    private static readonly KeyEventMessage[] CtrlC =
    [
        new(KeyEventType.KeyDown, KeyModifiers.Control, null, SpecialKey.Control_L),
        new(KeyEventType.KeyDown, KeyModifiers.Control, 'c', null),
        new(KeyEventType.KeyUp, KeyModifiers.Control, 'c', null),
        new(KeyEventType.KeyUp, KeyModifiers.None, null, SpecialKey.Control_L),
    ];

    [Test]
    public async Task OnASlave_CtrlAndTheKeyGoThroughItsOutput_AsAMastersWould()
    {
        var output = new RecordingOutput();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await new OutputShortcutInjector(output).PressControl('c', null, CancellationToken.None), Is.EqualTo(ShortcutPress.Pressed));

            Assert.That(output.Keys, Is.EqualTo(CtrlC));
        }
    }

    // a press that did not land is pressed once more, as a new keyboard may drop its first keys
    [Test]
    public async Task OnASlave_APressThatDidNotLand_IsPressedOnceMore()
    {
        var output = new RecordingOutput();
        var asked = 0;

        var pressed = await new OutputShortcutInjector(output).PressControl('c', _ => Task.FromResult(++asked == 2), CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pressed, Is.EqualTo(ShortcutPress.Pressed));
            Assert.That(output.Keys, Is.EqualTo(CtrlC.Concat(CtrlC)));
        }
    }

    [Test]
    public async Task Landing_ThatTookAtOnce_IsPressedOnce()
    {
        var presses = 0;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await ShortcutLanding.Press(() => ++presses > 0, _ => Task.FromResult(true), CancellationToken.None), Is.EqualTo(ShortcutPress.Pressed));
            Assert.That(presses, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Landing_ThatNeverTook_IsPressedTwice_ThenNotLanded()
    {
        var presses = 0;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await ShortcutLanding.Press(() => ++presses > 0, _ => Task.FromResult(false), CancellationToken.None), Is.EqualTo(ShortcutPress.NotLanded));
            Assert.That(presses, Is.EqualTo(2));
        }
    }

    [Test]
    public async Task Landing_APressNotSent_IsUnavailable_AndNotAsked()
    {
        var asked = false;

        var pressed = await ShortcutLanding.Press(() => false, _ =>
        {
            asked = true;
            return Task.FromResult(true);
        }, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pressed, Is.EqualTo(ShortcutPress.Unavailable));
            Assert.That(asked, Is.False);
        }
    }

    private sealed class RecordingOutput : IPlatformOutput
    {
        public List<KeyEventMessage> Keys { get; } = [];
        public void MoveMouse(int x, int y) => throw new NotSupportedException();
        public void MoveMouseRelative(int dx, int dy) => throw new NotSupportedException();
        public void InjectKey(KeyEventMessage msg) => Keys.Add(msg);
        public void InjectMouseButton(MouseButtonMessage msg) => throw new NotSupportedException();
        public void InjectMouseScroll(MouseScrollMessage msg) => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }
}
