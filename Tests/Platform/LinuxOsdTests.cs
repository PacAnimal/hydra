using Hydra.Platform.Linux;

namespace Tests.Platform;

[TestFixture]
public class LinuxOsdTests
{
    [TestCase(false, false, true, LinuxOsdKind.Xorg, TestName = "X11 → the X11 OSD")]
    [TestCase(false, false, false, LinuxOsdKind.None, TestName = "a console → none")]
    [TestCase(true, true, false, LinuxOsdKind.LayerShell, TestName = "Wayland with a layer shell → the layer shell's")]
    [TestCase(true, true, true, LinuxOsdKind.LayerShell, TestName = "Wayland with a layer shell and XWayland → the layer shell's")]
    [TestCase(true, false, true, LinuxOsdKind.Xorg, TestName = "Wayland without one, with XWayland (GNOME) → the X11 OSD on XWayland")]
    [TestCase(true, false, false, LinuxOsdKind.None, TestName = "Wayland without a layer shell or XWayland → none")]
    public void Choose(bool wayland, bool layerShell, bool hasXDisplay, LinuxOsdKind expected)
    {
        Assert.That(LinuxOsd.Choose(wayland, layerShell, hasXDisplay), Is.EqualTo(expected));
    }
}
