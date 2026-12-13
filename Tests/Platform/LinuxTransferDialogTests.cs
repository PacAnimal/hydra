using Hydra.FileTransfer;
using Hydra.Platform.Linux;
using Tests.Setup;

namespace Tests.Platform;

// the Linux transfer dialog over a recording window: what it is shown and when, on the dialog's own thread, and what
// the user's dismissal does
[TestFixture]
public class LinuxTransferDialogTests
{
    private static readonly FileTransferInfo OneFile = new(["a.txt"], 100, IsSender: true);

    private CapturingLog<LinuxTransferDialog> _log = null!;
    private StartedTimers _time = null!;
    private NotificationQueue<RecordingWindow> _opened = null!;
    private int _openFailures;
    private LinuxTransferDialog? _dialog;

    [SetUp]
    public void SetUp()
    {
        _log = new CapturingLog<LinuxTransferDialog>();
        _time = new StartedTimers();
        _opened = new NotificationQueue<RecordingWindow>();
        _openFailures = 0;
    }

    [TearDown]
    public void TearDown()
    {
        _dialog?.Dispose();
        _dialog = null;
    }

    private LinuxTransferDialog Dialog() => _dialog = new LinuxTransferDialog(_log, dismiss =>
    {
        if (_openFailures > 0 && _openFailures-- > 0) throw new InvalidOperationException("no display");
        var window = new RecordingWindow(dismiss);
        _opened.Push(window);
        return window;
    }, _time);

    private Task<RecordingWindow> Opened() => _opened.Next("a window");

    [Test]
    public async Task ATransfer_IsShownOnOneWindow_OnTheDialogsThread_AndHiddenWhenClosed()
    {
        var dialog = Dialog();

        dialog.ShowTransferring(OneFile);
        var window = await Opened();
        var shown = await window.Calls.Next("the first view");
        dialog.Close();
        var hidden = await window.Calls.Next("the hide");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown.What, Is.EqualTo("show Sending 1 file"));
            Assert.That(hidden.What, Is.EqualTo("hide"));
            Assert.That(new[] { shown.Thread, hidden.Thread }, Is.All.EqualTo("HydraTransferPanel"));
        }
    }

    // a paste's Ctrl+V waits while the panel is up, as on Wayland it has the keyboard
    [Test]
    public async Task Showing_FromTheFirstView_UntilThePanelIsHidden()
    {
        var dialog = Dialog();
        Assert.That(dialog.Showing, Is.False);

        // before the dialog's thread has drawn it too
        dialog.ShowTransferring(OneFile);
        Assert.That(dialog.Showing, Is.True);
        await dialog.Drained();
        Assert.That(dialog.Showing, Is.True);

        dialog.Close();
        await dialog.Drained();
        Assert.That(dialog.Showing, Is.False);
    }

    // the button, Escape or the window's close: the transfer under way is cancelled, and the panel hidden
    [Test]
    public async Task TheWindowsDismissal_CancelsTheTransfer_AndHidesThePanel()
    {
        var dialog = Dialog();
        var cancelled = new TaskCompletionSource();
        dialog.CancelRequested += () => cancelled.TrySetResult();
        dialog.ShowTransferring(OneFile);
        var window = await Opened();
        await window.Calls.Next("the view");

        window.Dismiss();

        await cancelled.Task.WaitAsync(Bound);
        Assert.That((await window.Calls.Next("the hide")).What, Is.EqualTo("hide"));
    }

    // a window call that throws drops that window; the next view opens another
    [Test]
    public async Task AWindowThatFails_IsDropped_AndAnotherOpenedForTheNextView()
    {
        var dialog = Dialog();
        dialog.ShowTransferring(OneFile);
        var first = await Opened();
        await first.Calls.Next("the view");
        first.FailNext = true;

        dialog.ShowError("disk full");
        await _log.WaitFor(e => e.Message.Contains("failed", StringComparison.Ordinal));
        dialog.ShowTransferring(OneFile);
        var second = await Opened();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await first.Calls.Next("the drop")).What, Is.EqualTo("dispose"));
            Assert.That((await second.Calls.Next("the new view")).What, Is.EqualTo("show Sending 1 file"));
        }
    }

    // a desktop with no window to show leaves the panel silent, said once; Dispose lets the dialog's thread finish
    // what it was given
    [Test]
    public void NoWindow_IsLoggedOnce_AndNotAskedForAgain()
    {
        _openFailures = 1;
        var dialog = Dialog();

        dialog.ShowTransferring(OneFile);
        dialog.ShowError("gone");
        dialog.ShowTransferring(OneFile);
        dialog.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_log.Messages.Count(m => m.Contains("cannot show", StringComparison.Ordinal)), Is.EqualTo(1));
            Assert.That(_opened.Count, Is.Zero, "asked once");
        }
    }

    [Test]
    public async Task Dispose_ClosesTheWindow()
    {
        var dialog = Dialog();
        dialog.ShowTransferring(OneFile);
        var window = await Opened();
        await window.Calls.Next("the view");

        dialog.Dispose();

        Assert.That((await window.Calls.Next("the dispose")).What, Is.EqualTo("dispose"));
    }

    private sealed record Call(string What, string? Thread);

    private sealed class RecordingWindow(Action dismiss) : ITransferPanelWindow
    {
        public NotificationQueue<Call> Calls { get; } = new();
        public volatile bool FailNext;

        public TimeSpan PumpEvery => Timeout.InfiniteTimeSpan;

        public void Dismiss() => dismiss();

        public void Show(TransferPanelView view)
        {
            if (FailNext) throw new InvalidOperationException("the window is gone");
            Record($"show {view.Title}");
        }

        public void Hide() => Record("hide");

        public void Pump() { }

        public void Dispose() => Record("dispose");

        private void Record(string what) => Calls.Push(new Call(what, Thread.CurrentThread.Name));
    }
}
