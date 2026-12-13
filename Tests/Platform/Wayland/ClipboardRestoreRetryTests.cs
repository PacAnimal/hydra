using Hydra.Platform.Linux.Wayland;

namespace Tests.Platform.Wayland;

// whether a session restored from its token without the clipboard is started again without the token. pure, so these
// run everywhere.
[TestFixture]
public class ClipboardRestoreRetryTests
{
    [Test]
    public void RestoredWithoutClipboard_Retries() =>
        Assert.That(ClipboardRestoreRetry.ShouldRetry(usedToken: true, askedClipboard: true, clipboardSupported: true, clipboardEnabled: false, alreadyRetried: false), Is.True);

    [Test]
    public void RestoredWithClipboard_DoesNotRetry() =>
        Assert.That(ClipboardRestoreRetry.ShouldRetry(usedToken: true, askedClipboard: true, clipboardSupported: true, clipboardEnabled: true, alreadyRetried: false), Is.False);

    [Test]
    public void FreshSessionWithoutClipboard_DoesNotRetry() =>
        Assert.That(ClipboardRestoreRetry.ShouldRetry(usedToken: false, askedClipboard: true, clipboardSupported: true, clipboardEnabled: false, alreadyRetried: false), Is.False);

    [Test]
    public void ClipboardNotAskedFor_DoesNotRetry() =>
        Assert.That(ClipboardRestoreRetry.ShouldRetry(usedToken: true, askedClipboard: false, clipboardSupported: true, clipboardEnabled: false, alreadyRetried: false), Is.False);

    [Test]
    public void ClipboardUnsupported_AsOnInputCaptureVersion1_DoesNotRetry() =>
        Assert.That(ClipboardRestoreRetry.ShouldRetry(usedToken: true, askedClipboard: true, clipboardSupported: false, clipboardEnabled: false, alreadyRetried: false), Is.False);

    [Test]
    public void AlreadyRetriedThisRun_DoesNotRetryAgain() =>
        Assert.That(ClipboardRestoreRetry.ShouldRetry(usedToken: true, askedClipboard: true, clipboardSupported: true, clipboardEnabled: false, alreadyRetried: true), Is.False);

    // each kind of session retries once a run, a home keyboard's apart from the capture's
    [Test]
    public void EachKind_RetriesOnce()
    {
        var retry = new ClipboardRestoreRetry();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(retry.Take("input capture", usedToken: true, clipboardSupported: true, clipboardEnabled: false), Is.True);
            Assert.That(retry.Take("input capture", usedToken: true, clipboardSupported: true, clipboardEnabled: false), Is.False, "the capture's again");
            Assert.That(retry.Take("home keyboard", usedToken: true, clipboardSupported: true, clipboardEnabled: false), Is.True);
            Assert.That(retry.Take("home keyboard", usedToken: true, clipboardSupported: true, clipboardEnabled: false), Is.False, "the keyboard's again");
        }
    }

    // a start that needs no retry spends none
    [Test]
    public void AStartWithTheClipboard_KeepsTheRetry()
    {
        var retry = new ClipboardRestoreRetry();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(retry.Take("remote desktop", usedToken: true, clipboardSupported: true, clipboardEnabled: true), Is.False);
            Assert.That(retry.Take("remote desktop", usedToken: true, clipboardSupported: true, clipboardEnabled: false), Is.True);
        }
    }
}
