using Hydra.Keyboard;
using Hydra.Relay;
using Microsoft.Extensions.Logging;

namespace Hydra.Platform.Linux.Wayland;

// a Wayland master's at home: a keyboard opened for the press (IWaylandSession.OpenKeyboard) and closed after it, so no
// remote control session stands while unused, typing the shortcut's key as a slave's would (WaylandInjection.Plan),
// once keysHeld says the user lets go of the hotkey's chord. A refused keyboard is shown (DeniedOsd) and asked for
// again at the next press
internal sealed class WaylandShortcutInjector(IWaylandSession session, Func<bool> keysHeld, IOsdNotification osd, ILogger log, TimeProvider time)
    : IShortcutInjector
{
    internal const string DeniedOsd = "Keyboard Access Denied";

    // how long a keyboard just opened is given before it types: mutter 50 drops what a new keyboard types in its first
    // moments, and nothing on the wire says when they are over; landed catches a press it still drops
    internal static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(250);

    public async Task<ShortcutPress> PressControl(char key, Func<CancellationToken, Task<bool>>? landed, CancellationToken cancel)
    {
        if (!await KeysUp.Wait(keysHeld, time, cancel)) return ShortcutPress.KeysHeld;
        HomeKeyboard? keyboard;
        try
        {
            keyboard = await session.OpenKeyboard(cancel);
        }
        catch (PortalDeniedException e)
        {
            if (log.IsEnabled(LogLevel.Warning)) log.LogWarning("The keyboard to press Ctrl+{Key} with was refused: {Error}", key, e.Message);
            osd.Show(DeniedOsd);
            return ShortcutPress.Denied;
        }
        if (keyboard == null) return ShortcutPress.Unavailable;
        await using (keyboard)
        {
            var device = keyboard.Device;
            if (device.Keymap is not { } text) return ShortcutPress.Unavailable;
            using var keymap = new XkbKeymapLookup(text);
            var down = new KeyEventMessage(KeyEventType.KeyDown, KeyModifiers.Control, key, null);
            var plan = WaylandInjection.Plan(keymap, down, HeldModifierKeys.None, capsLock: false, device.Group, anyGroup: device.SelectsGroup)
                       ?? WaylandInjection.PlanReference(keymap, key, HeldModifierKeys.None, capsLock: false);
            if (plan == null || WaylandInjection.SpecialKeyCode(keymap, SpecialKey.Control_L) is not { } control) return ShortcutPress.Unavailable;
            await Task.Delay(Settle, time, cancel);
            return await ShortcutLanding.Press(() => Press(device, control, plan), landed, cancel);
        }
    }

    // Ctrl down, the plan's strokes, then every key still down let go of, the last pressed first, each key a frame of
    // its own as a slave sends it; whether every key went
    private static bool Press(IInjectionDevice device, uint control, EiKeyPlan plan)
    {
        device.StartEmulating();
        var selected = plan.Group is { } group && group != device.Group && device.SelectGroup(group);
        List<uint> down = [];
        var sent = Key(device, control, true, down);
        foreach (var stroke in plan.Strokes) sent &= Key(device, stroke.EvdevKey, stroke.Pressed, down);
        for (var i = down.Count - 1; i >= 0; i--) sent &= Key(device, down[i], false, down);
        if (selected) device.SelectGroup(null);
        device.StopEmulating();
        return sent;
    }

    private static bool Key(IInjectionDevice device, uint key, bool pressed, List<uint> down)
    {
        if (pressed) down.Add(key);
        else down.Remove(key);
        if (!device.Key(key, pressed)) return false;
        device.Frame();
        return true;
    }
}
