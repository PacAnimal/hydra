using Hydra.Platform.Linux;
using Microsoft.Extensions.Time.Testing;

namespace Tests.Setup;

// a desktop's Ctrl shortcuts: each press runs OnPress (what the app with the keyboard does with it), retried as the real
// injectors retry one that did not land, the landing check driven on the fake clock when there is one; Outcome, when
// set, is reported without pressing
internal sealed class FakeShortcutInjector(FakeTimeProvider? time = null) : IShortcutInjector
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(15);

    public List<char> Pressed { get; } = [];
    public Action<char>? OnPress { get; set; }
    public ShortcutPress? Outcome { get; set; }

    public async Task<ShortcutPress> PressControl(char key, Func<CancellationToken, Task<bool>>? landed, CancellationToken cancel)
    {
        if (Outcome is { } outcome) return outcome;
        return await ShortcutLanding.Press(() =>
        {
            Pressed.Add(key);
            OnPress?.Invoke(key);
            return true;
        }, landed == null ? null : check => Drive(landed(check)), cancel);
    }

    // the clock stepped until the check answers
    private async Task<bool> Drive(Task<bool> check)
    {
        while (time != null && !check.IsCompleted)
        {
            time.Advance(Step);
            await Task.Yield();
        }
        return await check;
    }
}
