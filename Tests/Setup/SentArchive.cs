using System.Formats.Tar;
using System.IO.Compression;
using Hydra.FileTransfer;

namespace Tests.Setup;

// what TarGzStreamer.Compress sends for some paths: its chunks (copied, since the streamer may reuse its buffer), its hash
// and what it skipped
public sealed record SentArchive(List<byte[]> Chunks, byte[] Hash)
{
    public List<string> Skipped { get; } = [];

    public static async Task<SentArchive> Of(List<string> paths, Action<string>? onFileStart = null)
    {
        var chunks = new List<byte[]>();
        var skipped = new List<string>();
        var hash = await TarGzStreamer.Compress(paths, (data, _, _) =>
        {
            chunks.Add(data.ToArray());
            return ValueTask.CompletedTask;
        }, onFileStart ?? (_ => { }), CancellationToken.None, (entry, _) => skipped.Add(entry)).WaitAsync(TestBound.Bound);
        var sent = new SentArchive(chunks, hash);
        sent.Skipped.AddRange(skipped);
        return sent;
    }

    // every entry's name, in archive order
    public Task<List<string>> EntryNames() => EntryNamesOf(Chunks);

    public static async Task<List<string>> EntryNamesOf(IEnumerable<byte[]> chunks) => [.. (await EntriesOf(chunks)).Select(e => e.Name)];

    // every entry's header, its data left unread
    public Task<List<TarEntry>> Entries() => EntriesOf(Chunks);

    private static async Task<List<TarEntry>> EntriesOf(IEnumerable<byte[]> chunks)
    {
        var entries = new List<TarEntry>();
        await using var gzip = new GZipStream(new MemoryStream([.. chunks.SelectMany(c => c)]), CompressionMode.Decompress);
        using var tar = new TarReader(gzip);
        while (await tar.GetNextEntryAsync() is { } entry)
            entries.Add(entry);
        return entries;
    }

    // the archive fed whole to an extractor into dir, which is returned completed for the caller to dispose
    public async Task<TarGzExtractor> ExtractTo(string dir)
    {
        var extractor = new TarGzExtractor(dir, _ => { }, CancellationToken.None);
        try
        {
            foreach (var chunk in Chunks)
                await extractor.WriteChunk(chunk);
            await extractor.Complete().AsTask().WaitAsync(TestBound.Bound);
            return extractor;
        }
        catch
        {
            extractor.Dispose();
            throw;
        }
    }
}
