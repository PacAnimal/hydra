using Hydra.Relay;
using Hydra.Screen;

namespace Tests.Relay;

[TestFixture]
public class LocalCursorWatchTests
{
    private const long Settled = LocalCursorWatch.SettleMs;

    [Test]
    public void NothingPlaced_NothingMoved()
    {
        var watch = new LocalCursorWatch();

        Assert.That(watch.Moved(new ScreenPoint(10, 10), 1000), Is.Null);
    }

    [Test]
    public void WhereItWasPut_IsNoMove()
    {
        var watch = new LocalCursorWatch();
        watch.Placed(new ScreenPoint(500, 400), 0);

        Assert.That(watch.Moved(new ScreenPoint(501, 399), Settled), Is.Null, "macOS rounds the point it was given");
    }

    [Test]
    public void ElsewhereBeforeItSettles_IsNoMove()
    {
        var watch = new LocalCursorWatch();
        watch.Placed(new ScreenPoint(500, 400), 0);

        Assert.That(watch.Moved(new ScreenPoint(200, 400), Settled - 1), Is.Null, "Hydra's own move may not have landed yet");
    }

    [Test]
    public void ElsewhereOnceSettled_IsAMove_ReportedOnce()
    {
        var watch = new LocalCursorWatch();
        watch.Placed(new ScreenPoint(500, 400), 0);

        var first = watch.Moved(new ScreenPoint(200, 380), Settled);
        var again = watch.Moved(new ScreenPoint(200, 380), Settled + 200);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo(new ScreenPoint(200, 380)));
            Assert.That(again, Is.Null, "the same point is not news");
        }
    }

    [Test]
    public void Forgotten_NothingMoved()
    {
        var watch = new LocalCursorWatch();
        watch.Placed(new ScreenPoint(500, 400), 0);
        watch.Forget();

        Assert.That(watch.Moved(new ScreenPoint(200, 380), Settled), Is.Null);
    }
}
