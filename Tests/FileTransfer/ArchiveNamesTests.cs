using Hydra.FileTransfer;
using Tests.Setup;

namespace Tests.FileTransfer;

// where a received entry lands: as sent wherever the filesystem takes it, made legal on Windows, numbered when taken
[TestFixture]
public class ArchiveNamesTests
{
    private string _root = null!;

    [SetUp]
    public void SetUp() => _root = TestPaths.FreshFixtureRoot(nameof(ArchiveNamesTests));

    [TestCase("plain.txt", "plain.txt")]
    [TestCase("a<b>c.txt", "a_b_c.txt")]
    [TestCase("Notes: draft.txt", "Notes_ draft.txt")]
    [TestCase("say \"hi\"", "say _hi_")]
    [TestCase(@"back\slash", "back_slash")]
    [TestCase("pipe|q?star*", "pipe_q_star_")]
    [TestCase("tab\there", "tab_here")]
    [TestCase("bell\u0007", "bell_")]
    [TestCase("trailing.", "trailing_")]
    [TestCase("trailing ", "trailing_")]
    [TestCase("dots. .", "dots___")]
    [TestCase("...", "___")]
    [TestCase(" leading", " leading")]
    [TestCase("CON", "CON_")]
    [TestCase("con.txt", "con_.txt")]
    [TestCase("NUL.tar.gz", "NUL_.tar.gz")]
    [TestCase("AUX .txt", "AUX _.txt")]
    [TestCase("COM1", "COM1_")]
    [TestCase("lpt9.log", "lpt9_.log")]
    [TestCase("COM²", "COM²_")]
    [TestCase("CONOUT$", "CONOUT$_")]
    [TestCase("CONSOLE", "CONSOLE")]
    [TestCase("COM10", "COM10")]
    [TestCase("x.CON", "x.CON")]
    [TestCase("héllo wörld (1).txt", "héllo wörld (1).txt")]
    public void OnWindows_ANameIsMadeLegal(string sent, string landed) =>
        Assert.That(ArchiveNames.WindowsName(sent), Is.EqualTo(landed));

    [TestCase("Notes: draft.txt")]
    [TestCase("trailing.")]
    [TestCase(" leading and trailing ")]
    [TestCase("CON.txt")]
    [TestCase("tab\there")]
    [TestCase(@"back\slash")]
    [TestCase("...")]
    public void OnUnix_ANameIsKeptAsSent(string name)
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("Windows paths cannot hold these names");
        Assert.That(Names(windows: false).Resolve(name), Is.EqualTo(Path.Combine(_root, name)));
    }

    // a separator or drive Windows would read in a name is only a character of it
    [TestCase(@"..\..\evil.txt", ".._.._evil.txt")]
    [TestCase(@"\\server\share", "__server_share")]
    [TestCase("C:/x", "C_/x")]
    [TestCase("a/C:evil", "a/C_evil")]
    [TestCase("file.txt:stream", "file.txt_stream")]
    public void OnWindows_AnEntryLandsUnderTheRoot(string sent, string landed) =>
        Assert.That(Names(windows: true).Resolve(sent), Is.EqualTo(Path.GetFullPath(Path.Combine(_root, landed))));

    [TestCase("")]
    [TestCase("/")]
    [TestCase(".")]
    [TestCase("..")]
    [TestCase("../../etc/evil.txt")]
    [TestCase("a/../../evil.txt")]
    [TestCase("a/./b")]
    [TestCase("nul\0byte")]
    public void AnEntryNamingNothingUnderTheRoot_LandsNowhere(string name)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Names(windows: false).Resolve(name), Is.Null);
            Assert.That(Names(windows: true).Resolve(name), Is.Null);
        }
    }

    [Test]
    public void AnAbsoluteEntry_LandsUnderTheRoot() =>
        Assert.That(Names(windows: false).Resolve("/etc/evil.txt"), Is.EqualTo(Path.Combine(_root, "etc", "evil.txt")));

    [Test]
    public void EveryEntryUnderAFolder_FollowsItsLegalName()
    {
        var names = Names(windows: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(names.Resolve("a:b/"), Is.EqualTo(Path.Combine(_root, "a_b")));
            Assert.That(names.Resolve("a:b/c?.txt"), Is.EqualTo(Path.Combine(_root, "a_b", "c_.txt")));
            Assert.That(names.Resolve("a:b/CON/x"), Is.EqualTo(Path.Combine(_root, "a_b", "CON_", "x")));
        }
    }

    // a:b and a?b both make a_b: the second is numbered, and stays so for every entry under it
    [Test]
    public void TwoNamesMadeTheSame_AreNumbered()
    {
        var names = Names(windows: true);
        Directory.CreateDirectory(names.Resolve("a:b/")!);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(names.Resolve("a?b/"), Is.EqualTo(Path.Combine(_root, "a_b (1)")));
            Assert.That(names.Resolve("a?b/f.txt"), Is.EqualTo(Path.Combine(_root, "a_b (1)", "f.txt")));
            Assert.That(names.Resolve("a:b/f.txt"), Is.EqualTo(Path.Combine(_root, "a_b", "f.txt")));
        }
    }

    [Test]
    public void AFileNameTaken_IsNumbered_BeforeItsExtension()
    {
        var names = Names(windows: true);
        File.WriteAllText(names.Resolve("r?.txt")!, "first");
        File.WriteAllText(names.Resolve("r*.txt")!, "second");

        Assert.That(names.Resolve("r|.txt"), Is.EqualTo(Path.Combine(_root, "r_ (2).txt")));
    }

    // what decides is the volume: two names differing in case are one name only where the volume folds case
    [Test]
    public void NamesDifferingInCase_AreNumbered_OnlyWhereTheVolumeFoldsCase()
    {
        var names = Names(windows: false);
        File.WriteAllText(names.Resolve("Readme")!, "upper");
        var folds = File.Exists(Path.Combine(_root, "README"));

        Assert.That(names.Resolve("README"), Is.EqualTo(Path.Combine(_root, folds ? "README (1)" : "README")));
    }

    private ArchiveNames Names(bool windows) => new(_root, windows);
}
