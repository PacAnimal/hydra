using Cathedral.Utils;
using Microsoft.Win32.SafeHandles;

namespace Hydra.FileTransfer;

// what a transfer sends from the paths selected: folders and regular files, walked by directory handle without following
// a link, so a link (to a file, a folder, out of the selection or round in a cycle) is never read, and a FIFO, socket or
// device node never opened. whatever it passes over it names to onSkipped, with why
internal static class SourceTree
{
    // a folder that cannot be listed throws, failing the transfer rather than sending part of it
    public static IEnumerable<SourceEntry> Walk(IEnumerable<string> paths, Action<string, string>? onSkipped = null)
    {
        // two items selected under one name (a/report.pdf, b/report.pdf) would land on one another: the later is numbered
        var sent = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var name = Path.GetFileName(full);
            if (name.Length == 0 || Path.GetDirectoryName(full) is not { } parent)
            {
                onSkipped?.Invoke(path, "a filesystem root");
                continue;
            }
            if (!Directory.Exists(parent))
            {
                onSkipped?.Invoke(path, Gone);
                continue;
            }

            var entryName = name;
            for (var n = 1; !sent.Add(entryName); n++)
                entryName = FileUtils.Numbered(name, n);

            using var dir = FileSystemUtils.OpenDirectory(parent);
            foreach (var entry in Visit(dir, name, full, FileSystemUtils.StatAt(dir, name), entryName, onSkipped))
                yield return entry;
        }
    }

    private const string Gone = "gone";

    private static IEnumerable<SourceEntry> Visit(SafeFileHandle dir, string name, string path, PathStatus status, string entryName,
        Action<string, string>? onSkipped)
    {
        if (status.IsRegularFile)
        {
            yield return new SourceEntry(dir, name, path, entryName, status);
            yield break;
        }
        if (!status.IsDirectory)
        {
            onSkipped?.Invoke(entryName, !status.Exists ? Gone : status.IsSymlink ? "a link" : "not a regular file");
            yield break;
        }

        yield return new SourceEntry(dir, name, path, entryName + "/", status);
        using var sub = FileSystemUtils.OpenDirectoryBeneath(dir, name);
        foreach (var (childName, childStatus) in FileSystemUtils.EnumerateWithoutFollowing(sub).OrderBy(c => c.Name, StringComparer.Ordinal).ToList())
            foreach (var entry in Visit(sub, childName, Path.Combine(path, childName), childStatus ?? FileSystemUtils.StatAt(sub, childName),
                         $"{entryName}/{childName}", onSkipped))
                yield return entry;
    }
}

// a folder (EntryName ending in /) or a regular file, Name in Dir, which stays open only until the walk moves on; Path is
// where it is
internal sealed record SourceEntry(SafeFileHandle Dir, string Name, string Path, string EntryName, PathStatus Status)
{
    // permission bits a receiver may give the file: set-id and sticky bits never cross
    private const uint PermissionMask = 0x1FF; // 0777

    public bool IsDirectory => Status.IsDirectory;

    public UnixFileMode? Mode => Status.PermissionBits is { } bits ? (UnixFileMode)(bits & PermissionMask) : null;

    // on Unix never blocks on a FIFO swapped in since the walk read it, never follows a link, and refuses what is no longer
    // a regular file. Windows has no FIFOs, and opening a reparse point as itself would read a cloud or dedup file's stub
    public FileStream OpenRead()
    {
        if (OperatingSystem.IsWindows())
            return new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.Asynchronous);

        var handle = FileSystemUtils.OpenAt(Dir, Name, FileMode.Open, FileAccess.Read, nonBlocking: true);
        try
        {
            if (FileSystemUtils.StatHandle(handle).IsRegularFile) return new FileStream(handle, FileAccess.Read, bufferSize: 1);
            throw new IOException($"{Name} is no longer a regular file");
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }
}
