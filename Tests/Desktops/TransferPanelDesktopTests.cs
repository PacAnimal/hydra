using Hydra.FileTransfer;
using Hydra.Platform.Linux;
using Hydra.Platform.Linux.Wayland;
using Microsoft.Extensions.Logging;
using Tests.Setup;

namespace Tests.Desktops;

// the transfer panel as a native toplevel on each Wayland desktop, driven in this process through the dialog: the
// compositor configures it, decorating it where it offers to (KDE, Hyprland) or leaving it its own title bar (GNOME),
// and Escape on it cancels the transfer
[Category("Desktops")]
[TestFixture(DesktopKind.Gnome)]
[TestFixture(DesktopKind.Kde)]
[TestFixture(DesktopKind.Hyprland)]
[NonParallelizable]
public sealed class TransferPanelDesktopTests(DesktopKind kind)
{
    private const string Script = "/usr/local/bin/desktop.sh";
    private const int KeyEsc = 1;
    private static readonly FileTransferInfo OneFile = new(["a.txt"], 4096, IsSender: true);

    private Desktop? _desktop;
    private UserHands? _hands;
    private NativeEnvironment? _environment;
    private LinuxTransferDialog? _dialog;

    [OneTimeSetUp]
    public async Task StartDesktop()
    {
        if (!File.Exists(Script)) Assert.Ignore($"{Script} is not installed; the desktop tests run in the desktop lane's container");
        if (!Desktop.Available(kind)) Assert.Ignore($"this lane has no {Desktop.Arg(kind)} desktop");
        _desktop = await Desktop.Start(kind, "panel-" + Desktop.Arg(kind));
        _hands = await UserHands.Attach(_desktop, TestLog.Factory.CreateLogger<UserHands>());
        // only the desktop's own display: a client must never reach another through one left in the runner's env
        _environment = NativeEnvironment.Swap(_desktop.Env, "DISPLAY", "WAYLAND_DISPLAY", "XAUTHORITY", "HYPRLAND_INSTANCE_SIGNATURE");
    }

    [OneTimeTearDown]
    public async Task StopDesktop()
    {
        _environment?.Dispose();
        if (_hands != null) await _hands.DisposeAsync();
        if (_desktop != null) await _desktop.DisposeAsync();
    }

    [TearDown]
    public void CloseDialog()
    {
        _dialog?.Dispose();
        _dialog = null;
    }

    private TaskCompletionSource _focused = null!;

    private async Task<WaylandPanelShown> Show(Action? cancelled = null)
    {
        var shown = new TaskCompletionSource<WaylandPanelShown>(TaskCreationOptions.RunContinuationsAsynchronously);
        _focused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var log = TestLog.Factory.CreateLogger<LinuxTransferDialog>();
        _dialog = new LinuxTransferDialog(log, dismiss =>
        {
            var panel = WaylandTransferPanel.Open(dismiss, log);
            panel.Shown += configured => shown.TrySetResult(configured);
            panel.KeyboardEntered += () => _focused.TrySetResult();
            return panel;
        }, TimeProvider.System);
        if (cancelled != null) _dialog.CancelRequested += cancelled;
        _dialog.ShowTransferring(OneFile);
        return await shown.Task.WaitAsync(Bound);
    }

    [Test]
    public async Task ThePanel_IsConfigured_WithTheDesktopsDecorations()
    {
        var shown = await Show();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown.ServerDecorated, Is.EqualTo(kind != DesktopKind.Gnome), "GNOME draws no decorations for a client");
            Assert.That(shown.Width, Is.EqualTo(TransferPanelRenderer.Width));
            Assert.That(shown.Height, Is.EqualTo(TransferPanelRenderer.Height(titleBar: !shown.ServerDecorated)));
        }
    }

    // a new toplevel takes the keyboard on every one of these desktops
    [Test]
    public async Task Escape_OnThePanel_CancelsTheTransfer()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Show(() => cancelled.TrySetResult());
        await _focused.Task.WaitAsync(Bound);

        await _hands!.Tap(KeyEsc);

        await cancelled.Task.WaitAsync(Bound);
    }
}
