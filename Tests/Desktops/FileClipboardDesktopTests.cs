using System.Text.Json;
using Hydra.Platform;
using Hydra.Platform.Linux;
using Microsoft.Extensions.Logging.Abstractions;
using Tests.Setup;

namespace Tests.Desktops;

// Files on a real desktop's clipboard, against GTK 4's own file list, which Nautilus copies and pastes through: an X11
// desktop through XorgClipboardSync, a Wayland one through wl-clipboard. Not GNOME: mutter offers wl-clipboard no
// data-control protocol, so Hydra takes its clipboard from the portal there
[Category("Desktops")]
[TestFixture(DesktopKind.Openbox)]
[TestFixture(DesktopKind.Kde)]
public sealed class FileClipboardDesktopTests(DesktopKind kind)
{
    private const string Script = "/usr/local/bin/desktop.sh";

    // a space, a percent and a non-ASCII name, each escaped in the URI
    private static readonly string[] Paths = ["/tmp/hydra files/a b.txt", "/tmp/hydra files/100%", "/tmp/hydra files/café"];

    private Desktop? _desktop;
    private Probe? _probe;
    private NativeEnvironment? _environment;
    private ILinuxClipboard? _sync;

    [SetUp]
    public async Task StartDesktop()
    {
        if (!File.Exists(Script)) Assert.Ignore($"{Script} is not installed; the desktop tests run in the desktop lane's container");
        if (!Desktop.Available(kind)) Assert.Ignore($"this lane has no {Desktop.Arg(kind)} desktop");
        _desktop = await Desktop.Start(kind, "file-clipboard");
        _probe = await Probe.Input(_desktop);
        // the desktop alone: a Wayland one's wl-clipboard never falls back to an X display
        _environment = NativeEnvironment.Swap(_desktop.Env, _desktop.IsWayland ? ["DISPLAY"] : ["WAYLAND_DISPLAY"]);
        _sync = _desktop.IsWayland ? new WaylandClipboardSync(NullLogger.Instance) : new XorgClipboardSync();
    }

    [TearDown]
    public async Task StopDesktop()
    {
        (_sync as IDisposable)?.Dispose();
        _environment?.Dispose();
        _environment = null;
        if (_probe != null) await _probe.DisposeAsync();
        if (_desktop != null) await _desktop.DisposeAsync();
    }

    [Test]
    public async Task AGtkFileCopy_ReadsAsItsFiles()
    {
        await _probe!.Command(new { copy_files = Paths }, "copied_files");

        var files = _sync!.ReadFiles();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(files?.Paths, Is.EqualTo(Paths));
            Assert.That(files?.Cut, Is.False);
            Assert.That(_sync.ReadAll(), Is.EqualTo(ClipboardRead.Files), "never synced as its text");
        }
    }

    [Test]
    public async Task AFileWrite_PastesInGtk_AsTheFiles()
    {
        Assert.That(_sync!.WriteFiles(Paths, cut: false), Is.True);

        var pasted = (await _probe!.Command(new { paste_files = true }, "pasted_files")).GetProperty("pasted_files");

        Assert.That(pasted.ValueKind == JsonValueKind.Array ? pasted.EnumerateArray().Select(p => p.GetString()).ToArray() : null, Is.EqualTo(Paths),
            pasted.ToString());
    }

    // Hydra's own file write keeps a peer's copy off the clipboard, but is no copy of the user's; a text write ends it
    [Test]
    public void AFileWrite_IsHydrasOwn_UntilATextWrite()
    {
        var sync = _sync!;
        _sync!.WriteFiles(Paths, cut: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sync.ReadAll(), Is.EqualTo(ClipboardRead.Files));
            Assert.That(sync.HasFileClipboard(), Is.True);
            Assert.That(sync.CanUseEchoFallback(), Is.True);
            Assert.That(_sync.ReadFiles(), Is.Null);
        }

        sync.SetClipboard(new ClipboardSnapshot("written", null, null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sync.ReadAll(), Is.EqualTo(ClipboardRead.Empty));
            Assert.That(sync.HasFileClipboard(), Is.False);
        }
    }

    // X11 serves the file types alone; wl-copy offers any text/ type as plain text too, so a text field pastes the URIs
    [Test]
    public async Task AFileWrite_PastedIntoATextField_IsNothingOnX11_AndTheUrisOnWlClipboard()
    {
        _sync!.WriteFiles(Paths, cut: false);

        var pasted = (await _probe!.Command(new { paste = true }, "pasted")).GetProperty("pasted");

        Assert.That(pasted.ValueKind == JsonValueKind.String ? pasted.GetString() : null,
            Is.EqualTo(_desktop!.IsWayland ? System.Text.Encoding.UTF8.GetString(FileClipboard.UriListBytes(Paths)) : null));
    }

    // borrowed for a paste of files, then put back: GTK pastes the files during, its own copy after, as it copied it
    [Test]
    public async Task ABorrow_PastesItsFiles_ThenGivesGtkItsCopyBack()
    {
        await _probe!.Command(new { copy = "gtk's own" }, "copied");
        var clipboard = new BorrowableClipboard(_sync!, NullLogger.Instance);
        var count = clipboard.ChangeCount();
        string?[]? during = null;

        await clipboard.Borrow(async os =>
        {
            os.WriteFiles(Paths, cut: false);
            var pasted = (await _probe.Command(new { paste_files = true }, "pasted_files")).GetProperty("pasted_files");
            during = pasted.ValueKind == JsonValueKind.Array ? [.. pasted.EnumerateArray().Select(p => p.GetString())] : null;
            return true;
        }, (os, _) => os.CanUseEchoFallback());

        var after = (await _probe.Command(new { paste = true }, "pasted")).GetProperty("pasted");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(during, Is.EqualTo(Paths));
            Assert.That(after.ValueKind == JsonValueKind.String ? after.GetString() : null, Is.EqualTo("gtk's own"));
            Assert.That(clipboard.ReadAll().Text, Is.EqualTo("gtk's own"), "the sync reads GTK's copy as before, never Hydra's restore");
            Assert.That(clipboard.ChangeCount(), Is.EqualTo(count), "and sees no copy made");
        }
    }
}
