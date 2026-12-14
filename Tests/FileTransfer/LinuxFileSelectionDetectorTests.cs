using System.Text;
using Hydra.Platform.Linux;
using Tests.Setup;

namespace Tests.FileTransfer;

// the copy hotkey on Linux: the file manager's own Ctrl+C on a borrowed clipboard, read as files, the clipboard put back
[TestFixture]
public class LinuxFileSelectionDetectorTests
{
    private const string TextType = "text/plain;charset=utf-8";

    private StartedTimers _time = null!;
    private FakeLinuxClipboard _os = null!;
    private FakeShortcutInjector _injector = null!;
    private CapturingLog<LinuxFileSelectionDetector> _log = null!;
    private LinuxFileSelectionDetector _detector = null!;
    private BorrowableClipboard _clipboard = null!;
    private bool _ready;
    private CancellationTokenSource _cancel = null!;

    [SetUp]
    public void SetUp()
    {
        _cancel = new CancellationTokenSource();
        _ready = true;
        Use(new FakeLinuxClipboard());
    }

    [TearDown]
    public void TearDown() => _cancel.Dispose();

    private void Use(FakeLinuxClipboard os)
    {
        _time = new StartedTimers();
        _os = os;
        _injector = new FakeShortcutInjector(_time);
        _log = new CapturingLog<LinuxFileSelectionDetector>();
        _clipboard = new BorrowableClipboard(os, _log);
        _detector = new LinuxFileSelectionDetector(_clipboard, _injector, () => _ready, _time, _log);
    }

    private string? ServedText => _os.Served.TryGetValue(TextType, out var text) ? Encoding.UTF8.GetString(text) : null;

    [Test]
    public void TheFileManagersCopy_IsTheSelection_AndTheClipboardIsPutBack()
    {
        _os.Copy("mine");
        _injector.OnPress = _ => _os.CopyFiles("/home/u/a.txt", "/home/u/b");

        var result = _detector.GetSelectedPaths(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Paths, Is.EqualTo(["/home/u/a.txt", "/home/u/b"]));
            Assert.That(result.FileManagerFocused, Is.True);
            Assert.That(_injector.Pressed, Is.EqualTo(['c']), "one Ctrl+C, which landed");
            Assert.That(ServedText, Is.EqualTo("mine"));
        }
    }

    // a Wayland transfer panel has the keyboard, so a Ctrl+C pressed while it shows would copy nothing from the file
    // manager: the press waits for it to go
    [Test]
    public async Task UntilTheKeysReachTheFileManager_ThePressWaits()
    {
        _ready = false;
        _injector.OnPress = _ => _os.CopyFiles("/home/u/a.txt");

        var copying = Task.Run(() => _detector.GetSelectedPaths(CancellationToken.None));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _time.Started.Next("a look for the keys"), Is.EqualTo(Polling.Interval));
            Assert.That(_injector.Opened, Is.Zero, "no keys opened while the panel has the keyboard");
        }
        _ready = true;
        _time.Advance(Polling.Interval);
        var result = await copying.WaitAsync(TestBound.Bound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Paths, Is.EqualTo(["/home/u/a.txt"]));
            Assert.That(_injector.Pressed, Is.EqualTo(['c']));
        }
    }

    // a panel that never goes is no copy: nothing is borrowed or pressed, and the copy fails
    [Test]
    public async Task NeverReady_FailsTheCopy_UntouchedClipboard()
    {
        _ready = false;
        _os.Copy("mine");

        var copying = Task.Run(() => _detector.GetSelectedPaths(CancellationToken.None));
        Assert.That(await _time.Started.Next("a look for the keys"), Is.EqualTo(Polling.Interval));
        _time.Advance(LinuxFileSelectionDetector.KeysWait);
        var result = await copying.WaitAsync(TestBound.Bound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Failed, Is.True);
            Assert.That(_injector.Opened, Is.Zero);
            Assert.That(_os.Writes, Is.Empty);
            Assert.That(ServedText, Is.EqualTo("mine"));
        }
    }

    // the keys' open can wait seconds (a chord let go of, a new keyboard settling): a master's cursor leaving meanwhile
    // takes the keys into its grab, so no Ctrl+C goes and the clipboard is not borrowed: not even its counter moves,
    // which a slave's next pull would read as a copy
    [Test]
    public void KeysNoLongerReachingTheFileManager_AsTheyOpen_PressNothing()
    {
        _os.Copy("mine");
        var counted = _clipboard.ChangeCount();
        _injector.OnOpen = () => _ready = false;

        var result = _detector.GetSelectedPaths(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Failed, Is.True);
            Assert.That(_injector.Pressed, Is.Empty);
            Assert.That(_injector.Closed, Is.EqualTo(1), "the keys closed");
            Assert.That(_os.Writes, Is.Empty, "not even cleared");
            Assert.That(ServedText, Is.EqualTo("mine"));
            Assert.That(_clipboard.ChangeCount(), Is.EqualTo(counted), "no copy counted");
        }
    }

    // a hotkey's copy given up on (the router stopping) stops waiting for the keys
    [Test]
    public async Task ACancelWhileWaiting_EndsTheWait()
    {
        _ready = false;
        var token = _cancel.Token;

        var copying = Task.Run(() => _detector.GetSelectedPaths(token));
        Assert.That(await _time.Started.Next("a look for the keys"), Is.EqualTo(Polling.Interval));
        await _cancel.CancelAsync();

        Assert.That(async () => await copying.WaitAsync(TestBound.Bound), Throws.InstanceOf<OperationCanceledException>());
        Assert.That(_injector.Opened, Is.Zero);
    }

    // a GNOME or KDE master at home: the keys' session serves the clipboard, which goes with it, so the copy is made and
    // read there, the run's clipboard is never touched, and nothing is put back
    [Test]
    public void TheKeysOwnClipboard_IsLentInstead_AndNothingIsPutBack()
    {
        _os.Copy("mine");
        var keys = new FakeLinuxClipboard();
        _injector.Clipboard = keys;
        _injector.OnPress = _ => keys.CopyFiles("/home/u/a.txt");

        var result = _detector.GetSelectedPaths(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Paths, Is.EqualTo(["/home/u/a.txt"]));
            Assert.That(_os.Writes, Is.Empty, "the run's clipboard untouched");
            Assert.That(ServedText, Is.EqualTo("mine"));
            Assert.That(keys.Writes, Does.Not.Contain("restore"), "nothing put back on the keys' clipboard");
            Assert.That(_injector.Closed, Is.EqualTo(_injector.Opened).And.EqualTo(1), "the keys closed after the borrow");
        }
    }

    [Test]
    public void WithoutACounter_TheFilesAreStillReadAndPutBack()
    {
        Use(new FakeLinuxClipboard(counter: false));
        _os.Copy("mine");
        _injector.OnPress = _ => _os.CopyFiles("/home/u/a.txt");

        var result = _detector.GetSelectedPaths(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Paths, Is.EqualTo(["/home/u/a.txt"]));
            Assert.That(ServedText, Is.EqualTo("mine"));
        }
    }

    // the files on the clipboard before are what was copied earlier, never what is selected now
    [Test]
    public void NothingLanding_IsNothingSelected_EvenWithFilesThereBefore()
    {
        _os.CopyFiles("/home/u/earlier.txt");

        var result = _detector.GetSelectedPaths(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Failed, Is.False);
            Assert.That(result.FileManagerFocused, Is.True);
            Assert.That(result.Paths, Is.Null);
            Assert.That(_injector.Pressed, Is.EqualTo(['c', 'c']), "pressed again, as a keyboard just made may drop its first keys");
            Assert.That(_os.Served, Does.ContainKey(FileClipboard.Gnome), "the earlier copy put back");
        }
    }

    [Test]
    public void ATextCopy_IsNothingSelected_AndTheClipboardIsPutBack()
    {
        _os.Copy("mine");
        _injector.OnPress = _ => _os.Copy("a line from an editor");

        var result = _detector.GetSelectedPaths(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Failed, Is.False);
            Assert.That(result.Paths, Is.Null);
            Assert.That(_injector.Pressed, Is.EqualTo(['c']));
            Assert.That(ServedText, Is.EqualTo("mine"));
        }
    }

    // the source is never touched: the transfer copies, whatever the file manager marked
    [Test]
    public void ACut_IsACopy()
    {
        _injector.OnPress = _ => _os.CutFiles("/home/u/a.txt");

        Assert.That(_detector.GetSelectedPaths(CancellationToken.None).Paths, Is.EqualTo(["/home/u/a.txt"]));
    }

    [Test]
    public void FilesOnAnotherMachine_FailTheCopy_NamingTheScheme()
    {
        _injector.OnPress = _ => _os.CopyRemoteFiles("sftp");

        var result = _detector.GetSelectedPaths(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Failed, Is.True);
            Assert.That(_log.Messages, Has.Some.Contains("sftp"));
        }
    }

    // ShortcutPress by name, as it is internal
    [TestCase(nameof(ShortcutPress.KeysHeld))]
    [TestCase(nameof(ShortcutPress.Denied))]
    [TestCase(nameof(ShortcutPress.Unavailable))]
    public void KeysRefused_FailTheCopy_AndLeaveTheClipboardAlone(string outcome)
    {
        _os.Copy("mine");
        _injector.Outcome = Enum.Parse<ShortcutPress>(outcome);

        var result = _detector.GetSelectedPaths(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Failed, Is.True);
            Assert.That(_os.Writes, Is.Empty, "not even cleared");
            Assert.That(ServedText, Is.EqualTo("mine"));
        }
    }

    [Test]
    public void AnUnreadableCopy_FailsTheCopy()
    {
        _injector.OnPress = _ => _os.BecomeUnreadable();

        Assert.That(_detector.GetSelectedPaths(CancellationToken.None).Failed, Is.True);
    }

    [Test]
    public void ACancelledQuery_Throws_AndPutsTheClipboardBack()
    {
        _os.Copy("mine");
        _injector.OnPress = _ => _cancel.Cancel();

        Assert.Throws<TaskCanceledException>(() => _detector.GetSelectedPaths(_cancel.Token));
        Assert.That(ServedText, Is.EqualTo("mine"));
    }
}
