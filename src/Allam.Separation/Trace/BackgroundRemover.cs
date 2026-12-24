using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Masks;

namespace Allam.Separation.Trace;

public enum BackgroundMode
{
    /// <summary>مافيش إزالة — الصورة زي ما هي.</summary>
    None,
    /// <summary>خلفية سادة أو فاتحة (أبيض/رمادي) بتتشال باللون المكتشف.</summary>
    Solid,
    /// <summary>خلفية فاتحة بس (أفتح من حد معين).</summary>
    Light,
    /// <summary>تلقائي: يجرب السادة الأول، ولو مش سادة يشتغل على التدرّج والاستمرارية.</summary>
    Auto,
}

public sealed class BackgroundOptions
{
    public BackgroundMode Mode { get; set; } = BackgroundMode.Auto;
    /// <summary>لون خلفية صريح بدل الاكتشاف التلقائي.</summary>
    public Rgb? SampleColor { get; set; }
    /// <summary>تسامح اللون (DeltaE2000) — كل ما زاد شال أكتر.</summary>
    public double ToleranceDeltaE { get; set; } = 12;
    /// <summary>تسامح أوسع للتدرّجات في الوضع التلقائي (فرق بين البكسل وجاره).</summary>
    public double GradientToleranceDeltaE { get; set; } = 6;
    /// <summary>حد التوقف عند الحواف القوية — بيمنع الخلفية إنها تتسرّب للتصميم.</summary>
    public double EdgeStopDeltaE { get; set; } = 28;
    /// <summary>نسبة عرض الإطار اللي بتتقري منه الخلفية (٪ من أصغر ضلع).</summary>
    public double BorderSamplePercent { get; set; } = 6;
    /// <summary>أقل نصيب للون الخلفية عشان يتحسب سادة.</summary>
    public double SolidShareMinimum { get; set; } = 0.55;
    /// <summary>في الوضع التلقائي بنقبل خلفية سادة بنصيب أقل (٠.٣٥) قبل ما نجرّب التدرّج،
    /// لأن الإزالة السادة أأمن: بتشيل لون واحد متصل بالحدود بس.</summary>
    public double AutoSolidShareMinimum { get; set; } = 0.35;
    /// <summary>أقصى نسبة إزالة نقبلها في المسار التلقائي (التدرّج). لو عدّتها الإزالة بتتلغي
    /// ونرجّع الصورة الأصلية — التصميم ما يضيعش أبدًا.</summary>
    public double MaxAutoRemovedPercent { get; set; } = 95;
    /// <summary>الخلفية الفاتحة لازم تكون أفتح من كده (0..1).</summary>
    public double LightLuminanceMinimum { get; set; } = 0.5;
    /// <summary>نعومة الحافة بالبكسل (0 = حافة حادة، مناسب للفصل والتتبع).</summary>
    public double FeatherPx { get; set; } = 0.6;
    /// <summary>يشيل الجزر الصغيرة اللي بتفضل بعد الإزالة.</summary>
    public bool RemoveIslands { get; set; } = true;
    public double MinIslandAreaMm2 { get; set; } = 0.2;

    /// <summary>نسخة من الإعدادات — بتستخدم في التتبع لما يحتاج يعدّل الإزالة مؤقتًا.</summary>
    public BackgroundOptions Clone() => (BackgroundOptions)MemberwiseClone();
}

public sealed class BackgroundRemovalResult
{
    public required PixelBuffer Output { get; init; }
    /// <summary>255 = بيتطبع، 0 = اتشال.</summary>
    public required Mask Foreground { get; init; }
    public Rgb DetectedColor { get; init; }
    public bool SolidDetected { get; init; }
    public string ModeUsed { get; init; } = "none";
    public double RemovedPercent { get; init; }
    /// <summary>الإزالة التلقائية كانت هتضيّع التصميم فاتلغت ورجّعنا الأصل.</summary>
    public bool OverRemovalDetected { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
}

/// <summary>
/// إزالة الخلفية: بتقري إطار الصورة تعرف لون الخلفية، وبتفشي من الحدود للداخل (flood fill)
/// فالأبيض اللي جوّه التصميم ما بيتشالش. الوضع التلقائي بيكمّل على التدرّج (استمرارية محلية)
/// وبيقف عند الحواف القوية، فخلفيات الاستوديو المتدرّجة بتتشال والتصميم بيفضل.
/// </summary>
public static class BackgroundRemover
{
    public static BackgroundRemovalResult Remove(PixelBuffer image, BackgroundOptions? options = null)
    {
        options ??= new BackgroundOptions();
        if (options.Mode == BackgroundMode.None)
        {
            return new BackgroundRemovalResult
            {
                Output = image.Clone(),
                Foreground = Mask.FromPredicate(image.Width, image.Height,
                    (x, y) => image.GetAlpha(x, y) >= 128 ? (byte)255 : (byte)0),
                ModeUsed = "none",
            };
        }

        var notes = new List<string>();

        // صورة أصلاً بخلفية شفافة (SVG أو PNG مصدّر)؟ مفيش خلفية تتشال
        var borderProbe = SampleBorder(image, options.BorderSamplePercent);
        if (borderProbe.Count > 0)
        {
            int transparentBorder = 0;
            foreach (int p in borderProbe)
                if (image.Data[p * 4 + 3] < 8) transparentBorder++;
            // الشفافية موجودة أصلاً (SVG/PNG مصدّر)؟ الخلفية هي الشفافية نفسها
            int transparentSample = 0, sampleCount = 0;
            for (int y = 0; y < image.Height; y += 4)
                for (int x = 0; x < image.Width; x += 4)
                {
                    sampleCount++;
                    if (image.GetAlpha(x, y) < 8) transparentSample++;
                }
            double transparentShare = sampleCount > 0 ? (double)transparentSample / sampleCount : 0;
            if (transparentBorder >= borderProbe.Count * 0.5 || transparentShare >= 0.05)
            {
                notes.Add("الصورة أصلاً بخلفية شفافة — مفيش إزالة مطلوبة، الشفافية هي الخلفية.");
                return new BackgroundRemovalResult
                {
                    Output = image.Clone(),
                    Foreground = Mask.FromPredicate(image.Width, image.Height,
                        (x, y) => image.GetAlpha(x, y) >= 128 ? (byte)255 : (byte)0),
                    ModeUsed = "transparent",
                    Notes = notes,
                };
            }
        }

        var border = borderProbe;
        Rgb? detected = options.SampleColor;
        double share = 0;
        if (detected is null)
        {
            (detected, share) = DominantBorderColor(image, border);
            double bar = options.Mode == BackgroundMode.Auto
                ? Math.Min(options.SolidShareMinimum, options.AutoSolidShareMinimum)
                : options.SolidShareMinimum;
            if (detected is { } c && share < bar)
            {
                notes.Add($"لون الحدود مش سادة ({share:P0} من الإطار) — جرّبت التدرّج والاستمرارية.");
                detected = null;
            }
        }
        else
        {
            share = 1;
        }

        bool light = detected is { } dc && dc.Luminance >= options.LightLuminanceMinimum;
        if (options.Mode == BackgroundMode.Light && detected is not null && !light)
        {
            notes.Add("الخلفية المكتشفة غامقة، ووضع «فاتحة بس» مش هيشيلها.");
            detected = null;
        }

        var keep = new bool[image.Width * image.Height];
        string modeUsed;
        if (detected is { } background)
        {
            modeUsed = "solid";
            FloodFromBorder(image, keep, background, options, useGradient: false);
        }
        else
        {
            modeUsed = "auto";
            var seed = border.Count > 0
                ? image.GetRgb(border[0] % image.Width, border[0] / image.Width)
                : Rgb.White;
            FloodFromBorder(image, keep, seed, options, useGradient: true);
        }

        var mask = new Mask(image.Width, image.Height);
        long kept = 0;
        for (int i = 0; i < keep.Length; i++)
        {
            mask.Data[i] = keep[i] ? (byte)255 : (byte)0;
            if (keep[i]) kept++;
        }

        if (options.RemoveIslands)
        {
            long removed = RemoveSmallIslands(mask, image.Dpi, options.MinIslandAreaMm2);
            if (removed > 0) notes.Add($"اتشال {removed} جزيرة صغيرة أقل من {options.MinIslandAreaMm2:0.##} مم².");
        }

        double removedPercent = 100.0 * (keep.Length - kept) / Math.Max(1, keep.Length);

        // المسار التلقائي (التدرّج) لو شال الصورة كلها، يبقى الخلفية مش سادة والتصميم هضاع — نرجّع الأصل
        if (modeUsed == "auto" && removedPercent > options.MaxAutoRemovedPercent)
        {
            notes.Add($"الإزالة التلقائية كانت هتشيل {removedPercent:0.#}% من الصورة — رجعت الأصل. الخلفية مش سادة، اختار لون الخلفية يدوي.");
            return new BackgroundRemovalResult
            {
                Output = image.Clone(),
                Foreground = Mask.FromPredicate(image.Width, image.Height,
                    (x, y) => image.GetAlpha(x, y) >= 128 ? (byte)255 : (byte)0),
                DetectedColor = detected ?? Rgb.White,
                SolidDetected = false,
                ModeUsed = "skipped",
                RemovedPercent = 0,
                OverRemovalDetected = true,
                Notes = notes,
            };
        }

        var output = ComposeAlpha(image, mask, options.FeatherPx);
        notes.Add($"اتشال {removedPercent:0.#}% من البكسلات ({(detected is { } cc ? cc.ToHex() : "خلفية متدرّجة")}).");

        return new BackgroundRemovalResult
        {
            Output = output,
            Foreground = mask,
            DetectedColor = detected ?? Rgb.White,
            SolidDetected = detected is not null,
            ModeUsed = modeUsed,
            RemovedPercent = removedPercent,
            Notes = notes,
        };
    }

    /// <summary>بيكتشف لون الخلفية السادة من إطار الصورة (بيرجع null لو مفيش لون غالب).</summary>
    public static Rgb? DetectSolidBackground(PixelBuffer image, double borderSamplePercent = 6, double minShare = 0.55)
    {
        var border = SampleBorder(image, borderSamplePercent);
        var (color, share) = DominantBorderColor(image, border);
        return share >= minShare ? color : null;
    }

    private static List<int> SampleBorder(PixelBuffer image, double percent)
    {
        int band = Math.Max(1, (int)Math.Round(Math.Min(image.Width, image.Height) * Math.Clamp(percent, 0.5, 50) / 100.0));
        var indices = new List<int>();
        for (int y = 0; y < image.Height; y++)
        {
            bool rowBand = y < band || y >= image.Height - band;
            for (int x = 0; x < image.Width; x++)
            {
                if (rowBand || x < band || x >= image.Width - band)
                    indices.Add(y * image.Width + x);
            }
        }
        return indices;
    }

    /// <summary>يجمّع ألوان الإطار في دِلاء كويسة وياخد أكبر دلو.</summary>
    private static (Rgb? Color, double Share) DominantBorderColor(PixelBuffer image, List<int> border)
    {
        if (border.Count == 0) return (null, 0);
        var counts = new Dictionary<int, int>();
        long r = 0, g = 0, b = 0;
        foreach (int p in border)
        {
            int x = p % image.Width, y = p / image.Width;
            var c = image.GetRgb(x, y);
            int key = (c.R >> 4) << 8 | (c.G >> 4) << 4 | (c.B >> 4);
            counts.TryGetValue(key, out int n);
            counts[key] = n + 1;
            if (n == 0) { }
        }
        int bestKey = counts.OrderByDescending(kv => kv.Value).First().Key;
        long bestCount = counts[bestKey];
        foreach (int p in border)
        {
            int x = p % image.Width, y = p / image.Width;
            var c = image.GetRgb(x, y);
            int key = (c.R >> 4) << 8 | (c.G >> 4) << 4 | (c.B >> 4);
            if (key != bestKey) continue;
            r += c.R; g += c.G; b += c.B;
        }
        if (bestCount == 0) return (null, 0);
        var color = new Rgb((byte)(r / bestCount), (byte)(g / bestCount), (byte)(b / bestCount));
        return (color, (double)bestCount / border.Count);
    }

    /// <summary>
    /// تفشي من كل بكسلات الحدود للداخل. البكسل بيتحسب خلفية لو لونه قريب من لون الخلفية،
    /// وفي الوضع التلقائي كمان لو الفرق بينه وبين البكسل اللي إحنا جايين منه صغير
    /// (استمرارية محلية) وما فيش حافة قوية بينهم.
    /// </summary>
    private static void FloodFromBorder(PixelBuffer image, bool[] keep, Rgb seed, BackgroundOptions options, bool useGradient)
    {
        int w = image.Width, h = image.Height;
        var removed = new bool[w * h];
        var queue = new Queue<int>();

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (x != 0 && y != 0 && x != w - 1 && y != h - 1) continue;
                int p = y * w + x;
                if (image.GetAlpha(x, y) < 8) { removed[p] = true; queue.Enqueue(p); continue; }
                if (ColorMath.DeltaE(image.GetRgb(x, y), seed) <= options.ToleranceDeltaE)
                {
                    removed[p] = true;
                    queue.Enqueue(p);
                }
            }

        while (queue.Count > 0)
        {
            int p = queue.Dequeue();
            int px = p % w, py = p / w;
            var current = image.GetRgb(px, py);
            for (int k = 0; k < 4; k++)
            {
                int nx = px + (k == 0 ? 1 : k == 1 ? -1 : 0);
                int ny = py + (k == 2 ? 1 : k == 3 ? -1 : 0);
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int q = ny * w + nx;
                if (removed[q]) continue;
                if (image.GetAlpha(nx, ny) < 8) { removed[q] = true; queue.Enqueue(q); continue; }

                var candidate = image.GetRgb(nx, ny);
                double toSeed = ColorMath.DeltaE(candidate, seed);
                double toCurrent = ColorMath.DeltaE(candidate, current);
                bool accept = toSeed <= options.ToleranceDeltaE;
                if (!accept && useGradient)
                {
                    accept = toCurrent <= options.GradientToleranceDeltaE
                              && toSeed <= options.EdgeStopDeltaE * 6
                              && toCurrent < options.EdgeStopDeltaE;
                }
                if (!accept) continue;
                removed[q] = true;
                queue.Enqueue(q);
            }
        }

        for (int i = 0; i < keep.Length; i++) keep[i] = !removed[i];
    }

    private static long RemoveSmallIslands(Mask mask, double dpi, double minAreaMm2)
    {
        if (minAreaMm2 <= 0) return 0;
        double pxPerMm = dpi / 25.4;
        double minPx = minAreaMm2 * pxPerMm * pxPerMm;
        var (labels, count) = ContourTracer.LabelComponents(mask, foreground: true, out _);
        if (count == 0) return 0;
        var areas = new long[count + 1];
        for (int i = 0; i < labels.Length; i++)
            if (labels[i] > 0) areas[labels[i]]++;
        long removedIslands = 0;
        for (int label = 1; label <= count; label++)
        {
            if (areas[label] >= minPx) continue;
            removedIslands++;
            for (int i = 0; i < labels.Length; i++)
                if (labels[i] == label) mask.Data[i] = 0;
        }
        return removedIslands;
    }

    /// <summary>يركّب ألفا ناعم على الحافة من المسافة الموقّعة (FeatherPx = 0 يعني حافة حادة).</summary>
    private static PixelBuffer ComposeAlpha(PixelBuffer image, Mask mask, double featherPx)
    {
        var output = new PixelBuffer(image.Width, image.Height, image.Dpi);
        Buffer.BlockCopy(image.Data, 0, output.Data, 0, image.Data.Length);

        if (featherPx <= 0)
        {
            for (int i = 0; i < mask.Data.Length; i++)
                if (mask.Data[i] == 0) output.Data[i * 4 + 3] = 0;
            return output;
        }

        var signed = DistanceTransform.SignedDistance(mask);
        for (int i = 0; i < signed.Length; i++)
        {
            double alpha = Math.Clamp(signed[i] / (2 * featherPx) + 0.5, 0, 1);
            output.Data[i * 4 + 3] = (byte)Math.Round(alpha * image.Data[i * 4 + 3]);
        }
        return output;
    }
}
