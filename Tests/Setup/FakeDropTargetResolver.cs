using Hydra.FileTransfer;

namespace Tests.Setup;

public sealed class FakeDropTargetResolver(string directory) : IDropTargetResolver
{
    // each received tree's folder, as it was when moved out of
    public List<ReceivedFolder> Moved { get; } = [];

    public string GetPasteDirectory() => directory;

    public void MoveToDestination(string tempDir, string destDir)
    {
        Moved.Add(new ReceivedFolder(tempDir, UnixMode.Of(tempDir)));
        FileUtils.MoveTo(tempDir, destDir);
    }
}

public sealed record ReceivedFolder(string Path, UnixFileMode Mode);
