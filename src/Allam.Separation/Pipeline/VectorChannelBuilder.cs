using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Allam.Separation.Trace;

namespace Allam.Separation.Pipeline;

/// <summary>حبر واحد في التصميم بعد عدّ الألوان: لونه، وأشكاله في الفيكتور، ومساحته.</summary>
public sealed class VectorInkGroup
{
    public required Rgb Color { get; init; }
    public required IReadOnlyList<VectorShape> Shapes { get; init; }
    public double AreaMm2 { get; init; }
    /// <summary>نصيبه من مساحة الحبر الكلية (٠..١).</summary>
    public double Share { get; init; }
    public ChannelKind Kind { get; init; }
    /// <summary>عدد بكسلات القناة بعد الرسم على الدقة المطلوبة.</summary>
    public long PixelCount { get; set; }
}

/// <summary>
/// عدّ الألوان وبناء القنوات من الفيكتور: كل لون في المستند = فيلم لوحده.
/// العدد بيطلع من الألوان اللي فعلاً لها مساحة، مش من عدد ثابت، وبيتقلّل بالدمج
/// (فرق لوني أقل من الحد) وبحد أقصى عدد المحطات.
/// </summary>
public static class VectorChannelBuilder
{
    /// <summary>يعدّ ألوان المستند: يجمّع الأشكال باللون، يدمج المتقارب، ويرمي/يضم النصيب الضئيل.</summary>
    public static IReadOnlyList<VectorInkGroup> CountColors(
        VectorDocument document,
        int maxInks,
        double minShare,
        double mergeDeltaE,
        List<SeparationWarning> warnings,
        double noiseShare = 0.03,
        double noiseDeltaE = 15,
        bool mergeNeutralInks = true,
        bool mergeTints = true,
        double tintMaxDeltaE = 40,
        double tintMaxShare = 0.25)
    {
        ArgumentNullException.ThrowIfNull(document);
        warnings ??= new List<SeparationWarning>();
        maxInks = Math.Clamp(maxInks, 1, 16);

        var grouped = new Dictionary<Rgb, List<VectorShape>>();
        foreach (var shape in document.Shapes)
        {
            if (!grouped.TryGetValue(shape.Fill, out var list))
            {
                list = new List<VectorShape>();
                grouped[shape.Fill] = list;
            }
            list.Add(shape);
        }

        var inks = grouped
            .Select(kv => (Color: kv.Key, Shapes: kv.Value, Area: kv.Value.Sum(s => s.AreaMm2)))
            .OrderByDescending(x => x.Area)
            .ToList();

        if (inks.Count == 0) return Array.Empty<VectorInkGroup>();

        double total = inks.Sum(x => x.Area);
        if (total <= 0) return Array.Empty<VectorInkGroup>();

        // ١) دمج المتقاربين (فرق أقل من الحد) — الأكبر هو اللي بيفضل.
        bool merged = true;
        while (merged && inks.Count > 1)
        {
            merged = false;
            double best = double.MaxValue;
            int bi = -1, bj = -1;
            for (int i = 0; i < inks.Count; i++)
                for (int j = i + 1; j < inks.Count; j++)
                {
                    double d = ColorMath.DeltaE(inks[i].Color, inks[j].Color);
                    if (d < best) { best = d; bi = i; bj = j; }
                }
            if (bi < 0 || best >= mergeDeltaE) break;

            var keep = inks[bi];
            var drop = inks[bj];
            inks[bi] = (keep.Color, keep.Shapes.Concat(drop.Shapes).ToList(), keep.Area + drop.Area);
            inks.RemoveAt(bj);
            merged = true;
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "COLOR_MERGED_CLOSE",
                $"دمج {drop.Color.ToHex()} في {keep.Color.ToHex()} — فرقهم ΔE {best:0.0} أقل من {mergeDeltaE:0.#}، فمش لونين مختلفين على الشبلونة."));
        }

        // ١ب) الرمادي مش حبر لوحده في السلك سكرين: التظليل الرمادي بيتطبع نقط أسود (تينت).
        //     فكل الأحبار المحايدة بتتجمّع في أغمقها (الأسود)، والتدرّج بيتحوّل لتغطية نقط.
        if (mergeNeutralInks)
        {
            var neutralIndexes = new List<int>();
            for (int i = 0; i < inks.Count; i++)
                if (Chroma(inks[i].Color) < 0.15 && inks[i].Color.Luminance < 0.85) neutralIndexes.Add(i);

            if (neutralIndexes.Count > 1)
            {
                double realShare = 0.01;
                var realNeutrals = neutralIndexes.Where(i => total > 0 && inks[i].Area / total >= realShare).ToList();
                var pool = realNeutrals.Count > 0 ? realNeutrals : neutralIndexes;
                int targetIndex = pool.OrderBy(i => inks[i].Color.Luminance).First();
                var target = inks[targetIndex];
                var mergedShapes = target.Shapes.ToList();
                double mergedArea = target.Area;
                var dropped = new List<Rgb>();

                foreach (int i in neutralIndexes.OrderByDescending(i => i))
                {
                    if (i == targetIndex) continue;
                    mergedShapes.AddRange(inks[i].Shapes);
                    mergedArea += inks[i].Area;
                    dropped.Add(inks[i].Color);
                    inks.RemoveAt(i);
                    if (i < targetIndex) targetIndex--;
                }

                inks[targetIndex] = (target.Color, mergedShapes, mergedArea);
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "NEUTRAL_INKS_MERGED",
                    $"الرمادي مش شبلونة لوحده: {string.Join("، ", dropped.Select(c => c.ToHex()))} اتضموا في {target.Color.ToHex()} — التظليل بيتطبع نقط أسود."));
            }
        }

        // ١ج) التينت مش حبر تاني: لون أفتح بنفس عائلة اللون الغامق (فرق صبغة بسيط) بيتضم له،
        //     والتغطية بتتحوّل لنقط — زي ما الورشة بتعمل: حبر أحمر واحد وتينته نقط.
        if (mergeTints && inks.Count > 1)
        {
            bool folded = true;
            while (folded && inks.Count > 1)
            {
                folded = false;
                double bestD = double.MaxValue;
                int lightIdx = -1, darkIdx = -1;
                for (int i = 0; i < inks.Count; i++)
                {
                    for (int j = 0; j < inks.Count; j++)
                    {
                        if (i == j) continue;
                        if (inks[i].Color.Luminance <= inks[j].Color.Luminance) continue; // i لازم يكون الأفتح
                        if (Chroma(inks[i].Color) < 0.15) continue;                        // الرمادي شغّلناه فوق
                        double hue = HueDistance(inks[i].Color, inks[j].Color);
                        if (hue > 20) continue;
                        double share = total > 0 ? inks[i].Area / total : 1;
                        if (share > tintMaxShare) continue;
                        double d = ColorMath.DeltaE(inks[i].Color, inks[j].Color);
                        if (d > tintMaxDeltaE) continue;
                        if (d < bestD) { bestD = d; lightIdx = i; darkIdx = j; }
                    }
                }
                if (lightIdx < 0) break;

                var light = inks[lightIdx];
                var dark = inks[darkIdx];
                // لون المجموعة = الأثقل مساحةً (الحبر الحقيقي)، والتاني تينت.
                var inkColor = light.Area > dark.Area ? light.Color : dark.Color;
                inks[darkIdx] = (inkColor, dark.Shapes.Concat(light.Shapes).ToList(), dark.Area + light.Area);
                inks.RemoveAt(lightIdx);
                folded = true;
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "TINT_INK_MERGED",
                    $"{light.Color.ToHex()} تينت لـ{dark.Color.ToHex()} (نفس الصبغة) — اتضم كتغطية نقط بدل شبلونة زيادة."));
            }
        }

        // ٢) حد أقصى لعدد الأحبار: الأصغر بيتضم لأقرب لون.
        while (inks.Count > maxInks)
        {
            int smallest = 0;
            for (int i = 1; i < inks.Count; i++)
                if (inks[i].Area < inks[smallest].Area) smallest = i;

            int nearest = -1;
            double bestD = double.MaxValue;
            for (int i = 0; i < inks.Count; i++)
            {
                if (i == smallest) continue;
                double d = ColorMath.DeltaE(inks[smallest].Color, inks[i].Color);
                if (d < bestD) { bestD = d; nearest = i; }
            }
            if (nearest < 0) break;

            var drop = inks[smallest];
            var keep = inks[nearest];
            inks[nearest] = (keep.Color, keep.Shapes.Concat(drop.Shapes).ToList(), keep.Area + drop.Area);
            inks.RemoveAt(smallest);
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "COLOR_MERGED_LIMIT",
                $"الحد الأقصى {maxInks} حبر — {drop.Color.ToHex()} ({drop.Area:0.#} مم²) اندمج في {keep.Color.ToHex()} (ΔE {bestD:0.0})."));
        }

        // ٣) النصيب الضئيل جدًا بيتضم لأقرب لون بدل ما يبقى قناة فاضية.
        double minArea = Math.Max(0, minShare) * total;
        if (inks.Count > 1 && minArea > 0)
        {
            bool folded = true;
            while (folded && inks.Count > 1)
            {
                folded = false;
                int smallest = 0;
                for (int i = 1; i < inks.Count; i++)
                    if (inks[i].Area < inks[smallest].Area) smallest = i;
                if (inks[smallest].Area >= minArea) break;

                int nearest = -1;
                double bestD = double.MaxValue;
                for (int i = 0; i < inks.Count; i++)
                {
                    if (i == smallest) continue;
                    double d = ColorMath.DeltaE(inks[smallest].Color, inks[i].Color);
                    if (d < bestD) { bestD = d; nearest = i; }
                }
                if (nearest < 0) break;

                var drop = inks[smallest];
                var keep = inks[nearest];
                inks[nearest] = (keep.Color, keep.Shapes.Concat(drop.Shapes).ToList(), keep.Area + drop.Area);
                inks.RemoveAt(smallest);
                folded = true;
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "COLOR_FOLDED_SMALL",
                    $"{drop.Color.ToHex()} مساحته {drop.Area:0.##} مم² أقل من الحد — اندمج في {keep.Color.ToHex()} عشان ميبقاش فيه شبلونة فاضية."));
            }
        }

        // ٤) ألوان الضوضاء: نصيب صغير جدًا وفرقه اللوني قريب من لون تاني = أثر JPEG/حواف، مش حبر.
        if (inks.Count > 1)
        {
            bool folded = true;
            while (folded && inks.Count > 1)
            {
                folded = false;
                for (int i = 0; i < inks.Count && !folded; i++)
                {
                    double share = total > 0 ? inks[i].Area / total : 0;
                    if (share >= noiseShare) continue;
                    int nearest = -1;
                    double bestD = double.MaxValue;
                    for (int j = 0; j < inks.Count; j++)
                    {
                        if (j == i) continue;
                        double d = ColorMath.DeltaE(inks[i].Color, inks[j].Color);
                        if (d < bestD) { bestD = d; nearest = j; }
                    }
                    if (nearest < 0 || bestD > noiseDeltaE) continue;

                    var drop = inks[i];
                    var keep = inks[nearest];
                    inks[nearest] = (keep.Color, keep.Shapes.Concat(drop.Shapes).ToList(), keep.Area + drop.Area);
                    inks.RemoveAt(i);
                    folded = true;
                    warnings.Add(new SeparationWarning(WarningSeverity.Info, "COLOR_NOISE_FOLDED",
                        $"{drop.Color.ToHex()} نصيبه {share:P1} وفرقه ΔE {bestD:0.0} عن {keep.Color.ToHex()} — أثر حواف/JPEG، اتضم وماخدش شبلونة."));
                }
            }
        }

        double keptTotal = inks.Sum(x => x.Area);
        return inks.Select(x => new VectorInkGroup
        {
            Color = x.Color,
            Shapes = x.Shapes,
            AreaMm2 = x.Area,
            Share = keptTotal > 0 ? x.Area / keptTotal : 0,
            Kind = KindOf(x.Color),
        }).ToList();
    }

    /// <summary>تصنيف الحبر: أرضية/أسود/أبيض/لون — بيحدد ترتيب البرس وطريقة الهافتون.</summary>
    public static ChannelKind KindOf(Rgb color)
    {
        if (color.Luminance > 0.85) return ChannelKind.White;
        if (color.Luminance < 0.12) return ChannelKind.Black;
        return ChannelKind.Color;
    }

    /// <summary>فرق الصبغة (بالدرجات ٠..١٨٠) بين لونين في Lab — بيقول لو نفس الحبر بتينت مختلف.</summary>
    public static double HueDistance(Rgb a, Rgb b)
    {
        var la = ColorMath.ToLab(a);
        var lb = ColorMath.ToLab(b);
        double ha = Math.Atan2(la.B, la.A) * 180.0 / Math.PI;
        double hb = Math.Atan2(lb.B, lb.A) * 180.0 / Math.PI;
        double d = Math.Abs(ha - hb) % 360;
        return d > 180 ? 360 - d : d;
    }

    /// <summary>مدى تشبّع اللون (٠ رمادي … ١ لون صريح).</summary>
    public static double Chroma(Rgb color)
    {
        int max = Math.Max(color.R, Math.Max(color.G, color.B));
        int min = Math.Min(color.R, Math.Min(color.G, color.B));
        return (max - min) / 255.0;
    }

    /// <summary>
    /// يبني قناة لكل حبر: ماسك من الفيكتور (رسم مرة واحدة على الدقة المطلوبة)،
    /// وبعدين تغطية متدرّجة للحبر الغامق/الرمادي عشان التظليل يطلع نقط هافتون
    /// والمساحات السادة تفضل سادة ١٠٠٪.
    /// </summary>
    public static List<SeparationChannel> BuildChannels(
        VectorDocument document,
        PixelBuffer source,
        IReadOnlyList<VectorInkGroup> inks,
        SeparationOptions options,
        Mask? foreground,
        List<SeparationWarning> warnings)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(inks);
        ArgumentNullException.ThrowIfNull(options);
        warnings ??= new List<SeparationWarning>();

        if (inks.Count == 0) return new List<SeparationChannel>();

        var raster = VectorRasterizer.Render(document, options.Dpi);
        int w = raster.Width, h = raster.Height;

        // فهرس اللون لكل بكسل: رسم الفيكتور بدون تنعيم بيدي ألوان مطابقة بالظبط.
        // بعد الدمج، الأشكال بتحتفظ بلونها الأصلي — فالفهرس لازم يمشي على كل شكل في المجموعة
        // مش على لون المجموعة بس، وإلا التينت والأشكال المدمجة بتضيع.
        var lookup = new Dictionary<int, int>();
        for (int i = 0; i < inks.Count; i++)
        {
            lookup[Key(inks[i].Color)] = i;
            foreach (var shape in inks[i].Shapes)
                lookup[Key(shape.Fill)] = i;
        }

        var indexMap = new byte[w * h]; // 0 = مفيش حبر، غير كده رقم الحبر + ١
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (raster.GetAlpha(x, y) < 128) continue;
                var c = raster.GetRgb(x, y);
                if (!lookup.TryGetValue(Key(c), out int ink))
                {
                    double bestD = double.MaxValue;
                    for (int i = 0; i < inks.Count; i++)
                    {
                        double d = ColorMath.DeltaE(c, inks[i].Color);
                        if (d < bestD) { bestD = d; ink = i; }
                    }
                }
                indexMap[y * w + x] = (byte)(ink + 1);
            }
        }

        var channels = new List<SeparationChannel>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < inks.Count; i++)
        {
            var ink = inks[i];
            var mask = new Mask(w, h);
            byte wanted = (byte)(i + 1);
            long count = 0;
            for (int p = 0; p < indexMap.Length; p++)
                if (indexMap[p] == wanted) { mask.Data[p] = 255; count++; }

            if (count == 0)
            {
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "CHANNEL_EMPTY",
                    $"الحبر {ink.Color.ToHex()} طلع فاضي على دقة {options.Dpi:0} DPI — اتشال من الأفلام."));
                continue;
            }

            if (foreground is not null) ApplyForegroundGate(mask, foreground);

            bool tonal = IsTonalInk(ink.Color) || ink.Kind == ChannelKind.Color;
            if (tonal) ApplyTone(mask, source, ink.Color);

            count = mask.CountNonZero();
            if (count == 0)
            {
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "CHANNEL_EMPTY",
                    $"الحبر {ink.Color.ToHex()} فضل فاضي بعد إزالة الخلفية — اتشال من الأفلام."));
                continue;
            }

            string name = UniqueName(NameOf(ink), usedNames);
            channels.Add(new SeparationChannel
            {
                Name = name,
                InkColor = ink.Color,
                Coverage = mask,
                Kind = ink.Kind,
                Style = ink.Kind is ChannelKind.White or ChannelKind.Underbase ? HalftoneStyle.Solid : HalftoneStyle.Halftone,
            });
        }

        return channels;
    }

    private static string NameOf(VectorInkGroup ink) => ink.Kind switch
    {
        ChannelKind.White => "White",
        ChannelKind.Black => "Black",
        _ => ColorMath.NameOf(ink.Color),
    };

    /// <summary>الحبر الغامق أو الرمادي هو اللي بيشيل التظليل بنقط — الأبيض والألوان السادة بتتطبع سادة.</summary>
    private static bool IsTonalInk(Rgb color) => Chroma(color) < 0.15 && color.Luminance is > 0.02 and < 0.85;

    /// <summary>
    /// التغطية المتدرّجة للحبر الغامق: كثافة الحبر = (١ − إضاءة البكسل) ÷ (١ − إضاءة الحبر).
    /// الأسود الصريح ١٠٠٪، الرمادي الغامق ~٥٠٪، والقريب من الأبيض صفر.
    /// </summary>
    private static void ApplyTone(Mask mask, PixelBuffer source, Rgb ink)
    {
        int w = mask.Width, h = mask.Height;
        double inkLum = Math.Clamp(ink.Luminance, 0.0, 0.98);
        double span = Math.Max(0.05, 1.0 - inkLum);

        for (int y = 0; y < h; y++)
        {
            int sy = Math.Min(source.Height - 1, (int)((long)y * source.Height / h));
            for (int x = 0; x < w; x++)
            {
                int p = y * w + x;
                if (mask.Data[p] == 0) continue;
                int sx = Math.Min(source.Width - 1, (int)((long)x * source.Width / w));
                double lum = source.GetRgb(sx, sy).Luminance;
                double coverage = (1.0 - lum) / span;
                byte value = coverage >= 0.92 ? (byte)255
                    : coverage <= 0.08 ? (byte)0
                    : (byte)Math.Round(Math.Clamp(coverage, 0, 1) * 255);
                mask.Data[p] = value;
            }
        }
    }

    /// <summary>بوابة ماسك المقدمة: أي بكسل اتشال في إزالة الخلفية ميتطبعش حتى لو الفيكتور غطاه.</summary>
    private static void ApplyForegroundGate(Mask mask, Mask foreground)
    {
        int w = mask.Width, h = mask.Height;
        for (int y = 0; y < h; y++)
        {
            int fy = Math.Min(foreground.Height - 1, (int)((long)y * foreground.Height / h));
            for (int x = 0; x < w; x++)
            {
                int p = y * w + x;
                if (mask.Data[p] == 0) continue;
                int fx = Math.Min(foreground.Width - 1, (int)((long)x * foreground.Width / w));
                if (foreground.Data[fy * foreground.Width + fx] == 0) mask.Data[p] = 0;
            }
        }
    }

    private static int Key(Rgb c) => (c.R << 16) | (c.G << 8) | c.B;

    private static string UniqueName(string baseName, HashSet<string> used)
    {
        if (used.Add(baseName)) return baseName;
        for (int i = 2; ; i++)
        {
            string candidate = $"{baseName} {i}";
            if (used.Add(candidate)) return candidate;
        }
    }
}
