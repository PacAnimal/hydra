using System.Runtime.InteropServices;
using Hydra.Platform.Linux.Wayland;

namespace Tests.Platform.Wayland;

// a portal that never answers SelectionRead is an unreadable clipboard within the read's timeout, never a hang; the
// pipe it hands over late is closed unread
[TestFixture]
public class PortalClipboardHandoverTests
{
    [Test]
    public async Task APipeHandedOverInTime_IsTheReadsPipe()
    {
        using var pipe = new Pipe();

        var handed = await PortalClipboard.HandedOver(Task.FromResult<SafeHandle>(pipe), "text/plain", Bound, CancellationToken.None);

        Assert.That(handed, Is.SameAs(pipe));
    }

    [Test]
    public async Task APortalThatDoesNotAnswerInTime_TimesOut_AndItsLatePipeIsClosed()
    {
        var asked = new TaskCompletionSource<SafeHandle>(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.That(async () => await PortalClipboard.HandedOver(asked.Task, "text/uri-list", TimeSpan.Zero, CancellationToken.None),
            Throws.TypeOf<TimeoutException>().With.Message.Contains("text/uri-list"));

        var late = new Pipe();
        asked.SetResult(late);
        await late.Closed.WaitAsync(Bound);
    }

    [Test]
    public void ACancelledRead_IsACancel_NotATimeout()
    {
        var asked = new TaskCompletionSource<SafeHandle>(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.That(async () => await PortalClipboard.HandedOver(asked.Task, "text/plain", Bound, new CancellationToken(canceled: true)),
            Throws.InstanceOf<OperationCanceledException>());
        asked.SetException(new InvalidOperationException("the bus went away"));
    }

    // a handle that says when it is closed
    private sealed class Pipe() : SafeHandle(1, ownsHandle: true)
    {
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Closed => _closed.Task;

        public override bool IsInvalid => false;

        protected override bool ReleaseHandle()
        {
            _closed.TrySetResult();
            return true;
        }
    }
}
