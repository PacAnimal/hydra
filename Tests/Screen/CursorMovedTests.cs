using Cathedral.Extensions;
using Hydra.Relay;
using Microsoft.Extensions.Time.Testing;
using Tests.Setup;

namespace Tests.Screen;

// the slave says its cursor was moved by hand: the next motion goes on from there, not from where the master left it
[TestFixture]
public class CursorMovedTests : ServicesFixture
{
    private FakePlatform _platform = null!;
    private FakeRelay _relay = null!;
    private readonly FakeTimeProvider _timers = new();

    [SetUp]
    public async Task SetUp()
    {
        (_platform, _relay, _) = await Services.Visiting(TransitionTestHelper.CreateService(timeProvider: _timers));
    }

    // past the send throttle, so the move goes out at once
    private void MoveRight(int dx)
    {
        _timers.Advance(TimeSpan.FromSeconds(1));
        _platform.FireMouseMove(_platform.WarpX + dx, _platform.WarpY);
    }

    [Test]
    public async Task TheNextMove_StartsWhereTheSlaveSaysTheCursorIs()
    {
        await _relay.FireMessageReceived("remote", MessageKind.CursorMoved, new CursorMovedMessage("remote", 400, 300).ToSaneJson());
        _relay.Sent.Clear();

        MoveRight(5);

        var move = _relay.Sent.Of<MouseMoveMessage>(MessageKind.MouseMove, "remote").Last();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(move.X, Is.EqualTo(405));
            Assert.That(move.Y, Is.EqualTo(300));
        }
    }

    [Test]
    public async Task FromAHostTheCursorIsNotOn_IsIgnored()
    {
        _relay.Sent.Clear();
        MoveRight(5);
        var before = _relay.Sent.Of<MouseMoveMessage>(MessageKind.MouseMove, "remote").Last();

        await _relay.FireMessageReceived("elsewhere", MessageKind.CursorMoved, new CursorMovedMessage("elsewhere", 400, 300).ToSaneJson());
        _relay.Sent.Clear();
        MoveRight(5);

        var after = _relay.Sent.Of<MouseMoveMessage>(MessageKind.MouseMove, "remote").Last();
        Assert.That(after.X, Is.EqualTo(before.X + 5));
    }
}
