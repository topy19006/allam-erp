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
    public static PixelBuffer Render(SeparationChannel channel, FilmLayout layout, SeparationOptions options, FilmRenderOptions? renderOptions = null, int tileIndex = 0)
    {
        var ro = renderOptions ?? new FilmRenderOptions();
        double dpi = layout.Dpi;
        var tile = layout.Tiles[Math.Clamp(tileIndex, 0, layout.Tiles.Count - 1)];
        var page = new PixelBuffer(layout.PageWidthPx, layout.PageHeightPx, dpi);
        page.Fill(Rgb.White);

        int px0 = layout.MmToPx(tile.PrintXmm), py0 = layout.MmToPx(tile.PrintYmm);
        int pw = layout.MmToPx(tile.PrintWidthMm), ph = layout.MmToPx(tile.PrintHeightMm);
        var coverage = channel.Coverage;

        // خطة الهافتون المحسوبة في المحرك هي المصدر الوحيد للفيلم: نفسها اللي بتغذي المعاينة
        // والتقرير، فمستحيل الفيلم يطلع حاجة والتقرير يقول حاجة تانية. لو القناة اتبنت بالإيد
        // (اختبار أو واجهة) بنبني الخطة من إعداداتها.
        var plan = channel.Plan ?? HalftonePlan.Build(dpi, channel.Lpi, channel.AngleDegrees, channel.Shape,
            channel.MinDotPercent, channel.MaxDotPercent, options.Film.DotGainPercent, 100, null,
            channel.Style != HalftoneStyle.Solid);
        if (Math.Abs(plan.Dpi - dpi) > 0.01) plan = plan.WithDpi(dpi);
        var screen = plan.Screen;

        double u0 = layout.DesignWidthMm <= 0 ? 0 : tile.SourceXmm / layout.DesignWidthMm;
        double u1 = layout.DesignWidthMm <= 0 ? 1 : (tile.SourceXmm + tile.SourceWidthMm) / layout.DesignWidthMm;
        double v0 = layout.DesignHeightMm <= 0 ? 0 : tile.SourceYmm / layout.DesignHeightMm;
        double v1 = layout.DesignHeightMm <= 0 ? 1 : (tile.SourceYmm + tile.SourceHeightMm) / layout.DesignHeightMm;

        for (int y = 0; y < ph; y++)
        {
            int py = py0 + y;
            if (py < 0 || py >= page.Height) continue;
            double v = v0 + (v1 - v0) * (ph <= 1 ? 0 : y / (double)(ph - 1));
            int cy = Math.Min(coverage.Height - 1, Math.Max(0, (int)(v * coverage.Height)));
            for (int x = 0; x < pw; x++)
            {
                int px = px0 + x;
                if (px < 0 || px >= page.Width) continue;
                double u = u0 + (u1 - u0) * (pw <= 1 ? 0 : x / (double)(pw - 1));
                int cx = Math.Min(coverage.Width - 1, Math.Max(0, (int)(u * coverage.Width)));
                byte cov = coverage.Data[cy * coverage.Width + cx];
                byte film = plan.FilmCoverage(cov);
                if (film == 0) continue;

                bool ink = screen is null ? film > 127 : screen.IsInk(x, y, film);
                if (ink) page.SetRgb(px, py, ro.InkColor);
            }
        }

        if (ro.DrawRegistration && options.Registration.Enabled)
            DrawMarks(page, tile.Marks, dpi, options.Registration, ro.InkColor);

        // الفيلم بيتسلّم معكوس للتعريض: الحبر لتحت والشبلونة تتعرّض من الضهر.
        if (options.Film.MirrorForExposure)
            MirrorHorizontally(page);

        if (ro.DrawLabel)
        {
            double pixel = ro.LabelHeightMm * dpi / 25.4 / 5.0;
            double marginPx = 2.0 * dpi / 25.4;
            string label = layout.IsTiled ? $"{channel.Label} /{tile.Index + 1}" : channel.Label;
            RasterDraw.Text(page, label, marginPx, marginPx, Math.Max(1, pixel), ro.InkColor);
        }

        return page;
    }

    public static IReadOnlyList<PixelBuffer> RenderAll(SeparationChannel channel, FilmLayout layout, SeparationOptions options, FilmRenderOptions? renderOptions = null)
        => layout.Tiles.Select((_, i) => Render(channel, layout, options, renderOptions, i)).ToList();

    /// <summary>قلب الصفحة أفقيًا: كل بكسل يقابل اللي على الناحية التانية من نفس السطر.</summary>
    public static void MirrorHorizontally(PixelBuffer page)
    {
        var data = page.Data;
        int w = page.Width, h = page.Height;
        for (int y = 0; y < h; y++)
        {
            int row = y * w * 4;
            for (int x = 0; x < w / 2; x++)
            {
                int a = row + x * 4;
                int b = row + (w - 1 - x) * 4;
                for (int k = 0; k < 4; k++)
                {
                    byte tmp = data[a + k];
                    data[a + k] = data[b + k];
                    data[b + k] = tmp;
                }
            }
        }
    }

    public static void DrawMarks(PixelBuffer page, IReadOnlyList<RegistrationMark> marks, double dpi, RegistrationOptions reg, Rgb ink)
    {
        double stroke = Math.Max(1.0, reg.StrokeMm * dpi / 25.4);
        double size = reg.MarkSizeMm * dpi / 25.4;
        double half = size / 2.0;

        foreach (var mark in marks)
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
