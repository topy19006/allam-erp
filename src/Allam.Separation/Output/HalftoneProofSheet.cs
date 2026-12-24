using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Halftone;

namespace Allam.Separation.Output;

public sealed class HalftoneProofOptions
{
    public double Dpi { get; set; } = 600;
    /// <summary>عرض كل مربع درجة (مم) — ١٤ مم بتوري ٢٥ نقطة عند ٤٥ LPI.</summary>
    public double SwatchMm { get; set; } = 14;
    public double RowHeightMm { get; set; } = 16;
    public double LabelWidthMm { get; set; } = 46;
    public int Steps { get; set; } = 11;
    /// <summary>فراغ بين مربعات الدرجات (مم) عشان العين تفصل بينهم.</summary>
    public double GapMm { get; set; } = 1.2;
    public Rgb Paper { get; set; } = Rgb.White;
    public Rgb Ink { get; set; } = Rgb.Black;
}

/// <summary>
/// ورقة بروفة الهافتون: صف لكل شبلونة، وفيه سلم درجات ٠–١٠٠٪ بالنقط الحقيقية (نفس LPI
/// والزاوية والشكل والتعويض)، مع سطر بيانات فوقه. دي «شوف النتيجة قبل الطباعة» — نفس اللي
/// هيطلع على الفيلم بالظبط، بيتفرّج عليه على الشاشة أو يتطبع على ورق.
/// </summary>
public static class HalftoneProofSheet
{
    public static PixelBuffer Render(IReadOnlyList<(string Label, HalftonePlan Plan)> rows, HalftoneProofOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var o = options ?? new HalftoneProofOptions();
        double dpi = o.Dpi <= 0 ? 600 : o.Dpi;
        int steps = Math.Clamp(o.Steps, 2, 21);

        int labelPx = (int)Math.Round(o.LabelWidthMm * dpi / 25.4);
        int swatchPx = (int)Math.Round(o.SwatchMm * dpi / 25.4);
        int gapPx = (int)Math.Round(o.GapMm * dpi / 25.4);
        int rowPx = (int)Math.Round(o.RowHeightMm * dpi / 25.4);
        int headerPx = (int)Math.Round(6 * dpi / 25.4);
        int marginPx = (int)Math.Round(3 * dpi / 25.4);

        int width = labelPx + (swatchPx + gapPx) * steps + marginPx * 2;
        int height = headerPx + rowPx * Math.Max(1, rows.Count) + marginPx * 2;
        var page = new PixelBuffer(width, height, dpi);
        page.Fill(o.Paper);

        double text = Math.Max(1.0, 1.6 * dpi / 25.4 / 5.0);

        // سلم الدرجات فوق: ٠ ١٠ ٢٠ ... ١٠٠
        for (int i = 0; i < steps; i++)
        {
            int percent = (int)Math.Round(i * 100.0 / (steps - 1));
            RasterDraw.Text(page, percent.ToString(), marginPx + labelPx + i * (swatchPx + gapPx) + 2, marginPx, text, o.Ink);
        }

        for (int r = 0; r < rows.Count; r++)
        {
            var (label, plan) = rows[r];
            int top = marginPx + headerPx + r * rowPx;
            string summary = $"{label} {plan.Lpi:0}LPI {plan.AngleDegrees:0}DEG {plan.Shape} G{plan.DotGainPercent:0} S{plan.DotStrengthPercent:0} {plan.MinDotPercent:0}-{plan.MaxDotPercent:0}";
            RasterDraw.Text(page, summary, marginPx, top + 2, text, o.Ink);

            for (int i = 0; i < steps; i++)
            {
                int percent = (int)Math.Round(i * 100.0 / (steps - 1));
                byte coverage = (byte)Math.Clamp((int)Math.Round(percent / 100.0 * 255.0), 0, 255);
                byte film = plan.FilmCoverage(coverage);
                if (film == 0) continue;

                int x0 = marginPx + labelPx + i * (swatchPx + gapPx);
                var screen = plan.Screen;
                for (int y = 0; y < rowPx; y++)
                {
                    int py = top + y;
                    if (py < 0 || py >= height) continue;
                    for (int x = 0; x < swatchPx; x++)
                    {
                        int px = x0 + x;
                        if (px < 0 || px >= width) continue;
                        bool ink = screen is null ? film > 127 : screen.IsInk(px, py, film);
                        if (ink) page.SetRgb(px, py, o.Ink);
                    }
                }
            }
        }

        return page;
    }

    public static void Save(IReadOnlyList<(string Label, HalftonePlan Plan)> rows, string path, HalftoneProofOptions? options = null)
        => PngExporter.Save(Render(rows, options), path);
}
