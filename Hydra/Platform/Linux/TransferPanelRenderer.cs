using Hydra.FileTransfer;
using static Hydra.Platform.Linux.CairoNativeMethods;

namespace Hydra.Platform.Linux;

// where a point on the panel lands
internal enum TransferPanelPart
{
    None,
    Button,
    TitleBar,
}

// a rectangle on the panel, in logical pixels
internal readonly record struct PanelRect(double X, double Y, double Width, double Height)
{
    internal bool Contains(double x, double y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
}

// the transfer panel's picture, laid out in logical pixels as the macOS shield's panel is: its title, the file names
// cut to fit, the progress bar, the status line and the one button; titleBar puts a title bar of its own above, for a
// compositor that draws none (GNOME). drawn at an integer scale for a HiDPI output
internal static class TransferPanelRenderer
{
    internal const int Width = 360;
    internal const int TitleBarHeight = 28;
    private const int ContentHeight = 140;
    private const int Margin = 16;
    private const string FontFamily = "sans-serif";
    private const string Ellipsis = "…";

    private static readonly Rgb Background = new(0.925, 0.925, 0.925);
    private static readonly Rgb TitleBarFill = new(0.855, 0.855, 0.855);
    private static readonly Rgb Primary = new(0.1, 0.1, 0.1);
    private static readonly Rgb Secondary = new(0.43, 0.43, 0.43);
    private static readonly Rgb Track = new(0.815, 0.815, 0.815);
    internal static readonly Rgb Accent = new(0.208, 0.518, 0.894);
    private static readonly Rgb ButtonFill = new(1, 1, 1);
    private static readonly Rgb ButtonBorder = new(0.69, 0.69, 0.69);

    internal static int Height(bool titleBar) => ContentHeight + (titleBar ? TitleBarHeight : 0);

    internal static PanelRect Bar(bool titleBar) => new(Margin, Top(titleBar) + 76, Width - 2 * Margin, 8);

    internal static PanelRect Button(bool titleBar) => new(Width - 88, Top(titleBar) + 106, 72, 22);

    // the widths the names and the status line are cut to
    internal const double NamesWidth = Width - 2 * Margin;
    private const double StatusWidth = Width - 100;

    // what a click at the point lands on: the button only while it shows
    internal static TransferPanelPart At(TransferPanelView view, bool titleBar, double x, double y) =>
        view.Button != null && Button(titleBar).Contains(x, y) ? TransferPanelPart.Button
        : titleBar && y >= 0 && y < TitleBarHeight && x >= 0 && x < Width ? TransferPanelPart.TitleBar
        : TransferPanelPart.None;

    internal static CairoImage Render(TransferPanelView view, bool titleBar, int scale) =>
        CairoImage.Draw(Width * scale, Height(titleBar) * scale, cr =>
        {
            cairo_scale(cr, scale, scale);
            Fill(cr, new PanelRect(0, 0, Width, Height(titleBar)), Background);
            var top = Top(titleBar);
            if (titleBar)
            {
                Fill(cr, new PanelRect(0, 0, Width, TitleBarHeight), TitleBarFill);
                Text(cr, TransferFormat.WindowTitle, 12, bold: true, Primary, Width, centreIn: new PanelRect(0, 0, Width, TitleBarHeight));
            }
            Text(cr, view.Title, 13, bold: true, Primary, NamesWidth, at: (Margin, top + 33));
            Text(cr, view.Subtitle, 11, bold: false, Secondary, NamesWidth, at: (Margin, top + 54));

            var bar = Bar(titleBar);
            Rounded(cr, bar, bar.Height / 2, Track);
            if (view.Fraction > 0) Rounded(cr, bar with { Width = bar.Width * Math.Clamp(view.Fraction, 0, 1) }, bar.Height / 2, Accent);

            Text(cr, view.Status, 10, bold: false, Secondary, StatusWidth, at: (Margin, top + 103));
            if (view.Button is not { } label) return;
            var button = Button(titleBar);
            Rounded(cr, button, 5, ButtonBorder);
            Rounded(cr, new PanelRect(button.X + 1, button.Y + 1, button.Width - 2, button.Height - 2), 4, ButtonFill);
            Text(cr, label, 12, bold: false, Primary, button.Width, centreIn: button);
        });

    // the text cut to the width with an ellipsis, never through a surrogate pair; as is when it fits
    internal static string Fit(nint cr, string text, double width)
    {
        if (Advance(cr, text) <= width) return text;
        // the longest prefix that fits with the ellipsis
        int fits = 0, over = text.Length;
        while (over - fits > 1)
        {
            var mid = (fits + over) / 2;
            if (Advance(cr, Cut(text, mid)) <= width) fits = mid;
            else over = mid;
        }
        return Cut(text, fits);
    }

    private static string Cut(string text, int length)
    {
        if (length > 0 && char.IsHighSurrogate(text[length - 1])) length--;
        return text[..length] + Ellipsis;
    }

    private static double Advance(nint cr, string text)
    {
        cairo_text_extents(cr, text, out var extents);
        return extents.x_advance;
    }

    private static double Top(bool titleBar) => titleBar ? TitleBarHeight : 0;

    // the text in the font, cut to the width: from a baseline's start, or centred in a rectangle
    private static void Text(nint cr, string text, double size, bool bold, Rgb colour, double width, (double X, double Y)? at = null, PanelRect? centreIn = null)
    {
        cairo_select_font_face(cr, FontFamily, CAIRO_FONT_SLANT_NORMAL, bold ? CAIRO_FONT_WEIGHT_BOLD : CAIRO_FONT_WEIGHT_NORMAL);
        cairo_set_font_size(cr, size);
        var fitted = Fit(cr, text, width);
        if (centreIn is { } box)
        {
            cairo_text_extents(cr, fitted, out var extents);
            at = (box.X + (box.Width - extents.x_advance) / 2, box.Y + (box.Height - extents.height) / 2 - extents.y_bearing);
        }
        var (x, y) = at!.Value;
        cairo_set_source_rgba(cr, colour.R, colour.G, colour.B, 1);
        cairo_move_to(cr, x, y);
        cairo_show_text(cr, fitted);
    }

    private static void Fill(nint cr, PanelRect rect, Rgb colour)
    {
        cairo_set_source_rgba(cr, colour.R, colour.G, colour.B, 1);
        cairo_rectangle(cr, rect.X, rect.Y, rect.Width, rect.Height);
        cairo_fill(cr);
    }

    private static void Rounded(nint cr, PanelRect rect, double radius, Rgb colour)
    {
        radius = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2);
        cairo_set_source_rgba(cr, colour.R, colour.G, colour.B, 1);
        cairo_new_sub_path(cr);
        cairo_arc(cr, rect.X + rect.Width - radius, rect.Y + radius, radius, -Math.PI / 2, 0);
        cairo_arc(cr, rect.X + rect.Width - radius, rect.Y + rect.Height - radius, radius, 0, Math.PI / 2);
        cairo_arc(cr, rect.X + radius, rect.Y + rect.Height - radius, radius, Math.PI / 2, Math.PI);
        cairo_arc(cr, rect.X + radius, rect.Y + radius, radius, Math.PI, 3 * Math.PI / 2);
        cairo_close_path(cr);
        cairo_fill(cr);
    }

    internal readonly record struct Rgb(double R, double G, double B);
}
