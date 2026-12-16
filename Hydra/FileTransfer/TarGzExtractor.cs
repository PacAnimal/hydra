using System.Formats.Tar;
using System.IO.Compression;
using System.IO.Pipelines;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Cathedral.Utils;
using Microsoft.Win32.SafeHandles;

namespace Hydra.FileTransfer;

// receives tar.gz chunks via WriteChunk, extracts to a temp directory on the fly.
// call Complete after the last chunk to flush and finish extraction.
public sealed class TarGzExtractor : IDisposable
{
    private const int ExtractTaskDisposalWaitMs = 2000; // how long to wait for extract loop to exit before disposing _sha

    private readonly ArchiveNames _names;
    private readonly Action<string> _onFileStart;
    // a chunk in a piece or two: at a pipe's default 4 KiB a chunk is dozens of pooled arrays, more than a small machine's pool keeps
    internal static readonly PipeOptions Buffering = new(minimumSegmentSize: TarGzStreamer.ChunkSize);

    private readonly Pipe _pipe;
    private readonly Task _extractTask;
    private readonly IncrementalHash _sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private long _bytesReceived;
    private long _bytesExtracted;
    private volatile byte[]? _cachedHash;
    private readonly Toggle _disposed = new();

    public long BytesReceived => Interlocked.Read(ref _bytesReceived);

    // uncompressed bytes written to disk — use this for progress display
    public long BytesExtracted => Interlocked.Read(ref _bytesExtracted);

    public TarGzExtractor(string tempDir, Action<string> onFileStart, CancellationToken cancel) : this(tempDir, onFileStart, Buffering, cancel)
    {
    }

    internal TarGzExtractor(string tempDir, Action<string> onFileStart, PipeOptions buffering, CancellationToken cancel)
    {
        _pipe = new Pipe(buffering);
        _onFileStart = onFileStart;
        Directory.CreateDirectory(tempDir);
        _names = ArchiveNames.ForThisPlatform(tempDir);
        _extractTask = ExtractLoop(cancel);
    }

    // data is copied into the pipe, so the caller may reuse it once this completes
    public async ValueTask WriteChunk(ReadOnlyMemory<byte> data)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_sha) _sha.AppendData(data.Span);
        Interlocked.Add(ref _bytesReceived, data.Length);
        await _pipe.Writer.WriteAsync(data);
    }

    // call after the last chunk; waits for extraction to finish
    public async ValueTask Complete()
    {
        await _pipe.Writer.CompleteAsync();
        await _extractTask;
    }

    // call this only after Complete returns
    public byte[] GetHash()
    {
        if (_cachedHash != null) return _cachedHash;
        lock (_sha)
        {
            if (_cachedHash != null) return _cachedHash;
            var hash = _sha.GetHashAndReset();
            _cachedHash = hash;
            return hash;
        }
    }

    private async Task ExtractLoop(CancellationToken cancel)
    {
        try
        {
            await using var gzip = new GZipStream(_pipe.Reader.AsStream(), CompressionMode.Decompress);
            using var tar = new TarReader(gzip, leaveOpen: false);
            using var buf = BufferPool.Create(TarGzStreamer.ProgressBufferSize);

            TarEntry? entry;
            while ((entry = await tar.GetNextEntryAsync(copyData: false, cancel)) != null)
            {
                cancel.ThrowIfCancellationRequested();
                if (_names.Resolve(entry.Name) is not { } destPath) continue;

                switch (entry.EntryType)
                {
                    case TarEntryType.Directory:
                        Directory.CreateDirectory(destPath);
                        break;
                    case TarEntryType.RegularFile:
                    case TarEntryType.V7RegularFile:
                        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                        _onFileStart(Path.GetFileName(destPath));
                        await ExtractFileEntry(destPath, entry, buf.AsMemory(), cancel);
                        break;
                    case TarEntryType.SymbolicLink:
                    case TarEntryType.HardLink:
                        break; // skip symlinks and hard links silently
                        // other entry types (device nodes, fifos, etc.) silently skipped
                }
            }
        }
        finally
        {
            await _pipe.Reader.CompleteAsync();
        }
    }

    // streams a tar entry's data to disk, incrementing _bytesExtracted per read so progress is smooth
    private async Task ExtractFileEntry(string destPath, TarEntry entry, Memory<byte> buf, CancellationToken cancel)
    {
        await using var dst = File.Open(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
        if (!OperatingSystem.IsWindows()) GrantExecute(dst.SafeFileHandle, entry.Mode);
        if (entry.DataStream is not { } dataStream) return;
        int read;
        while ((read = await dataStream.ReadAsync(buf, cancel)) > 0)
        {
            await dst.WriteAsync(buf[..read], cancel);
            Interlocked.Add(ref _bytesExtracted, read);
        }
    }

    // a file the sender could execute is executable here too, by whoever the umask lets read it; no other bit crosses
    [UnsupportedOSPlatform("windows")]
    private static void GrantExecute(SafeFileHandle file, UnixFileMode sent)
    {
        const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        var mode = File.GetUnixFileMode(file);
        var readable = (UnixFileMode)((int)(mode & (UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead)) >> 2);
        if ((sent & execute & readable) is var granted && granted != 0)
            File.SetUnixFileMode(file, mode | granted);
    }

    public void Dispose()
    {
        if (!_disposed.TrySet()) return;
        // complete both ends to unblock ExtractLoop, then wait briefly for it to exit before disposing _sha
        try { _pipe.Writer.Complete(); } catch { /* already completed */ }
        try { _pipe.Reader.Complete(); } catch { /* already completed */ }
        try { _extractTask.Wait(TimeSpan.FromMilliseconds(ExtractTaskDisposalWaitMs)); } catch { /* task faulted or timed out — ignore during disposal */ }
        lock (_sha) _sha.Dispose();
    }
}
