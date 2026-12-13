using Hydra.Platform.Linux.Wayland;

namespace Tests.Platform.Wayland;

// a press's keyboard lets go of everything it runs on, so no remote control session outlives the press
[TestFixture]
public class HomeKeyboardTests
{
    [Test]
    public async Task APartThatThrows_StillLetsGoOfTheRest_AndTheSession()
    {
        var device = new RecordingDevice();
        var after = new RecordingDevice();
        var session = new Session();
        var keyboard = new HomeKeyboard(device, [device, new Throwing(), after], session);

        Assert.That(async () => await keyboard.DisposeAsync(), Throws.InvalidOperationException);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(device.Disposed, Is.True);
            Assert.That(after.Disposed, Is.True);
            Assert.That(session.Disposed, Is.True);
        }
    }

    private sealed class Throwing : IDisposable
    {
        public void Dispose() => throw new InvalidOperationException("the connection is already gone");
    }

    private sealed class Session : IAsyncDisposable
    {
        public bool Disposed { get; private set; }

        public async ValueTask DisposeAsync()
        {
            await ValueTask.CompletedTask;
            Disposed = true;
        }
    }
}
