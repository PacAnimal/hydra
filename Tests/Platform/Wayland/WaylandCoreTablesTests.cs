using System.Runtime.InteropServices;
using Hydra.Platform.Linux.Wayland;
using static Hydra.Platform.Linux.Wayland.WaylandProtocols;

namespace Tests.Platform.Wayland;

// libwayland-client's own core tables, which our tables point at and whose opcodes the OSD sends by number: each is
// exported under its name, and each opcode we name is the message wayland.xml gives it. needs libwayland-client, so it
// runs in the desktops lane's image
[TestFixture]
[Category("Desktops")]
public unsafe class WaylandCoreTablesTests
{
    [OneTimeSetUp]
    public void RequireLibwayland()
    {
        if (!OperatingSystem.IsLinux() || !NativeLibrary.TryLoad(WaylandClientNativeMethods.Libwayland, out _))
            Assert.Ignore($"needs {WaylandClientNativeMethods.Libwayland} (run ./run-tests.sh desktops)");
    }

    [Test]
    public void EveryCoreInterface_ResolvesToTheTableOfItsName()
    {
        foreach (var core in CoreInterfaces)
            Assert.That(Marshal.PtrToStringUTF8(((WlInterface*)Shared[core])->name), Is.EqualTo(core));
    }

    [TestCase(Compositor, CompositorCreateSurface, "create_surface")]
    [TestCase(Compositor, CompositorCreateRegion, "create_region")]
    [TestCase(Surface, SurfaceDestroy, "destroy")]
    [TestCase(Surface, SurfaceAttach, "attach")]
    [TestCase(Surface, SurfaceDamage, "damage")]
    [TestCase(Surface, SurfaceSetInputRegion, "set_input_region")]
    [TestCase(Surface, SurfaceCommit, "commit")]
    [TestCase(Surface, SurfaceSetBufferScale, "set_buffer_scale")]
    [TestCase(Region, RegionDestroy, "destroy")]
    [TestCase(Shm, ShmCreatePool, "create_pool")]
    [TestCase(ShmPool, ShmPoolCreateBuffer, "create_buffer")]
    [TestCase(ShmPool, ShmPoolDestroy, "destroy")]
    [TestCase(WaylandProtocols.Buffer, BufferDestroy, "destroy")]
    [TestCase(Output, OutputRelease, "release")]
    public void ARequestOpcode_IsTheMessageOfItsName(string @interface, uint opcode, string name)
    {
        var table = (WlInterface*)Shared[@interface];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(opcode, Is.LessThan((uint)table->method_count));
            Assert.That(Marshal.PtrToStringUTF8(((WlMessage*)table->methods)[opcode].name), Is.EqualTo(name));
        }
    }

    [TestCase(Surface, SurfaceEnter, "enter")]
    [TestCase(WaylandProtocols.Buffer, BufferRelease, "release")]
    [TestCase(Output, OutputGeometry, "geometry")]
    [TestCase(Output, OutputMode, "mode")]
    [TestCase(Output, OutputDone, "done")]
    [TestCase(Output, OutputScale, "scale")]
    [TestCase(Output, OutputNameEvent, "name")]
    [TestCase(Output, OutputDescriptionEvent, "description")]
    public void AnEventOpcode_IsTheMessageOfItsName(string @interface, uint opcode, string name)
    {
        var table = (WlInterface*)Shared[@interface];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(opcode, Is.LessThan((uint)table->event_count));
            Assert.That(Marshal.PtrToStringUTF8(((WlMessage*)table->events)[opcode].name), Is.EqualTo(name));
        }
    }
}
