using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Separation;

/// <summary>One screen's numbers, as the operator sees them in the report.
/// <see cref="CoveragePercent"/> is the mean ink laid down over the design area: a tone counts as
/// its share, so it is the number that compares with the design's real ink.</summary>
public sealed record ChannelMetric(
    string Name,
    string InkHex,
    ChannelKind Kind,
    HalftoneStyle Style,
    int PressOrder,
    double CoveragePercent,
    double SolidPercent,
    double TonalPercent,
    double InkGrams);

/// <summary>
/// Objective numbers for a separation, so two settings can be compared instead of argued about:
/// how many screens, how much ink each one lays down, and how close the printed result is to the
/// design (SSIM on luminance plus mean ΔE2000).
/// </summary>
public sealed class SeparationMetrics
{
    public required int ChannelCount { get; init; }
    public required IReadOnlyList<ChannelMetric> Channels { get; init; }
    /// <summary>Ink of all screens together, in percent of the design area.</summary>
    public required double TotalInkPercent { get; init; }
    /// <summary>Structural similarity of the printed result to the design, 0..1.</summary>
    public required double Ssim { get; init; }
    public required double MeanDeltaE { get; init; }
    /// <summary>Pixels whose printed colour is within ΔE 5 of the design.</summary>
    public required double FaithfulPercent { get; init; }
    /// <summary>Share of inked pixels that print as a tone instead of solid.</summary>
    public required double TonalPercent { get; init; }
    public required int EmptyChannels { get; init; }
    /// <summary>Screens carrying less than 0.5% of the design — the "empty" channels to merge.</summary>
    public required int ThinChannels { get; init; }

    public static SeparationMetrics Compute(SeparationResult result, PixelBuffer source, Rgb? garment = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(source);

        int w = source.Width, h = source.Height;
        var composite = Output.PreviewRenderer.Composite(result, garment ?? result.Options.Garment.Color);
        int cw = composite.Width, chh = composite.Height;

        var channels = new List<ChannelMetric>();
        long totalPixels = (long)w * h;
        foreach (var ch in result.Channels)
        {
            long sum = 0, solid = 0, tonal = 0;
            var data = ch.Coverage.Data;
            for (int i = 0; i < data.Length; i++)
            {
                byte v = data[i];
                if (v == 0) continue;
                sum += v;
                if (v == 255) solid++;
                else tonal++;
            }
            double share = data.Length == 0 ? 0 : sum * 100.0 / 255.0 / data.Length;
            double solidPercent = totalPixels == 0 ? 0 : solid * 100.0 / totalPixels;
            double tonalPercent = totalPixels == 0 ? 0 : tonal * 100.0 / totalPixels;
            double grams = result.Ink.Channels.FirstOrDefault(c => c.Channel == ch.Name)?.InkGrams ?? 0;
            channels.Add(new ChannelMetric(ch.Name, ch.InkColor.ToHex(), ch.Kind, ch.Style, ch.PressOrder,
                Math.Round(share, 2), Math.Round(solidPercent, 2), Math.Round(tonalPercent, 2), grams));
        }

        var a = new double[w * h];
        var b = new double[w * h];
        double deltaESum = 0;
        long faithful = 0, samples = 0;
        int stride = Math.Max(1, (int)Math.Sqrt(w * (double)h / 60_000.0));
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var sa = source.GetRgb(x, y);
                int cx = Math.Min(cw - 1, x * cw / Math.Max(1, w));
                int cy = Math.Min(chh - 1, y * chh / Math.Max(1, h));
                var sb = composite.GetRgb(cx, cy);
                a[y * w + x] = sa.Luminance * 255.0;
                b[y * w + x] = sb.Luminance * 255.0;
                if (x % stride != 0 || y % stride != 0) continue;
                double dE = ColorMath.DeltaE(sa, sb);
                deltaESum += dE;
                if (dE < 5) faithful++;
                samples++;
            }
        }

        long inked = 0, tonalPixels = 0;
        for (int p = 0; p < w * h; p++)
        {
            bool any = false, tone = false;
            foreach (var ch in result.Channels)
            {
                if (ch.Kind == ChannelKind.Underbase) continue;
                byte v = ch.Coverage.Data[p];
                if (v == 0) continue;
                any = true;
                if (v < 255) tone = true;
            }
            if (any) inked++;
            if (tone) tonalPixels++;
        }

        return new SeparationMetrics
        {
            ChannelCount = result.Channels.Count,
            Channels = channels,
            TotalInkPercent = Math.Round(channels.Where(c => c.Kind != ChannelKind.Underbase).Sum(c => c.CoveragePercent), 2),
            Ssim = Math.Round(ComputeSsim(a, b, w, h, 8), 4),
            MeanDeltaE = Math.Round(deltaESum / Math.Max(1, samples), 2),
            FaithfulPercent = Math.Round(faithful * 100.0 / Math.Max(1, samples), 1),
            TonalPercent = inked == 0 ? 0 : Math.Round(tonalPixels * 100.0 / inked, 1),
            EmptyChannels = result.Channels.Count(c => c.Coverage.CountNonZero() == 0),
            ThinChannels = channels.Count(c => c.Kind != ChannelKind.Underbase && c.CoveragePercent < 0.5),
        };
    }

    /// <summary>SSIM on luminance with non-overlapping windows (Wang et al. 2004).</summary>
    public static double ComputeSsim(double[] a, double[] b, int width, int height, int window)
    {
        const double L = 255;
        double c1 = Math.Pow(0.01 * L, 2), c2 = Math.Pow(0.03 * L, 2);
        double total = 0;
        int count = 0;
        for (int y0 = 0; y0 + window <= height; y0 += window)
        {
            for (int x0 = 0; x0 + window <= width; x0 += window)
            {
                double meanA = 0, meanB = 0;
                for (int y = y0; y < y0 + window; y++)
                    for (int x = x0; x < x0 + window; x++)
                    {
                        meanA += a[y * width + x];
                        meanB += b[y * width + x];
                    }
                int n = window * window;
                meanA /= n;
                meanB /= n;

                double varA = 0, varB = 0, cov = 0;
                for (int y = y0; y < y0 + window; y++)
                    for (int x = x0; x < x0 + window; x++)
                    {
                        double da = a[y * width + x] - meanA;
                        double db = b[y * width + x] - meanB;
                        varA += da * da;
                        varB += db * db;
                        cov += da * db;
                    }
                int m = n - 1;
                varA /= m;
                varB /= m;
                cov /= m;

                total += ((2 * meanA * meanB + c1) * (2 * cov + c2)) /
                         ((meanA * meanA + meanB * meanB + c1) * (varA + varB + c2));
                count++;
            }
        }
        return count == 0 ? 0 : total / count;
    }
}
