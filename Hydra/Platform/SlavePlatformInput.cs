using Hydra.Keyboard;
using Hydra.Mouse;
using Hydra.Screen;

namespace Hydra.Platform;

// no-op IPlatformInput for slave — delegates cursor ops to the output handler
internal sealed class SlavePlatformInput(ICursor cursor) : IPlatformInput
{
    public bool IsOnVirtualScreen { get; set; }

    public ValueTask HideCursor() => cursor.HideCursor();
    public ValueTask ShowCursor() => cursor.ShowCursor();
    public void WarpCursor(int x, int y) => cursor.WarpCursor(x, y);
    public ScreenPoint? GetCursorPosition() => cursor.GetCursorPosition();
    // the hider's once-a-second check reads it: macOS shows the cursor again after the lock screen, and nothing says so
    public bool CursorIsVisible => cursor.CursorIsVisible;

    public Task StartEventTap(Action<double, double> onMouseMove, Action<double, double>? onMouseDelta,
        Action<KeyEvent> onKeyEvent, Action<MouseButtonEvent> onMouseButton, Action<MouseScrollEvent> onMouseScroll,
        Action? onLocalActivity = null)
        => Task.CompletedTask;
    public void StopEventTap() { }
    public bool RecentresItself => false;
    public bool AnyMouseButtonHeld() => false;
    public event Action? CaptureFailed { add { } remove { } }
    public event Action? KeyboardCapturedLate { add { } remove { } }
    public event Action<ScreenPoint?>? InjectedInput { add { } remove { } }
    public bool SeesSwallowed(MouseButton button) => false;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
