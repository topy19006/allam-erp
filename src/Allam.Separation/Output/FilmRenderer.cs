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

        HalftoneScreen? screen = channel.Style == HalftoneStyle.Solid
            ? null
            : new HalftoneScreen(dpi, channel.Lpi, channel.AngleDegrees, channel.Shape, options.Film.DotGainPercent);

        int minByte = (int)Math.Round(channel.MinDotPercent / 100.0 * 255);
        int maxByte = (int)Math.Round(channel.MaxDotPercent / 100.0 * 255);
        if (minByte > maxByte) minByte = maxByte;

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
                if (cov == 0) continue;

                if (cov < minByte) continue;
                bool ink;
                if (cov >= maxByte) ink = true;
                else if (screen is null) ink = cov > 127;
                else ink = screen.IsInk(x, y, cov);
                if (ink) page.SetRgb(px, py, ro.InkColor);
            }
        }

        if (ro.DrawRegistration && options.Registration.Enabled)
            DrawMarks(page, tile.Marks, dpi, options.Registration, ro.InkColor);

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
