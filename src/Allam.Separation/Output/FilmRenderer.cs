using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Layout;
using Allam.Separation.Separation;

namespace Allam.Separation.Output;

public sealed class FilmRenderOptions
{
    public Rgb InkColor { get; set; } = Rgb.Black;
    public bool DrawRegistration { get; set; } = true;
    public bool DrawLabel { get; set; } = true;
    public double LabelHeightMm { get; set; } = 3.0;
}

/// <summary>Renders one separated layer onto a full film page, marks and label included.</summary>
public static class FilmRenderer
{
    public static PixelBuffer Render(SeparationChannel channel, FilmLayout layout, SeparationOptions options, FilmRenderOptions? renderOptions = null)
    {
        var ro = renderOptions ?? new FilmRenderOptions();
        double dpi = layout.Dpi;
        var page = new PixelBuffer(layout.PageWidthPx, layout.PageHeightPx, dpi);
        page.Fill(Rgb.White);

        int px0 = layout.PrintXPx, py0 = layout.PrintYPx;
        int pw = layout.PrintWidthPx, ph = layout.PrintHeightPx;
        var coverage = channel.Coverage;

        HalftoneScreen? screen = channel.Style == HalftoneStyle.Solid
            ? null
            : new HalftoneScreen(dpi, channel.Lpi, channel.AngleDegrees, channel.Shape);

        double sx = coverage.Width / (double)Math.Max(1, pw);
        double sy = coverage.Height / (double)Math.Max(1, ph);

        for (int y = 0; y < ph; y++)
        {
            int py = py0 + y;
            if (py < 0 || py >= page.Height) continue;
            int cy = Math.Min(coverage.Height - 1, (int)(y * sy));
            for (int x = 0; x < pw; x++)
            {
                int px = px0 + x;
                if (px < 0 || px >= page.Width) continue;
                int cx = Math.Min(coverage.Width - 1, (int)(x * sx));
                byte cov = coverage.Data[cy * coverage.Width + cx];
                if (cov == 0) continue;

                bool ink = screen is null ? cov > 127 : screen.IsInk(x, y, cov);
                if (ink) page.SetRgb(px, py, ro.InkColor);
            }
        }

        if (ro.DrawRegistration && options.Registration.Enabled)
            DrawMarks(page, layout, options.Registration, ro.InkColor);

        if (ro.DrawLabel)
        {
            double pixel = ro.LabelHeightMm * dpi / 25.4 / 5.0;
            double marginPx = 2.0 * dpi / 25.4;
            RasterDraw.Text(page, channel.Label, marginPx, marginPx, Math.Max(1, pixel), ro.InkColor);
        }

        return page;
    }

    public static void DrawMarks(PixelBuffer page, FilmLayout layout, RegistrationOptions reg, Rgb ink)
    {
        double dpi = layout.Dpi;
        double stroke = Math.Max(1.0, reg.StrokeMm * dpi / 25.4);
        double size = reg.MarkSizeMm * dpi / 25.4;
        double half = size / 2.0;

        foreach (var mark in layout.Marks)
        {
            double cx = mark.CenterXmm * dpi / 25.4;
            double cy = mark.CenterYmm * dpi / 25.4;

            if (reg.Style is RegistrationMarkStyle.CrossWithCircle or RegistrationMarkStyle.CrossOnly)
            {
                RasterDraw.Line(page, cx - half, cy, cx + half, cy, stroke, ink);
                RasterDraw.Line(page, cx, cy - half, cx, cy + half, stroke, ink);
            }
            if (reg.Style is RegistrationMarkStyle.CrossWithCircle or RegistrationMarkStyle.CircleOnly)
                RasterDraw.Circle(page, cx, cy, half * 0.6, stroke, ink);
        }
    }
}
