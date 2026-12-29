using System.Buffers;
using System.Diagnostics.Tracing;

namespace Tests.Setup;

/// <summary>
/// The most arrays of each size <c>ArrayPool&lt;byte&gt;.Shared</c> had out at once while this was recording, read from the
/// pool's own event source on every thread. The pool keeps a thread's last array of a size plus
/// <see cref="ArraysKeptPerSizeOnOneCpu"/> others per CPU, so work that holds more of one size than that at once
/// allocates fresh arrays every time on a one-CPU machine, however many CPUs this one has.
/// </summary>
public sealed class SharedPoolHolding : EventListener
{
    // SharedArrayPool's per-partition limit, one partition per CPU, plus the array a thread keeps for itself
    public const int ArraysKeptPerSizeOnOneCpu = 32 + 1;

    private static readonly int SharedPool = ArrayPool<byte>.Shared.GetHashCode();

    private readonly Lock _lock = new();
    private readonly Dictionary<(int Id, int Size), int> _out = [];
    private readonly Dictionary<int, int> _held = [];
    private readonly Dictionary<int, int> _most = [];
    private long _bytes;
    private long _mostBytes;
    private bool _recording;

    /// <summary>Starts counting afresh: what is already out is not this work's.</summary>
    public void Start()
    {
        lock (_lock)
        {
            _out.Clear();
            _held.Clear();
            _most.Clear();
            _bytes = 0;
            _mostBytes = 0;
            _recording = true;
        }
    }

    public void Stop()
    {
        lock (_lock) _recording = false;
    }

    /// <summary>Per array size, the most that were out at once.</summary>
    public IReadOnlyDictionary<int, int> MostHeldAtOnce
    {
        get
        {
            lock (_lock) return new Dictionary<int, int>(_most);
        }
    }

    /// <summary>The most bytes of pooled arrays that were out at once, across every size.</summary>
    public long MostBytesHeldAtOnce
    {
        get
        {
            lock (_lock) return _mostBytes;
        }
    }

    public override string ToString() =>
        $"{string.Join(", ", MostHeldAtOnce.OrderBy(size => size.Key).Select(size => $"{size.Value} × {size.Key} B"))}, {MostBytesHeldAtOnce} B at once";

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name == "System.Buffers.ArrayPoolEventSource") EnableEvents(eventSource, EventLevel.Verbose);
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        // the event's pool id is the pool's hash code; char and other pools write to the same source
        if (eventData.Payload is not [int id, int size, int pool, ..] || pool != SharedPool) return;
        lock (_lock)
        {
            if (!_recording) return;
            var key = (id, size);
            switch (eventData.EventName)
            {
                case "BufferRented":
                    _out[key] = _out.GetValueOrDefault(key) + 1;
                    var held = _held[size] = _held.GetValueOrDefault(size) + 1;
                    if (held > _most.GetValueOrDefault(size)) _most[size] = held;
                    _bytes += size;
                    _mostBytes = Math.Max(_mostBytes, _bytes);
                    break;
                // only what was rented while recording
                case "BufferReturned" when _out.GetValueOrDefault(key) > 0:
                    _out[key]--;
                    _held[size]--;
                    _bytes -= size;
                    break;
            }
        }
    }
}
