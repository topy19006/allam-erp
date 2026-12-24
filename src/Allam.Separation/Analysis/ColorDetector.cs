using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Analysis;

/// <summary>
/// Finds the flat colours a screen-print design actually uses. Spot art is made of a handful of
/// solid inks, so a binned histogram recovers them exactly instead of approximating them; the
/// remaining tone is handed to median cut and k-means.
/// </summary>
public static class ColorDetector
{
    private const int Bits = 5;             // 32 levels per channel
    private const double MergeDeltaE = 2.5; // bins closer than this are the same ink
    private const int MaxSamples = 600_000;

    public static List<ColorBucket> Detect(PixelBuffer image, double minShare = 0.001, byte alphaThreshold = 8)
    {
        int shift = 8 - Bits;
        var sums = new Dictionary<int, (long R, long G, long B, long Count)>();
        long total = (long)image.Width * image.Height;
        int step = total > MaxSamples ? (int)Math.Ceiling(Math.Sqrt(total / (double)MaxSamples)) : 1;

        for (int y = 0; y < image.Height; y += step)
        {
            for (int x = 0; x < image.Width; x += step)
            {
                if (image.GetAlpha(x, y) < alphaThreshold) continue;
                var c = image.GetRgb(x, y);
                int key = ((c.R >> shift) << (Bits * 2)) | ((c.G >> shift) << Bits) | (c.B >> shift);
                if (sums.TryGetValue(key, out var acc))
                    sums[key] = (acc.R + c.R, acc.G + c.G, acc.B + c.B, acc.Count + 1);
                else
                    sums[key] = (c.R, c.G, c.B, 1);
            }
        }

        var bins = sums.Values
            .Select(v => new ColorBucket(
                new Rgb((byte)(v.R / v.Count), (byte)(v.G / v.Count), (byte)(v.B / v.Count)),
                v.Count))
            .OrderByDescending(b => b.PixelCount)
            .ToList();

        long sampled = bins.Sum(b => b.PixelCount);
        long minPixels = Math.Max(1, (long)(sampled * minShare));

        var accepted = new List<ColorBucket>();
        foreach (var bin in bins)
        {
            if (bin.PixelCount < minPixels) continue;
            int match = -1;
            for (int i = 0; i < accepted.Count; i++)
            {
                if (ColorMath.DeltaE(accepted[i].Color, bin.Color) < MergeDeltaE) { match = i; break; }
            }
            if (match >= 0)
            {
                var a = accepted[match];
                long n = a.PixelCount + bin.PixelCount;
                accepted[match] = new ColorBucket(
                    new Rgb(
                        (byte)((a.Color.R * a.PixelCount + bin.Color.R * bin.PixelCount) / n),
                        (byte)((a.Color.G * a.PixelCount + bin.Color.G * bin.PixelCount) / n),
                        (byte)((a.Color.B * a.PixelCount + bin.Color.B * bin.PixelCount) / n)),
                    n);
            }
            else
            {
                accepted.Add(bin);
            }
        }

        accepted.Sort((a, b) => b.PixelCount.CompareTo(a.PixelCount));
        return accepted;
    }
}
