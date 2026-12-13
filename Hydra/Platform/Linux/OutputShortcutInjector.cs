using Hydra.Keyboard;
using Hydra.Relay;

namespace Hydra.Platform.Linux;

// a slave's: queued on its output, as its master's keys go in, so the keys it holds for the master stay as they are; the
// master's hotkey chord is let go of there already (KeyEventMessage.Chorded)
internal sealed class OutputShortcutInjector(IPlatformOutput output) : IShortcutInjector
{
    public Task<ShortcutPress> PressControl(char key, Func<CancellationToken, Task<bool>>? landed, CancellationToken cancel) =>
        ShortcutLanding.Press(() =>
        {
            foreach (var keyEvent in ControlChord(key)) output.InjectKey(keyEvent);
            return true;
        }, landed, cancel);

    // Ctrl+key as a master sends it
    internal static KeyEventMessage[] ControlChord(char key) =>
    [
        new(KeyEventType.KeyDown, KeyModifiers.Control, null, SpecialKey.Control_L),
        new(KeyEventType.KeyDown, KeyModifiers.Control, key, null),
        new(KeyEventType.KeyUp, KeyModifiers.Control, key, null),
        new(KeyEventType.KeyUp, KeyModifiers.None, null, SpecialKey.Control_L),
    ];
}
