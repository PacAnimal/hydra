using System.Threading.Channels;
using Hydra.Platform.Linux;
using Microsoft.Extensions.Logging;
using Tests.Setup;

namespace Tests.Platform;

// the thread, queue and timing every Linux OSD shares, against a backend that records each call it is given
[TestFixture]
public class OsdPresenterTests
{
    // long enough that a stalled runner never sees a notice fade while a test reads it; Dispose takes it down
    private static readonly TimeSpan Held = TimeSpan.FromMinutes(5);
    // several fade ticks long, so a stalled runner still sets an opacity between full and gone
    private static readonly TimeSpan FadeFor = TimeSpan.FromMilliseconds(300);

    private readonly List<RecordingPresenter> _presenters = [];

    // every presenter a test started, stopped after it: some tests dispose theirs part way, which is what they test
    [TearDown]
    public void DisposePresenters()
    {
        foreach (var presenter in _presenters) presenter.Dispose();
        _presenters.Clear();
    }

    [Test]
    public async Task ANotice_ShowsAtFullOpacity_FadesDownEveryStep_ThenGoes()
    {
        var osd = Started(new RecordingPresenter(TimeSpan.Zero, FadeFor));
        osd.Show("Cursor lock: On");

        Assert.That(await osd.Next(), Is.EqualTo("open"));
        Assert.That(await osd.Next(), Is.EqualTo("show Cursor lock: On"));
        var opacities = new List<double>();
        string call;
        while ((call = await osd.Next()).StartsWith("opacity ", StringComparison.Ordinal))
            opacities.Add(double.Parse(call["opacity ".Length..], System.Globalization.CultureInfo.InvariantCulture));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(call, Is.EqualTo("hide"));
            Assert.That(opacities, Is.Not.Empty, "it went without a fade");
            Assert.That(opacities, Is.Ordered.Descending);
            Assert.That(opacities.All(o => o is > 0 and < 1), Is.True, $"every fade step is below the full opacity it was shown at: {string.Join(", ", opacities)}");
        }
    }

    [Test]
    public async Task NoFade_GoesAtTheEndOfItsTime()
    {
        var osd = Started(new RecordingPresenter(TimeSpan.Zero, TimeSpan.Zero));
        osd.Show("x");

        Assert.That(await osd.Calls(3), Is.EqualTo(["open", "show x", "hide"]));
    }

    [Test]
    public async Task ABurst_ShowsOnlyItsNewest()
    {
        var osd = Started(new RecordingPresenter(Held, FadeFor));
        osd.ShowGate.Hold();
        osd.Show("first");
        Assert.That(await osd.Calls(2), Is.EqualTo(["open", "show first"]));

        // the presenter is inside the first notice's show while the burst queues
        osd.Show("second");
        osd.Show("third");
        osd.ShowGate.Release();

        Assert.That(await osd.Next(), Is.EqualTo("show third"));
    }

    [Test]
    public async Task ANewNotice_ReplacesTheOneShowing_WithoutTakingItDownFirst()
    {
        var osd = Started(new RecordingPresenter(Held, FadeFor));
        osd.Show("one");
        Assert.That(await osd.Calls(2), Is.EqualTo(["open", "show one"]));

        osd.Show("two");

        Assert.That(await osd.Next(), Is.EqualTo("show two"), "the backend replaces the notice in place, with no gap");
    }

    [Test]
    public async Task ANoticeThatShowsNothing_IsNeitherFadedNorTakenDown()
    {
        var osd = Started(new RecordingPresenter(TimeSpan.Zero, FadeFor, shows: text => text != "blank"));
        osd.Show("blank");
        Assert.That(await osd.Calls(2), Is.EqualTo(["open", "show blank"]));

        // the sentinel's show comes straight after: nothing faded or went in between
        osd.Show("sentinel");

        Assert.That(await osd.Next(), Is.EqualTo("show sentinel"));
    }

    [Test]
    public async Task AFailingNotice_IsDroppedWithItsSurface_Logged_AndTheNextShows()
    {
        var log = new CapturingLog<RecordingPresenter>();
        var osd = Started(new RecordingPresenter(Held, FadeFor, log, shows: text => text == "bad" ? throw new InvalidOperationException("boom") : true));
        osd.Show("bad");
        Assert.That(await osd.Calls(3), Is.EqualTo(["open", "show bad", "hide"]));

        osd.Show("good");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await osd.Next(), Is.EqualTo("show good"));
            Assert.That(log.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message), Has.Some.Contains("failed to show a notice"));
        }
    }

    [Test]
    public async Task AnOsdThatCannotOpen_StaysSilent_WarnedOnce()
    {
        var log = new CapturingLog<RecordingPresenter>();
        var osd = Started(new RecordingPresenter(Held, FadeFor, log, opens: "the X11 display could not be opened"));
        osd.Show("one");
        osd.Show("two");

        Assert.That(await osd.Calls(2), Is.EqualTo(["open", "close"]));
        osd.Dispose();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(log.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message),
                    Is.EqualTo(["The OSD cannot show: the X11 display could not be opened; notifications will not show"]));
            Assert.That(osd.Recorded, Is.EqualTo(["open", "close"]), "nothing was shown");
        }
    }

    [Test]
    public async Task Dispose_TakesTheNoticeDown_ThenCloses()
    {
        var osd = Started(new RecordingPresenter(Held, FadeFor));
        osd.Show("x");
        Assert.That(await osd.Calls(2), Is.EqualTo(["open", "show x"]));

        osd.Dispose();

        Assert.That(await osd.Calls(2), Is.EqualTo(["hide", "close"]));
    }

    [Test]
    public async Task ShowAndDispose_AfterDispose_AreIgnored()
    {
        var osd = Started(new RecordingPresenter(Held, FadeFor));
        osd.Show("x");
        Assert.That(await osd.Calls(2), Is.EqualTo(["open", "show x"]));
        osd.Dispose();
        Assert.That(await osd.Calls(2), Is.EqualTo(["hide", "close"]));

        Assert.That(() =>
        {
            osd.Show("late");
            osd.Dispose();
        }, Throws.Nothing);
        Assert.That(osd.Recorded, Has.None.EqualTo("show late"));
    }

    private RecordingPresenter Started(RecordingPresenter presenter)
    {
        _presenters.Add(presenter);
        return presenter;
    }

    [Test]
    public void Cut_LeavesAShortNoticeAlone()
    {
        Assert.That(OsdPresenter.Cut("Cursor lock: On"), Is.EqualTo("Cursor lock: On"));
    }

    [Test]
    public void Cut_EndsALongNoticeWithAnEllipsis_AtTwoHundredChars()
    {
        var cut = OsdPresenter.Cut(new string('a', 500));

        Assert.That(cut, Has.Length.EqualTo(200));
        Assert.That(cut, Does.EndWith("…"));
    }

    [Test]
    public void Cut_NeverSplitsASurrogatePair()
    {
        // an emoji whose high surrogate sits where the cut would fall
        var text = new string('a', 198) + "😀" + new string('b', 100);

        var cut = OsdPresenter.Cut(text);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(char.IsHighSurrogate(cut[^2]), Is.False);
            Assert.That(cut, Is.EqualTo(new string('a', 198) + "…"));
        }
    }

    // a backend that records each call the presenter makes, in order, for a test to read as they come
    private sealed class RecordingPresenter : OsdPresenter
    {
        private readonly Channel<string> _calls = Channel.CreateUnbounded<string>();
        private readonly List<string> _recorded = [];
        private readonly string? _opens;
        private readonly Func<string, bool> _shows;

        // opens: what Open answers, null opening; shows: whether a notice shows, or throws (default: every one shows)
        internal RecordingPresenter(TimeSpan showFor, TimeSpan fadeFor, ILogger? log = null, string? opens = null, Func<string, bool>? shows = null)
            : base(log ?? new CapturingLog<RecordingPresenter>(), showFor, fadeFor)
        {
            _opens = opens;
            _shows = shows ?? (_ => true);
            Start();
        }
        // held, ShowNotice parks once it has recorded its call
        internal Gate ShowGate { get; } = new();

        internal string[] Recorded
        {
            get
            {
                lock (_recorded) return [.. _recorded];
            }
        }

        internal async Task<string> Next() => await _calls.Reader.ReadAsync().AsTask().WaitAsync(TestBound.Bound);

        internal async Task<string[]> Calls(int count)
        {
            var calls = new string[count];
            for (var i = 0; i < count; i++) calls[i] = await Next();
            return calls;
        }

        protected override string? Open()
        {
            Record("open");
            return _opens;
        }

        protected override bool ShowNotice(string text)
        {
            Record($"show {text}");
            ShowGate.Passed().Wait();
            return _shows(text);
        }

        protected override void SetOpacity(double opacity) =>
            Record(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"opacity {opacity}"));

        protected override void HideNotice() => Record("hide");

        protected override void Close() => Record("close");

        private void Record(string call)
        {
            lock (_recorded) _recorded.Add(call);
            _calls.Writer.TryWrite(call);
        }
    }
}
