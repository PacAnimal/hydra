using System.Runtime.InteropServices;
using Hydra.FileTransfer;
using Hydra.Platform.Linux;
using Microsoft.Extensions.Logging.Abstractions;
using Tests.Setup;

namespace Tests.Platform;

// the transfer panel's X11 dialog against a live X server, through the dialog that drives it: what the window says it
// is, what the user's click and Escape do, and its unmapping and destruction
[TestFixture]
[Category("Linux")]
[NonParallelizable]
public class XorgTransferPanelTests
{
    private static readonly FileTransferInfo OneFile = new(["a.txt"], 4096, IsSender: false);

    private nint _display;
    private StartedTimers _time = null!;
    private LinuxTransferDialog? _dialog;
    private TaskCompletionSource<nint> _painted = null!;
    private TaskCompletionSource<nint> _hidden = null!;
    private TaskCompletionSource _cancelled = null!;

    [OneTimeSetUp]
    public void RequireX11() => X11Required.OrIgnore();

    [SetUp]
    public void SetUp()
    {
        _display = XlibRuntime.OpenDisplayOrThrow("transfer panel tests");
        _time = new StartedTimers();
        _painted = new TaskCompletionSource<nint>(TaskCreationOptions.RunContinuationsAsynchronously);
        _hidden = new TaskCompletionSource<nint>(TaskCreationOptions.RunContinuationsAsynchronously);
        _cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dialog = new LinuxTransferDialog(NullLogger.Instance, dismiss =>
        {
            var panel = XorgTransferPanel.Open(dismiss);
            panel.Painted += window => _painted.TrySetResult(window);
            panel.Hidden += window => _hidden.TrySetResult(window);
            return panel;
        }, _time);
        _dialog.CancelRequested += () => _cancelled.TrySetResult();
    }

    [TearDown]
    public void TearDown()
    {
        _dialog?.Dispose();
        _dialog = null;
        if (_display != nint.Zero) _ = NativeMethods.XCloseDisplay(_display);
        _display = nint.Zero;
    }

    private async Task<nint> Shown()
    {
        _dialog!.ShowTransferring(OneFile);
        return await _painted.Task.WaitAsync(Bound);
    }

    [Test]
    public async Task ItIsAFixedSizeDialog_KeptAbove_OfClassHydra()
    {
        var window = await Shown();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Attributes(window).MapState, Is.EqualTo(NativeMethods.IsViewable));
            Assert.That(Attributes(window).Width, Is.EqualTo(TransferPanelRenderer.Width));
            Assert.That(Text(window, "WM_NAME", NativeMethods.XA_STRING), Is.EqualTo(TransferFormat.WindowTitle));
            Assert.That(Text(window, "WM_CLASS", NativeMethods.XA_STRING), Is.EqualTo("hydra\0Hydra\0"));
            Assert.That(Atom(window, "_NET_WM_WINDOW_TYPE"), Is.EqualTo("_NET_WM_WINDOW_TYPE_DIALOG"));
            Assert.That(Atom(window, "_NET_WM_STATE"), Is.EqualTo("_NET_WM_STATE_ABOVE"));
            Assert.That(Atom(window, "WM_PROTOCOLS"), Is.EqualTo("WM_DELETE_WINDOW"));
            Assert.That(Longs(window, "WM_HINTS", NativeMethods.XA_WM_HINTS), Is.EqualTo(new long[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 }),
                "input false: it never takes the keyboard, as macOS's never does");
        }
    }

    // placed where the pointer is each time it maps, never where it last was
    [Test]
    public async Task EachTransfer_PlacesThePanelAgain()
    {
        var window = await Shown();
        var placed = Attributes(window);
        _dialog!.Close();
        await _hidden.Task.WaitAsync(Bound);
        _ = NativeMethods.XMoveWindow(_display, window, placed.X + 200, placed.Y + 200);
        _ = NativeMethods.XSync(_display, false);
        _painted = new TaskCompletionSource<nint>(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.That(await Shown(), Is.EqualTo(window), "the same window");

        var again = Attributes(window);
        Assert.That((again.X, again.Y), Is.EqualTo((placed.X, placed.Y)));
    }

    [Test]
    public async Task AClickOnCancel_CancelsTheTransfer_AndUnmapsThePanel()
    {
        var window = await Shown();
        var button = TransferPanelRenderer.Button(titleBar: false);
        var at = Attributes(window);

        _ = NativeMethods.XTestFakeMotionEvent(_display, NativeMethods.XDefaultScreen(_display), at.X + (int)(button.X + button.Width / 2),
            at.Y + (int)(button.Y + button.Height / 2), 0);
        _ = NativeMethods.XTestFakeButtonEvent(_display, 1, true, 0);
        _ = NativeMethods.XTestFakeButtonEvent(_display, 1, false, 0);
        _ = NativeMethods.XSync(_display, false);

        await _cancelled.Task.WaitAsync(Bound);
        Assert.That(await _hidden.Task.WaitAsync(Bound), Is.EqualTo(window));
    }

    // it never asks for the keyboard, but a window manager may still hand it over
    [Test]
    public async Task Escape_CancelsTheTransfer_WhenItHasTheKeyboard()
    {
        var window = await Shown();
        _ = NativeMethods.XSetInputFocus(_display, window, 1, 0);
        var escape = NativeMethods.XKeysymToKeycode(_display, NativeMethods.XK_Escape);

        _ = NativeMethods.XTestFakeKeyEvent(_display, escape, true, 0);
        _ = NativeMethods.XTestFakeKeyEvent(_display, escape, false, 0);
        _ = NativeMethods.XSync(_display, false);

        await _cancelled.Task.WaitAsync(Bound);
    }

    // done: unmapped once its time is up, the same window kept for the next transfer; gone once disposed
    [Test]
    public async Task ACompletedTransfer_IsUnmapped_AndTheWindowDestroyedOnDispose()
    {
        var window = await Shown();
        _dialog!.ShowCompleted();
        await _time.Started.Next("the close");
        _time.Advance(TransferPanelModel.CompletedFor);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _hidden.Task.WaitAsync(Bound), Is.EqualTo(window));
            Assert.That(Attributes(window).MapState, Is.Not.EqualTo(NativeMethods.IsViewable));
        }

        _dialog.Dispose();
        Assert.That(Exists(window), Is.False);
    }

    private XWindowAttributes Attributes(nint window)
    {
        XWindowAttributes attributes = default;
        Assert.That(XErrors.Succeeds(_display, () => _ = NativeMethods.XGetWindowAttributes(_display, window, out attributes)), Is.True);
        return attributes;
    }

    private bool Exists(nint window) =>
        XErrors.Succeeds(_display, () => _ = NativeMethods.XGetWindowAttributes(_display, window, out _));

    private string? Text(nint window, string property, nint type)
    {
        var data = Property(window, property, type, out var count);
        if (data == nint.Zero) return null;
        var bytes = new byte[count];
        Marshal.Copy(data, bytes, 0, count);
        var text = System.Text.Encoding.Latin1.GetString(bytes);
        _ = NativeMethods.XFree(data);
        return text;
    }

    private long[] Longs(nint window, string property, nint type)
    {
        var data = Property(window, property, type, out var count);
        if (data == nint.Zero) return [];
        var values = Enumerable.Range(0, count).Select(i => Marshal.ReadInt64(data, i * 8)).ToArray();
        _ = NativeMethods.XFree(data);
        return values;
    }

    // the first atom of an atom list property, by name
    private string? Atom(nint window, string property)
    {
        var data = Property(window, property, NativeMethods.XA_ATOM, out var count);
        if (data == nint.Zero) return null;
        var atom = count > 0 ? Marshal.ReadIntPtr(data) : nint.Zero;
        _ = NativeMethods.XFree(data);
        if (atom == nint.Zero) return null;
        var name = NativeMethods.XGetAtomName(_display, atom);
        var text = Marshal.PtrToStringUTF8(name);
        _ = NativeMethods.XFree(name);
        return text;
    }

    private nint Property(nint window, string property, nint type, out int count)
    {
        var atom = NativeMethods.XInternAtom(_display, property, false);
        count = 0;
        if (NativeMethods.XGetWindowProperty(_display, window, atom, 0, 1024, false, type, out _, out _, out var items, out _, out var data) != 0) return nint.Zero;
        count = (int)items;
        return data;
    }
}
