using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Analysis;

/// <summary>إزاي بنخزّن تعيين اللون لكل بكسل بعد ما نحسبه.</summary>
public enum IndexStorage
{
    /// <summary>مصفوفة <c>int[]</c> (٤ بايت/بكسل) — الافتراضي القديم.</summary>
    Int32,
    /// <summary>خريطة <c>byte[]</c> (بايت/بكسل، ٢٥٥ = شفاف) — نفس التعيين بأقل ذاكرة.</summary>
    Byte,
    /// <summary>من غير تخزين: العدّاد بس.</summary>
    None,
}

public sealed class QuantizedImage
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required IReadOnlyList<Rgb> Palette { get; init; }
    /// <summary>Palette index per pixel, -1 for transparent. فاضي لو التخزين مش Int32.</summary>
    public required int[] Index { get; init; }
    /// <summary>خريطة اللون (بايت/بكسل، ٢٥٥ = شفاف) — موجودة لو التخزين Byte.</summary>
    public byte[]? IndexMap { get; init; }
    public required long[] Counts { get; init; }
}

/// <summary>
/// Palette pipeline: detect the flat inks, then reduce (median cut + k-means) when there are more
/// colours than the press can carry, then build the per-pixel index map.
/// </summary>
public static class ColorQuantizer
{
    /// <param name="storage">إزاي نخزّن التعيين: <c>Int32</c> (الافتراضي)، <c>Byte</c> (بايت/بكسل)،
    /// أو <c>None</c>. التعيين نفسه في الحالات كلها واحد (DeltaE2000 ومرور واحد).</param>
    public static QuantizedImage Quantize(PixelBuffer image, int maxColors, byte alphaThreshold = 8, double minShare = 0.001, IndexStorage storage = IndexStorage.Int32)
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
                Index = storage == IndexStorage.Int32
                    ? Enumerable.Repeat(-1, image.Width * image.Height).ToArray()
                    : Array.Empty<int>(),
                IndexMap = storage == IndexStorage.Byte
                    ? Enumerable.Repeat((byte)255, image.Width * image.Height).ToArray()
                    : null,
                Counts = Array.Empty<long>(),
            };
        }

        var palette = buckets.Select(b => b.Color).ToList();
        return BuildIndex(image, palette, alphaThreshold, storage);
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

    public static QuantizedImage BuildIndex(PixelBuffer image, IReadOnlyList<Rgb> palette, byte alphaThreshold = 8, IndexStorage storage = IndexStorage.Int32)
    {
        int n = image.Width * image.Height;
        var index = storage == IndexStorage.Int32 ? new int[n] : Array.Empty<int>();
        var map = storage == IndexStorage.Byte ? new byte[n] : null;
        var counts = new long[palette.Count];
        var paletteLab = palette.Select(ColorMath.ToLab).ToArray();

        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                int p = y * image.Width + x;
                if (image.GetAlpha(x, y) < alphaThreshold)
                {
                    if (map is not null) map[p] = 255;
                    else if (index.Length > 0) index[p] = -1;
                    continue;
                }
                var lab = ColorMath.ToLab(image.GetRgb(x, y));
                int best = 0;
                double bestD = double.MaxValue;
                for (int c = 0; c < palette.Count; c++)
                {
                    double d = ColorMath.DeltaE2000(lab, paletteLab[c]);
                    if (d < bestD) { bestD = d; best = c; }
                }
                if (map is not null) map[p] = (byte)best;
                else if (index.Length > 0) index[p] = best;
                counts[best]++;
            }
        }

        return new QuantizedImage
        {
            Width = image.Width,
            Height = image.Height,
            Palette = palette,
            Index = index,
            IndexMap = map,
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

    /// <summary>پاليت من عيّنة بس (من غير مصفوفة فهرس بحجم الصورة) — للصور الكبيرة.</summary>
    public static IReadOnlyList<Rgb> PaletteFromSamples(PixelBuffer image, int maxColors, byte alphaThreshold = 128, double minShare = 0.001)
    {
        var quantized = Quantize(image, maxColors, alphaThreshold, minShare);
        return quantized.Palette;
    }

    /// <summary>
    /// ماسك لون واحد من الپاليت من غير ما نبني مصفوفة فهرس (٤ بايت/بكسل) — بنحسب أقرب لون
    /// لكل بكسل وقت المرور. أبطأ شوية لكن الذاكرة تفضل ١ بايت/بكسل.
    /// </summary>
    public static Mask MaskForColor(PixelBuffer image, IReadOnlyList<Rgb> palette, int index, byte alphaThreshold = 128)
    {
        if (index < 0 || index >= palette.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var mask = new Mask(image.Width, image.Height);
        var paletteLab = palette.Select(ColorMath.ToLab).ToArray();
        // مسافة إقليدية في Lab (أسرع بكتير من DeltaE2000 وبكافية لتعيين البكسل للون)
        var paletteL = paletteLab.Select(l => l.L).ToArray();
        var paletteA = paletteLab.Select(l => l.A).ToArray();
        var paletteB = paletteLab.Select(l => l.B).ToArray();

        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                if (image.GetAlpha(x, y) < alphaThreshold) continue;
                var lab = ColorMath.ToLab(image.GetRgb(x, y));
                double best = double.MaxValue;
                int bestIndex = 0;
                for (int c = 0; c < paletteLab.Length; c++)
                {
                    double dl = lab.L - paletteL[c], da = lab.A - paletteA[c], db = lab.B - paletteB[c];
                    double d = dl * dl + da * da + db * db;
                    if (d < best) { best = d; bestIndex = c; }
                }
                if (bestIndex == index) mask.Data[y * image.Width + x] = 255;
            }
        return mask;
    }

    /// <summary>
    /// خريطة لون لكل بكسل (بايت واحد لكل بكسل، ٢٥٥ = شفاف) — بديل مصفوفة الفهرس
    /// (٤ بايت/بكسل) عشان الصور الكبيرة. المرور بيحصل مرة واحدة لكل الپاليت.
    /// <paramref name="deltaE2000"/> = true بيستخدم نفس حساب <see cref="BuildIndex"/> بالظبط
    /// (DeltaE2000، وأول لون بيفوز في التعادل) فالنتيجة بتطلع مطابقة وبتوفر ٣ بايت/بكسل.
    /// </summary>
    public static byte[] BuildIndexMap(PixelBuffer image, IReadOnlyList<Rgb> palette, byte alphaThreshold = 128, bool deltaE2000 = false)
    {
        if (palette.Count >= 255) throw new ArgumentOutOfRangeException(nameof(palette), "خريطة البايت بتشيل ٢٥٤ لون كتير.");
        var map = new byte[image.Width * image.Height];
        var paletteLab = palette.Select(ColorMath.ToLab).ToArray();
        var paletteL = paletteLab.Select(l => l.L).ToArray();
        var paletteA = paletteLab.Select(l => l.A).ToArray();
        var paletteB = paletteLab.Select(l => l.B).ToArray();

        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                int p = y * image.Width + x;
                if (image.GetAlpha(x, y) < alphaThreshold) { map[p] = 255; continue; }
                var lab = ColorMath.ToLab(image.GetRgb(x, y));
                double best = double.MaxValue;
                int bestIndex = 0;
                for (int c = 0; c < paletteLab.Length; c++)
                {
                    double d;
                    if (deltaE2000)
                    {
                        d = ColorMath.DeltaE2000(lab, paletteLab[c]);
                    }
                    else
                    {
                        double dl = lab.L - paletteL[c], da = lab.A - paletteA[c], db = lab.B - paletteB[c];
                        d = dl * dl + da * da + db * db;
                    }
                    if (d < best) { best = d; bestIndex = c; }
                }
                map[p] = (byte)bestIndex;
            }
        return map;
    }

    /// <summary>ماسك لون من خريطة اللون (بايت/بكسل) — سريع ومن غير حسابات ألوان.</summary>
    public static Mask MaskFromIndexMap(byte[] map, int width, int height, int index)
    {
        var mask = new Mask(width, height);
        FillMaskFromIndexMap(map, index, mask);
        return mask;
    }

    /// <summary>يملا ماسك موجود من خريطة اللون — بيوفّر تخصيص ماسك جديد لكل لون.</summary>
    public static void FillMaskFromIndexMap(byte[] map, int index, Mask target)
    {
        byte wanted = (byte)index;
        var data = target.Data;
        for (int i = 0; i < map.Length; i++)
            data[i] = map[i] == wanted ? (byte)255 : (byte)0;
    }
}
