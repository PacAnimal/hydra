using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using Cathedral.Utils;

namespace Hydra.FileTransfer;

public static class TarGzStreamer
{
    // Keep each queued/encrypted SignalR invocation small enough that bulk transfer cannot monopolize the
    // same ordered connection used by keyboard and mouse input. FileTransferService awaits each send.
    public static readonly int ChunkSize = 256 * 1024;
    public const int ProgressBufferSize = 256 * 1024; // shared by sender (ByteCountingStream) and receiver (ExtractFileEntry)
    private const int EndOfArchiveBytes = 2 * 512; // two zero records

    // total uncompressed bytes of every regular file a transfer of paths sends
    public static long ComputeTotalBytes(List<string> paths) =>
        SourceTree.Walk(paths).Where(e => !e.IsDirectory).Sum(e => e.Status.Size);

    // creates a tar.gz stream from paths, calls onChunk for each bounded chunk of compressed output.
    // onChunk receives (compressedData, sequenceNumber, uncompressedBytesWrittenSoFar); compressedData is reused for the
    // next chunk, so onChunk is done with it once its task completes.
    // returns SHA-256 hash of all compressed bytes (same data the receiver will hash). what is not sent (a link, a FIFO,
    // a file gone or unreadable) is named to onSkipped with why.
    public static async Task<byte[]> Compress(List<string> paths, Func<ReadOnlyMemory<byte>, int, long, ValueTask> onChunk, Action<string> onFileStart,
        CancellationToken cancel, Action<string, string>? onSkipped = null)
    {
        var progress = new StreamProgress();
        await using var chunker = new ChunkingWriteStream(ChunkSize, data => onChunk(data, progress.Sequence++, progress.UncompressedWritten));

        await using (var gzip = new GZipStream(chunker, CompressionLevel.Optimal, leaveOpen: true))
        {
            // ByteCountingStream sits between TarWriter and GZipStream; pre-increments the counter
            // before each write so onChunk (which fires inside gzip.WriteAsync) reads current bytes.
            await using var counter = new ByteCountingStream(gzip, n => progress.UncompressedWritten = n);
            await using var tar = new TarWriter(counter, TarEntryFormat.Gnu, leaveOpen: true);
            var empty = true;
            foreach (var entry in SourceTree.Walk(paths, onSkipped))
            {
                cancel.ThrowIfCancellationRequested();
                if (entry.IsDirectory)
                    await tar.WriteEntryAsync(new GnuTarEntry(TarEntryType.Directory, entry.EntryName), cancel);
                else
                {
                    onFileStart(entry.Name);
                    if (!await AddFile(tar, entry, onSkipped, cancel)) continue;
                }
                empty = false;
            }
            // TarWriter ends only an archive it wrote entries to, and a reader takes one with no end as truncated
            if (empty) await counter.WriteAsync(new byte[EndOfArchiveBytes], cancel);
            // dispose tar first to flush trailing blocks into gzip
        }
        // gzip is now disposed — all compressed bytes have been written to chunker

        // flush any remaining partial chunk
        await chunker.FlushFinal();

        return chunker.GetHashAndReset();
    }

    // shared by the chunker and the byte counter, which run inside each other's writes
    private sealed class StreamProgress
    {
        public int Sequence { get; set; }
        public long UncompressedWritten { get; set; }
    }

    // owns the file's stream, so a write that throws (a cancelled transfer, most commonly) cannot leak it: TarWriter's own
    // string-path overload disposes its stream only after a write that returned, and a leaked handle blocks deleting the
    // file on Windows. false when the file could not be opened, and so was skipped
    private static async Task<bool> AddFile(TarWriter tar, SourceEntry file, Action<string, string>? onSkipped, CancellationToken cancel)
    {
        FileStream stream;
        try { stream = file.OpenRead(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            onSkipped?.Invoke(file.EntryName, e.Message);
            return false;
        }
        await using (stream)
        {
            var entry = new GnuTarEntry(TarEntryType.RegularFile, file.EntryName)
            {
                DataStream = stream,
                ModificationTime = new DateTimeOffset(file.Status.LastWriteTimeUtc, TimeSpan.Zero),
            };
            if (file.Mode is { } mode) entry.Mode = mode;
            await tar.WriteEntryAsync(entry, cancel);
        }
        return true;
    }

    // write-only stream that buffers incoming bytes into ProgressBufferSize chunks and reports the
    // running total via onCount before flushing each chunk to inner. pre-reporting ensures the count
    // is current if gzip triggers onChunk inside the inner WriteAsync call.
    internal sealed class ByteCountingStream(Stream inner, Action<long> onCount) : Stream
    {
        private long _total;
        private readonly BufferPool _buf = BufferPool.Create(ProgressBufferSize);
        private int _pos;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            var src = buffer.AsSpan(offset, count);
            while (src.Length > 0)
            {
                var toCopy = Math.Min(_buf.Length - _pos, src.Length);
                src[..toCopy].CopyTo(_buf.AsSpan()[_pos..]);
                _pos += toCopy;
                src = src[toCopy..];
                if (_pos == _buf.Length) FlushBuffer();
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var src = buffer;
            while (src.Length > 0)
            {
                var toCopy = Math.Min(_buf.Length - _pos, src.Length);
                src[..toCopy].CopyTo(_buf.Slice(_pos));
                _pos += toCopy;
                src = src[toCopy..];
                if (_pos == _buf.Length) await FlushBufferAsync(cancellationToken);
            }
        }

        private void FlushBuffer()
        {
            if (_pos == 0) return;
            _total += _pos;
            onCount(_total);
            inner.Write(_buf.SliceReadOnlySpan(0, _pos));
            _pos = 0;
        }

        private async ValueTask FlushBufferAsync(CancellationToken cancel)
        {
            if (_pos == 0) return;
            _total += _pos;
            onCount(_total);
            await inner.WriteAsync(_buf.SliceReadOnlyMemory(0, _pos), cancel);
            _pos = 0;
        }

        public override void Flush() { FlushBuffer(); inner.Flush(); }
        public override async Task FlushAsync(CancellationToken cancellationToken) { await FlushBufferAsync(cancellationToken); await inner.FlushAsync(cancellationToken); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                FlushBuffer();
                inner.Dispose();
                _buf.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await FlushBufferAsync(CancellationToken.None);
            await inner.DisposeAsync();
            await base.DisposeAsync();
        }
    }

    // write-only stream that accumulates bytes and fires a callback for each full chunk, hashing what it hands out; every
    // chunk is the one buffer, refilled once the callback's task completes
    internal sealed class ChunkingWriteStream(int chunkSize, Func<ReadOnlyMemory<byte>, ValueTask> onChunk) : Stream
    {
        private readonly IncrementalHash _sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly BufferPool _buffer = BufferPool.Create(chunkSize);
        private int _pos;

        // SHA-256 of every chunk handed to onChunk so far
        public byte[] GetHashAndReset() => _sha.GetHashAndReset();

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            WriteMemory(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            WriteMemory(buffer);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteMemory(buffer.AsMemory(offset, count)).AsTask();

        private async ValueTask WriteMemory(ReadOnlyMemory<byte> buffer)
        {
            var remaining = buffer.Length;
            var srcOffset = 0;
            while (remaining > 0)
            {
                var canFit = chunkSize - _pos;
                var toCopy = Math.Min(canFit, remaining);
                buffer.Slice(srcOffset, toCopy).CopyTo(_buffer.Slice(_pos));
                _pos += toCopy;
                srcOffset += toCopy;
                remaining -= toCopy;
                if (_pos == chunkSize)
                    await FlushChunk();
            }
        }

        // flush any remaining bytes as a final (possibly partial) chunk
        public async Task FlushFinal()
        {
            if (_pos > 0) await FlushChunk();
        }

        private async Task FlushChunk()
        {
            var chunk = _buffer.Slice(0, _pos);
            _pos = 0;
            _sha.AppendData(chunk.Span);
            await onChunk(chunk);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _sha.Dispose();
                _buffer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
