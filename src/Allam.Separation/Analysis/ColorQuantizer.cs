using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Analysis;

public sealed class QuantizedImage
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required IReadOnlyList<Rgb> Palette { get; init; }
    /// <summary>Palette index per pixel, -1 for transparent.</summary>
    public required int[] Index { get; init; }
    public required long[] Counts { get; init; }
}

/// <summary>
/// Palette pipeline: detect the flat inks, then reduce (median cut + k-means) when there are more
/// colours than the press can carry, then build the per-pixel index map.
/// </summary>
public static class ColorQuantizer
{
    public static QuantizedImage Quantize(PixelBuffer image, int maxColors, byte alphaThreshold = 8, double minShare = 0.001)
    {
        if (maxColors < 1) throw new ArgumentOutOfRangeException(nameof(maxColors));

        var detected = ColorDetector.Detect(image, minShare, alphaThreshold);
        List<ColorBucket> buckets;

        if (detected.Count == 0)
        {
            buckets = MedianCut.Quantize(image, maxColors, alphaThreshold);
        }
        else if (detected.Count <= maxColors)
        {
            buckets = RefineDetected(image, detected, alphaThreshold);
        }
        else
        {
            var seeds = detected.Take(maxColors).Select(b => b.Color).ToList();
            var (centers, counts) = KMeans.Refine(SampleOpaque(image, alphaThreshold), seeds);
            buckets = new List<ColorBucket>();
            for (int i = 0; i < centers.Length; i++)
                if (counts[i] > 0) buckets.Add(new ColorBucket(centers[i], counts[i]));
        }

        if (buckets.Count == 0)
        {
            return new QuantizedImage
            {
                Width = image.Width,
                Height = image.Height,
                Palette = Array.Empty<Rgb>(),
                Index = Enumerable.Repeat(-1, image.Width * image.Height).ToArray(),
                Counts = Array.Empty<long>(),
            };
        }

        var palette = buckets.Select(b => b.Color).ToList();
        return BuildIndex(image, palette, alphaThreshold);
    }

    /// <summary>Polishes the detected inks with one k-means pass so edge blends do not shift them.</summary>
    private static List<ColorBucket> RefineDetected(PixelBuffer image, List<ColorBucket> detected, byte alphaThreshold)
    {
        var samples = SampleOpaque(image, alphaThreshold);
        var seeds = detected.Select(b => b.Color).ToList();
        var (centers, counts) = KMeans.Refine(samples, seeds, 12);

        var result = new List<ColorBucket>();
        for (int i = 0; i < centers.Length; i++)
            if (counts[i] > 0) result.Add(new ColorBucket(centers[i], counts[i]));
        return result.Count > 0 ? result : detected;
    }

    private static List<Rgb> SampleOpaque(PixelBuffer image, byte alphaThreshold)
    {
        var samples = new List<Rgb>();
        long total = (long)image.Width * image.Height;
        int step = total > 200_000 ? (int)Math.Ceiling(Math.Sqrt(total / 200_000.0)) : 1;
        for (int y = 0; y < image.Height; y += step)
            for (int x = 0; x < image.Width; x += step)
                if (image.GetAlpha(x, y) >= alphaThreshold)
                    samples.Add(image.GetRgb(x, y));
        return samples;
    }

    public static QuantizedImage BuildIndex(PixelBuffer image, IReadOnlyList<Rgb> palette, byte alphaThreshold = 8)
    {
        int n = image.Width * image.Height;
        var index = new int[n];
        var counts = new long[palette.Count];
        var paletteLab = palette.Select(ColorMath.ToLab).ToArray();

        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                int p = y * image.Width + x;
                if (image.GetAlpha(x, y) < alphaThreshold) { index[p] = -1; continue; }
                var lab = ColorMath.ToLab(image.GetRgb(x, y));
                int best = 0;
                double bestD = double.MaxValue;
                for (int c = 0; c < palette.Count; c++)
                {
                    double d = ColorMath.DeltaE2000(lab, paletteLab[c]);
                    if (d < bestD) { bestD = d; best = c; }
                }
                index[p] = best;
                counts[best]++;
            }
        }

        return new QuantizedImage
        {
            Width = image.Width,
            Height = image.Height,
            Palette = palette,
            Index = index,
            Counts = counts,
        };
    }

    public static Mask MaskFor(QuantizedImage image, int paletteIndex)
    {
        var mask = new Mask(image.Width, image.Height);
        for (int i = 0; i < image.Index.Length; i++)
            mask.Data[i] = image.Index[i] == paletteIndex ? (byte)255 : (byte)0;
        return mask;
    }
}
