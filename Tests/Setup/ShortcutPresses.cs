using Hydra.Platform.Linux;

namespace Tests.Setup;

internal static class ShortcutPresses
{
    // one press on keys opened for it, as a borrow presses
    internal static async Task<ShortcutPress> PressControl(this IShortcutInjector injector, char key, Func<CancellationToken, Task<bool>>? landed,
        CancellationToken cancel)
    {
        await using var keys = await injector.Open(cancel);
        return await keys.PressControl(key, landed, cancel);
    }
}
