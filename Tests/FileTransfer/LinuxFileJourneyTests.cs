using System.Runtime.Versioning;
using Hydra.Platform;
using Hydra.Platform.Linux;
using Tests.Setup;

namespace Tests.FileTransfer;

// files copied out of one Linux file manager and pasted into another, over the real X clipboard: the copy hotkey's
// Ctrl+C, the archive across, the paste's Ctrl+V. The file manager stands in for Nautilus, as another X client
[TestFixture]
[Category("Linux")]
[NonParallelizable]
[UnsupportedOSPlatform("windows")]
public class LinuxFileJourneyTests
{
    private string _root = null!;
    private XorgClipboardSync _hydra = null!;
    private XorgClipboardSync _app = null!;
    private XorgClipboardSync _fileManagersClipboard = null!;
    private StandInFileManager _fileManager = null!;
    private FakeShortcutInjector _keys = null!;
    private BorrowableClipboard _clipboard = null!;

    [OneTimeSetUp]
    public void RequireX11() => X11Required.OrIgnore();

    [SetUp]
    public void SetUp()
    {
        _root = TestPaths.FreshFixtureRoot(nameof(LinuxFileJourneyTests));
        _hydra = new XorgClipboardSync();
        _app = new XorgClipboardSync();
        _fileManagersClipboard = new XorgClipboardSync();
        _fileManager = new StandInFileManager(_fileManagersClipboard, Directory.CreateDirectory(Path.Combine(_root, "Documents")).FullName);
        _keys = new FakeShortcutInjector { OnPress = _fileManager.Press };
        _clipboard = new BorrowableClipboard(_hydra, new CapturingLog<BorrowableClipboard>());
    }

    [TearDown]
    public void TearDown()
    {
        _fileManagersClipboard.Dispose();
        _app.Dispose();
        _hydra.Dispose();
    }

    [Test]
    public async Task FilesCopiedAndPasted_ArriveWhole_TheSourceAndTheClipboardsAsBefore()
    {
        var source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
        var report = Path.Combine(source, "report one.pdf");
        File.WriteAllBytes(report, [.. Enumerable.Range(0, 300_000).Select(i => (byte)i)]);
        var photos = Directory.CreateDirectory(Path.Combine(source, "photos", "empty")).Parent!.FullName;
        File.WriteAllText(Path.Combine(photos, "ø.jpg"), "jpeg");
        _fileManager.Selection = [report, photos];

        // copied where the files are
        _app.SetClipboard(new ClipboardSnapshot("copied on the source", null, null));
        var copied = new LinuxFileSelectionDetector(_clipboard, _keys, TimeProvider.System, new CapturingLog<LinuxFileSelectionDetector>())
            .GetSelectedPaths(CancellationToken.None);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(copied.Paths, Is.EqualTo([report, photos]));
            Assert.That(_app.ReadAll().Text, Is.EqualTo("copied on the source"), "the source's clipboard put back");
        }

        // across, then pasted where the file manager shows
        var sent = await SentArchive.Of(copied.Paths!);
        var received = Path.Combine(_root, "received");
        using (await sent.ExtractTo(received)) { }
        _app.SetClipboard(new ClipboardSnapshot("copied on the target", null, null));
        var resolver = new LinuxDropTargetResolver(_clipboard, _keys, new RecordingOsd(), () => true, () => false, Path.Combine(_root, "incoming"),
            TimeProvider.System, new CapturingLog<LinuxDropTargetResolver>());
        var staging = resolver.GetPasteDirectory()!;
        resolver.MoveToDestination(received, staging);
        await resolver.Pasting.WaitAsync(TestBound.Bound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.ReadAllBytes(Path.Combine(_fileManager.Folder, "report one.pdf")), Is.EqualTo(File.ReadAllBytes(report)));
            Assert.That(File.ReadAllText(Path.Combine(_fileManager.Folder, "photos", "ø.jpg")), Is.EqualTo("jpeg"));
            Assert.That(Directory.Exists(Path.Combine(_fileManager.Folder, "photos", "empty")), Is.True);
            Assert.That(File.Exists(report) && Directory.Exists(photos), Is.True, "the source left alone");
            Assert.That(Directory.GetFileSystemEntries(staging), Is.Empty, "moved out of staging");
            Assert.That(_keys.Pressed, Is.EqualTo(['c', 'v']));
            Assert.That(_app.ReadAll().Text, Is.EqualTo("copied on the target"), "the target's clipboard put back");
        }
    }

    // Nautilus as Hydra sees it: Ctrl+C puts its selection on the clipboard, Ctrl+V copies or moves what the clipboard holds
    // into the folder it shows
    private sealed class StandInFileManager(XorgClipboardSync clipboard, string folder)
    {
        public string Folder => folder;
        public string[] Selection { get; set; } = [];

        public void Press(char key)
        {
            if (key == 'c') clipboard.WriteFiles(Selection, cut: false);
            if (key != 'v' || clipboard.ReadFiles() is not { } files) return;
            foreach (var path in files.Paths)
            {
                var into = Path.Combine(folder, Path.GetFileName(path));
                if (Directory.Exists(path))
                {
                    if (files.Cut) Directory.Move(path, into);
                    else throw new InvalidOperationException("the stand-in copies no folders");
                }
                else if (files.Cut) File.Move(path, into);
                else File.Copy(path, into);
            }
        }
    }
}
