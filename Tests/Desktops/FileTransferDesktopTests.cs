using System.Diagnostics;
using System.Text.Json;
using Tests.Setup;

namespace Tests.Desktops;

// files copied and pasted with the hotkeys between two real Linux desktops, each probe acting as the file manager with
// the keyboard (its Ctrl+C copies a selection as GTK does, its Ctrl+V pastes the clipboard's files into its folder):
// what arrives, what is left at the source, and each side's clipboard after. A master whose portal serves the
// clipboard (gnome, kde) borrows its press session's at home, which goes with it, so its clipboard is not put back
[Category("Desktops")]
[TestFixtureSource(typeof(DesktopPairs), nameof(DesktopPairs.All))]
public sealed class FileTransferDesktopTests(DesktopKind master, DesktopKind slave) : DesktopPair(master, slave)
{
    private const string FilesHandedOver = "Paste: the files were handed to the file manager";
    // past the clipboard stream's chunks, and many of the transfer's
    private const int BigFile = 32 * 1024 * 1024;

    private string _root = null!;

    private bool PortalMaster => MasterKind is DesktopKind.Gnome or DesktopKind.Kde;

    protected override string? Unsupported() =>
        EvdevMaster ? "a remote-only master has no desktop of its own to copy from or paste into" : null;

    [SetUp]
    public void FreshFolders() =>
        _root = TestPaths.FreshDirectory(Path.Combine("/tmp/hydra-ft", $"{Desktop.Arg(MasterKind)}-{Desktop.Arg(SlaveKind)}",
            TestContext.CurrentContext.Test.MethodName!));

    [TearDown]
    public async Task NoFileManagers()
    {
        await MasterProbe!.Command(new { file_manager = (object?)null }, "file_manager");
        await SlaveProbe.Command(new { file_manager = (object?)null }, "file_manager");
    }

    [Test]
    public async Task CopiedAtHome_PastedOnTheSlave_ArriveWhole()
    {
        var source = Source();
        var folder = Folder("on-hs");
        await CopyOnMaster(new { copy = "copied on hm" }, "copied", "copied on hm");
        await FileManager(MasterProbe!, source.Selection, Folder("on-hm"));
        await FileManager(SlaveProbe, [], folder);

        await Copy(MasterProbe!, source, "hm");
        if (!PortalMaster) Assert.That(await ClipboardText(MasterProbe!), Is.EqualTo("copied on hm"), "the master's clipboard put back");

        await CrossRight();
        if (!PortalMaster) await Holds(SlaveProbe, "copied on hm");
        await ClickOn(SlaveProbe);
        await CopyOnSlave(new { copy = "copied on hs" }, "copied", "copied on hs");
        var pasted = await Paste(SlaveProbe, Slave);

        using (Assert.EnterMultipleScope())
        {
            // wl-copy serves one type, the uri-list, so a paste there is a copy and its staging left to the sweep
            Assert.That(pasted.GetProperty("cut").GetBoolean(), Is.EqualTo(SlaveKind != DesktopKind.Hyprland), "moved out of the slave's staging");
            source.AssertArrivedIn(folder);
            Assert.That(await ClipboardText(SlaveProbe), Is.EqualTo("copied on hs"), "the slave's clipboard put back");
        }
    }

    [Test]
    public async Task CopiedOnTheSlave_PastedAtHome_ArriveWhole()
    {
        var source = Source();
        var folder = Folder("on-hm");
        await FileManager(MasterProbe!, [], folder);
        await FileManager(SlaveProbe, source.Selection, Folder("on-hs"));

        await CrossRight();
        await ClickOn(SlaveProbe);
        await CopyOnSlave(new { copy = "copied on hs" }, "copied", "copied on hs");
        await Copy(SlaveProbe, source, "hs");
        Assert.That(await ClipboardText(SlaveProbe), Is.EqualTo("copied on hs"), "the slave's clipboard put back");

        await ReturnLeft();
        if (MasterIsWayland)
            await WaitForCaptureReleased();
        if (!PortalMaster) await Holds(MasterProbe!, "copied on hs");
        await CopyOnMaster(new { copy = "copied on hm" }, "copied", "copied on hm");
        await Paste(MasterProbe!, Master);

        using (Assert.EnterMultipleScope())
        {
            source.AssertArrivedIn(folder);
            if (!PortalMaster) Assert.That(await ClipboardText(MasterProbe!), Is.EqualTo("copied on hm"), "the master's clipboard put back");
        }
    }

    // the copy hotkey where the cursor is: that desktop's file manager copies its selection, which the master takes
    private async Task Copy(Probe fileManager, SourceFiles source, string host)
    {
        var from = Master.Log.Count;
        await Hands.Tap(Keys.CopyFilesHotkey);
        await fileManager.WaitFor(e => Probe.Has(e, "fm_copied"));
        await Master.WaitForLog($"Copy buffer set: {source.Selection.Length} items from {host}", from);
        Assert.That(source.Intact(), Is.True, "the source left alone");
    }

    // the paste hotkey where the cursor is: the files cross, and that desktop's file manager pastes them; its paste
    private async Task<JsonElement> Paste(Probe fileManager, HydraInstance receiver)
    {
        var from = receiver.Log.Count;
        await Hands.Tap(Keys.PasteFilesHotkey);
        var pasted = await fileManager.WaitFor(e => Probe.Has(e, "fm_pasted"));
        Assert.That(pasted.GetProperty("fm_pasted").ValueKind, Is.EqualTo(JsonValueKind.Array), pasted.ToString());
        // the clipboard is put back once the paste's wait is over
        await receiver.WaitForLog(FilesHandedOver, from);
        return pasted;
    }

    // the crossing's clipboard sync written on that side, so it lands under nothing the test copies next: its log line
    // comes before its write
    private static async Task Holds(Probe probe, string text)
    {
        var bound = Stopwatch.StartNew();
        while (await ClipboardText(probe) != text)
            if (bound.Elapsed > Bound) Assert.Fail($"the clipboard never held '{text}'");
    }

    private static async Task FileManager(Probe probe, string[] selection, string folder) =>
        await probe.Command(new { file_manager = new { selection, folder } }, "file_manager");

    private static async Task<string?> ClipboardText(Probe probe) =>
        (await probe.Command(new { paste = true }, "pasted")).GetProperty("pasted").GetString();

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    // a big file, an executable and a folder of a unicode name, an empty folder, a FIFO and a link, which never cross
    private SourceFiles Source()
    {
        var dir = Folder("source");
        var report = Path.Combine(dir, "report one.pdf");
        File.WriteAllBytes(report, [.. Enumerable.Range(0, BigFile).Select(i => (byte)(i * 31 % 251))]);
        var tool = Path.Combine(dir, "tool");
        File.WriteAllText(tool, "#!/bin/sh\necho hi\n");
        UnixMode.Set(tool, UnixMode.Of(tool) | UnixFileMode.UserExecute);
        var photos = Directory.CreateDirectory(Path.Combine(dir, "фото")).FullName;
        File.WriteAllText(Path.Combine(photos, "ø.jpg"), "jpeg");
        Directory.CreateDirectory(Path.Combine(photos, "empty"));
        File.CreateSymbolicLink(Path.Combine(photos, "link"), report);
        Mkfifo(Path.Combine(photos, "pipe"));
        return new SourceFiles(report, tool, photos);
    }

    private static void Mkfifo(string path)
    {
        using var mkfifo = Process.Start("mkfifo", [path]);
        mkfifo.WaitForExit();
        Assert.That(mkfifo.ExitCode, Is.Zero, "mkfifo");
    }

    private sealed record SourceFiles(string Report, string Tool, string Photos)
    {
        private readonly byte[] _report = File.ReadAllBytes(Report);

        public string[] Selection => [Report, Tool, Photos];

        public bool Intact() => File.Exists(Report) && File.Exists(Tool) && File.Exists(Path.Combine(Photos, "ø.jpg"));

        public void AssertArrivedIn(string folder)
        {
            var photos = Path.Combine(folder, Path.GetFileName(Photos));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(File.ReadAllBytes(Path.Combine(folder, Path.GetFileName(Report))), Is.EqualTo(_report), "the big file");
                Assert.That(UnixMode.Of(Path.Combine(folder, Path.GetFileName(Tool))) & UnixFileMode.UserExecute, Is.EqualTo(UnixFileMode.UserExecute));
                Assert.That(File.ReadAllText(Path.Combine(photos, "ø.jpg")), Is.EqualTo("jpeg"));
                Assert.That(Directory.Exists(Path.Combine(photos, "empty")), Is.True, "the empty folder");
                Assert.That(Path.Exists(Path.Combine(photos, "link")) || Path.Exists(Path.Combine(photos, "pipe")), Is.False, "no link and no FIFO");
                Assert.That(Intact(), Is.True, "the source left alone");
            }
        }
    }
}
