using Hydra.FileTransfer;

namespace Hydra.Platform.Linux;

// what the transfer panel shows: Fraction 0 to 1; Button the one button's label, null for none
internal sealed record TransferPanelView(string Title, string Subtitle, string Status, double Fraction, string? Button)
{
    internal const string Cancel = "Cancel";
    internal const string Close = "Close";
}

// the transfer panel's state, as the macOS shield's panel keeps it, apart from any window: shown at a transfer's
// start, its progress shown at most every ProgressInterval (the latest held back shown when the interval ends),
// closed CompletedFor after it completes, an error kept until dismissed. Dismissing it (its button, Escape, the
// window's close) cancels a transfer under way, once. Changed carries every new view, null once hidden; it is raised
// under the model's lock, in order, so its handler only hands the view on. CancelRequested is raised with none held
internal sealed class TransferPanelModel(TimeProvider time) : IDisposable
{
    internal static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);
    internal static readonly TimeSpan CompletedFor = TimeSpan.FromSeconds(1.5);

    private enum Stage
    {
        Hidden,
        Transferring,
        Completed,
        Failed,
    }

    private readonly Lock _lock = new();
    private Stage _stage;
    private TransferPanelView _view = new(TransferFormat.WindowTitle, "", "", 0, null);
    private long _total;
    private long _shownAt = long.MinValue;
    private TransferPanelView? _heldBack;
    private ITimer? _timer;

    public event Action<TransferPanelView?>? Changed;
    public event Action? CancelRequested;

    internal void Begin(FileTransferInfo info)
    {
        lock (_lock)
        {
            _total = info.TotalBytes;
            _shownAt = long.MinValue;
            Show(Stage.Transferring,
                new TransferPanelView(TransferFormat.Title(info), TransferFormat.Names(info.FileNames), TransferFormat.Transferring, 0, TransferPanelView.Cancel));
        }
    }

    internal void CurrentFile(string name)
    {
        lock (_lock)
        {
            if (_stage != Stage.Transferring) return;
            if (_heldBack != null) _heldBack = _heldBack with { Subtitle = name };
            Show(Stage.Transferring, _view with { Subtitle = name }, keepTimer: _heldBack != null);
        }
    }

    internal void Progress(long bytes, double bytesPerSecond)
    {
        lock (_lock)
        {
            if (_stage != Stage.Transferring) return;
            var view = _view with
            {
                Status = TransferFormat.Status(bytes, _total, bytesPerSecond),
                Fraction = _total > 0 ? Math.Clamp((double)bytes / _total, 0, 1) : 0,
            };
            var now = time.GetTimestamp();
            if (_shownAt != long.MinValue && time.GetElapsedTime(_shownAt, now) < ProgressInterval)
            {
                // the latest held back, shown when the interval ends
                _heldBack = view;
                _timer ??= time.CreateTimer(_ => ShowHeldBack(), null, ProgressInterval - time.GetElapsedTime(_shownAt, now), Timeout.InfiniteTimeSpan);
                return;
            }
            _shownAt = now;
            Show(Stage.Transferring, view);
        }
    }

    internal void Completed()
    {
        lock (_lock)
        {
            if (_stage is not (Stage.Transferring or Stage.Completed)) return;
            Show(Stage.Completed, _view with { Status = TransferFormat.Complete, Fraction = 1, Button = null });
            _timer = time.CreateTimer(_ => CloseAfterCompleted(), null, CompletedFor, Timeout.InfiniteTimeSpan);
        }
    }

    // shown even when the panel was not: a failure is never silent
    internal void Error(string message)
    {
        lock (_lock) Show(Stage.Failed, _view with { Status = TransferFormat.Error(message), Button = TransferPanelView.Close });
    }

    internal void Close()
    {
        lock (_lock) Hide();
    }

    // the user let go of the panel: a transfer under way is cancelled, anything else only closed. the cancel is raised
    // with no lock held, as its handler tears the transfer down and calls back in
    internal void Dismiss()
    {
        bool cancel;
        lock (_lock)
        {
            cancel = _stage == Stage.Transferring;
            Hide();
        }
        if (cancel) CancelRequested?.Invoke();
    }

    public void Dispose()
    {
        lock (_lock) StopTimer();
    }

    private void ShowHeldBack()
    {
        lock (_lock)
        {
            _timer?.Dispose();
            _timer = null;
            if (_stage != Stage.Transferring || _heldBack is not { } view) return;
            _shownAt = time.GetTimestamp();
            Show(Stage.Transferring, view);
        }
    }

    private void CloseAfterCompleted()
    {
        lock (_lock)
        {
            // a Begin since replaced the timer and the stage
            if (_stage == Stage.Completed) Hide();
        }
    }

    private void Hide()
    {
        StopTimer();
        if (_stage == Stage.Hidden) return;
        _stage = Stage.Hidden;
        Changed?.Invoke(null);
    }

    private void Show(Stage stage, TransferPanelView view, bool keepTimer = false)
    {
        if (!keepTimer) StopTimer();
        _stage = stage;
        _view = view;
        Changed?.Invoke(view);
    }

    private void StopTimer()
    {
        _heldBack = null;
        _timer?.Dispose();
        _timer = null;
    }
}
