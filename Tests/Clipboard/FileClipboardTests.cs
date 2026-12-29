using System.Text;
using Hydra.Platform;
using Hydra.Platform.Linux;

using Tests.Setup;

namespace Tests.Clipboard;

// the three ways Linux file managers put files on the clipboard, read and written
[TestFixture]
public class FileClipboardTests
{
    [TestCase("copy\nfile:///home/u/a.txt\nfile:///home/u/b", false)]
    [TestCase("cut\nfile:///home/u/a.txt\nfile:///home/u/b", true)]
    [TestCase("copy\r\nfile:///home/u/a.txt\r\nfile:///home/u/b\r\n", false)]
    [TestCase("cut\nfile:///home/u/a.txt\nfile:///home/u/b\n", true)]
    public void AGnomeCopy_IsRead(string data, bool cut) =>
        Assert.That(FileClipboard.ParseGnome(Bytes(data)), Is.EqualTo(new CopiedFiles(["/home/u/a.txt", "/home/u/b"], cut)).Using(Same));

    [Test]
    public void AGnomeCopyOfNothing_IsNoFiles() =>
        Assert.That(FileClipboard.ParseGnome(Bytes("copy"))!.Paths, Is.Empty);

    [TestCase("")]
    [TestCase("\n\n")]
    [TestCase("move\nfile:///a")]
    [TestCase("file:///a")]
    [TestCase("Copy\nfile:///a")]
    public void WhatIsNoGnomeCopy_IsNotTakenForOne(string data) => Assert.That(FileClipboard.ParseGnome(Bytes(data)), Is.Null);

    [Test]
    public void AUriList_IsRead_CommentsSkipped()
    {
        var read = FileClipboard.ParseUriList(Bytes("# from dolphin\r\nfile:///a\r\nfile:///b%20c\r\n"), cut: false);
        Assert.That(read, Is.EqualTo(new CopiedFiles(["/a", "/b c"], false)).Using(Same));
    }

    [TestCase("1", true)]
    [TestCase("1\n", true)]
    [TestCase("0", false)]
    [TestCase("", false)]
    public void KdesCutMark_IsRead(string data, bool cut) => Assert.That(FileClipboard.IsKdeCut(Bytes(data)), Is.EqualTo(cut));

    [Test]
    public void NoKdeMark_IsACopy() => Assert.That(FileClipboard.IsKdeCut(null), Is.False);

    [TestCase("file:///home/u/a", "/home/u/a")]
    [TestCase("file://localhost/home/u/a", "/home/u/a")]
    [TestCase("FILE://LOCALHOST/a", "/a")]
    [TestCase("file:/home/u/a", "/home/u/a")]
    [TestCase("file:///a%20b", "/a b")]
    [TestCase("file:///100%25", "/100%")]
    [TestCase("file:///a%23b", "/a#b")]
    [TestCase("file:///what%3F", "/what?")]
    [TestCase("file:///line%0Abreak", "/line\nbreak")]
    [TestCase("file:///caf%C3%A9", "/café")]
    [TestCase("file:///café", "/café")]
    [TestCase("file:///a+b", "/a+b")]
    [TestCase("file:///😀/a", "/😀/a")]
    [TestCase("file:///%F0%9F%98%80", "/😀")]
    public void AFileUri_NamesItsPath(string uri, string path) => Assert.That(FileClipboard.ToPath(uri), Is.EqualTo(path));

    [TestCase("file://otherhost/a")]
    [TestCase("sftp://host/home/u/a")]
    [TestCase("smb://server/share/a")]
    [TestCase("trash:///a")]
    [TestCase("recent:///a")]
    [TestCase("mtp://phone/a")]
    [TestCase("https://example.com/a")]
    [TestCase("file://")]
    [TestCase("file:relative")]
    [TestCase("file:///a%2")]
    [TestCase("file:///a%zz")]
    [TestCase("file:///%FF")]
    [TestCase("file:///a%00b")]
    public void WhatNamesNoLocalFile_HasNoPath(string uri) => Assert.That(FileClipboard.ToPath(uri), Is.Null);

    // an attribute's string cannot hold a lone surrogate, so it is made here
    [Test]
    public void ALoneSurrogate_NamesNoLocalFile() => Assert.That(FileClipboard.ToPath("file:///a" + (char)0xD800 + "b"), Is.Null);

    // a line that is not UTF-8 names no file: never a path with U+FFFD in it
    [Test]
    public void ALineThatIsNotUtf8_NamesNoLocalFile()
    {
        byte[] data = [.. "copy\nfile:///a\nfile:///b"u8, 0xFF, .. "\n"u8];

        Assert.That(FileClipboard.ParseGnome(data), Is.EqualTo(new CopiedFiles(["/a"], false, "(not UTF-8)")).Using(Same));
    }

    [Test]
    public void AFileOnThisHost_ByName_IsLocal() =>
        Assert.That(FileClipboard.ToPath($"file://{Environment.MachineName}/a"), Is.EqualTo("/a"));

    // the paths that are local go; the first entry that is not is named, so the copy can be refused as not local
    [Test]
    public void ACopyWithRemoteEntries_KeepsTheLocal_AndNamesTheFirstRemote()
    {
        var read = FileClipboard.ParseGnome(Bytes("copy\nfile:///a\nsftp://h/b\nfile:///c\nsmb://s/d"))!;

        Assert.That(read, Is.EqualTo(new CopiedFiles(["/a", "/c"], false, "sftp://h/b")).Using(Same));
    }

    [Test]
    public void ARepeatedPath_IsKeptOnce_InOrder()
    {
        var read = FileClipboard.ParseUriList(Bytes("file:///b\r\nfile:///a\r\nfile://localhost/b\r\n"), cut: false);
        Assert.That(read.Paths, Is.EqualTo(["/b", "/a"]));
    }

    [Test]
    public void AWrite_IsWhatEachFileManagerReads()
    {
        string[] paths = ["/home/u/My File.txt", "/home/u/100%", "/home/u/café"];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Encoding.UTF8.GetString(FileClipboard.GnomeBytes(paths, cut: true)),
                Is.EqualTo("cut\nfile:///home/u/My%20File.txt\nfile:///home/u/100%25\nfile:///home/u/caf%C3%A9"));
            Assert.That(Encoding.UTF8.GetString(FileClipboard.UriListBytes(paths)),
                Is.EqualTo("file:///home/u/My%20File.txt\r\nfile:///home/u/100%25\r\nfile:///home/u/caf%C3%A9\r\n"));
            Assert.That(FileClipboard.KdeCutBytes(true), Is.EqualTo("1"u8.ToArray()));
            Assert.That(FileClipboard.KdeCutBytes(false), Is.EqualTo("0"u8.ToArray()));
        }
    }

    // GLib's g_filename_to_uri leaves these be; everything else is escaped
    [Test]
    public void AUri_EscapesAsGLibDoes() =>
        Assert.That(FileClipboard.ToUri("/a-._~!$&'()*+,;=:@ #?%\t"), Is.EqualTo("file:///a-._~!$&'()*+,;=:@%20%23%3F%25%09"));

    // every name a Linux file can have that is UTF-8 survives the trip, whatever it holds
    [Test]
    public void EveryPath_RoundTrips_ThroughEachFormat()
    {
        var random = new Random(20261213);
        const string alphabet = "aZ09 -._~!$&'()*+,;=:@#?%[]{}<>|\\\"`^\t\n\réüß€日本😀́";
        var paths = Enumerable.Range(0, 500).Select(_ =>
            "/" + string.Join('/', Enumerable.Range(0, random.Next(1, 4)).Select(_ =>
                string.Concat(Enumerable.Range(0, random.Next(1, 12)).Select(_ => PickRune(alphabet, random)))))).Distinct().ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(FileClipboard.ParseGnome(FileClipboard.GnomeBytes(paths, cut: true)), Is.EqualTo(new CopiedFiles(paths, true)).Using(Same));
            Assert.That(FileClipboard.ParseUriList(FileClipboard.UriListBytes(paths), cut: false), Is.EqualTo(new CopiedFiles(paths, false)).Using(Same));
        }
    }

    [Test]
    public void AFileCopy_IsToldFromACopiedLink()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(IsFiles(Offer(FileClipboard.Gnome, "copy\nfile:///a")), Is.True);
            Assert.That(IsFiles(Offer(FileClipboard.Gnome, "cut\nsftp://h/a")), Is.True, "a remote copy is still files");
            Assert.That(IsFiles(Offer(FileClipboard.UriList, "file:///a\r\nfile://localhost/b\r\n")), Is.True);
            Assert.That(IsFiles(Offer(FileClipboard.UriList, "https://example.com/\r\n")), Is.False);
            Assert.That(IsFiles(Offer(FileClipboard.UriList, "file:///a\r\nhttps://example.com/\r\n")), Is.False);
            Assert.That(IsFiles(Offer(FileClipboard.UriList, "# nothing\r\n")), Is.False);
            Assert.That(IsFiles(Offer(FileClipboard.Gnome, "not a verb\nfile:///a")), Is.False);
            Assert.That(IsFiles(Offer("text/plain", "file:///a")), Is.False);
        }
    }

    // Nautilus 3.30 to 42 offered its copy as text alone
    [TestCase("x-special/nautilus-clipboard\ncut\nfile:///home/u/a.txt\nfile:///home/u/b%20c\n", true)]
    [TestCase("x-special/nautilus-clipboard\ncopy\nfile:///home/u/a.txt\nfile:///home/u/b%20c", false)]
    public void AnOldNautilusCopy_IsReadFromItsText(string text, bool cut)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(FileClipboard.Read(Reader(Offer(FileClipboard.Text, text))), Is.EqualTo(new CopiedFiles(["/home/u/a.txt", "/home/u/b c"], cut)).Using(Same));
            Assert.That(FileClipboard.IsNautilus(text), Is.True);
        }
    }

    [TestCase("x-special/nautilus-clipboard")]
    [TestCase("x-special/nautilus-clipboard\nmove\nfile:///a")]
    [TestCase("just text\nx-special/nautilus-clipboard\ncopy\nfile:///a")]
    [TestCase("copy\nfile:///a")]
    public void TextThatIsNoNautilusCopy_IsNoFiles(string text)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(FileClipboard.Read(Reader(Offer(FileClipboard.Text, text))), Is.Null);
            Assert.That(FileClipboard.IsNautilus(text), Is.False);
        }
    }

    // the text is read only when the file types say nothing, and the cut mark only for a uri-list
    [Test]
    public void ARead_AsksOnlyForWhatItNeeds()
    {
        var asked = new List<string>();
        var offered = Offer(FileClipboard.Gnome, "copy\nfile:///a");

        FileClipboard.Read(type =>
        {
            asked.Add(type);
            return Reader(offered)(type);
        });
        FileClipboard.IsFiles(type =>
        {
            asked.Add("is:" + type);
            return null;
        });

        Assert.That(asked, Is.EqualTo([FileClipboard.Gnome, "is:" + FileClipboard.Gnome, "is:" + FileClipboard.UriList]));
    }

    // a file type that cannot be read leaves the clipboard unknown, never text
    [Test]
    public void AFileTypeThatCannotBeRead_IsUnreadable()
    {
        static byte[]? Failing(string type) => type == FileClipboard.Gnome ? throw new ClipboardUnreadableException("broke") : null;

        using (Assert.EnterMultipleScope())
        {
            Assert.Throws<ClipboardUnreadableException>(() => FileClipboard.Read(Failing));
            Assert.Throws<ClipboardUnreadableException>(() => FileClipboard.IsFiles(Failing));
            Assert.That(ClipboardUtils.Known(() => FileClipboard.IsFiles(Failing)), Is.False, "unknown is no files");
        }
    }

    [Test]
    public void ARead_PrefersGnomesCopy_ElseTakesKdesCutMark()
    {
        var both = new Dictionary<string, string>
        {
            [FileClipboard.Gnome] = "copy\nfile:///g",
            [FileClipboard.UriList] = "file:///u\r\n",
            [FileClipboard.KdeCut] = "1",
        };
        var kde = new Dictionary<string, string> { [FileClipboard.UriList] = "file:///u\r\n", [FileClipboard.KdeCut] = "1" };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(FileClipboard.Read(Reader(both)), Is.EqualTo(new CopiedFiles(["/g"], false)).Using(Same));
            Assert.That(FileClipboard.Read(Reader(kde)), Is.EqualTo(new CopiedFiles(["/u"], true)).Using(Same));
            Assert.That(FileClipboard.Read(Reader(new Dictionary<string, string> { ["text/plain"] = "x" })), Is.Null);
        }
    }

    // a write serves exactly the three file types, and none of them as text
    [Test]
    public void AWrite_ServesOnlyTheFileTypes()
    {
        string[] paths = ["/a"];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(FileClipboard.Offered, Is.EquivalentTo([FileClipboard.Gnome, FileClipboard.UriList, FileClipboard.KdeCut]));
            foreach (var type in FileClipboard.Offered)
                Assert.That(FileClipboard.Serve(type, paths, cut: false), Is.Not.Null, type);
            Assert.That(FileClipboard.Serve("text/plain", paths, cut: false), Is.Null);
            Assert.That(FileClipboard.Serve("UTF8_STRING", paths, cut: false), Is.Null);
        }
    }

    private static bool IsFiles(Dictionary<string, string> offered) => FileClipboard.IsFiles(Reader(offered));

    private static Dictionary<string, string> Offer(string type, string data) => new() { [type] = data };

    private static Func<string, byte[]?> Reader(Dictionary<string, string> offered) =>
        type => offered.TryGetValue(type, out var data) ? Bytes(data) : null;

    private static string PickRune(string alphabet, Random random)
    {
        var runes = alphabet.EnumerateRunes().ToArray();
        return runes[random.Next(runes.Length)].ToString();
    }

    private static readonly SameFiles Same = SameFiles.Comparer;

    private static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
}
