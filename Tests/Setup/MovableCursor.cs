using Hydra.Platform;
using Hydra.Screen;

namespace Tests.Setup;

public sealed class MovableCursor : ICursor
{
    public ScreenPoint? Position { get; set; }

    public ValueTask HideCursor() => ValueTask.CompletedTask;
    public ValueTask ShowCursor() => ValueTask.CompletedTask;
    public ScreenPoint? GetCursorPosition() => Position;
}
