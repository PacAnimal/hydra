using System.Runtime.Versioning;
using System.Text;
using Hydra.Platform.Linux;
using Tests.Setup;

namespace Tests.FileTransfer;

// a paste on Linux: the files staged in a folder of Hydra's own, handed to the file manager as a cut through its own
// Ctrl+V on a borrowed clipboard, then the clipboard put back; staging nothing took is deleted, old staging swept
[TestFixture]
[UnsupportedOSPlatform("windows")]
public class LinuxDropTargetResolverTests
{
    private const string TextType = "text/plain;charset=utf-8";
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private string _root = null!;
    private string _staging = null!;
    private StartedTimers _time = null!;
    private FakeLinuxClipboard _os = null!;
    private FakeShortcutInjector _injector = null!;
    private RecordingOsd _osd = null!;
    private bool _ready;
    private LinuxDropTargetResolver _resolver = null!;

    [OneTimeSetUp]
    public void NotOnWindows()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("staging is a Unix folder");
    }

    [SetUp]
    public void SetUp()
    {
        _root = TestPaths.FreshFixtureRoot(nameof(LinuxDropTargetResolverTests));
        _staging = Path.Combine(_root, "cache", "hydra", "incoming");
        _ready = true;
        Use(new FakeLinuxClipboard());
    }

    // a folder a test made unreadable is opened up again, so the next fixture root can be deleted
    [TearDown]
    public void OpenUp()
    {
        foreach (var dir in Directory.EnumerateDirectories(_root, "*", SearchOption.AllDirectories))
            File.SetUnixFileMode(dir, OwnerOnly);
    }

    private void Use(FakeLinuxClipboard os)
    {
        _time = new StartedTimers();
        _time.SetUtcNow(DateTimeOffset.UtcNow);
        _os = os;
        _injector = new FakeShortcutInjector(_time);
        _osd = new RecordingOsd();
        _resolver = new LinuxDropTargetResolver(new BorrowableClipboard(os, new CapturingLog<BorrowableClipboard>()), _injector, _osd, () => _ready,
            _staging, _time, new CapturingLog<LinuxDropTargetResolver>());
    }

    private string? ServedText => _os.Served.TryGetValue(TextType, out var text) ? Encoding.UTF8.GetString(text) : null;

    // a received transfer: a file and a folder holding one
    private string Received()
    {
        var temp = Path.Combine(_root, "received-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(temp, "folder"));
        File.WriteAllText(Path.Combine(temp, "a.txt"), "a");
        File.WriteAllText(Path.Combine(temp, "folder", "b.txt"), "b");
        return temp;
    }

    // received into staging, the clock stepped through the paste's waits until it ends
    private async Task Paste(string staging)
    {
        _resolver.MoveToDestination(Received(), staging);
        await Settle();
    }

    private async Task Settle()
    {
        var until = DateTime.UtcNow + TestBound.Bound;
        while (!_resolver.Pasting.IsCompleted && DateTime.UtcNow < until)
        {
            _time.Advance(Polling.Interval);
            await Task.Yield();
        }
        await _resolver.Pasting.WaitAsync(TestBound.Bound);
    }

    [Test]
    public void EachTransfer_StagesInAFolderOfItsOwn_OnlyItsOwnerCanOpen()
    {
        var first = _resolver.GetPasteDirectory();
        var second = _resolver.GetPasteDirectory();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.Not.EqualTo(second));
            Assert.That(Path.GetDirectoryName(first), Is.EqualTo(_staging));
            Assert.That(File.GetUnixFileMode(first), Is.EqualTo(OwnerOnly));
            Assert.That(File.GetUnixFileMode(_staging), Is.EqualTo(OwnerOnly));
        }
    }

    [Test]
    public void TheStagingRoot_IsUnderTheCacheHome()
    {
        var before = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        try
        {
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", "/var/cache/someone");
            Assert.That(LinuxDropTargetResolver.DefaultStagingRoot(), Is.EqualTo("/var/cache/someone/hydra/incoming"));
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", null);
            Assert.That(LinuxDropTargetResolver.DefaultStagingRoot(),
                Is.EqualTo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "hydra", "incoming")));
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CACHE_HOME", before);
        }
    }

    [Test]
    public async Task TheTopLevelItems_GoOnTheClipboardAsACut_OneCtrlVTakesThem_AndTheClipboardIsPutBack()
    {
        _os.Copy("mine");
        var staging = _resolver.GetPasteDirectory();
        CopiedFiles? pasted = null;
        _injector.OnPress = _ => pasted = _os.PasteFiles();

        await Paste(staging);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pasted!.Paths, Is.EquivalentTo([Path.Combine(staging, "a.txt"), Path.Combine(staging, "folder")]));
            Assert.That(pasted.Cut, Is.True, "moved out of staging, as the file manager's own paste of a cut");
            Assert.That(_injector.Pressed, Is.EqualTo(['v']));
            Assert.That(ServedText, Is.EqualTo("mine"));
            Assert.That(File.Exists(Path.Combine(staging, "folder", "b.txt")), Is.True, "the file manager moves them");
            Assert.That(_osd.Shown.Count, Is.Zero);
        }
    }

    // a GNOME or KDE master at home: the files go on the keys' own clipboard, which goes with them after the paste
    [Test]
    public async Task OnTheKeysOwnClipboard_TheFilesArePasted_TheRunsClipboardUntouched()
    {
        _os.Copy("mine");
        var keys = new FakeLinuxClipboard();
        _injector.Clipboard = keys;
        var staging = _resolver.GetPasteDirectory();
        CopiedFiles? pasted = null;
        _injector.OnPress = _ => pasted = keys.PasteFiles();

        await Paste(staging);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pasted!.Paths, Is.EquivalentTo([Path.Combine(staging, "a.txt"), Path.Combine(staging, "folder")]));
            Assert.That(_os.Writes, Is.Empty, "the run's clipboard untouched");
            Assert.That(ServedText, Is.EqualTo("mine"));
            Assert.That(keys.Writes, Does.Not.Contain("restore"));
            Assert.That(_injector.Closed, Is.EqualTo(1), "the keys closed after the paste");
            Assert.That(_osd.Shown.Count, Is.Zero);
        }
    }

    [Test]
    public async Task FilesNothingTook_AreDeleted_AndSaidSo()
    {
        _os.Copy("mine");
        var staging = _resolver.GetPasteDirectory();

        await Paste(staging);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_injector.Pressed, Is.EqualTo(['v', 'v']), "pressed again, as a keyboard just made may drop its first keys");
            Assert.That(Directory.Exists(staging), Is.False);
            Assert.That(ServedText, Is.EqualTo("mine"));
        }
        Assert.That(await _osd.Shown.Next("the files untaken"), Is.EqualTo(LinuxDropTargetResolver.NotTakenOsd));
    }

    // a clipboard manager fetches the files as soon as they land, so a fetch ends nothing early: the files stay PasteWait
    [Test]
    public async Task AFetch_NeverPutsTheClipboardBackEarly()
    {
        _os.Copy("mine");
        var staging = _resolver.GetPasteDirectory();
        _injector.OnPress = _ => _os.PasteFiles();

        _resolver.MoveToDestination(Received(), staging);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _time.Started.Next("the paste's wait"), Is.EqualTo(LinuxDropTargetResolver.PasteWait));
            Assert.That(_os.Served, Does.ContainKey(FileClipboard.Gnome), "the files on the clipboard until the wait ends");
        }
        _time.Advance(LinuxDropTargetResolver.PasteWait);
        await _resolver.Pasting.WaitAsync(TestBound.Bound);

        Assert.That(ServedText, Is.EqualTo("mine"));
    }

    // a master's grab takes what it presses during a visit, and a Wayland panel has the keyboard, so the press waits
    [Test]
    public async Task UntilTheKeysReachTheApp_ThePressWaits()
    {
        _ready = false;
        var staging = _resolver.GetPasteDirectory();
        _injector.OnPress = _ => _os.PasteFiles();

        _resolver.MoveToDestination(Received(), staging);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _time.Started.Next("a look for the keys"), Is.EqualTo(Polling.Interval));
            Assert.That(_injector.Pressed, Is.Empty);
        }
        _ready = true;
        await Settle();

        Assert.That(_injector.Pressed, Is.EqualTo(['v']));
    }

    // ready when the wait ends but gone by the time the keys open (a master's cursor left meanwhile): the files are kept,
    // and the clipboard is never borrowed
    [Test]
    public async Task KeysNoLongerReachingTheApp_AsTheyOpen_KeepTheFiles()
    {
        _os.Copy("mine");
        _injector.OnOpen = () => _ready = false;
        var staging = _resolver.GetPasteDirectory();

        await Paste(staging);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_injector.Pressed, Is.Empty);
            Assert.That(File.Exists(Path.Combine(staging, "a.txt")), Is.True);
            Assert.That(_os.Writes, Is.Empty, "the clipboard never borrowed");
            Assert.That(ServedText, Is.EqualTo("mine"));
        }
        Assert.That(await _osd.Shown.Next("the files kept"), Is.EqualTo(LinuxDropTargetResolver.KeptOsd));
    }

    // never ready is no sign nothing would take the files: they are kept, and said so
    [Test]
    public async Task NeverReady_KeepsTheFiles()
    {
        _ready = false;
        var staging = _resolver.GetPasteDirectory();

        await Paste(staging);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_injector.Pressed, Is.Empty);
            Assert.That(File.Exists(Path.Combine(staging, "a.txt")), Is.True);
            Assert.That(_os.Writes, Is.Empty, "the clipboard never borrowed");
        }
        Assert.That(await _osd.Shown.Next("the files kept"), Is.EqualTo(LinuxDropTargetResolver.KeptOsd));
    }

    [Test]
    public void ATransferThatEndedBeforeThePaste_LetsItsStagingGo_AndNoOtherFolder()
    {
        var staging = _resolver.GetPasteDirectory();
        var other = Directory.CreateDirectory(Path.Combine(_root, "not staging")).FullName;

        _resolver.Discard(staging);
        _resolver.Discard(other);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Directory.Exists(staging), Is.False);
            Assert.That(Directory.Exists(other), Is.True, "only a folder it handed out");
        }
    }

    // wl-clipboard serves the files itself: they stay on the clipboard PasteWait, then it is put back, the staging kept
    [Test]
    public async Task WhereTheFetchCannotBeSeen_TheFilesStayAWhile_PressedOnce()
    {
        Use(new FakeLinuxClipboard(fetches: false));
        _os.Copy("mine");
        var staging = _resolver.GetPasteDirectory();

        _resolver.MoveToDestination(Received(), staging);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _time.Started.Next("the paste's wait"), Is.EqualTo(LinuxDropTargetResolver.PasteWait));
            Assert.That(_os.FilesWritten, Is.Not.Null, "the files on the clipboard meanwhile");
        }
        _time.Advance(LinuxDropTargetResolver.PasteWait);
        await _resolver.Pasting.WaitAsync(TestBound.Bound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_injector.Pressed, Is.EqualTo(['v']), "never pressed twice without a check that cannot miss");
            Assert.That(Directory.Exists(staging), Is.True);
            Assert.That(ServedText, Is.EqualTo("mine"));
        }
    }

    // a press not made says nothing of whether the files were wanted: ShortcutPress by name, as it is internal
    [TestCase(nameof(ShortcutPress.KeysHeld))]
    [TestCase(nameof(ShortcutPress.Denied))]
    [TestCase(nameof(ShortcutPress.Unavailable))]
    public async Task KeysRefused_KeepTheFiles_AndLeaveTheClipboardAlone(string outcome)
    {
        _os.Copy("mine");
        _injector.Outcome = Enum.Parse<ShortcutPress>(outcome);
        var staging = _resolver.GetPasteDirectory();

        await Paste(staging);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.Exists(Path.Combine(staging, "a.txt")), Is.True);
            Assert.That(_os.Writes, Is.Empty, "nothing written to a clipboard the keys could not be had for");
            Assert.That(ServedText, Is.EqualTo("mine"));
        }
        Assert.That(await _osd.Shown.Next("the files kept"), Is.EqualTo(LinuxDropTargetResolver.KeptOsd));
    }

    [Test]
    public void TheSweep_TakesStagingOlderThanADay_NeverOneInUse_NorWhatALinkPointsAt()
    {
        var inUse = _resolver.GetPasteDirectory();
        var old = Directory.CreateDirectory(Path.Combine(_staging, "old")).FullName;
        File.WriteAllText(Path.Combine(old, "left.txt"), "left");
        var recent = Directory.CreateDirectory(Path.Combine(_staging, "recent")).FullName;
        var outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");
        var link = Path.Combine(_staging, "link");
        Directory.CreateSymbolicLink(link, outside);
        var dayAgo = DateTime.UtcNow - LinuxDropTargetResolver.KeptFor - TimeSpan.FromMinutes(1);
        foreach (var dir in new[] { inUse, old }) Directory.SetLastWriteTimeUtc(dir, dayAgo);
        File.SetLastWriteTimeUtc(link, dayAgo);

        _resolver.GetPasteDirectory();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Directory.Exists(old), Is.False);
            Assert.That(Directory.Exists(inUse), Is.True);
            Assert.That(Directory.Exists(recent), Is.True);
            Assert.That(Path.Exists(link), Is.False, "the link removed");
            Assert.That(File.Exists(Path.Combine(outside, "keep.txt")), Is.True, "never followed");
        }
    }

    [Test]
    public void AFolderTheSweepCannotDelete_IsLeft_AndThePasteGoesOn()
    {
        var stuck = Directory.CreateDirectory(Path.Combine(_staging, "stuck", "inner")).Parent!.FullName;
        File.WriteAllText(Path.Combine(stuck, "inner", "x"), "x");
        Directory.SetLastWriteTimeUtc(stuck, DateTime.UtcNow - LinuxDropTargetResolver.KeptFor - TimeSpan.FromMinutes(1));
        File.SetUnixFileMode(stuck, UnixFileMode.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_resolver.GetPasteDirectory(), Is.Not.Null);
            Assert.That(Directory.Exists(stuck), Is.True);
        }
    }
}
