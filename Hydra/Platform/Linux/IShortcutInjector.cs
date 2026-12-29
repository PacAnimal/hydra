namespace Hydra.Platform.Linux;

// how a shortcut's press went: Pressed (sent, or queued on a slave, and landed if asked), NotLanded (pressed twice,
// never landed), KeysHeld (the user held a key past KeysUp.Bound), Denied (the user refused the keyboard; asked again
// next time), Unavailable (no keyboard to press it with, or none whose keys would reach the app: ReachingKeys)
internal enum ShortcutPress
{
    Pressed,
    NotLanded,
    KeysHeld,
    Denied,
    Unavailable,
}

// presses a Ctrl shortcut on this desktop as if typed here: a file manager's Ctrl+C or Ctrl+V while Hydra borrows the
// clipboard (BorrowableClipboard). Only with the cursor home: during a visit a master's grab takes what it types
internal interface IShortcutInjector
{
    // the keys to press with, once a master's user lets go of the hotkey's chord, disposed after; a borrow opens them
    // in its turn (BorrowableClipboard.Borrow), as a Wayland master's keyboard may serve the clipboard it lends
    Task<IShortcutKeys> Open(CancellationToken cancel);
}

internal interface IShortcutKeys : IAsyncDisposable
{
    // why there are no keys to press with, null when there are: a borrow lends nothing to keys refused
    ShortcutPress? Refused => null;

    // the clipboard to borrow in place of the run's while the keys are open, null for the run's: a GNOME or KDE master
    // at home, whose InputCapture session has the clipboard only during a visit, borrows its keyboard session's
    ILinuxClipboard? Clipboard => null;

    // Ctrl+key. landed, when given, says (bounding its own wait) whether the press did what it should; if not it is
    // pressed once more, as a keyboard just made may drop its first keys (mutter 50). Give it only for a shortcut safe to
    // repeat, or with a check that cannot miss: a second Ctrl+V pastes twice
    Task<ShortcutPress> PressControl(char key, Func<CancellationToken, Task<bool>>? landed, CancellationToken cancel);
}

// keys that could not be had: every press reports why
internal sealed class RefusedKeys(ShortcutPress why) : IShortcutKeys
{
    public ShortcutPress? Refused => why;

    public async Task<ShortcutPress> PressControl(char key, Func<CancellationToken, Task<bool>>? landed, CancellationToken cancel)
    {
        await Task.CompletedTask;
        return why;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

// keys that need nothing opened: each press is press, landed as ShortcutLanding sees it
internal sealed class PressingKeys(Func<char, bool> press) : IShortcutKeys
{
    public Task<ShortcutPress> PressControl(char key, Func<CancellationToken, Task<bool>>? landed, CancellationToken cancel) =>
        ShortcutLanding.Press(() => press(key), landed, cancel);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

// keys opened only while they still reach the app (ready asked once they are open, which can take seconds): keys that
// would not (a master's cursor gone into its grab, a Wayland panel come up) are refused, so a borrow lends nothing
internal sealed class ReachingKeys(IShortcutInjector inner, Func<bool> ready) : IShortcutInjector
{
    public async Task<IShortcutKeys> Open(CancellationToken cancel)
    {
        var keys = await inner.Open(cancel);
        if (keys.Refused != null || ready()) return keys;
        await keys.DisposeAsync();
        return new RefusedKeys(ShortcutPress.Unavailable);
    }
}

// waits for the user's keys to be let go of, at most Bound
internal static class KeysUp
{
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(3);

    // whether they were let go of in time
    internal static Task<bool> Wait(Func<bool> held, TimeProvider time, CancellationToken cancel) => Polling.Until(() => !held(), Bound, time, cancel);
}

internal static class ShortcutLanding
{
    // press, then once more unless landed says it took; press says whether it was sent
    internal static async Task<ShortcutPress> Press(Func<bool> press, Func<CancellationToken, Task<bool>>? landed, CancellationToken cancel)
    {
        if (!press()) return ShortcutPress.Unavailable;
        if (landed == null || await landed(cancel)) return ShortcutPress.Pressed;
        if (!press()) return ShortcutPress.Unavailable;
        return await landed(cancel) ? ShortcutPress.Pressed : ShortcutPress.NotLanded;
    }
}
