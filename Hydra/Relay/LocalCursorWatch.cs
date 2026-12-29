using Hydra.Screen;

namespace Hydra.Relay;

// whether the cursor moved on this machine after a master put it somewhere, by its trackpad say. The master goes on from
// where it put it, so its next move would throw the cursor back there. A move of Hydra's own lands within Settle.
internal sealed class LocalCursorWatch
{
    internal const long SettleMs = 250;
    private const int Slack = 2;

    private readonly Lock _lock = new();
    private ScreenPoint? _placed;
    private long _placedAt;

    public void Placed(ScreenPoint at, long nowMs)
    {
        lock (_lock)
        {
            _placed = at;
            _placedAt = nowMs;
        }
    }

    // no master's position to compare with: no visit, or one in relative mode
    public void Forget()
    {
        lock (_lock) _placed = null;
    }

    // where the cursor is, once it has moved away from where it was last put or last reported
    public ScreenPoint? Moved(ScreenPoint? actual, long nowMs)
    {
        lock (_lock)
        {
            if (_placed is not { } placed || actual is not { } at) return null;
            if (nowMs - _placedAt < SettleMs) return null;
            if (Math.Abs(at.X - placed.X) <= Slack && Math.Abs(at.Y - placed.Y) <= Slack) return null;
            _placed = at;
            return at;
        }
    }
}
