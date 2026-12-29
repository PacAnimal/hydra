using Hydra.FileTransfer;

namespace Tests.FileTransfer;

// the words every progress panel shows, as the macOS shield's Swift panel formats them (formatBytes, formatSpeed,
// formatNames in Resources/MacShield/main.swift)
[TestFixture]
public class TransferFormatTests
{
    [TestCase(0, "0 B")]
    [TestCase(1023, "1023 B")]
    [TestCase(1024, "1 KB")]
    [TestCase(1_600, "2 KB")]
    [TestCase(1_048_575, "1024 KB")]
    [TestCase(1_048_576, "1.0 MB")]
    [TestCase(11_010_048, "10.5 MB")]
    [TestCase(1_073_741_824, "1.0 GB")]
    [TestCase(5_046_586_573, "4.7 GB")]
    public void Bytes(long bytes, string shown) => Assert.That(TransferFormat.Bytes(bytes), Is.EqualTo(shown));

    [TestCase(0, "0 B/s")]
    [TestCase(512.4, "512 B/s")]
    [TestCase(2048, "2 KB/s")]
    [TestCase(1_572_864, "1.5 MB/s")]
    [TestCase(3_221_225_472, "3072.0 MB/s")]
    public void Speed(double bytesPerSecond, string shown) => Assert.That(TransferFormat.Speed(bytesPerSecond), Is.EqualTo(shown));

    [Test]
    public void Names_ShowsThree_ThenHowManyMore()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(TransferFormat.Names(["a.txt"]), Is.EqualTo("a.txt"));
            Assert.That(TransferFormat.Names(["a", "b", "c"]), Is.EqualTo("a, b, c"));
            Assert.That(TransferFormat.Names(["a", "b", "c", "d", "e"]), Is.EqualTo("a, b, c +2 more"));
        }
    }

    [Test]
    public void Title_CountsTheFiles_ForEachSide()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(TransferFormat.Title(new FileTransferInfo(["a"], 1, IsSender: true)), Is.EqualTo("Sending 1 file"));
            Assert.That(TransferFormat.Title(new FileTransferInfo(["a", "b"], 1, IsSender: false)), Is.EqualTo("Receiving 2 files"));
        }
    }

    [Test]
    public void Status_ShowsTheTotal_OnlyWhenKnown()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(TransferFormat.Status(1024, 2048, 1024), Is.EqualTo("1 KB / 2 KB  ·  1 KB/s"));
            Assert.That(TransferFormat.Status(1024, 0, 1024), Is.EqualTo("1 KB  ·  1 KB/s"));
        }
    }

    // the culture of the machine never turns the decimal point into a comma
    [Test]
    public void Decimals_AreAPoint_WhateverTheCulture()
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("nb-NO");
            Assert.That(TransferFormat.Bytes(11_010_048), Is.EqualTo("10.5 MB"));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }
}
