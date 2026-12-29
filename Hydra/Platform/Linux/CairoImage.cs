using System.Runtime.InteropServices;
using static Hydra.Platform.Linux.CairoNativeMethods;

namespace Hydra.Platform.Linux;

// a picture cairo drew on an ARGB32 image, put on an X drawable or into a Wayland shm buffer: the OSD's text (Osd) and
// the transfer panel (Draw). shared by the X11 and Wayland windows of both
internal sealed class CairoImage : IDisposable
{
    private nint _surface;

    internal int Width { get; }
    internal int Height { get; }
    internal int Stride => cairo_image_surface_get_stride(_surface);

    private CairoImage(nint surface, int width, int height)
    {
        _surface = surface;
        Width = width;
        Height = height;
    }

    // what drawing lacks: cairo; null when it has it
    internal static string? Missing()
    {
        try
        {
            using var probe = Osd("x", OsdStyle.EmSize);
            return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return "it needs cairo (libcairo.so.2)";
        }
    }

    // a picture of width by height pixels, drawn on transparency by draw (given the cairo context)
    internal static CairoImage Draw(int width, int height, Action<nint> draw)
    {
        var surface = cairo_image_surface_create(CAIRO_FORMAT_ARGB32, width, height);
        var cr = cairo_create(surface);
        try
        {
            if (cairo_status(cr) != CAIRO_STATUS_SUCCESS) throw new InvalidOperationException("cairo could not draw");
            draw(cr);
        }
        catch
        {
            cairo_surface_destroy(surface);
            throw;
        }
        finally
        {
            cairo_destroy(cr);
        }
        cairo_surface_flush(surface);
        return new CairoImage(surface, width, height);
    }

    // the OSD's text in OsdStyle's passes: a graduated dark glow, a near-white fill and a hard outline; null for text
    // with no ink
    internal static CairoImage? Osd(string text, double emSize)
    {
        var padding = OsdStyle.PaddingFor(emSize);

        var (x1, y1, x2, y2) = Extents(text, emSize);
        if (x2 <= x1 || y2 <= y1) return null;
        var width = (int)Math.Ceiling(x2 - x1) + padding * 2;
        var height = (int)Math.Ceiling(y2 - y1) + padding * 2;

        return Draw(width, height, cr =>
        {
            Path(cr, text, emSize, padding - x1, padding - y1);
            cairo_set_line_join(cr, CAIRO_LINE_JOIN_ROUND);
            foreach (var (widthFactor, alpha) in OsdStyle.GlowPasses)
            {
                cairo_set_source_rgba(cr, 0, 0, 0, alpha / 255.0);
                cairo_set_line_width(cr, emSize * widthFactor);
                cairo_stroke_preserve(cr);
            }
            const double grey = OsdStyle.FillGrey / 255.0;
            cairo_set_source_rgba(cr, grey, grey, grey, OsdStyle.FillAlpha / 255.0);
            cairo_fill_preserve(cr);
            cairo_set_source_rgba(cr, 0, 0, 0, OsdStyle.OutlineAlpha / 255.0);
            cairo_set_line_width(cr, 1);
            cairo_stroke(cr);
        });
    }

    // the image's bytes, row after row of Stride bytes
    internal byte[] Pixels()
    {
        var bytes = new byte[Stride * Height];
        Marshal.Copy(cairo_image_surface_get_data(_surface), bytes, 0, bytes.Length);
        return bytes;
    }

    // the image draws into an X drawable of the visual at the alpha: over the drawable `under` (of the same visual and
    // size) as it is, or, with none, onto transparency (an ARGB drawable a compositor blends)
    internal void PaintOnto(nint display, nint drawable, nint visual, nint under, double alpha)
    {
        var background = under == nint.Zero ? nint.Zero : cairo_xlib_surface_create(display, under, visual, Width, Height);
        try
        {
            Paint(cairo_xlib_surface_create(display, drawable, visual, Width, Height), background, alpha);
        }
        finally
        {
            if (background != nint.Zero) cairo_surface_destroy(background);
        }
    }

    // the image onto transparency at the alpha, in memory laid out as its own: premultiplied ARGB32 rows of stride
    // bytes, which is a Wayland ARGB8888 shm buffer's layout
    internal void PaintInto(nint pixels, int stride, double alpha) =>
        Paint(cairo_image_surface_create_for_data(pixels, CAIRO_FORMAT_ARGB32, Width, Height, stride), nint.Zero, alpha);

    // a second owner of the same image, disposed apart from this one
    internal CairoImage Keep() => new(cairo_surface_reference(_surface), Width, Height);

    public void Dispose()
    {
        if (_surface == nint.Zero) return;
        cairo_surface_destroy(_surface);
        _surface = nint.Zero;
    }

    // paints over the background, or transparency, then the image at the alpha; takes the target and destroys it
    private void Paint(nint target, nint background, double alpha)
    {
        var cr = cairo_create(target);
        try
        {
            cairo_set_operator(cr, CAIRO_OPERATOR_SOURCE);
            if (background == nint.Zero) cairo_set_source_rgba(cr, 0, 0, 0, 0);
            else cairo_set_source_surface(cr, background, 0, 0);
            cairo_paint(cr);
            cairo_set_operator(cr, CAIRO_OPERATOR_OVER);
            cairo_set_source_surface(cr, _surface, 0, 0);
            cairo_paint_with_alpha(cr, alpha);
            cairo_surface_flush(target);
        }
        finally
        {
            cairo_destroy(cr);
            cairo_surface_destroy(target);
        }
    }

    private static (double X1, double Y1, double X2, double Y2) Extents(string text, double emSize)
    {
        var surface = cairo_image_surface_create(CAIRO_FORMAT_ARGB32, 1, 1);
        var cr = cairo_create(surface);
        try
        {
            Path(cr, text, emSize, 0, 0);
            cairo_path_extents(cr, out var x1, out var y1, out var x2, out var y2);
            return (x1, y1, x2, y2);
        }
        finally
        {
            cairo_destroy(cr);
            cairo_surface_destroy(surface);
        }
    }

    private static void Path(nint cr, string text, double emSize, double x, double y)
    {
        cairo_select_font_face(cr, "sans-serif", CAIRO_FONT_SLANT_NORMAL, CAIRO_FONT_WEIGHT_BOLD);
        cairo_set_font_size(cr, emSize);
        cairo_move_to(cr, x, y);
        cairo_text_path(cr, text);
    }
}
