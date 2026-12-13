using Hydra.Keyboard;
using Hydra.Relay;

namespace Hydra.Platform.Linux;

// a slave's: queued on its output, as its master's keys go in, so the keys it holds for the master stay as they are; the
// master's hotkey chord is let go of there already (KeyEventMessage.Chorded)
internal sealed class OutputShortcutInjector(IPlatformOutput output) : IShortcutInjector
{
    public async Task<IShortcutKeys> Open(CancellationToken cancel)
    {
        await Task.CompletedTask;
        return new PressingKeys(key =>
        {
            foreach (var keyEvent in ControlChord(key)) output.InjectKey(keyEvent);
            return true;
        });
    }

    // Ctrl+key as a master sends it
    internal static KeyEventMessage[] ControlChord(char key) =>
    [
        new(KeyEventType.KeyDown, KeyModifiers.Control, null, SpecialKey.Control_L),
        new(KeyEventType.KeyDown, KeyModifiers.Control, key, null),
        new(KeyEventType.KeyUp, KeyModifiers.Control, key, null),
        new(KeyEventType.KeyUp, KeyModifiers.None, null, SpecialKey.Control_L),
    ];
}
