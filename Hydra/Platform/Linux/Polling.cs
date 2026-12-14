namespace Hydra.Platform.Linux;

// a wait on something that says nothing when it changes (a key, the clipboard, a panel), asked every Interval
internal static class Polling
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(15);

    // whether it held within the time given
    internal static async Task<bool> Until(Func<bool> holds, TimeSpan within, TimeProvider time, CancellationToken cancel)
    {
        var until = time.GetUtcNow() + within;
        while (!holds())
        {
            if (time.GetUtcNow() >= until) return false;
            await Task.Delay(Interval, time, cancel);
        }
        return true;
    }
}
