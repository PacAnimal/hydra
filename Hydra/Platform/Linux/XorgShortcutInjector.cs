namespace Hydra.Platform.Linux;

// an X11 master's at home: XTest on a connection of its own, once no key is held here. The key typing the character on
// the layout as it stands, else its key on a us keyboard (a layout with no Latin key for it), which the toolkits match
// as the Latin shortcut
internal sealed class XorgShortcutInjector(TimeProvider time) : IShortcutInjector
{
    public async Task<IShortcutKeys> Open(CancellationToken cancel)
    {
        var display = NativeMethods.XOpenDisplay(null);
        if (display == nint.Zero) return new RefusedKeys(ShortcutPress.Unavailable);
        var keys = new Keys(display);
        try
        {
            if (!await KeysUp.Wait(() => XorgDisplayHelper.HeldKeycodes(display).Count > 0, time, cancel))
            {
                await keys.DisposeAsync();
                return new RefusedKeys(ShortcutPress.KeysHeld);
            }
            return keys;
        }
        catch
        {
            await keys.DisposeAsync();
            throw;
        }
    }

    private sealed class Keys(nint display) : IShortcutKeys
    {
        public async Task<ShortcutPress> PressControl(char key, Func<CancellationToken, Task<bool>>? landed, CancellationToken cancel)
        {
            var control = NativeMethods.XKeysymToKeycode(display, XorgVirtualKey.Control_L);
            if (control == 0 || KeyFor(display, key) is not { } code) return ShortcutPress.Unavailable;
            return await ShortcutLanding.Press(() =>
            {
                Press(display, control, true);
                Press(display, code, true);
                Press(display, code, false);
                Press(display, control, false);
                _ = NativeMethods.XSync(display, false);
                return true;
            }, landed, cancel);
        }

        public ValueTask DisposeAsync()
        {
            _ = NativeMethods.XCloseDisplay(display);
            return ValueTask.CompletedTask;
        }
    }

    private static uint? KeyFor(nint display, char key)
    {
        var keysym = XkbKeymapLookup.CharToKeysym(key);
        var code = NativeMethods.XKeysymToKeycode(display, keysym);
        if (code != 0) return code;
        return LatinShortcutKeysym.ReferenceKeyFor(keysym) is { } reference ? reference.EvdevKey + 8 : null;
    }

    private static void Press(nint display, uint keycode, bool down) => _ = NativeMethods.XTestFakeKeyEvent(display, keycode, down, 0);
}
