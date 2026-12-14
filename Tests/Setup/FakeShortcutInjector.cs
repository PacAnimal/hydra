using Hydra.Platform.Linux;
using Microsoft.Extensions.Time.Testing;

namespace Tests.Setup;

// a desktop's Ctrl shortcuts: each press runs OnPress (what the app with the keyboard does with it), retried as the real
// injectors retry one that did not land, the landing check driven on the fake clock when there is one; Outcome, when
// set, refuses the keys as the real injectors do (RefusedKeys). Clipboard, when set, is the keys' own clipboard, lent in
// place of the run's. OnOpen runs as the keys open, as the user acts during a real open's wait
internal sealed class FakeShortcutInjector(FakeTimeProvider? time = null) : IShortcutInjector
{
    private static TimeSpan Step => Polling.Interval;

    public List<char> Pressed { get; } = [];
    public Action<char>? OnPress { get; set; }
    public Action? OnOpen { get; set; }
    public ShortcutPress? Outcome { get; set; }
    public ILinuxClipboard? Clipboard { get; set; }
    // keys opened, and those closed again
    public int Opened { get; private set; }
    public int Closed { get; private set; }

    public async Task<IShortcutKeys> Open(CancellationToken cancel)
    {
        await Task.CompletedTask;
        Opened++;
        OnOpen?.Invoke();
        return Outcome is { } outcome ? new RefusedKeys(outcome) : new Keys(this);
    }

    private sealed class Keys(FakeShortcutInjector injector) : IShortcutKeys
    {
        public ILinuxClipboard? Clipboard => injector.Clipboard;

        public async Task<ShortcutPress> PressControl(char key, Func<CancellationToken, Task<bool>>? landed, CancellationToken cancel)
        {
            return await ShortcutLanding.Press(() =>
            {
                injector.Pressed.Add(key);
                injector.OnPress?.Invoke(key);
                return true;
            }, landed == null ? null : check => injector.Drive(landed(check)), cancel);
        }

        public ValueTask DisposeAsync()
        {
            injector.Closed++;
            return ValueTask.CompletedTask;
        }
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
