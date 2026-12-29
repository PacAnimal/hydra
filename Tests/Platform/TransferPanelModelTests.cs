using Hydra.FileTransfer;
using Hydra.Platform.Linux;
using Tests.Setup;

namespace Tests.Platform;

// the Linux transfer panel's state, as the macOS shield's panel keeps it: no window, every view it would show recorded
[TestFixture]
public class TransferPanelModelTests
{
    private static readonly FileTransferInfo TwoFiles = new(["a.txt", "b.txt"], 2048, IsSender: true);

    private StartedTimers _time = null!;
    private TransferPanelModel _model = null!;
    private List<TransferPanelView?> _views = null!;
    private int _cancels;

    [SetUp]
    public void SetUp()
    {
        _time = new StartedTimers();
        _model = new TransferPanelModel(_time);
        _views = [];
        _cancels = 0;
        _model.Changed += _views.Add;
        _model.CancelRequested += () => _cancels++;
    }

    [TearDown]
    public void TearDown() => _model.Dispose();

    private TransferPanelView Last => _views[^1] ?? throw new AssertionException("the panel is hidden");

    [Test]
    public void ATransfer_IsShownFromItsStart_ToItsTimedClose()
    {
        _model.Begin(TwoFiles);
        Assert.That(Last, Is.EqualTo(new TransferPanelView("Sending 2 files", "a.txt, b.txt", "Transferring…", 0, "Cancel")));

        _model.CurrentFile("a.txt");
        _model.Progress(1024, 1024);
        Assert.That(Last, Is.EqualTo(new TransferPanelView("Sending 2 files", "a.txt", "1 KB / 2 KB  ·  1 KB/s", 0.5, "Cancel")));

        _model.Completed();
        Assert.That(Last, Is.EqualTo(new TransferPanelView("Sending 2 files", "a.txt", "Transfer complete", 1, null)));

        _time.Advance(TransferPanelModel.CompletedFor - TimeSpan.FromMilliseconds(1));
        Assert.That(_views[^1], Is.Not.Null, "shown until its time is up");
        _time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.That(_views[^1], Is.Null);
    }

    // a progress within the interval is held back, the latest of them shown when it ends: the last never lost
    [Test]
    public void Progress_IsShownAtMostEveryInterval_AndTheLatestHeldBackShownAfter()
    {
        _model.Begin(TwoFiles);
        _model.Progress(512, 0);
        var shown = _views.Count;

        _model.Progress(1024, 0);
        _model.CurrentFile("b.txt");
        _model.Progress(2048, 0);
        Assert.That(_views.Skip(shown).Select(v => v!.Status), Has.None.Contains("2 KB / 2 KB"), "held back within the interval");

        _time.Advance(TransferPanelModel.ProgressInterval);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Last.Status, Does.StartWith("2 KB / 2 KB"));
            Assert.That(Last.Fraction, Is.EqualTo(1));
            Assert.That(Last.Subtitle, Is.EqualTo("b.txt"), "the file named since kept");
        }
    }

    [Test]
    public void AProgressHeldBack_IsDropped_WhenTheTransferCompletes()
    {
        _model.Begin(TwoFiles);
        _model.Progress(512, 0);
        _model.Progress(1024, 0);
        _model.Completed();

        _time.Advance(TransferPanelModel.ProgressInterval);

        Assert.That(Last.Status, Is.EqualTo(TransferFormat.Complete));
    }

    // a new transfer during the completed one's last moments replaces it, and its timer closes nothing
    [Test]
    public void ABeginWhileCompleted_ReplacesThePanel_AndIsNotClosedByTheOldTimer()
    {
        _model.Begin(TwoFiles);
        _model.Completed();
        _model.Begin(new FileTransferInfo(["c.txt"], 10, IsSender: false));

        _time.Advance(TransferPanelModel.CompletedFor);

        Assert.That(Last.Title, Is.EqualTo("Receiving 1 file"));
    }

    [Test]
    public void AnError_StaysShown_UntilDismissed_WithoutCancelling()
    {
        _model.Begin(TwoFiles);
        _model.Error("Transfer failed: disk full");
        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.That(Last, Is.EqualTo(new TransferPanelView("Sending 2 files", "a.txt, b.txt", "Error: Transfer failed: disk full", 0, "Close")));

        _model.Dismiss();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_views[^1], Is.Null);
            Assert.That(_cancels, Is.Zero);
        }
    }

    [Test]
    public void AnError_IsShown_EvenWithNoTransferShowing()
    {
        _model.Error("Transfer aborted: gone");

        Assert.That(Last.Status, Is.EqualTo("Error: Transfer aborted: gone"));
    }

    [Test]
    public void Dismissing_ATransferUnderWay_CancelsItOnce()
    {
        _model.Begin(TwoFiles);

        _model.Dismiss();
        _model.Dismiss();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_cancels, Is.EqualTo(1));
            Assert.That(_views[^1], Is.Null);
        }
    }

    // the cancel's handler tears the transfer down, so it runs with the model free: another thread's update gets through
    [Test]
    public void TheCancel_IsRaisedWithNoLockHeld()
    {
        var updated = false;
        _model.CancelRequested += () => updated = Task.Run(() => _model.Progress(1, 1)).Wait(Bound);
        _model.Begin(TwoFiles);

        _model.Dismiss();

        Assert.That(updated, Is.True);
    }

    [Test]
    public void Dismissing_ACompletedOrClosedTransfer_CancelsNothing()
    {
        _model.Begin(TwoFiles);
        _model.Completed();
        _model.Dismiss();
        _model.Begin(TwoFiles);
        _model.Close();
        _model.Dismiss();

        Assert.That(_cancels, Is.Zero);
    }

    [Test]
    public void Close_HidesOnce_AndUpdatesAfterItShowNothing()
    {
        _model.Begin(TwoFiles);
        _model.Close();
        _model.Close();
        _model.Progress(1024, 0);
        _model.CurrentFile("a.txt");
        _model.Completed();

        Assert.That(_views, Is.EqualTo([_views[0], null]));
    }

    [Test]
    public void AnUnknownTotal_ShowsBytesAndSpeed_AndAnEmptyBar()
    {
        _model.Begin(new FileTransferInfo(["a"], 0, IsSender: false));
        _model.Progress(4096, 2048);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Last.Status, Is.EqualTo("4 KB  ·  2 KB/s"));
            Assert.That(Last.Fraction, Is.Zero);
        }
    }

    // calls from many threads leave it in one coherent state, and its views arrive in the order made
    [Test]
    public async Task ConcurrentCalls_KeepOneStateAndAnOrderedStream()
    {
        _model.Begin(TwoFiles);
        var workers = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            for (var n = 0; n < 500; n++)
            {
                _model.Progress(n, n);
                _model.CurrentFile($"{i}-{n}");
                if (n % 50 == 0) _time.Advance(TransferPanelModel.ProgressInterval);
            }
        }));
        await Task.WhenAll(workers).WaitAsync(Bound);
        _model.Completed();
        _time.Advance(TransferPanelModel.CompletedFor);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_views[^1], Is.Null, "closed after it completed");
            Assert.That(_views[^2]!.Status, Is.EqualTo(TransferFormat.Complete));
        }
    }
}
