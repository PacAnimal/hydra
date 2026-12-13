using System.Runtime.InteropServices;
using static Hydra.Platform.Linux.Wayland.WaylandClientNativeMethods;

namespace Hydra.Platform.Linux.Wayland;

// one request or event as the protocol XML declares it: its signature in libwayland's syntax ("2" prefix for a
// since-v2 message, "?" before a nullable arg) and, per arg, the interface an object or new_id arg names
internal sealed record WaylandMessageSpec(string Name, string Signature, IReadOnlyList<string?> Types);

internal sealed record WaylandInterfaceSpec(
    string Name,
    int Version,
    IReadOnlyList<WaylandMessageSpec> Requests,
    IReadOnlyList<WaylandMessageSpec> Events);

// the wl_interface tables wayland-scanner would generate for the wlroots virtual input protocols, xdg-output, the
// wlroots layer shell, xdg-shell and xdg-decoration, laid out by hand in unmanaged memory, beside libwayland's own core tables (CoreInterfaces).
// Shared is built once and never freed: libwayland keeps pointers into it for every proxy of these interfaces.
internal sealed unsafe class WaylandProtocols
{
    internal const string VirtualPointerManager = "zwlr_virtual_pointer_manager_v1";
    internal const string VirtualPointer = "zwlr_virtual_pointer_v1";
    internal const string VirtualKeyboardManager = "zwp_virtual_keyboard_manager_v1";
    internal const string VirtualKeyboard = "zwp_virtual_keyboard_v1";
    internal const string XdgOutputManager = "zxdg_output_manager_v1";
    internal const string XdgOutput = "zxdg_output_v1";
    internal const string LayerShell = "zwlr_layer_shell_v1";
    internal const string LayerSurface = "zwlr_layer_surface_v1";
    internal const string WmBase = "xdg_wm_base";
    internal const string XdgSurface = "xdg_surface";
    internal const string XdgToplevel = "xdg_toplevel";
    internal const string DecorationManager = "zxdg_decoration_manager_v1";
    internal const string ToplevelDecoration = "zxdg_toplevel_decoration_v1";
    internal const string Registry = "wl_registry";
    internal const string Seat = "wl_seat";
    internal const string Keyboard = "wl_keyboard";
    internal const string Pointer = "wl_pointer";
    internal const string Output = "wl_output";
    internal const string Compositor = "wl_compositor";
    internal const string Surface = "wl_surface";
    internal const string Region = "wl_region";
    internal const string Shm = "wl_shm";
    internal const string ShmPool = "wl_shm_pool";
    internal const string Buffer = "wl_buffer";
    internal const string Callback = "wl_callback";

    // the core interfaces libwayland-client exports as <name>_interface, resolved whether or not a table of ours names one
    internal static IReadOnlyList<string> CoreInterfaces { get; } = [Registry, Seat, Keyboard, Pointer, Output, Compositor, Surface, Region, Shm, ShmPool, Buffer, Callback];

    // -- request opcodes, in XML order --

    internal const uint PointerMotion = 0;
    internal const uint PointerMotionAbsolute = 1;
    internal const uint PointerButton = 2;
    internal const uint PointerAxis = 3;
    internal const uint PointerFrame = 4;
    internal const uint PointerAxisSource = 5;
    internal const uint PointerAxisStop = 6;
    internal const uint PointerAxisDiscrete = 7;
    internal const uint PointerDestroy = 8;

    internal const uint PointerManagerCreate = 0;
    internal const uint PointerManagerDestroy = 1;
    internal const uint PointerManagerCreateWithOutput = 2;

    internal const uint KeyboardKeymap = 0;
    internal const uint KeyboardKey = 1;
    internal const uint KeyboardModifiers = 2;
    internal const uint KeyboardDestroy = 3;

    internal const uint KeyboardManagerCreate = 0;

    internal const uint XdgOutputManagerDestroy = 0;
    internal const uint XdgOutputManagerGet = 1;

    internal const uint XdgOutputDestroy = 0;

    internal const uint LayerShellGetLayerSurface = 0;
    internal const uint LayerShellDestroy = 1;

    internal const uint LayerSurfaceSetSize = 0;
    internal const uint LayerSurfaceSetAnchor = 1;
    internal const uint LayerSurfaceSetMargin = 3;
    internal const uint LayerSurfaceSetKeyboardInteractivity = 4;
    internal const uint LayerSurfaceAckConfigure = 6;
    internal const uint LayerSurfaceDestroy = 7;

    internal const uint CompositorCreateSurface = 0;
    internal const uint CompositorCreateRegion = 1;

    internal const uint SurfaceDestroy = 0;
    internal const uint SurfaceAttach = 1;
    internal const uint SurfaceDamage = 2;
    internal const uint SurfaceSetInputRegion = 5;
    internal const uint SurfaceCommit = 6;
    internal const uint SurfaceSetBufferScale = 8;

    internal const uint RegionDestroy = 0;

    // -- xdg-shell and xdg-decoration requests, at version 1 --

    internal const uint WmBaseDestroy = 0;
    internal const uint WmBaseGetXdgSurface = 2;
    internal const uint WmBasePong = 3;
    internal const uint XdgSurfaceDestroy = 0;
    internal const uint XdgSurfaceGetToplevel = 1;
    internal const uint XdgSurfaceAckConfigure = 4;
    internal const uint ToplevelDestroy = 0;
    internal const uint ToplevelSetTitle = 2;
    internal const uint ToplevelSetAppId = 3;
    internal const uint ToplevelMove = 5;
    internal const uint ToplevelSetMaxSize = 7;
    internal const uint ToplevelSetMinSize = 8;
    internal const uint DecorationManagerDestroy = 0;
    internal const uint DecorationManagerGetToplevelDecoration = 1;
    internal const uint ToplevelDecorationDestroy = 0;
    internal const uint ToplevelDecorationSetMode = 1;
    internal const uint DecorationServerSide = 2;

    // -- wl_seat, wl_pointer and wl_keyboard --

    internal const uint WlSeatGetPointer = 0;
    internal const uint WlSeatGetKeyboard = 1;
    internal const uint WlSeatRelease = 3;
    internal const uint WlPointerRelease = 1;
    internal const uint WlKeyboardRelease = 0;

    internal const uint ShmCreatePool = 0;

    internal const uint ShmPoolCreateBuffer = 0;
    internal const uint ShmPoolDestroy = 1;

    internal const uint BufferDestroy = 0;

    internal const uint OutputRelease = 0;

    // -- xdg_output event opcodes --

    internal const uint XdgOutputLogicalPosition = 0;
    internal const uint XdgOutputLogicalSize = 1;
    internal const uint XdgOutputDone = 2;
    internal const uint XdgOutputName = 3;
    internal const uint XdgOutputDescription = 4;

    // -- zwlr_layer_surface_v1, wl_surface and wl_buffer event opcodes --

    internal const uint LayerSurfaceConfigure = 0;
    internal const uint LayerSurfaceClosed = 1;
    internal const uint SurfaceEnter = 0;

    // -- xdg-shell, xdg-decoration and input event opcodes --

    internal const uint WmBasePing = 0;
    internal const uint XdgSurfaceConfigure = 0;
    internal const uint ToplevelClose = 1;
    internal const uint ToplevelDecorationConfigure = 0;
    internal const uint WlSeatCapabilities = 0;
    internal const uint WlSeatCapabilityPointer = 1 << 0;
    internal const uint WlSeatCapabilityKeyboard = 1 << 1;
    internal const uint WlPointerEnter = 0;
    internal const uint WlPointerLeave = 1;
    internal const uint WlPointerMotion = 2;
    internal const uint WlPointerButton = 3;
    internal const uint WlKeyboardKeymap = 0;
    internal const uint WlKeyboardEnter = 1;
    internal const uint WlKeyboardLeave = 2;
    internal const uint WlKeyboardKey = 3;
    internal const uint BufferRelease = 0;

    // -- wl_output event opcodes --

    internal const uint OutputGeometry = 0;
    internal const uint OutputMode = 1;
    internal const uint OutputDone = 2;
    internal const uint OutputScale = 3;
    internal const uint OutputNameEvent = 4;
    internal const uint OutputDescriptionEvent = 5;

    // built once a process, on first use: CountWaylandOutputs needs it before DI
    private static readonly Lazy<WaylandProtocols> SharedTables = new(() =>
    {
        var lib = NativeLibrary.Load(Libwayland);
        return Build(name => NativeLibrary.GetExport(lib, name + "_interface"));
    });

    internal static IReadOnlyList<WaylandInterfaceSpec> Specs { get; } =
    [
        new(VirtualPointer, 2,
        [
            new("motion", "uff", [null, null, null]),
            new("motion_absolute", "uuuuu", [null, null, null, null, null]),
            new("button", "uuu", [null, null, null]),
            new("axis", "uuf", [null, null, null]),
            new("frame", "", []),
            new("axis_source", "u", [null]),
            new("axis_stop", "uu", [null, null]),
            new("axis_discrete", "uufi", [null, null, null, null]),
            new("destroy", "", []),
        ], []),
        new(VirtualPointerManager, 2,
        [
            new("create_virtual_pointer", "?on", [Seat, VirtualPointer]),
            new("destroy", "", []),
            new("create_virtual_pointer_with_output", "2?o?on", [Seat, Output, VirtualPointer]),
        ], []),
        new(VirtualKeyboard, 1,
        [
            new("keymap", "uhu", [null, null, null]),
            new("key", "uuu", [null, null, null]),
            new("modifiers", "uuuu", [null, null, null, null]),
            new("destroy", "", []),
        ], []),
        new(VirtualKeyboardManager, 1,
        [
            new("create_virtual_keyboard", "on", [Seat, VirtualKeyboard]),
        ], []),
        new(XdgOutputManager, 3,
        [
            new("destroy", "", []),
            new("get_xdg_output", "no", [XdgOutput, Output]),
        ], []),
        new(XdgOutput, 3,
        [
            new("destroy", "", []),
        ],
        [
            new("logical_position", "ii", [null, null]),
            new("logical_size", "ii", [null, null]),
            new("done", "", []),
            new("name", "2s", [null]),
            new("description", "2s", [null]),
        ]),
        new(LayerShell, 4,
        [
            new("get_layer_surface", "no?ous", [LayerSurface, Surface, Output, null, null]),
            new("destroy", "3", []),
        ], []),
        // get_popup's xdg_popup is left untyped: no table of ours declares xdg-shell, and Hydra never makes a popup
        new(LayerSurface, 4,
        [
            new("set_size", "uu", [null, null]),
            new("set_anchor", "u", [null]),
            new("set_exclusive_zone", "i", [null]),
            new("set_margin", "iiii", [null, null, null, null]),
            new("set_keyboard_interactivity", "u", [null]),
            new("get_popup", "o", [null]),
            new("ack_configure", "u", [null]),
            new("destroy", "", []),
            new("set_layer", "2u", [null]),
        ],
        [
            new("configure", "uuu", [null, null, null]),
            new("closed", "", []),
        ]),
        // positioners and popups are left untyped: Hydra never makes one
        new(WmBase, 1,
        [
            new("destroy", "", []),
            new("create_positioner", "n", [null]),
            new("get_xdg_surface", "no", [XdgSurface, Surface]),
            new("pong", "u", [null]),
        ],
        [
            new("ping", "u", [null]),
        ]),
        new(XdgSurface, 1,
        [
            new("destroy", "", []),
            new("get_toplevel", "n", [XdgToplevel]),
            new("get_popup", "n?oo", [null, XdgSurface, null]),
            new("set_window_geometry", "iiii", [null, null, null, null]),
            new("ack_configure", "u", [null]),
        ],
        [
            new("configure", "u", [null]),
        ]),
        new(XdgToplevel, 1,
        [
            new("destroy", "", []),
            new("set_parent", "?o", [XdgToplevel]),
            new("set_title", "s", [null]),
            new("set_app_id", "s", [null]),
            new("show_window_menu", "ouii", [Seat, null, null, null]),
            new("move", "ou", [Seat, null]),
            new("resize", "ouu", [Seat, null, null]),
            new("set_max_size", "ii", [null, null]),
            new("set_min_size", "ii", [null, null]),
            new("set_maximized", "", []),
            new("unset_maximized", "", []),
            new("set_fullscreen", "?o", [Output]),
            new("unset_fullscreen", "", []),
            new("set_minimized", "", []),
        ],
        [
            new("configure", "iia", [null, null, null]),
            new("close", "", []),
        ]),
        new(DecorationManager, 1,
        [
            new("destroy", "", []),
            new("get_toplevel_decoration", "no", [ToplevelDecoration, XdgToplevel]),
        ], []),
        new(ToplevelDecoration, 1,
        [
            new("destroy", "", []),
            new("set_mode", "u", [null]),
            new("unset_mode", "", []),
        ],
        [
            new("configure", "u", [null]),
        ]),
    ];

    private readonly Dictionary<string, nint> _interfaces;

    private WaylandProtocols(Dictionary<string, nint> interfaces)
    {
        _interfaces = interfaces;
    }

    // ours, and libwayland's own core tables
    internal static WaylandProtocols Shared => SharedTables.Value;

    // a wl_interface* by name: one of ours, or a core one resolved through external
    internal nint this[string name] => _interfaces.TryGetValue(name, out var found)
        ? found
        : throw new KeyNotFoundException($"no wl_interface table for {name}");

    // builds the tables, resolving the core interfaces through external. Never freed.
    internal static WaylandProtocols Build(Func<string, nint> external)
    {
        var interfaces = new Dictionary<string, nint>();
        // every interface first, so a message can point at one declared after it
        foreach (var spec in Specs)
            interfaces[spec.Name] = (nint)NativeMemory.AllocZeroed((nuint)sizeof(WlInterface));

        nint Resolve(string name)
        {
            if (interfaces.TryGetValue(name, out var found)) return found;
            var resolved = external(name);
            if (resolved == 0) throw new InvalidOperationException($"wl_interface {name} not found");
            interfaces[name] = resolved;
            return resolved;
        }

        foreach (var spec in Specs)
        {
            var table = (WlInterface*)interfaces[spec.Name];
            table->name = Marshal.StringToCoTaskMemUTF8(spec.Name);
            table->version = spec.Version;
            table->method_count = spec.Requests.Count;
            table->methods = Messages(spec.Requests, Resolve);
            table->event_count = spec.Events.Count;
            table->events = Messages(spec.Events, Resolve);
        }
        foreach (var core in CoreInterfaces) Resolve(core);
        return new WaylandProtocols(interfaces);
    }

    private static nint Messages(IReadOnlyList<WaylandMessageSpec> messages, Func<string, nint> resolve)
    {
        if (messages.Count == 0) return 0;
        var array = (WlMessage*)NativeMemory.AllocZeroed((nuint)messages.Count, (nuint)sizeof(WlMessage));
        for (var i = 0; i < messages.Count; i++)
        {
            var message = messages[i];
            array[i].name = Marshal.StringToCoTaskMemUTF8(message.Name);
            array[i].signature = Marshal.StringToCoTaskMemUTF8(message.Signature);
            if (message.Types.Count == 0) continue;
            var types = (nint*)NativeMemory.AllocZeroed((nuint)message.Types.Count, (nuint)sizeof(nint));
            for (var t = 0; t < message.Types.Count; t++)
                types[t] = message.Types[t] is { } name ? resolve(name) : 0;
            array[i].types = (nint)types;
        }
        return (nint)array;
    }
}
