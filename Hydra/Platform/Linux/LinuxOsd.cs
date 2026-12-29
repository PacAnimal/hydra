using Hydra.Config;
using Hydra.Platform.Linux.Wayland;
using Hydra.Screen;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hydra.Platform.Linux;

public enum LinuxOsdKind
{
    None,
    Xorg,
    LayerShell,
}

// which OSD a Linux run shows: the layer shell's under a Wayland compositor that has one (KDE, Hyprland, Sway), else the
// X11 one wherever there is an X display, which on Wayland is XWayland (GNOME); none on a console
internal static class LinuxOsd
{
    internal static LinuxOsdKind Choose(bool wayland, bool layerShell, bool hasXDisplay) =>
        wayland && layerShell ? LinuxOsdKind.LayerShell
        : hasXDisplay ? LinuxOsdKind.Xorg
        : LinuxOsdKind.None;

    internal static IOsdNotification Create(IServiceProvider services, bool wayland, bool hasXDisplay, Mode mode)
    {
        var loggers = services.GetRequiredService<ILoggerFactory>();
        // a wayland slave drives its cursor itself, so knows where it is; XWayland and the compositor do not tell us
        Func<ScreenPoint?>? pointer = wayland && mode == Mode.Slave ? () => services.GetService<ICursor>()?.GetCursorPosition() : null;
        switch (Choose(wayland, wayland && CompositorHasLayerShell(), hasXDisplay))
        {
            case LinuxOsdKind.LayerShell:
                return new WaylandOsdNotification(loggers.CreateLogger<WaylandOsdNotification>(), pointer);
            case LinuxOsdKind.Xorg:
                return new XorgOsdNotification(loggers.CreateLogger<XorgOsdNotification>(), pointer);
            default:
                if (wayland)
                    loggers.CreateLogger(typeof(LinuxOsd)).LogWarning(
                        "The OSD cannot show: the compositor has no layer shell and there is no XWayland display; notifications will not show");
                return new NullOsdNotification();
        }
    }

    internal static bool CompositorHasLayerShell()
    {
        try
        {
            using var client = WaylandClient.Connect(NullLogger.Instance);
            return WaylandOsdNotification.Supported(client);
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException or DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}
