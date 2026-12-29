using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Hydra.Platform;
using Hydra.Platform.Linux;
using Microsoft.Extensions.Logging.Abstractions;
using Tests.Setup;

namespace Tests.Clipboard;

// the real Xlib code against Xvfb, with xclip as the peer; sequential, since CLIPBOARD is global
[TestFixture]
[Category("Linux")]
[NonParallelizable]
public class XorgClipboardSyncTests
{
    [OneTimeSetUp]
    public void RequireX11() => X11Required.OrIgnore();

    [TearDown]
    public void KillStrayXclip()
    {
        // xclip daemonises to serve a selection it owns; drop any leftover so the next test starts clean
        try { Process.Start(new ProcessStartInfo("pkill", "-x xclip") { RedirectStandardError = true })?.WaitForExit(2000); }
        catch { /* pkill may be absent; a new owner evicts the old xclip anyway */ }
    }

    // -- serve side: our instance owns the selection, xclip reads a specific target --

    [Test]
    public void Serve_String_IsLatin1_Utf8String_IsUtf8()
    {
        using var owner = new XorgClipboardSync();
        owner.SetClipboard(new ClipboardSnapshot("café", null, null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(XclipRead("STRING"), Is.EqualTo(new byte[] { 0x63, 0x61, 0x66, 0xE9 }), "STRING must be ISO-8859-1");
            Assert.That(XclipRead("UTF8_STRING"), Is.EqualTo(Encoding.UTF8.GetBytes("café")), "UTF8_STRING must be UTF-8");
        }
    }

    [Test]
    public void Serve_Html_AndText()
    {
        using var owner = new XorgClipboardSync();
        owner.SetClipboard(new ClipboardSnapshot("café", null, null, Html: "<b>café</b>"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(XclipRead("text/html"), Is.EqualTo(Encoding.UTF8.GetBytes("<b>café</b>")));
            Assert.That(XclipRead("UTF8_STRING"), Is.EqualTo(Encoding.UTF8.GetBytes("café")));
        }
    }

    [Test]
    public void Serve_ImagePng()
    {
        var png = TestImages.Png;
        using var owner = new XorgClipboardSync();
        owner.SetClipboard(new ClipboardSnapshot(null, null, png));

        Assert.That(XclipRead("image/png"), Is.EqualTo(png));
    }

    // GTK 4's INCR reader hangs, so a clipboard that one ChangeProperty request carries is served whole, never by INCR
    [Test]
    public async Task Serve_OneMiB_IsOneProperty_WhenTheServerTakesSuchARequest()
    {
        var requestor = NativeMethods.XOpenDisplay(null);
        try
        {
            var size = 1024 * 1024;
            if (XorgClipboardSync.MaxPropertyBytes(requestor) < size)
                Assert.Ignore("this X server takes no request large enough for 1 MiB (no BIG-REQUESTS)");
            var text = new string('x', size);
            using var owner = new XorgClipboardSync();
            owner.SetClipboard(new ClipboardSnapshot(text, null, null));

            var window = NativeMethods.XCreateSimpleWindow(requestor, NativeMethods.XDefaultRootWindow(requestor), 0, 0, 1, 1, 0, nint.Zero, nint.Zero);
            var utf8 = NativeMethods.XInternAtom(requestor, "UTF8_STRING", false);
            var property = NativeMethods.XInternAtom(requestor, "HYDRA_TEST_SERVED", false);
            _ = NativeMethods.XConvertSelection(requestor, NativeMethods.XInternAtom(requestor, "CLIPBOARD", false), utf8, property, window, NativeMethods.CurrentTime);
            _ = NativeMethods.XFlush(requestor);
            var notify = await ReadEvents(stop => NextEvent(requestor, ev => ev.Type == NativeMethods.SelectionNotify, "the SelectionNotify", stop));
            Assert.That(notify.SelectionNotifyProperty, Is.EqualTo(property), "the owner refused the conversion");

            var rc = NativeMethods.XGetWindowProperty(requestor, window, property, 0, size / 4 + 1, false, NativeMethods.AnyPropertyType,
                out var type, out var format, out var nitems, out var bytesAfter, out var prop);
            if (prop != nint.Zero) _ = NativeMethods.XFree(prop);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(rc, Is.Zero);
                Assert.That(type, Is.EqualTo(utf8), "served by INCR, not as one property");
                Assert.That(format, Is.EqualTo(8));
                Assert.That(nitems, Is.EqualTo((nint)size));
                Assert.That(bytesAfter, Is.EqualTo(nint.Zero));
            }
        }
        finally
        {
            _ = NativeMethods.XCloseDisplay(requestor);
        }
    }

    // above the property limit, the owner serves by INCR: the INCR property with the whole size, then chunks no larger
    // than the limit, each after the requestor took the last, then a zero-length end
    [Test]
    public async Task Serve_AboveThePropertyLimit_IsByIncr_InChunksWithinIt()
    {
        const int limit = 64 * 1024;
        var data = new byte[300 * 1024];
        for (var i = 0; i < data.Length; i++) data[i] = (byte)('a' + i % 26);
        using var owner = new XorgClipboardSync(maxPropertyBytes: limit);
        owner.SetClipboard(new ClipboardSnapshot(Encoding.UTF8.GetString(data), null, null));

        var requestor = NativeMethods.XOpenDisplay(null);
        try
        {
            var window = NativeMethods.XCreateSimpleWindow(requestor, NativeMethods.XDefaultRootWindow(requestor), 0, 0, 1, 1, 0, nint.Zero, nint.Zero);
            _ = NativeMethods.XSelectInput(requestor, window, NativeMethods.PropertyChangeMask);
            var utf8 = NativeMethods.XInternAtom(requestor, "UTF8_STRING", false);
            var incr = NativeMethods.XInternAtom(requestor, "INCR", false);
            var property = NativeMethods.XInternAtom(requestor, "HYDRA_TEST_SERVED", false);

            var received = await ReadEvents(stop =>
            {
                _ = NativeMethods.XConvertSelection(requestor, NativeMethods.XInternAtom(requestor, "CLIPBOARD", false), utf8, property, window,
                    NativeMethods.CurrentTime);
                _ = NativeMethods.XFlush(requestor);
                var notify = NextEvent(requestor, ev => ev.Type == NativeMethods.SelectionNotify, "the SelectionNotify", stop);
                Assert.That(notify.SelectionNotifyProperty, Is.EqualTo(property), "the owner refused the conversion");

                // deleting the INCR property asks for the first chunk
                var start = TakeProperty(requestor, window, property);
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(start.Type, Is.EqualTo(incr), "served whole, not by INCR");
                    Assert.That(start.Format, Is.EqualTo(32));
                    Assert.That(BitConverter.ToInt64(start.Data), Is.EqualTo(data.Length), "the INCR property's size");
                }

                using var whole = new MemoryStream();
                while (true)
                {
                    _ = NextEvent(requestor, ev => ev.Type == NativeMethods.PropertyNotify && ev.EventWindow == window && ev.PropertyNotifyAtom == property
                                                   && ev.PropertyNotifyState == NativeMethods.PropertyNewValue, "the next chunk", stop);
                    var chunk = TakeProperty(requestor, window, property);
                    using (Assert.EnterMultipleScope())
                    {
                        Assert.That(chunk.Type, Is.EqualTo(utf8));
                        Assert.That(chunk.Format, Is.EqualTo(8));
                        Assert.That(chunk.Data, Has.Length.LessThanOrEqualTo(limit), "a chunk larger than the property limit");
                    }
                    if (chunk.Data.Length == 0) return whole.ToArray();
                    whole.Write(chunk.Data);
                }
            });

            Assert.That(received, Is.EqualTo(data));
        }
        finally
        {
            _ = NativeMethods.XCloseDisplay(requestor);
        }
    }

    // a requestor's event loop on another thread, stopped at Bound. Awaited whole rather than through WaitAsync, so it has
    // returned before its display is closed: closing one that a thread is still reading is undefined behaviour
    private static async Task<T> ReadEvents<T>(Func<CancellationToken, T> read)
    {
        using var stop = new CancellationTokenSource(Bound);
        return await Task.Run(() => read(stop.Token), CancellationToken.None);
    }

    // the next event that matches, past any other; waits on the connection's fd in short polls rather than blocking in
    // XNextEvent, so a stopped reader returns
    private static XEvent NextEvent(nint display, Func<XEvent, bool> wanted, string what, CancellationToken stop)
    {
        var poll = new PollFd { Fd = NativeMethods.XConnectionNumber(display), Events = NativeMethods.POLLIN };
        while (true)
        {
            while (NativeMethods.XEventsQueued(display, NativeMethods.QueuedAfterReading) > 0)
            {
                _ = NativeMethods.XNextEvent(display, out var ev);
                if (wanted(ev)) return ev;
            }
            if (stop.IsCancellationRequested) throw new TimeoutException($"Timed out waiting for {what}");
            poll.Revents = 0;
            _ = NativeMethods.Poll(ref poll, 1, 100);
        }
    }

    // a property read whole and deleted: its type, format and bytes, 32-bit items as Xlib's longs
    private static TakenProperty TakeProperty(nint display, nint window, nint property)
    {
        var rc = NativeMethods.XGetWindowProperty(display, window, property, 0, int.MaxValue / 4, true, NativeMethods.AnyPropertyType,
            out var type, out var format, out var nitems, out _, out var prop);
        Assert.That(rc, Is.Zero, "XGetWindowProperty failed");
        var data = new byte[(int)nitems * (format == 32 ? nint.Size : format / 8)];
        if (prop != nint.Zero)
        {
            Marshal.Copy(prop, data, 0, data.Length);
            _ = NativeMethods.XFree(prop);
        }
        return new TakenProperty(type, format, data);
    }

    [Test]
    public void Serve_Concealed_ListsThePasswordHintAndServesSecret()
    {
        using var owner = new XorgClipboardSync();
        owner.SetClipboard(new ClipboardSnapshot("hunter2", null, null, Concealed: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Targets(), Does.Contain("x-kde-passwordManagerHint"));
            Assert.That(XclipRead("x-kde-passwordManagerHint"), Is.EqualTo("secret"u8.ToArray()));
            Assert.That(XclipRead("UTF8_STRING"), Is.EqualTo("hunter2"u8.ToArray()));
        }
    }

    [Test]
    public void Serve_Plain_HasNoPasswordHint()
    {
        using var owner = new XorgClipboardSync();
        owner.SetClipboard(new ClipboardSnapshot("plain", null, null));

        Assert.That(Targets(), Does.Not.Contain("x-kde-passwordManagerHint"));
    }

    [Test]
    public void Read_SecretPasswordHint_FromForeignOwner_IsConcealed()
    {
        XclipWrite("x-kde-passwordManagerHint", "secret"u8.ToArray());

        using var reader = new XorgClipboardSync();
        Assert.That(reader.ReadAll().Concealed, Is.True);
    }

    [Test]
    public void RoundTrip_Concealed_BetweenInstances()
    {
        using var owner = new XorgClipboardSync();
        using var reader = new XorgClipboardSync();
        owner.SetClipboard(new ClipboardSnapshot("hunter2", null, null, Concealed: true));
        XclipRead("UTF8_STRING"); // barrier, as in RoundTrip_HtmlAndText_BetweenInstances

        var read = ClipboardUtils.ReadWithFallback(reader, null, NullLogger.Instance, "test");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read?.Text, Is.EqualTo("hunter2"));
            Assert.That(read?.Concealed, Is.True);
        }
    }

    private static string[] Targets() =>
        Encoding.UTF8.GetString(XclipRead("TARGETS")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // -- read side: xclip owns the selection, our instance reads it back --

    [Test]
    public void Read_Utf8Text_FromForeignOwner()
    {
        const string s = "café ☕ 日本語";
        XclipWrite("UTF8_STRING", Encoding.UTF8.GetBytes(s));

        using var reader = new XorgClipboardSync();
        Assert.That(reader.ReadAll().Text, Is.EqualTo(s));
    }

    [Test]
    public void Read_Html_FromForeignOwner()
    {
        XclipWrite("text/html", Encoding.UTF8.GetBytes("<i>café</i>"));

        using var reader = new XorgClipboardSync();
        Assert.That(reader.ReadAll().Html, Is.EqualTo("<i>café</i>"));
    }

    [Test]
    public void Read_ImagePng_FromForeignOwner()
    {
        var png = TestImages.Png;
        XclipWrite("image/png", png);

        using var reader = new XorgClipboardSync();
        Assert.That(reader.ReadAll().ImagePng, Is.EqualTo(png));
    }

    // -- round-trip between two of our own instances (no external peer) --

    [Test]
    public void RoundTrip_HtmlAndText_BetweenInstances()
    {
        using var owner = new XorgClipboardSync();
        using var reader = new XorgClipboardSync();
        owner.SetClipboard(new ClipboardSnapshot("plain", null, null, Html: "<b>rich</b>"));

        // barrier: block until the owner actually serves the selection to a third connection,
        // which proves ownership has propagated server-side before the C# reader converts it
        XclipRead("UTF8_STRING");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reader.ReadAll().Text, Is.EqualTo("plain"));
            Assert.That(reader.ReadAll().Html, Is.EqualTo("<b>rich</b>"));
        }
    }

    // -- PRIMARY: a selection of its own, read as it stands even when Hydra set it --

    [Test]
    public void Primary_SetByHydra_ReadsBackAsIs()
    {
        using var owner = new XorgClipboardSync();
        owner.SetPrimaryText("selected");

        Assert.That(owner.GetPrimaryText(), Is.EqualTo("selected"));
    }

    [Test]
    public void Primary_FromForeignOwner()
    {
        using var reader = new XorgClipboardSync();
        XclipWrite("UTF8_STRING", Encoding.UTF8.GetBytes("highlighted"), "primary");

        Assert.That(reader.GetPrimaryText(), Is.EqualTo("highlighted"));
    }

    [Test]
    public void Primary_AlreadyHeldElsewhere_IsLeftWithItsOwner()
    {
        // taking PRIMARY back with the same text would clear the owner's highlight
        using var owner = new XorgClipboardSync();
        using var receiver = new XorgClipboardSync();
        owner.SetPrimaryText("highlighted");
        XclipRead("UTF8_STRING", "primary"); // barrier: the server has the owner

        receiver.SetPrimaryText("highlighted");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(owner.OwnsPrimary, Is.True);
            Assert.That(receiver.OwnsPrimary, Is.False);
        }
    }

    [Test]
    public void SetClipboard_ServesClipboardAndPrimarySeparately()
    {
        using var owner = new XorgClipboardSync();
        owner.SetClipboard(new ClipboardSnapshot("copied", "selected", null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(XclipRead("UTF8_STRING"), Is.EqualTo(Encoding.UTF8.GetBytes("copied")));
            Assert.That(XclipRead("UTF8_STRING", "primary"), Is.EqualTo(Encoding.UTF8.GetBytes("selected")));
        }
    }

    [Test]
    public void EchoFallback_OnlyWhileClipboardIsStillOurs()
    {
        using var owner = new XorgClipboardSync();
        owner.SetClipboard(new ClipboardSnapshot("ours", null, null));
        Assert.That(owner.CanUseEchoFallback(), Is.True);

        XclipWrite("UTF8_STRING", Encoding.UTF8.GetBytes("theirs"));

        Assert.That(LosesOwnership(owner), Is.True);
    }

    // SelectionClear reaches the owner's event thread on its own time
    private static bool LosesOwnership(XorgClipboardSync owner) => SpinWait.SpinUntil(() => !owner.CanUseEchoFallback(), Bound);

    [Test]
    public void ChangeCount_MovesOnAWriteAndOnAnotherClientsCopy()
    {
        using var owner = new XorgClipboardSync();
        var start = owner.ChangeCount();
        owner.SetClipboard(new ClipboardSnapshot("ours", null, null));
        var afterWrite = owner.ChangeCount();

        XclipWrite("UTF8_STRING", Encoding.UTF8.GetBytes("ours"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterWrite, Is.Not.EqualTo(start));
            Assert.That(LosesOwnership(owner), Is.True);
            Assert.That(Moves(owner, afterWrite), Is.True, "an identical copy moves it too");
        }
    }

    [Test]
    public void ChangeCount_MovesWhenAnOwnerTakesTheClipboardAgainWithTheSameContent()
    {
        using var hydra = new XorgClipboardSync();
        using var otherApp = new XorgClipboardSync();
        hydra.SetClipboard(new ClipboardSnapshot("ours", null, null));
        otherApp.SetClipboard(new ClipboardSnapshot("theirs", null, null));
        Assert.That(LosesOwnership(hydra), Is.True, "pre-condition: the other client owns it");
        var before = Settled(hydra);

        // the same client, the same content: no SelectionClear reaches hydra, only XFixes' owner notice
        otherApp.SetClipboard(new ClipboardSnapshot("theirs", null, null));

        Assert.That(Moves(hydra, before), Is.True);
    }

    [Test]
    public void ChangeCount_OneOwnerChange_MovesOnce_CountedBeforeTheNotice()
    {
        using var hydra = new XorgClipboardSync();
        using var otherApp = new XorgClipboardSync();
        hydra.SetClipboard(new ClipboardSnapshot("ours", null, null));
        var before = Settled(hydra);

        otherApp.SetClipboard(new ClipboardSnapshot("theirs", null, null));
        _ = hydra.ChangeCount(); // most likely before SelectionClear and the owner notice land

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LosesOwnership(hydra), Is.True);
            Assert.That(Settled(hydra), Is.EqualTo(before + 1));
        }
    }

    [Test]
    public void ChangeCount_OneOwnerChange_MovesOnce_CountedAfterTheNotice()
    {
        using var hydra = new XorgClipboardSync();
        hydra.SetClipboard(new ClipboardSnapshot("ours", null, null));
        var before = Settled(hydra);

        XclipWrite("UTF8_STRING", Encoding.UTF8.GetBytes("theirs"));

        var lost = LosesOwnership(hydra);
        Thread.Sleep(300); // the owner notice lands before the counter is next asked

        using (Assert.EnterMultipleScope())
        {
            Assert.That(lost, Is.True);
            Assert.That(Settled(hydra), Is.EqualTo(before + 1));
        }
    }

    // with XFixes too, the counter moves as soon as another client owns CLIPBOARD (a read sees it at once), never waiting
    // on the owner notice, and the notice for that same change counts nothing more
    [Test]
    public void ChangeCount_AnotherClientOwnsTheClipboard_MovesAtOnce_AndOnlyOnce()
    {
        using var hydra = new XorgClipboardSync();
        using var otherApp = new XorgClipboardSync();
        hydra.SetClipboard(new ClipboardSnapshot("ours", null, null));
        var before = Settled(hydra);

        otherApp.SetClipboard(new ClipboardSnapshot("theirs", null, null));
        // a round trip on its own connection: the server has made it the owner before hydra asks
        _ = otherApp.ChangeCount();
        var atOnce = hydra.ChangeCount();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(atOnce, Is.EqualTo(before + 1), "counted on the first ask after the owner changed");
            Assert.That(LosesOwnership(hydra), Is.True);
            Assert.That(Settled(hydra), Is.EqualTo(before + 1));
        }
    }

    [Test]
    public void WroteAt_IsTheCountRightAfterTheWrite_AndAForeignCopyMovesPastIt()
    {
        using var hydra = new XorgClipboardSync();
        hydra.SetClipboard(new ClipboardSnapshot("ours", null, null));
        var afterWrite = hydra.ChangeCount();
        var wroteAt = hydra.WroteAt();

        XclipWrite("UTF8_STRING", Encoding.UTF8.GetBytes("ours"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(wroteAt, Is.Not.Null.And.EqualTo(afterWrite));
            Assert.That(Moves(hydra, afterWrite), Is.True);
            Assert.That(hydra.ChangeCount(), Is.GreaterThan(wroteAt ?? long.MaxValue));
            Assert.That(hydra.WroteAt(), Is.EqualTo(wroteAt), "another client's copy is no write of Hydra's");
        }
    }

    [Test]
    public void ReadAll_AnotherClientsCopyEqualToHydrasLastWrite_IsRead()
    {
        using var hydra = new XorgClipboardSync();
        hydra.SetClipboard(new ClipboardSnapshot("foo", null, null));

        XclipWrite("UTF8_STRING", Encoding.UTF8.GetBytes("foo"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LosesOwnership(hydra), Is.True);
            Assert.That(hydra.ReadAll().Text, Is.EqualTo("foo"));
        }
    }

    // XFixes' notice reaches the event thread on its own time
    private static bool Moves(XorgClipboardSync sync, long? from) => SpinWait.SpinUntil(() => sync.ChangeCount() != from, Bound);

    // the counter once every notice already on its way has landed
    private static long? Settled(XorgClipboardSync sync)
    {
        var last = sync.ChangeCount();
        while (true)
        {
            Thread.Sleep(300);
            var now = sync.ChangeCount();
            if (now == last) return now;
            last = now;
        }
    }

    [Test]
    public void Clear_LeavesThePlaceholderForOtherClients_NothingForHydra_AndLeavesPrimary()
    {
        using var owner = new XorgClipboardSync();
        owner.SetClipboard(new ClipboardSnapshot("copied", "selected", null));

        ((IClipboardSync)owner).ClearClipboard();

        var targets = Targets();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(XclipRead("UTF8_STRING"), Is.EqualTo(Encoding.UTF8.GetBytes(ClipboardSnapshot.PlaceholderText)));
            Assert.That(targets, Does.Contain("UTF8_STRING"));
            Assert.That(targets, Does.Contain("x-kde-passwordManagerHint"), "so Klipper never keeps the placeholder");
            Assert.That(XclipRead("x-kde-passwordManagerHint"), Is.EqualTo("secret"u8.ToArray()));
            Assert.That(ClipboardUtils.ReadWithFallback(owner, null, NullLogger.Instance, "test")!.HasClipboard, Is.False);
            Assert.That(XclipRead("UTF8_STRING", "primary"), Is.EqualTo(Encoding.UTF8.GetBytes("selected")));
        }
    }

    [Test]
    public void Clear_ReadByAnotherInstance_IsThePlaceholder_ReadAsEmpty()
    {
        using var owner = new XorgClipboardSync();
        using var reader = new XorgClipboardSync();
        ((IClipboardSync)owner).ClearClipboard();
        XclipRead("UTF8_STRING"); // barrier, as in RoundTrip_HtmlAndText_BetweenInstances

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reader.ReadAll().Text, Is.EqualTo(ClipboardSnapshot.PlaceholderText));
            Assert.That(ClipboardUtils.ReadWithFallback(reader, null, NullLogger.Instance, "test"), Is.EqualTo(ClipboardSnapshot.Empty));
        }
    }

    // an owner that does not list a format has none of it, and is never asked for it
    [Test]
    public async Task ReadAll_OnlyAsksForTheListedTargets()
    {
        await WithForeignOwner(async owner =>
        {
            using var reader = new XorgClipboardSync();
            var read = Task.Run(reader.ReadAll);
            var asked = new List<nint>();
            var served = Task.Run(() =>
            {
                var utf8 = NativeMethods.XInternAtom(owner, "UTF8_STRING", false);
                ServeTargets(owner, NextRequest(owner), [utf8]);
                var request = NextRequest(owner);
                asked.Add(request.SelectionRequestTarget);
                ServeBytes(owner, request, "listed"u8.ToArray());
            });

            await served.WaitAsync(Bound);
            var all = await read.WaitAsync(Bound);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(all, Is.EqualTo(new ClipboardRead("listed", null, null, null, false)));
                Assert.That(asked, Is.EqualTo([NativeMethods.XInternAtom(owner, "UTF8_STRING", false)]));
            }
        });
    }

    // a copy taken over by another owner mid-read is read again from the new owner, whole
    [Test]
    public async Task ReadAll_OwnerChangesDuringTheRead_ReadsTheNewCopy()
    {
        await WithForeignOwner(async owner =>
        {
            var clipboard = NativeMethods.XInternAtom(owner, "CLIPBOARD", false);
            var utf8 = NativeMethods.XInternAtom(owner, "UTF8_STRING", false);
            var hint = NativeMethods.XInternAtom(owner, "x-kde-passwordManagerHint", false);
            var second = NativeMethods.XCreateSimpleWindow(owner, NativeMethods.XDefaultRootWindow(owner), 0, 0, 1, 1, 0, nint.Zero, nint.Zero);
            using var reader = new XorgClipboardSync();
            var read = Task.Run(reader.ReadAll);
            var served = Task.Run(() =>
            {
                ServeTargets(owner, NextRequest(owner), [utf8]);
                var text = NextRequest(owner);
                // the password manager copies before the first owner answers for its text
                _ = NativeMethods.XSetSelectionOwner(owner, clipboard, second, NativeMethods.CurrentTime);
                ServeBytes(owner, text, "username"u8.ToArray());
                ServeTargets(owner, NextRequest(owner), [utf8, hint]);
                ServeBytes(owner, NextRequest(owner), "password"u8.ToArray());
                ServeBytes(owner, NextRequest(owner), "secret"u8.ToArray());
            });

            await served.WaitAsync(Bound);
            Assert.That(await read.WaitAsync(Bound), Is.EqualTo(new ClipboardRead("password", null, null, null, true)));
        });
    }

    // GTK 4 answers TIMESTAMP with each request's own time, not its taking's: a stamp that only echoes the request is
    // no change, so the copy is read
    [Test]
    public async Task ReadAll_OwnerEchoingTheRequestTimeAsTimestamp_IsRead()
    {
        await WithForeignOwner(async owner =>
        {
            var utf8 = NativeMethods.XInternAtom(owner, "UTF8_STRING", false);
            var timestamp = NativeMethods.XInternAtom(owner, "TIMESTAMP", false);
            using var reader = new XorgClipboardSync();
            var read = Task.Run(reader.ReadAll);
            var served = Task.Run(() =>
            {
                ServeTargets(owner, NextRequest(owner), [timestamp, utf8]);
                ServeStamp(owner, NextRequest(owner), echo: true);
                // a stamp that only echoes its request is not asked for again
                ServeBytes(owner, NextRequest(owner), "copied"u8.ToArray());
            });

            await served.WaitAsync(Bound);
            Assert.That((await read.WaitAsync(Bound)).Text, Is.EqualTo("copied"));
        });
    }

    // an owner taking CLIPBOARD again mid-read, same window, new content: its TIMESTAMP moves, so the read starts over
    [Test]
    public async Task ReadAll_SameOwnerCopiesAgainDuringTheRead_ReadsTheNewCopy()
    {
        await WithForeignOwner(async owner =>
        {
            var utf8 = NativeMethods.XInternAtom(owner, "UTF8_STRING", false);
            var timestamp = NativeMethods.XInternAtom(owner, "TIMESTAMP", false);
            using var reader = new XorgClipboardSync();
            var read = Task.Run(reader.ReadAll);
            var served = Task.Run(() =>
            {
                ServeTargets(owner, NextRequest(owner), [timestamp, utf8]);
                ServeStamp(owner, NextRequest(owner), echo: false, taken: 1000);
                ServeBytes(owner, NextRequest(owner), "old"u8.ToArray());
                ServeStamp(owner, NextRequest(owner), echo: false, taken: 2000);
                ServeTargets(owner, NextRequest(owner), [timestamp, utf8]);
                ServeStamp(owner, NextRequest(owner), echo: false, taken: 2000);
                ServeBytes(owner, NextRequest(owner), "new"u8.ToArray());
                ServeStamp(owner, NextRequest(owner), echo: false, taken: 2000);
            });

            await served.WaitAsync(Bound);
            Assert.That((await read.WaitAsync(Bound)).Text, Is.EqualTo("new"));
        });
    }

    // a TIMESTAMP answer: the request's own time when echo, else the given time of taking
    private static void ServeStamp(nint display, XEvent request, bool echo, uint taken = 0)
    {
        var time = echo ? (uint)request.SelectionRequestTime : taken;
        _ = NativeMethods.XChangeProperty(display, request.SelectionRequestRequestor, request.SelectionRequestProperty,
            NativeMethods.XInternAtom(display, "INTEGER", false), 32, NativeMethods.PropModeReplace, [(nint)time], 1);
        Notify(display, request, request.SelectionRequestTarget, request.SelectionRequestProperty);
    }

    // an owner that never answers for its TARGETS leaves the clipboard unreadable, never empty
    [Test]
    public async Task ReadAll_SilentTargets_IsUnreadable()
    {
        await WithForeignOwner(async owner =>
        {
            using var reader = new XorgClipboardSync();
            var read = Task.Run(reader.ReadAll);
            var answered = Task.Run(() => NextRequest(owner));

            await answered.WaitAsync(Bound);
            Assert.That(async () => await read.WaitAsync(Bound), Throws.TypeOf<ClipboardUnreadableException>());
        });
    }

    // an owner that refuses TARGETS is asked for its text directly, as UTF8_STRING
    [Test]
    public async Task ReadAll_RefusedTargets_AsksForUtf8Text()
    {
        await WithForeignOwner(async owner =>
        {
            using var reader = new XorgClipboardSync();
            var read = Task.Run(reader.ReadAll);
            var asked = new List<nint>();
            var served = Task.Run(() =>
            {
                var targets = NextRequest(owner);
                Notify(owner, targets, targets.SelectionRequestTarget, nint.Zero);
                var text = NextRequest(owner);
                asked.Add(text.SelectionRequestTarget);
                ServeBytes(owner, text, "plain ünïcode"u8.ToArray());
            });

            await served.WaitAsync(Bound);
            var all = await read.WaitAsync(Bound);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(all, Is.EqualTo(new ClipboardRead("plain ünïcode", null, null, null, false)));
                Assert.That(asked, Is.EqualTo([NativeMethods.XInternAtom(owner, "UTF8_STRING", false)]));
            }
        });
    }

    // an owner that refuses TARGETS and UTF8_STRING is asked for STRING, read as Latin-1
    [Test]
    public async Task ReadAll_RefusedTargetsAndUtf8_FallsBackToString()
    {
        await WithForeignOwner(async owner =>
        {
            using var reader = new XorgClipboardSync();
            var read = Task.Run(reader.ReadAll);
            var served = Task.Run(() =>
            {
                var targets = NextRequest(owner);
                Notify(owner, targets, targets.SelectionRequestTarget, nint.Zero);
                var utf8 = NextRequest(owner);
                Notify(owner, utf8, utf8.SelectionRequestTarget, nint.Zero);
                var latin1 = NextRequest(owner);
                Assert.That(latin1.SelectionRequestTarget, Is.EqualTo(NativeMethods.XA_STRING));
                ServeBytes(owner, latin1, [0x63, 0x61, 0x66, 0xE9]);
            });

            await served.WaitAsync(Bound);
            Assert.That(await read.WaitAsync(Bound), Is.EqualTo(new ClipboardRead("café", null, null, null, false)));
        });
    }

    // an owner that refuses TARGETS and every text target has nothing to read
    [Test]
    public async Task ReadAll_RefusedTargetsAndText_IsEmpty()
    {
        await WithForeignOwner(async owner =>
        {
            using var reader = new XorgClipboardSync();
            var read = Task.Run(reader.ReadAll);
            var refused = Task.Run(() =>
            {
                for (var i = 0; i < 3; i++)
                {
                    var request = NextRequest(owner);
                    Notify(owner, request, request.SelectionRequestTarget, nint.Zero);
                }
            });

            await refused.WaitAsync(Bound);
            Assert.That(await read.WaitAsync(Bound), Is.EqualTo(new ClipboardRead(null, null, null, null, false)));
        });
    }

    // a property larger than one XGetWindowProperty read, sent whole rather than by INCR, is read to its end
    [Test]
    public async Task Read_LargePropertyWithoutIncr_IsReadWhole()
    {
        await WithForeignOwner(async owner =>
        {
            var big = new byte[1_500_000];
            for (var i = 0; i < big.Length; i++) big[i] = (byte)('a' + i % 26);
            using var reader = new XorgClipboardSync();
            var read = ReadOffThread(reader, r => r.Text);
            var served = Task.Run(() =>
            {
                ServeTargets(owner, NextRequest(owner), [NativeMethods.XInternAtom(owner, "UTF8_STRING", false)]);
                ServeBytes(owner, NextRequest(owner), big);
            });

            await served.WaitAsync(Bound);
            Assert.That(await read.WaitAsync(Bound), Is.EqualTo(Encoding.UTF8.GetString(big)));
        });
    }

    // a late answer to a text read that already gave up: its data in its own property, or its refusal
    [TestCase(false)]
    [TestCase(true)]
    public async Task Read_IgnoresANotifyForAnotherTarget(bool refusal)
    {
        await WithForeignOwner(async owner =>
        {
            using var reader = new XorgClipboardSync();
            var read = ReadOffThread(reader, r => r.ImagePng);

            // the read's request has reached us, so it is waiting for an answer
            var answered = Task.Run(() =>
            {
                ServeTargets(owner, NextRequest(owner), [NativeMethods.XInternAtom(owner, "image/png", false)]);
                var request = NextRequest(owner);
                var staleProperty = refusal ? nint.Zero : NativeMethods.XInternAtom(owner, "HYDRA_STALE", false);
                Notify(owner, request, NativeMethods.XInternAtom(owner, "UTF8_STRING", false), staleProperty);
                ServeBytes(owner, request, TestImages.Png);
            });

            await answered.WaitAsync(Bound);
            Assert.That(await read.WaitAsync(Bound), Is.EqualTo(TestImages.Png));
        });
    }

    // an owner that never answers leaves the clipboard unreadable, never empty; one that refuses the target has none of it
    [TestCase(false)]
    [TestCase(true)]
    public async Task Read_SilentOwner_IsUnreadable_ARefusingOneIsEmpty(bool refuses)
    {
        await WithForeignOwner(async owner =>
        {
            using var reader = new XorgClipboardSync();
            var read = ReadOffThread(reader, r => r.ImagePng);
            var answered = Task.Run(() =>
            {
                ServeTargets(owner, NextRequest(owner), [NativeMethods.XInternAtom(owner, "image/png", false)]);
                var request = NextRequest(owner);
                if (refuses) Notify(owner, request, request.SelectionRequestTarget, nint.Zero);
            });

            await answered.WaitAsync(Bound);
            if (refuses)
                Assert.That(await read.WaitAsync(Bound), Is.Null);
            else
                Assert.That(async () => await read.WaitAsync(Bound), Throws.TypeOf<ClipboardUnreadableException>());
        });
    }

    // a large copy whose owner sends it slowly, each chunk inside the 2 s wait though the whole takes longer
    [Test]
    public async Task Read_SlowButProgressingIncr_IsNotGivenUp()
    {
        await WithForeignOwner(async owner =>
        {
            byte[][] chunks = ["slow "u8.ToArray(), "but "u8.ToArray(), "steady"u8.ToArray()];
            using var reader = new XorgClipboardSync();
            var read = ReadOffThread(reader, r => r.Text);
            var served = Task.Run(() =>
            {
                ServeTargets(owner, NextRequest(owner), [NativeMethods.XInternAtom(owner, "UTF8_STRING", false)]);
                ServeIncr(owner, NextRequest(owner), chunks, 900);
            });

            await served.WaitAsync(Bound);
            Assert.That(await read.WaitAsync(Bound), Is.EqualTo("slow but steady"));
        });
    }

    // a read that gave up mid-INCR: the owner's late chunks never feed, nor keep alive, the next read
    [Test]
    public async Task Read_GivenUpMidIncr_LateChunksNeverFeedTheNextRead()
    {
        await WithForeignOwner(async owner =>
        {
            var utf8 = NativeMethods.XInternAtom(owner, "UTF8_STRING", false);
            using var reader = new XorgClipboardSync();
            var first = ReadOffThread(reader, r => r.Text);
            XEvent stalled = default;
            var started = Task.Run(() =>
            {
                ServeTargets(owner, NextRequest(owner), [utf8]);
                stalled = NextRequest(owner);
                StartIncr(owner, stalled, 64);
                AwaitDeleted(owner, stalled.SelectionRequestRequestor, stalled.SelectionRequestProperty);
            });
            await started.WaitAsync(Bound);
            Assert.That(async () => await first.WaitAsync(Bound), Throws.TypeOf<ClipboardUnreadableException>());

            var second = ReadOffThread(reader, r => r.Text);
            var served = Task.Run(() =>
            {
                var targets = NextRequest(owner);
                // the stale transfer's late chunk, to the property the first read used
                ChangeProperty(owner, stalled, "stale"u8.ToArray());
                ServeTargets(owner, targets, [utf8]);
                ServeBytes(owner, NextRequest(owner), "fresh"u8.ToArray());
            });

            await served.WaitAsync(Bound);
            Assert.That(await second.WaitAsync(Bound), Is.EqualTo("fresh"));
        });
    }

    // a TARGETS request given up on, refused by its owner only once the next read has asked again: the refusal is the
    // first request's, so the next read still lists the targets and reads the image
    [Test]
    public async Task ReadAll_LateRefusalOfTargetsGivenUpOn_NeverAnswersTheNextRead()
    {
        await WithForeignOwner(async owner =>
        {
            var png = NativeMethods.XInternAtom(owner, "image/png", false);
            using var reader = new XorgClipboardSync();
            var first = ReadOffThread(reader, r => r.ImagePng);
            var stalled = await Task.Run(() => NextRequest(owner)).WaitAsync(Bound);
            Assert.That(async () => await first.WaitAsync(Bound), Throws.TypeOf<ClipboardUnreadableException>());

            var second = ReadOffThread(reader, r => r.ImagePng);
            var asked = new List<nint>();
            var served = Task.Run(() =>
            {
                var targets = NextRequest(owner);
                Notify(owner, stalled, stalled.SelectionRequestTarget, nint.Zero);
                ServeTargets(owner, targets, [png]);
                var image = NextRequest(owner);
                asked.Add(image.SelectionRequestTarget);
                ServeBytes(owner, image, TestImages.Png);
            });

            await served.WaitAsync(Bound);
            var read = await second.WaitAsync(Bound);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(read, Is.EqualTo(TestImages.Png));
                Assert.That(asked, Is.EqualTo([png]));
            }
        });
    }

    // one field of a read on another thread, while the test serves it
    private static Task<T> ReadOffThread<T>(XorgClipboardSync reader, Func<ClipboardRead, T> field) => Task.Run(() => field(reader.ReadAll()));

    // the requestor took the last chunk, so the owner may send the next
    private static void AwaitDeleted(nint display, nint window, nint property)
    {
        while (true)
        {
            _ = NativeMethods.XNextEvent(display, out var ev);
            if (ev.Type == NativeMethods.PropertyNotify && ev.EventWindow == window && ev.PropertyNotifyAtom == property
                && ev.PropertyNotifyState == NativeMethods.PropertyDelete)
                return;
        }
    }

    // an owner that never answers for the password hint leaves the copy unknown, never "not concealed"
    [Test]
    public async Task ReadAll_HintSilentOwner_IsUnreadable()
    {
        await WithForeignOwner(async owner =>
        {
            using var reader = new XorgClipboardSync();
            var read = Task.Run(reader.ReadAll);
            var answered = Task.Run(() =>
            {
                var hint = NativeMethods.XInternAtom(owner, "x-kde-passwordManagerHint", false);
                ServeTargets(owner, NextRequest(owner), [hint]);
            });

            await answered.WaitAsync(Bound);
            Assert.That(async () => await read.WaitAsync(Bound), Throws.TypeOf<ClipboardUnreadableException>());
        });
    }

    // a raw client owning CLIPBOARD, for the test to answer by hand
    private static async Task WithForeignOwner(Func<nint, Task> test)
    {
        var owner = NativeMethods.XOpenDisplay(null);
        try
        {
            var window = NativeMethods.XCreateSimpleWindow(owner, NativeMethods.XDefaultRootWindow(owner), 0, 0, 1, 1, 0, nint.Zero, nint.Zero);
            var clipboard = NativeMethods.XInternAtom(owner, "CLIPBOARD", false);
            _ = NativeMethods.XSetSelectionOwner(owner, clipboard, window, NativeMethods.CurrentTime);
            Assert.That(NativeMethods.XGetSelectionOwner(owner, clipboard), Is.EqualTo(window));
            await test(owner);
        }
        finally
        {
            _ = NativeMethods.XCloseDisplay(owner);
        }
    }

    // the next selection request, past any other event
    private static XEvent NextRequest(nint display)
    {
        while (true)
        {
            _ = NativeMethods.XNextEvent(display, out var ev);
            if (ev.Type == NativeMethods.SelectionRequest) return ev;
        }
    }

    private static void ServeTargets(nint display, XEvent request, nint[] listed)
    {
        nint[] atoms = [NativeMethods.XInternAtom(display, "TARGETS", false), .. listed];
        _ = NativeMethods.XChangeProperty(display, request.SelectionRequestRequestor, request.SelectionRequestProperty, NativeMethods.XA_ATOM, 32,
            NativeMethods.PropModeReplace, atoms, atoms.Length);
        Notify(display, request, request.SelectionRequestTarget, request.SelectionRequestProperty);
    }

    private static void ServeBytes(nint display, XEvent request, byte[] data)
    {
        ChangeProperty(display, request, data);
        Notify(display, request, request.SelectionRequestTarget, request.SelectionRequestProperty);
    }

    private static void ChangeProperty(nint display, XEvent request, byte[] data)
    {
        _ = NativeMethods.XChangeProperty(display, request.SelectionRequestRequestor, request.SelectionRequestProperty, request.SelectionRequestTarget, 8,
            NativeMethods.PropModeReplace, data, data.Length);
        _ = NativeMethods.XFlush(display);
    }

    private static void StartIncr(nint display, XEvent request, int size)
    {
        _ = NativeMethods.XSelectInput(display, request.SelectionRequestRequestor, NativeMethods.PropertyChangeMask);
        _ = NativeMethods.XChangeProperty(display, request.SelectionRequestRequestor, request.SelectionRequestProperty,
            NativeMethods.XInternAtom(display, "INCR", false), 32, NativeMethods.PropModeReplace, [size], 1);
        Notify(display, request, request.SelectionRequestTarget, request.SelectionRequestProperty);
    }

    // by INCR, each chunk after the requestor took the last, delayMs apart
    private static void ServeIncr(nint display, XEvent request, byte[][] chunks, int delayMs)
    {
        StartIncr(display, request, chunks.Sum(c => c.Length));
        foreach (var chunk in chunks.Append([]))
        {
            AwaitDeleted(display, request.SelectionRequestRequestor, request.SelectionRequestProperty);
            Thread.Sleep(delayMs);
            ChangeProperty(display, request, chunk);
        }
    }

    private static void Notify(nint display, XEvent request, nint target, nint property)
    {
        var notify = default(XEvent);
        notify.Type = NativeMethods.SelectionNotify;
        notify.SendEvent = 1;
        notify.EventDisplay = display;
        notify.SelectionNotifyRequestor = request.SelectionRequestRequestor;
        notify.SelectionNotifySelection = request.SelectionRequestSelection;
        notify.SelectionNotifyTarget = target;
        notify.SelectionNotifyProperty = property;
        notify.SelectionNotifyTime = request.SelectionRequestTime;
        _ = NativeMethods.XSendEvent(display, request.SelectionRequestRequestor, false, nint.Zero, ref notify);
        _ = NativeMethods.XFlush(display);
    }

    // -- xclip helpers (raw bytes in/out) --

    // -- files, as Linux file managers put them on the clipboard --

    [Test]
    public void FileWrite_OffersTheFileTypesAlone_AndServesEach()
    {
        using var owner = new XorgClipboardSync();
        Assert.That(owner.WriteFiles(["/tmp/hydra/My File.txt", "/tmp/hydra/dir"], cut: true), Is.True);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Targets(), Is.EquivalentTo((string[])["TARGETS", .. FileClipboard.Offered]), "no text, so a paste into a text field takes nothing");
            Assert.That(XclipRead(FileClipboard.Gnome), Is.EqualTo("cut\nfile:///tmp/hydra/My%20File.txt\nfile:///tmp/hydra/dir"u8.ToArray()));
            Assert.That(XclipRead(FileClipboard.UriList), Is.EqualTo("file:///tmp/hydra/My%20File.txt\r\nfile:///tmp/hydra/dir\r\n"u8.ToArray()));
            Assert.That(XclipRead(FileClipboard.KdeCut), Is.EqualTo("1"u8.ToArray()));
            Assert.That(XclipRead("UTF8_STRING"), Is.Empty);
        }
    }

    // a file manager pasting Hydra's files fetches a type it pastes from; the target list and KDE's cut marker are no paste
    [Test]
    public void FileWrite_CountsEachPasteOfItsFiles()
    {
        using var owner = new XorgClipboardSync();
        owner.WriteFiles(["/tmp/a"], cut: true);
        var before = owner.FileFetches();

        _ = Targets();
        _ = XclipRead(FileClipboard.KdeCut);
        _ = XclipRead(FileClipboard.Gnome);
        _ = XclipRead(FileClipboard.UriList);

        Assert.That(owner.FileFetches(), Is.EqualTo(before + 2));
    }

    [Test]
    public void FileWrite_IsHydrasOwn_AndReadsAsFiles()
    {
        using var owner = new XorgClipboardSync();
        var before = owner.ChangeCount()!.Value;

        owner.WriteFiles(["/tmp/a"], cut: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(owner.ChangeCount(), Is.GreaterThan(before));
            Assert.That(owner.WroteAt(), Is.EqualTo(owner.ChangeCount()));
            Assert.That(owner.ReadAll(), Is.EqualTo(ClipboardRead.Files));
            Assert.That(owner.HasFileClipboard(), Is.True, "a peer's clipboard never lands over it");
            Assert.That(owner.ReadFiles(), Is.Null, "Hydra's own write is no copy of the user's");
        }
    }

    [Test]
    public void FileWrite_ThenATextWrite_ServesTheTextAlone()
    {
        using var owner = new XorgClipboardSync();
        owner.WriteFiles(["/tmp/a"], cut: false);

        owner.SetClipboard(new ClipboardSnapshot("written", null, null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Targets(), Does.Not.Contain(FileClipboard.Gnome));
            Assert.That(owner.HasFileClipboard(), Is.False);
            Assert.That(XclipRead("UTF8_STRING"), Is.EqualTo("written"u8.ToArray()));
        }
    }

    [Test]
    public void FileWrite_TakenByAnotherClient_IsForgotten()
    {
        using var owner = new XorgClipboardSync();
        owner.WriteFiles(["/tmp/a"], cut: false);

        XclipWrite("UTF8_STRING", "theirs"u8.ToArray());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(LosesOwnership(owner), Is.True);
            Assert.That(owner.HasFileClipboard(), Is.False);
            Assert.That(owner.ReadAll().Text, Is.EqualTo("theirs"));
        }
    }

    [TestCase("copy", false)]
    [TestCase("cut", true)]
    public void AGnomeFileCopy_ReadsAsFiles(string verb, bool cut)
    {
        XclipWrite(FileClipboard.Gnome, Encoding.UTF8.GetBytes($"{verb}\nfile:///home/u/a.txt\nfile:///home/u/caf%C3%A9"));

        using var reader = new XorgClipboardSync();
        var files = reader.ReadFiles()!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reader.ReadAll(), Is.EqualTo(ClipboardRead.Files));
            Assert.That(reader.HasFileClipboard(), Is.True);
            Assert.That(files.Paths, Is.EqualTo(["/home/u/a.txt", "/home/u/café"]));
            Assert.That(files.Cut, Is.EqualTo(cut));
        }
    }

    [Test]
    public void AUriListOfFiles_ReadsAsFiles()
    {
        XclipWrite(FileClipboard.UriList, "file:///home/u/a.txt\r\n"u8.ToArray());

        using var reader = new XorgClipboardSync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reader.ReadAll(), Is.EqualTo(ClipboardRead.Files));
            Assert.That(reader.ReadFiles()!.Paths, Is.EqualTo(["/home/u/a.txt"]));
        }
    }

    [Test]
    public void ACopiedLink_IsNoFiles()
    {
        XclipWrite(FileClipboard.UriList, "https://example.com/\r\n"u8.ToArray());

        using var reader = new XorgClipboardSync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reader.ReadAll().HasFiles, Is.False);
            Assert.That(reader.HasFileClipboard(), Is.False);
            Assert.That(reader.ReadFiles(), Is.Null);
        }
    }

    // Nautilus 3.30 to 42 copied files as text alone
    [Test]
    public void AnOldNautilusCopy_ReadsAsFiles()
    {
        XclipWrite("UTF8_STRING", "x-special/nautilus-clipboard\ncopy\nfile:///home/u/a.txt\n"u8.ToArray());

        using var reader = new XorgClipboardSync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reader.ReadAll(), Is.EqualTo(ClipboardRead.Files));
            Assert.That(reader.HasFileClipboard(), Is.True);
            Assert.That(reader.ReadFiles(), Is.EqualTo(new CopiedFiles(["/home/u/a.txt"], false)).Using(SameFiles.Comparer));
        }
    }

    [Test]
    public void ReadFiles_OfText_IsNone()
    {
        XclipWrite("UTF8_STRING", "copied"u8.ToArray());

        using var reader = new XorgClipboardSync();

        Assert.That(reader.ReadFiles(), Is.Null);
    }

    // -- offers, as Hydra borrows the clipboard and puts it back --

    [Test]
    public void TakeOffer_OfAnotherOwner_ReadsEveryContentTarget()
    {
        using var owner = new XorgClipboardSync();
        using var reader = new XorgClipboardSync();
        owner.SetClipboard(new ClipboardSnapshot("plain", null, null, Html: "<b>rich</b>"));
        XclipRead("TARGETS"); // barrier, as in RoundTrip_HtmlAndText_BetweenInstances

        var offer = reader.TakeOffer().Types;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(offer["UTF8_STRING"], Is.EqualTo("plain"u8.ToArray()));
            Assert.That(offer["text/html"], Is.EqualTo("<b>rich</b>"u8.ToArray()));
            Assert.That(offer.Keys, Has.None.AnyOf("TARGETS", "TIMESTAMP"), "only content");
        }
    }

    [Test]
    public void TakeOffer_OfNoOwner_IsNone()
    {
        var owner = new XorgClipboardSync();
        owner.WriteFiles(["/tmp/a"], cut: false);
        owner.Dispose();
        using var reader = new XorgClipboardSync();

        Assert.That(reader.TakeOffer().Types, Is.Empty);
    }

    [Test]
    public void RestoreOffer_ServesEachTypeAsRead_AsHydrasOwn()
    {
        XclipWrite("image/png", TestImages.Png);
        using var sync = new XorgClipboardSync();
        var offer = sync.TakeOffer();
        sync.WriteFiles(["/tmp/a"], cut: false);

        Assert.That(sync.RestoreOffer(offer), Is.True);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Targets(), Is.EquivalentTo((string[])["TARGETS", .. offer.Types.Keys]));
            Assert.That(XclipRead("image/png"), Is.EqualTo(TestImages.Png));
            Assert.That(sync.CanUseEchoFallback(), Is.True);
            Assert.That(sync.ReadAll(), Is.EqualTo(ClipboardRead.Empty), "Hydra's own write");
            Assert.That(sync.ReadFiles(), Is.Null);
            Assert.That(sync.TakeOffer().Types["image/png"], Is.EqualTo(TestImages.Png), "taken again as it was");
        }
    }

    // a restored type past one property is served by INCR, as any write's
    [Test]
    public void RestoreOffer_PastOneProperty_IsServedByIncr()
    {
        var big = Enumerable.Range(0, 300_000).Select(i => (byte)i).ToArray();
        using var sync = new XorgClipboardSync(maxPropertyBytes: 64 * 1024);

        sync.RestoreOffer(ClipboardOffer.Of([new("application/x-custom", big)]));

        Assert.That(XclipRead("application/x-custom"), Is.EqualTo(big));
    }

    // a target its owner refuses is left out, the rest still taken
    [Test]
    public async Task TakeOffer_ATargetTheOwnerRefuses_IsLeftOut()
    {
        await WithForeignOwner(async owner =>
        {
            using var reader = new XorgClipboardSync();
            var taking = Task.Run(reader.TakeOffer);
            await Task.Run(() =>
            {
                ServeTargets(owner, NextRequest(owner),
                    [NativeMethods.XInternAtom(owner, "image/png", false), NativeMethods.XInternAtom(owner, "UTF8_STRING", false)]);
                ServeBytes(owner, NextRequest(owner), "kept"u8.ToArray());
                var image = NextRequest(owner);
                Notify(owner, image, image.SelectionRequestTarget, nint.Zero);
            }).WaitAsync(Bound);

            var offer = (await taking.WaitAsync(Bound)).Types;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(offer.Keys, Is.EqualTo(["UTF8_STRING"]), "text asked for first");
                Assert.That(offer["UTF8_STRING"], Is.EqualTo("kept"u8.ToArray()));
            }
        });
    }

    // the text a sync reads unanswered: the offer is unknown, never put back without it
    [Test]
    public async Task TakeOffer_TextTheOwnerNeverAnswers_IsUnreadable()
    {
        await WithForeignOwner(async owner =>
        {
            using var reader = new XorgClipboardSync();
            var taking = Task.Run(reader.TakeOffer);
            await Task.Run(() =>
            {
                ServeTargets(owner, NextRequest(owner), [NativeMethods.XInternAtom(owner, "UTF8_STRING", false)]);
                NextRequest(owner);
            }).WaitAsync(Bound);

            Assert.That(async () => await taking.WaitAsync(Bound), Throws.TypeOf<ClipboardUnreadableException>());
        });
    }

    [Test]
    public void RestoreOffer_OfNothing_Clears()
    {
        XclipWrite("UTF8_STRING", "the borrow's"u8.ToArray());
        using var sync = new XorgClipboardSync();

        Assert.That(sync.RestoreOffer(ClipboardOffer.None), Is.True);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sync.CanUseEchoFallback(), Is.True);
            Assert.That(XclipRead("UTF8_STRING"), Is.EqualTo(Encoding.UTF8.GetBytes(ClipboardSnapshot.PlaceholderText)));
        }
    }

    [Test]
    public void RestoreOffer_ThenATextWrite_ServesTheTextAlone()
    {
        using var sync = new XorgClipboardSync();
        sync.RestoreOffer(ClipboardOffer.Of([new("application/x-custom", "x"u8.ToArray())]));

        sync.SetClipboard(new ClipboardSnapshot("plain", null, null));

        Assert.That(Targets(), Does.Not.Contain("application/x-custom"));
    }

    [Test]
    public void RestoreOffer_TakenByAnotherOwner_IsNoLongerHydras()
    {
        using var sync = new XorgClipboardSync();
        sync.RestoreOffer(ClipboardOffer.Of([new("application/x-custom", "x"u8.ToArray())]));

        XclipWrite("UTF8_STRING", "copied"u8.ToArray());

        Assert.That(LosesOwnership(sync), Is.True);
    }

    // ten thousand paths run far past one property, so they cross by INCR both ways
    [Test]
    public void RoundTrip_TenThousandFiles_ByIncr_BetweenInstances()
    {
        var paths = Enumerable.Range(0, 10_000).Select(i => $"/home/u/photos/IMG {i:D5} é.jpg").ToList();
        using var owner = new XorgClipboardSync(maxPropertyBytes: 64 * 1024);
        using var reader = new XorgClipboardSync();
        owner.WriteFiles(paths, cut: true);
        XclipRead("TARGETS"); // barrier, as in RoundTrip_HtmlAndText_BetweenInstances

        var files = reader.ReadFiles()!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(FileClipboard.GnomeBytes(paths, cut: true), Has.Length.GreaterThan(64 * 1024 * 4), "well past one property");
            Assert.That(files.Paths, Is.EqualTo(paths));
            Assert.That(files.Cut, Is.True);
            Assert.That(reader.ReadAll(), Is.EqualTo(ClipboardRead.Files));
        }
    }

    private static byte[] XclipRead(string target, string selection = "clipboard")
    {
        using var p = Process.Start(new ProcessStartInfo("xclip", $"-selection {selection} -o -t {target}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        using var ms = new MemoryStream();
        p.StandardOutput.BaseStream.CopyTo(ms);
        p.WaitForExit(5000);
        return ms.ToArray();
    }

    private static void XclipWrite(string target, byte[] data, string selection = "clipboard")
    {
        using var p = Process.Start(new ProcessStartInfo("xclip", $"-selection {selection} -i -t {target}")
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
        })!;
        p.StandardInput.BaseStream.Write(data);
        p.StandardInput.BaseStream.Close();
        p.WaitForExit(5000);
    }

    private sealed record TakenProperty(nint Type, int Format, byte[] Data);
}
