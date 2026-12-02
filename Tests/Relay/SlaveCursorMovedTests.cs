using Cathedral.Extensions;
using Hydra.Relay;
using Hydra.Screen;
using Microsoft.Extensions.Time.Testing;
using Tests.Setup;

namespace Tests.Relay;

// the cursor moved by hand on the slave during a visit (a trackpad): the master on screen is told where it is now
[TestFixture]
public class SlaveCursorMovedTests
{
    private const string Master = "master-pc";

    private readonly SlaveRelays _slaves = new();

    [TearDown]
    public Task StopSlaves() => _slaves.StopAll();

    [Test]
    public async Task MovedByHandDuringAVisit_TellsTheMaster()
    {
        var (slave, cursor, clock) = await Visited();

        cursor.Position = new ScreenPoint(300, 700);
        clock.Advance(TimeSpan.FromMilliseconds(LocalCursorWatch.SettleMs));
        slave.CheckLocalCursor();

        var told = slave.Sent.Of<CursorMovedMessage>(MessageKind.CursorMoved, Master);
        Assert.That(told, Is.EqualTo(new[] { new CursorMovedMessage("home:0", 300, 700) }));
    }

    [Test]
    public async Task WhereTheMasterPutIt_TellsNothing()
    {
        var (slave, _, clock) = await Visited();

        clock.Advance(TimeSpan.FromMilliseconds(LocalCursorWatch.SettleMs));
        slave.CheckLocalCursor();

        Assert.That(slave.Sent.Of(MessageKind.CursorMoved), Is.Empty);
    }

    [Test]
    public async Task MovedAfterTheMasterLeft_TellsNothing()
    {
        var (slave, cursor, clock) = await Visited();
        await slave.SimulateReceive(Master, MessageKind.LeaveScreen, new LeaveScreenMessage().ToSaneJson());

        cursor.Position = new ScreenPoint(300, 700);
        clock.Advance(TimeSpan.FromMilliseconds(LocalCursorWatch.SettleMs));
        slave.CheckLocalCursor();

        Assert.That(slave.Sent.Of(MessageKind.CursorMoved), Is.Empty);
    }

    private async Task<(TestableSlaveRelay Slave, MovableCursor Cursor, FakeTimeProvider Clock)> Visited()
    {
        var clock = new FakeTimeProvider();
        var cursor = new MovableCursor();
        var slave = _slaves.Add(new TestableSlaveRelay(clock: clock, cursor: cursor));
        await slave.SimulateConnected();
        await slave.SimulateMasterConfig(Master);
        await slave.SimulateReceive(Master, MessageKind.EnterScreen, new EnterScreenMessage("home:0", 1280, 720, 2560, 1440).ToSaneJson());
        cursor.Position = new ScreenPoint(1280, 720);
        slave.Sent.Clear();
        return (slave, cursor, clock);
    }
}
