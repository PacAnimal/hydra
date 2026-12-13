using System.Net.Sockets;
using Cathedral.Utils;
using Hydra.FileTransfer;
using Tests.Setup;

namespace Tests.FileTransfer;

// what a transfer sends: folders and regular files only, never through a link, never opening a FIFO, socket or device
[TestFixture]
public class SourceTreeTests
{
    private string _root = null!;
    private static readonly string[] Links = ["dangling", "device", "loop", "out", "to-file", "to-folder"];

    [SetUp]
    public void SetUp() => _root = TestPaths.FreshFixtureRoot(nameof(SourceTreeTests));

    [Test]
    public async Task AFifoSelected_IsSkipped_WithoutHanging()
    {
        UnixOnly();
        var fifo = Fifo(_root, "pipe");
        var file = Write(_root, "a.txt", "aaa");

        var sent = await SentArchive.Of([fifo, file]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await sent.EntryNames(), Is.EqualTo(["a.txt"]));
            Assert.That(sent.Skipped, Is.EqualTo(["pipe"]));
        }
    }

    [Test]
    public async Task AFifoInAFolder_IsSkipped_WithoutHanging()
    {
        UnixOnly();
        var dir = Folder("dir");
        Fifo(dir, "pipe");
        Write(dir, "a.txt", "aaa");

        var sent = await SentArchive.Of([dir]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await sent.EntryNames(), Is.EqualTo(["dir/", "dir/a.txt"]));
            Assert.That(sent.Skipped, Is.EqualTo(["dir/pipe"]));
        }
    }

    [Test]
    public async Task ASocket_IsSkipped()
    {
        UnixOnly();
        var dir = Folder("dir");
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(Path.Combine(dir, "s")));
        Write(dir, "a.txt", "aaa");

        var sent = await SentArchive.Of([dir]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await sent.EntryNames(), Is.EqualTo(["dir/", "dir/a.txt"]));
            Assert.That(sent.Skipped, Is.EqualTo(["dir/s"]));
        }
    }

    // a link to a file, to a folder, to nothing, to the folder it is in, out of the selection and to a device: none read
    [Test]
    public async Task Links_AreNeverFollowed()
    {
        UnixOnly();
        var secret = Write(_root, "secret.txt", "outside");
        var dir = Folder("dir");
        Write(dir, "a.txt", "aaa");
        var sub = Directory.CreateDirectory(Path.Combine(dir, "sub")).FullName;
        Write(sub, "b.txt", "bbb");
        File.CreateSymbolicLink(Path.Combine(dir, "to-file"), Path.Combine(dir, "a.txt"));
        File.CreateSymbolicLink(Path.Combine(dir, "to-folder"), sub);
        File.CreateSymbolicLink(Path.Combine(dir, "dangling"), Path.Combine(_root, "nothing"));
        File.CreateSymbolicLink(Path.Combine(dir, "loop"), dir);
        File.CreateSymbolicLink(Path.Combine(dir, "out"), secret);
        File.CreateSymbolicLink(Path.Combine(dir, "device"), "/dev/null");

        var sent = await SentArchive.Of([dir]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await sent.EntryNames(), Is.EqualTo(["dir/", "dir/a.txt", "dir/sub/", "dir/sub/b.txt"]));
            Assert.That(sent.Skipped, Is.EquivalentTo(Links.Select(n => "dir/" + n)));
        }
    }

    [Test]
    public async Task ALinkSelected_IsNotFollowed()
    {
        UnixOnly();
        var link = Path.Combine(_root, "link.txt");
        File.CreateSymbolicLink(link, Write(_root, "target.txt", "data"));

        var sent = await SentArchive.Of([link]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await sent.EntryNames(), Is.Empty);
            Assert.That(sent.Skipped, Is.EqualTo(["link.txt"]));
        }
    }

    // nothing left to send (missing, or gone before it could be opened) is still a whole archive, which a receiver
    // takes as empty rather than truncated
    [TestCase(false)]
    [TestCase(true)]
    public async Task NothingToSend_IsAnEmptyArchive_ThatExtracts(bool goneOnOpen)
    {
        var file = goneOnOpen ? Write(_root, "a.txt", "a") : Path.Combine(_root, "missing");
        var sent = await SentArchive.Of([file], _ => File.Delete(file));
        var into = Path.Combine(_root, "received");

        using (await sent.ExtractTo(into)) { }

        Assert.That(Directory.GetFileSystemEntries(into), Is.Empty);
    }

    [Test]
    public void TheTotal_CountsNoLinkedOrSpecialFile()
    {
        UnixOnly();
        var big = Write(_root, "big.bin", new string('x', 100_000));
        var dir = Folder("dir");
        Write(dir, "a.txt", "aaaaa");
        File.CreateSymbolicLink(Path.Combine(dir, "big"), big);
        File.CreateSymbolicLink(Path.Combine(dir, "loop"), dir);
        Fifo(dir, "pipe");

        Assert.That(TarGzStreamer.ComputeTotalBytes([dir]), Is.EqualTo(5));
    }

    // gone between the walk reading it and the send opening it: skipped, the rest sent
    [Test]
    public async Task AFileGoneMidWalk_IsSkipped_TheRestSent()
    {
        var dir = Folder("dir");
        Write(dir, "a.txt", "aaa");
        var gone = Write(dir, "b.txt", "bbb");
        Write(dir, "c.txt", "ccc");

        var sent = await SentArchive.Of([dir], name => { if (name == "b.txt") File.Delete(gone); });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await sent.EntryNames(), Is.EqualTo(["dir/", "dir/a.txt", "dir/c.txt"]));
            Assert.That(sent.Skipped, Is.EqualTo(["dir/b.txt"]));
        }
    }

    // a folder swapped in for a file after the walk read it: skipped, not read as a file
    [Test]
    public async Task AFileSwappedForAFolderMidWalk_IsSkipped_TheRestSent()
    {
        UnixOnly();
        var dir = Folder("dir");
        Write(dir, "a.txt", "aaa");
        var swapped = Write(dir, "b.txt", "bbb");
        Write(dir, "c.txt", "ccc");

        var sent = await SentArchive.Of([dir], name =>
        {
            if (name != "b.txt") return;
            File.Delete(swapped);
            Directory.CreateDirectory(swapped);
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await sent.EntryNames(), Is.EqualTo(["dir/", "dir/a.txt", "dir/c.txt"]));
            Assert.That(sent.Skipped, Is.EqualTo(["dir/b.txt"]));
        }
    }

    // a/report.txt and b/report.txt selected together would land on one another: the later goes as report (1).txt
    [Test]
    public async Task TwoItemsSelectedUnderOneName_BothArrive()
    {
        var first = Write(Folder("a"), "report.txt", "first");
        var second = Write(Folder("b"), "report.txt", "second");
        var into = Path.Combine(_root, "received");

        using (await (await SentArchive.Of([first, second])).ExtractTo(into)) { }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.ReadAllText(Path.Combine(into, "report.txt")), Is.EqualTo("first"));
            Assert.That(File.ReadAllText(Path.Combine(into, "report (1).txt")), Is.EqualTo("second"));
        }
    }

    [Test]
    public async Task AnUnreadableFile_IsSkipped_TheRestSent()
    {
        UnixOnly();
        if (Environment.IsPrivilegedProcess) Assert.Ignore("needs a file this process cannot read");
        var dir = Folder("dir");
        Write(dir, "a.txt", "aaa");
        UnixMode.Set(Write(dir, "b.txt", "bbb"), UnixFileMode.None);

        var sent = await SentArchive.Of([dir]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await sent.EntryNames(), Is.EqualTo(["dir/", "dir/a.txt"]));
            Assert.That(sent.Skipped, Is.EqualTo(["dir/b.txt"]));
        }
    }

    [Test]
    public async Task AFolder_IsSentInNameOrder()
    {
        var dir = Folder("dir");
        Write(dir, "b.txt", "b");
        Write(dir, "C.txt", "c");
        Directory.CreateDirectory(Path.Combine(dir, "a", "empty"));

        var sent = await SentArchive.Of([dir]);

        Assert.That(await sent.EntryNames(), Is.EqualTo(["dir/", "dir/C.txt", "dir/a/", "dir/a/empty/", "dir/b.txt"]));
    }

    [Test]
    public async Task AFilesPermissions_AreSent_WithoutItsSetIdBits()
    {
        UnixOnly();
        var tool = Write(_root, "tool", "#!/bin/sh");
        UnixMode.Set(tool, (UnixFileMode)0x9ED); // 04755

        var entry = (await (await SentArchive.Of([tool])).Entries()).Single();

        Assert.That(entry.Mode, Is.EqualTo((UnixFileMode)0x1ED)); // 0755
    }

    private static void UnixOnly()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("Unix links, FIFOs and sockets");
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private static string Write(string dir, string name, string content)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Fifo(string dir, string name)
    {
        using var handle = FileSystemUtils.OpenDirectory(dir);
        FileSystemUtils.MakeFifoAt(handle, name, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return Path.Combine(dir, name);
    }
}
