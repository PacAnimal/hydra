using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Hydra.Platform.Linux;

// what every Linux OSD shares, whatever draws it: its own thread, where every backend call runs; a burst of notices
// shows only the newest, and a new notice replaces the one showing; each is shown at full opacity for its time, then
// faded. a backend that cannot open leaves the OSD silent, logged once at its start; a notice that fails is logged and
// dropped with its surface, and the OSD carries on
internal abstract class OsdPresenter : IOsdNotification, IDisposable
{
    // cairo's image limit is 32767 a side, and an X shape rectangle's is a short; the widest notice is far below either
    private const int MaxChars = 200;

    private readonly ILogger _log;
    private readonly TimeSpan _showFor;
    private readonly TimeSpan _fadeFor;
    private readonly BlockingCollection<string> _messages = [];
    private readonly Thread _thread;
    private int _disposed;

    // OSD thread only
    private bool _showing;
    private long _hideAt, _fadeStart;

    protected OsdPresenter(ILogger log, TimeSpan showFor, TimeSpan fadeFor)
    {
        _log = log;
        _showFor = showFor;
        _fadeFor = fadeFor;
        _thread = new Thread(Run) { IsBackground = true, Name = "HydraOsd" };
    }

    // what the backend lacks to show anything, such as its display or a library; null once it is ready
    protected abstract string? Open();

    // shows the text at full opacity in place of any notice showing; false when it shows nothing (no ink, no screen)
    protected abstract bool ShowNotice(string text);

    protected abstract void SetOpacity(double opacity);

    // takes the notice showing down; also how a failed notice is cleaned up, so it never throws for a half-made one
    protected abstract void HideNotice();

    // releases what Open took, after the last notice is down
    protected abstract void Close();

    // the deriving constructor's last call, once everything the backend calls on is set
    protected void Start() => _thread.Start();

    public void Show(string message)
    {
        try { _messages.Add(message); }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException) { /* disposed */ }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _messages.CompleteAdding();
        // the queue is left to the collector if the thread is still running, so the thread never meets a disposed one
        if (_thread.Join(TimeSpan.FromSeconds(2))) _messages.Dispose();
    }

    // a notice past MaxChars, cut with an ellipsis and never through a surrogate pair
    internal static string Cut(string text) =>
        text.Length <= MaxChars ? text : text[..(char.IsHighSurrogate(text[MaxChars - 2]) ? MaxChars - 2 : MaxChars - 1)] + "…";

    private void Run()
    {
        try
        {
            string? missing;
            try { missing = Open(); }
            catch (Exception ex) { missing = ex.Message; }
            if (missing != null)
            {
                _log.LogWarning("The OSD cannot show: {Missing}; notifications will not show", missing);
                return;
            }

            while (!_messages.IsCompleted)
            {
                if (!_messages.TryTake(out var message, Wait())) Step(Tick);
                else
                {
                    // a burst of notices shows only the newest
                    while (_messages.TryTake(out var newer)) message = newer;
                    Step(() => ShowNow(message));
                }
            }
        }
        catch (InvalidOperationException) when (Volatile.Read(ref _disposed) != 0)
        {
            // disposed while waiting
        }
        finally
        {
            Step(Hide);
            try { Close(); }
            catch (Exception ex) { _log.LogDebug(ex, "The OSD could not close"); }
            Drain();
        }
    }

    // a notice that fails is dropped with its surface; the next one starts clean
    private void Step(Action step)
    {
        try { step(); }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "The OSD failed to show a notice");
            _showing = false;
            try { HideNotice(); }
            catch (Exception cleanup) { _log.LogDebug(cleanup, "The OSD could not remove its notice"); }
        }
    }

    // after the OSD has stopped, Show still adds until Dispose: take them, so they are not kept
    private void Drain()
    {
        try { foreach (var _ in _messages.GetConsumingEnumerable()) { } }
        catch (ObjectDisposedException) { }
    }

    // how long to wait for a message before the next tick: forever while nothing shows
    private int Wait()
    {
        if (!_showing) return Timeout.Infinite;
        if (_fadeStart != 0) return (int)OsdStyle.FadeTick.TotalMilliseconds;
        return (int)Math.Max(0, _hideAt - Environment.TickCount64);
    }

    private void ShowNow(string text)
    {
        _fadeStart = 0;
        _showing = ShowNotice(Cut(text));
        _hideAt = Environment.TickCount64 + (long)_showFor.TotalMilliseconds;
    }

    private void Tick()
    {
        if (!_showing) return;
        var now = Environment.TickCount64;
        if (_fadeStart == 0)
        {
            if (now < _hideAt) return;
            if (_fadeFor <= TimeSpan.Zero) { Hide(); return; }
            // the first fade step is one tick in, so every step is below the full opacity it was shown at
            _fadeStart = now - (long)OsdStyle.FadeTick.TotalMilliseconds;
        }

        var left = 1 - (now - _fadeStart) / _fadeFor.TotalMilliseconds;
        if (left <= 0) { Hide(); return; }
        SetOpacity(Math.Clamp(left, 0, 1));
    }

    private void Hide()
    {
        _fadeStart = 0;
        if (!_showing) return;
        _showing = false;
        HideNotice();
    }
}
