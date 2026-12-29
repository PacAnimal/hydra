using Hydra.Platform.Linux;
using Tests.Setup;

namespace Tests.Desktops;

// XorgClipboardSync reading a GTK 4 app's copy on a real X desktop: GTK answers TIMESTAMP with each request's own time,
// not the time it took the clipboard, which once read as a copy made during every read ("changed while it was read,
// twice")
[Category("Desktops")]
public sealed class XorgClipboardDesktopTests
{
    private const string Script = "/usr/local/bin/desktop.sh";

    private Desktop? _desktop;
    private Probe? _probe;
    private NativeEnvironment? _environment;

    [SetUp]
    public async Task StartDesktop()
    {
        if (!File.Exists(Script)) Assert.Ignore($"{Script} is not installed; the desktop tests run in the desktop lane's container");
        if (!Desktop.Available(DesktopKind.Openbox)) Assert.Ignore("this lane has no openbox desktop");
        _desktop = await Desktop.Start(DesktopKind.Openbox, "xclip-read");
        _probe = await Probe.Input(_desktop);
        _environment = NativeEnvironment.Swap(new Dictionary<string, string> { ["DISPLAY"] = _desktop.Env["DISPLAY"] });
    }

    [TearDown]
    public async Task StopDesktop()
    {
        _environment?.Dispose();
        _environment = null;
        if (_probe != null) await _probe.DisposeAsync();
        if (_desktop != null) await _desktop.DisposeAsync();
    }

    [Test]
    public async Task ReadAll_OfAGtk4Copy_ReadsTheText()
    {
        var text = "gtk-" + Guid.NewGuid();
        await _probe!.Command(new { copy = text }, "copied");
        using var sync = new XorgClipboardSync();

        Assert.That(sync.ReadAll().Text, Is.EqualTo(text));
    }

    [Test]
    public async Task ReadAll_OfAGtk4Copy_MadeAgain_ReadsTheNewText()
    {
        await _probe!.Command(new { copy = "first" }, "copied");
        using var sync = new XorgClipboardSync();
        sync.ReadAll();

        var text = "again-" + Guid.NewGuid();
        await _probe.Command(new { copy = text }, "copied");

        Assert.That(sync.ReadAll().Text, Is.EqualTo(text));
    }
}
