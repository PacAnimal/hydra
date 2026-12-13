using Hydra.Keyboard;
using Hydra.Relay;
using Microsoft.Extensions.Logging;

namespace Hydra.Platform.Linux.Wayland;

// a Wayland master's at home: a keyboard opened for the borrow (IWaylandSession.OpenKeyboard) and closed after it, so
// no remote control session stands while unused, typing the shortcut's key as a slave's would (WaylandInjection.Plan),
// once keysHeld says the user lets go of the hotkey's chord. A refused keyboard is shown (DeniedOsd) and asked for
// again at the next press. runOnPortal says the run's clipboard is the portal's, which at home a GNOME or KDE master
// may not touch: keys then come only with their session's clipboard, else none
internal sealed class WaylandShortcutInjector(IWaylandSession session, Func<bool> keysHeld, Func<bool> runOnPortal, IOsdNotification osd, ILogger log,
    TimeProvider time) : IShortcutInjector
{
    internal const string DeniedOsd = "Keyboard Access Denied";

    // how long a keyboard just opened is given before it types: mutter 50 drops what a new keyboard types in its first
    // moments, and nothing on the wire says when they are over; landed catches a press it still drops
    internal static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(250);

    public async Task<IShortcutKeys> Open(CancellationToken cancel)
    {
        if (!await KeysUp.Wait(keysHeld, time, cancel)) return new RefusedKeys(ShortcutPress.KeysHeld);
        HomeKeyboard? keyboard;
        try
        {
            keyboard = await session.OpenKeyboard(cancel);
            // the open may complete on the portal bus's read loop, which what follows (a dispose, the run's clipboard) would block
            await Task.Yield();
        }
        catch (PortalDeniedException e)
        {
            if (log.IsEnabled(LogLevel.Warning)) log.LogWarning("The keyboard to press shortcuts with was refused: {Error}", e.Message);
            osd.Show(DeniedOsd);
            return new RefusedKeys(ShortcutPress.Denied);
        }
        if (keyboard == null) return new RefusedKeys(ShortcutPress.Unavailable);
        if (keyboard.Clipboard == null && runOnPortal())
        {
            await keyboard.DisposeAsync();
            log.LogWarning("The keyboard to press shortcuts with came without the clipboard, which the desktop serves Hydra at home only through it");
            return new RefusedKeys(ShortcutPress.Unavailable);
        }
        var clipboard = keyboard.Clipboard is { } portal
            ? new PortalClipboardSync(async _ =>
            {
                await Task.CompletedTask;
                return (IPortalClipboard?)portal;
            }, () => new NullClipboardSync(), time, log)
            : null;
        return new Keys(keyboard, clipboard, time);
    }

    private sealed class Keys(HomeKeyboard keyboard, PortalClipboardSync? clipboard, TimeProvider time) : IShortcutKeys
    {
        public ILinuxClipboard? Clipboard => clipboard;

        public async Task<ShortcutPress> PressControl(char key, Func<CancellationToken, Task<bool>>? landed, CancellationToken cancel)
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

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (clipboard != null) await clipboard.DisposeAsync();
            }
            finally
            {
                await keyboard.DisposeAsync();
            }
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
