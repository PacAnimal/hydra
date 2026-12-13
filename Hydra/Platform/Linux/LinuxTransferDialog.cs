using System.Collections.Concurrent;
using Hydra.FileTransfer;
using Hydra.Platform.Linux.Wayland;
using Microsoft.Extensions.Logging;

namespace Hydra.Platform.Linux;

// a window that shows the transfer panel, called on the dialog's thread only. the user's dismissal (the button, Escape,
// the window's close) goes to the dismiss it was made with, from any thread, never blocking
internal interface ITransferPanelWindow : IDisposable
{
    // how often Pump must run to see the window's events; infinite when they come by themselves
    TimeSpan PumpEvery { get; }

    // shows the view, mapping the window if it is not
    void Show(TransferPanelView view);

    void Hide();

    void Pump();
}

// the transfer panel on a Linux desktop, the macOS shield's panel's twin (TransferPanelModel, TransferPanelRenderer):
// a native toplevel on Wayland (WaylandTransferPanel), else an X11 dialog (XorgTransferPanel), opened on the dialog's
// own thread, where every window call runs. a window that cannot open leaves the panel silent, logged once; a call that
// fails is logged and the window dropped, a new one opened at the next view
internal sealed class LinuxTransferDialog : IFileTransferDialog, IDisposable
{
    private readonly ILogger _log;
    private readonly Func<Action, ITransferPanelWindow> _open;
    private readonly TransferPanelModel _model;
    private readonly BlockingCollection<Action> _work = [];
    private readonly Thread _thread;
    private int _disposed;

    // dialog thread only
    private ITransferPanelWindow? _window;
    private bool _unavailable;

    // drawn, by the dialog thread; asked for, by the model's
    private volatile bool _shown;
    private volatile bool _wanted;

    // the panel is on screen or on its way: on Wayland it has the keyboard, so a paste's Ctrl+V waits for it to go
    internal bool Showing => _wanted || _shown;

    public event Action? CancelRequested
    {
        add => _model.CancelRequested += value;
        remove => _model.CancelRequested -= value;
    }

    // open makes the window on the dialog's thread, given the dismissal to report; it throws when it cannot
    internal LinuxTransferDialog(ILogger log, Func<Action, ITransferPanelWindow> open, TimeProvider time)
    {
        _log = log;
        _open = open;
        _model = new TransferPanelModel(time);
        _model.Changed += view =>
        {
            _wanted = view != null;
            Post(() => Apply(view));
        };
        _thread = new Thread(Run) { IsBackground = true, Name = "HydraTransferPanel" };
        _thread.Start();
    }

    // the panel a Linux run shows: Wayland's where Hydra runs on Wayland, else X11's where there is a display; none on
    // a console
    internal static IFileTransferDialog Create(ILoggerFactory loggers, bool wayland, bool hasXDisplay)
    {
        var log = loggers.CreateLogger<LinuxTransferDialog>();
        if (wayland) return new LinuxTransferDialog(log, dismiss => WaylandTransferPanel.Open(dismiss, log), TimeProvider.System);
        if (hasXDisplay) return new LinuxTransferDialog(log, dismiss => XorgTransferPanel.Open(dismiss), TimeProvider.System);
        return new NullFileTransferDialog();
    }

    public void ShowTransferring(FileTransferInfo info) => _model.Begin(info);

    public void SetCurrentFile(string fileName) => _model.CurrentFile(fileName);

    public void UpdateProgress(long bytesTransferred, double bytesPerSecond) => _model.Progress(bytesTransferred, bytesPerSecond);

    public void ShowCompleted() => _model.Completed();

    public void ShowError(string message) => _model.Error(message);

    public void Close() => _model.Close();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _model.Dispose();
        _work.CompleteAdding();
        // the queue is left to the collector if the thread is still running, so the thread never meets a disposed one
        if (_thread.Join(TimeSpan.FromSeconds(2))) _work.Dispose();
    }

    // completes once the dialog's thread has done everything posted before it; for tests
    internal Task Drained()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() => done.TrySetResult());
        return done.Task;
    }

    private void Post(Action action)
    {
        try { _work.Add(action); }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException) { /* disposed */ }
    }

    private void Run()
    {
        try
        {
            while (!_work.IsCompleted)
            {
                var wait = _window?.PumpEvery ?? Timeout.InfiniteTimeSpan;
                if (_work.TryTake(out var action, wait)) action();
                if (_window != null) Step(_window.Pump);
            }
        }
        catch (InvalidOperationException) when (Volatile.Read(ref _disposed) != 0)
        {
            // disposed while waiting
        }
        finally
        {
            Drop();
        }
    }

    // null hides the panel
    private void Apply(TransferPanelView? view)
    {
        if (view == null)
        {
            if (_window != null) Step(_window.Hide);
            _shown = false;
            return;
        }
        if (_window == null && !Open()) return;
        Step(() =>
        {
            _window!.Show(view);
            _shown = true;
        });
    }

    private bool Open()
    {
        if (_unavailable) return false;
        try
        {
            _window = _open(() => Post(_model.Dismiss));
            return true;
        }
        catch (Exception ex)
        {
            _unavailable = true;
            _log.LogWarning("The file transfer panel cannot show: {Missing}; transfers will show no progress", ex.Message);
            return false;
        }
    }

    // a window call that fails drops the window; the next view opens another
    private void Step(Action step)
    {
        try { step(); }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "The file transfer panel failed");
            Drop();
        }
    }

    private void Drop()
    {
        var window = _window;
        _window = null;
        _shown = false;
        try { window?.Dispose(); }
        catch (Exception ex) { _log.LogDebug(ex, "The file transfer panel could not close"); }
    }
}
