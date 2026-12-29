using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Tests.Setup;

namespace Tests.FileTransfer;

// what a sent tree looks like once received
[TestFixture]
public class TransferRoundTripTests
{
    private const UnixFileMode Execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
    private const UnixFileMode SetId = UnixFileMode.SetUser | UnixFileMode.SetGroup | UnixFileMode.StickyBit;

    private string _root = null!;
    private string _out = null!;

    [SetUp]
    public void SetUp()
    {
        _root = TestPaths.FreshFixtureRoot(nameof(TransferRoundTripTests));
        _out = Path.Combine(_root, "received");
    }

    // names Windows refuses, which a Unix receiver used to drop without a word
    [TestCase("Notes: draft.txt")]
    [TestCase("trailing.")]
    [TestCase(" leading and trailing ")]
    [TestCase("CON.txt")]
    [TestCase("what?.txt")]
    [TestCase("tab\there")]
    public async Task OnUnix_ANameWindowsRefuses_ArrivesAsSent(string name)
    {
        UnixOnly();
        var dir = Directory.CreateDirectory(Path.Combine(_root, "sent", name)).FullName;
        File.WriteAllText(Path.Combine(dir, name), "data");

        await RoundTrip(dir);

        Assert.That(File.ReadAllText(Path.Combine(_out, name, name)), Is.EqualTo("data"));
    }

    // either form of é comes through byte for byte; each its own transfer, since APFS takes the two as one name
    [TestCase("é.txt")]
    [TestCase("é.txt")]
    public async Task AUnicodeName_ArrivesInTheFormSent(string name)
    {
        var file = Path.Combine(_root, name);
        File.WriteAllText(file, "accent");

        await RoundTrip(file);

        var landed = Path.GetFileName(Directory.GetFiles(_out).Single());
        Assert.That(Encoding.UTF8.GetBytes(landed), Is.EqualTo(Encoding.UTF8.GetBytes(name)));
    }

    [Test]
    public async Task AnExecutable_StaysExecutable_AndAPlainFilePlain()
    {
        UnixOnly();
        var dir = Directory.CreateDirectory(Path.Combine(_root, "bin")).FullName;
        var tool = Path.Combine(dir, "tool");
        File.WriteAllText(tool, "#!/bin/sh");
        UnixMode.Set(tool, UnixMode.Of(tool) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute);
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "plain");

        await RoundTrip(dir);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(UnixMode.Of(Path.Combine(_out, "bin", "tool")) & UnixFileMode.UserExecute, Is.EqualTo(UnixFileMode.UserExecute));
            Assert.That(UnixMode.Of(Path.Combine(_out, "bin", "notes.txt")) & Execute, Is.EqualTo(UnixFileMode.None));
        }
    }

    // a sender that sets set-id bits (another tool, or a hostile one) gets none of them honoured
    [Test]
    public async Task SetIdBitsSent_AreNeverGiven()
    {
        UnixOnly();
        await using (var archive = File.Create(Path.Combine(_root, "crafted.tgz")))
        {
            await using var gzip = new GZipStream(archive, CompressionLevel.Optimal);
            await using var tar = new TarWriter(gzip, TarEntryFormat.Gnu);
            await tar.WriteEntryAsync(new GnuTarEntry(TarEntryType.RegularFile, "su") { Mode = (UnixFileMode)0xFFF, DataStream = new MemoryStream("x"u8.ToArray()) });
        }
        var sent = new SentArchive([File.ReadAllBytes(Path.Combine(_root, "crafted.tgz"))], []);

        using (await sent.ExtractTo(_out)) { }

        var mode = UnixMode.Of(Path.Combine(_out, "su"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(mode & SetId, Is.EqualTo(UnixFileMode.None));
            Assert.That(mode & UnixFileMode.UserExecute, Is.EqualTo(UnixFileMode.UserExecute));
        }
    }

    [Test]
    public async Task ATreeOfEmptyFoldersAndAnEmptyFile_ArrivesWhole()
    {
        var dir = Path.Combine(_root, "tree");
        Directory.CreateDirectory(Path.Combine(dir, "a", "b", "c"));
        Directory.CreateDirectory(Path.Combine(dir, "d"));
        File.WriteAllBytes(Path.Combine(dir, "a", "empty"), []);

        await RoundTrip(dir);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Directory.Exists(Path.Combine(_out, "tree", "a", "b", "c")), Is.True);
            Assert.That(Directory.Exists(Path.Combine(_out, "tree", "d")), Is.True);
            Assert.That(new FileInfo(Path.Combine(_out, "tree", "a", "empty")).Length, Is.Zero);
        }
    }

    [Test]
    public async Task TenThousandFiles_AllArrive()
    {
        var dir = Path.Combine(_root, "many");
        for (var d = 0; d < 100; d++)
        {
            var sub = Directory.CreateDirectory(Path.Combine(dir, $"d{d}")).FullName;
            for (var f = 0; f < 100; f++)
                File.WriteAllText(Path.Combine(sub, $"f{f}"), $"{d}/{f}");
        }

        await RoundTrip(dir);

        var received = Directory.GetFiles(Path.Combine(_out, "many"), "*", SearchOption.AllDirectories);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(received, Has.Length.EqualTo(10_000));
            Assert.That(File.ReadAllText(Path.Combine(_out, "many", "d42", "f7")), Is.EqualTo("42/7"));
        }
    }

    private async Task RoundTrip(string path)
    {
        var sent = await SentArchive.Of([path]);
        using var extractor = await sent.ExtractTo(_out);
        Assert.That(extractor.GetHash(), Is.EqualTo(sent.Hash));
    }

    private static void UnixOnly()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("names, modes and links Windows has not");
    }
}
