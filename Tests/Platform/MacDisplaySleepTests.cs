using System.Runtime.Versioning;
using Hydra.Platform.MacOs;

namespace Tests.Platform;

// AnyDisplayAsleep binds CGGetOnlineDisplayList and CGDisplayIsAsleep; a wrong binding throws or reads garbage here
[TestFixture]
[Platform("MacOsX")]
[SupportedOSPlatform("macos")]
public class MacDisplaySleepTests
{
    // a wrong CGGetOnlineDisplayList binding throws or reads no displays; CGDisplayIsAsleep then runs on each
    [Test]
    public void AnyDisplayAsleep_BindsAndAnswers()
    {
        Assert.That(MacDisplayHelper.OnlineDisplays(), Is.Not.Empty, "a Mac always has a display online");
        Assert.DoesNotThrow(() => MacDisplayHelper.AnyDisplayAsleep());
    }
}
