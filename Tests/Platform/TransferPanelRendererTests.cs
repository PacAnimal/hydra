using Hydra.Platform.Linux;

namespace Tests.Platform;

// the transfer panel's picture, read back pixel by pixel. Needs cairo, so it self-skips off Linux
[TestFixture]
[Category("Linux")]
public class TransferPanelRendererTests
{
    private static readonly TransferPanelView Quarter = new("Sending 1 file", "a.txt", "1 KB / 4 KB  ·  1 KB/s", 0.25, TransferPanelView.Cancel);

    [OneTimeSetUp]
    public void RequireLinux()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Requires Linux with cairo (run ./run-tests.sh linux)");
    }

    [TestCase(1, false)]
    [TestCase(2, false)]
    [TestCase(3, true)]
    public void TheBar_IsFilled_AsFarAsTheProgress(int scale, bool titleBar)
    {
        using var image = TransferPanelRenderer.Render(Quarter, titleBar, scale);
        var bar = TransferPanelRenderer.Bar(titleBar);
        var y = bar.Y + bar.Height / 2;
        var end = bar.X + bar.Width * Quarter.Fraction;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(image.Width, Is.EqualTo(TransferPanelRenderer.Width * scale));
            Assert.That(image.Height, Is.EqualTo(TransferPanelRenderer.Height(titleBar) * scale));
            Assert.That(IsAccent(Pixel(image, end - 4, y, scale)), Is.True, "filled before the progress");
            Assert.That(IsAccent(Pixel(image, end + 4, y, scale)), Is.False, "empty after it");
        }
    }

    [Test]
    public void ALongName_IsCutWithAnEllipsis_AndStaysInsideThePanel()
    {
        var name = string.Concat(Enumerable.Repeat("very-long-file-name-", 30)) + ".txt";
        string fitted = "";
        using (CairoImage.Draw(1, 1, cr => fitted = TransferPanelRenderer.Fit(cr, name, TransferPanelRenderer.NamesWidth))) { }

        using var image = TransferPanelRenderer.Render(Quarter with { Subtitle = name }, titleBar: false, scale: 1);
        var inked = Enumerable.Range(42, 16).Any(y => Enumerable.Range(TransferPanelRenderer.Width - 15, 15).Any(x => !IsBackground(Pixel(image, x, y, 1))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(fitted, Does.EndWith("…").And.Length.LessThan(name.Length));
            Assert.That(inked, Is.False, "nothing drawn in the right margin");
        }
    }

    [Test]
    public void AShortName_IsLeftWhole()
    {
        string fitted = "";
        using (CairoImage.Draw(1, 1, cr => fitted = TransferPanelRenderer.Fit(cr, "a.txt", TransferPanelRenderer.NamesWidth))) { }

        Assert.That(fitted, Is.EqualTo("a.txt"));
    }

    // a click in logical pixels lands on the button where it is drawn, below a title bar where there is one
    [TestCase(false)]
    [TestCase(true)]
    public void TheButton_IsWhereItIsDrawn(bool titleBar)
    {
        var button = TransferPanelRenderer.Button(titleBar);
        using var image = TransferPanelRenderer.Render(Quarter, titleBar, scale: 2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(TransferPanelRenderer.At(Quarter, titleBar, button.X + 2, button.Y + 2), Is.EqualTo(TransferPanelPart.Button));
            Assert.That(TransferPanelRenderer.At(Quarter, titleBar, button.X - 2, button.Y + 2), Is.EqualTo(TransferPanelPart.None));
            Assert.That(IsBackground(Pixel(image, button.X + 3, button.Y + button.Height / 2, 2)), Is.False, "drawn there");
            Assert.That(TransferPanelRenderer.At(Quarter, titleBar, 10, 10),
                Is.EqualTo(titleBar ? TransferPanelPart.TitleBar : TransferPanelPart.None));
        }
    }

    // a completed transfer has no button: none drawn, and nothing there to click
    [Test]
    public void NoButton_IsNeitherDrawnNorClicked()
    {
        var done = Quarter with { Button = null };
        var button = TransferPanelRenderer.Button(titleBar: false);
        using var image = TransferPanelRenderer.Render(done, titleBar: false, scale: 1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(IsBackground(Pixel(image, button.X + 3, button.Y + button.Height / 2, 1)), Is.True);
            Assert.That(TransferPanelRenderer.At(done, false, button.X + 2, button.Y + 2), Is.EqualTo(TransferPanelPart.None));
        }
    }

    // the pixel at a logical point, as B, G, R (ARGB32 is little-endian)
    private static (byte B, byte G, byte R) Pixel(CairoImage image, double x, double y, int scale)
    {
        var pixels = image.Pixels();
        var at = (int)(y * scale) * image.Stride + (int)(x * scale) * 4;
        return (pixels[at], pixels[at + 1], pixels[at + 2]);
    }

    private static bool IsAccent((byte B, byte G, byte R) pixel) => pixel.B > 200 && pixel.R < 90;

    private static bool IsBackground((byte B, byte G, byte R) pixel) => new[] { pixel.B, pixel.G, pixel.R }.All(c => Math.Abs(c - 236) <= 1);
}
