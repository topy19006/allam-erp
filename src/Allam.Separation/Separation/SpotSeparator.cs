using System.Globalization;
using Allam.Separation.Core;

namespace Allam.Separation.Separation;

/// <summary>
/// فصل الألوان السادة.
/// الحبر مش درجة لون: درجات نفس اللون بتتطبع بحبر واحد، والهافتون هو اللي بيعمل الدرجة.
/// فالمحرك بيجمّع درجات اللون الواحد (نفس الصبغة، اختلاف إضاءة) في حبر واحد،
/// وبعدين بيحسب لكل بكسل نسبة تغطية من ٠ لـ٢٥٥ على حسب درجة لونه.
/// </summary>
public static class SpotSeparator
{
    private const byte PrintThreshold = 128;

    /// <summary>تحت كده اللون بيتحسب بلا صبغة (رمادي/أسود/أبيض).</summary>
    private const double AchromaticChroma = 12;

    /// <summary>اختلاف صبغة مسموح جوه نفس الحبر (بالدرجات).</summary>
    private const double HueTolerance = 22;

    /// <summary>أقصى فرق ΔE2000 بين لونين قبل ما يبقوا حبرين — غير كده يبقوا درجة واحدة.</summary>
    private const double FamilyDeltaE = 6.0;

    /// <summary>
    /// مسافة اللون عن لون القماش اللي بيتحسب "قماش مش حبر". كانت ١٠ وده كان بيبلع الألوان
    /// الفاتحة القريبة من الأبيض (سماوي فاتح على قميص أبيض كان بيختفي من الفصل خالص).
    /// </summary>
    private const double GarmentTolerance = 4.0;

    /// <summary>لون قريب من الحبر بالمسافة دي بيتحسب حبر سادة مش درجة.</summary>
    private const double InkSolidDistance = 16;

    public static IReadOnlyList<SeparationChannel> Separate(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes)
        => Separate(image, options, out notes, out _);

    public static IReadOnlyList<SeparationChannel> Separate(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes, out SeparationQuality quality, Action<string>? trace = null)
    {
        var log = new List<string>();
        var width = image.Width;
        var height = image.Height;
        var total = (long)width * height;

        // الهيستوجرام بالتوازي: قاموس لكل شريحة وبعدين دمج — ٣٦ مليون بكسل على قاموس واحد بطيء.
        var slices = new Dictionary<int, int>[Environment.ProcessorCount];
        System.Threading.Tasks.Parallel.For(0, slices.Length, slice =>
        {
            var local = new Dictionary<int, int>(4096);
            var from = height * slice / slices.Length;
            var to = height * (slice + 1) / slices.Length;
            for (var y = from; y < to; y++)
            for (var x = 0; x < width; x++)
            {
                if (image.GetAlpha(x, y) < 8) continue;
                var c = image.GetRgb(x, y);
                if (IsGarment(c, options)) continue;
                var key = (c.R << 16) | (c.G << 8) | c.B;
                local[key] = local.TryGetValue(key, out var n) ? n + 1 : 1;
            }

            slices[slice] = local;
        });

        var histogram = new Dictionary<int, int>(slices.Sum(d => d.Count));
        foreach (var slice in slices)
        foreach (var pair in slice)
            histogram[pair.Key] = histogram.TryGetValue(pair.Key, out var n) ? n + pair.Value : pair.Value;

        if (histogram.Count == 0)
        {
            log.Add("مفيش ألوان في التصميم بعد استبعاد لون القماش.");
            notes = log;
            quality = new SeparationQuality(0, 0, 0, 0, 0, 0, 0);
            return Array.Empty<SeparationChannel>();
        }

        // صفر = المحرك يختار (٨ زي الافتراضي)، مش حبر واحد — الصفر كان بيتحوّل لحبر واحد
        // فالتصميم كله كان بيطلع شبلونة واحدة بلون غلط.
        var maxColors = options.MaxColors > 0 ? options.MaxColors : 8;
        if (options.MaxColors <= 0)
            log.Add($"عدد الألوان: صفر = المحرك يختار — السقف {maxColors} حبر.");
        trace?.Invoke($"هيستوجرام: {histogram.Count} لون");
        var clusters = PickClusters(histogram, Math.Max(1, maxColors));
        // دمج على مستوى المجموعات كمان: مجموعتين متوسط لونهم قريب (ΔE أقل من الحد)
        // بيبقوا مجموعة واحدة قبل ما نختار الأحبار — ده اللي بيقلل عدد الألوان فعلاً
        // في التصميمات اللي فيها درجات كتير قريبة.
        clusters = MergeCloseClusters(clusters, options.Spot.MergeDeltaE, log);
        var inks = BuildInks(clusters, total, options.MinColorShare, log);
        var inksBeforeMerge = inks.Count;
        inks = MergeCloseInks(inks, options.Spot.MergeDeltaE, log);

        // طبقة الأسود: لو التصميم فيه رمادي/غامق ومفيش حبر رمادي بين الأحبار،
        // البكسلات دي بتقع على حبر ملوّن وتطبع صفر — يعني التصميم يطلع خطوط فاضية.
        if (inks.Count > 0 && inks.Count < maxColors && !inks.Any(i => i.Chroma < AchromaticChroma))
        {
            long greyPixels = 0;
            foreach (var (key, count) in histogram)
            {
                var c = new Rgb((byte)((key >> 16) & 0xFF), (byte)((key >> 8) & 0xFF), (byte)(key & 0xFF));
                var (gl, ga, gb) = Rgb.ToLab(c);
                if (Math.Sqrt(ga * ga + gb * gb) < AchromaticChroma && gl < 85) greyPixels += count;
            }

            var greyShare = greyPixels * 100.0 / total;
            if (greyShare >= 2 && inks.Count < maxColors)
            {
                inks.Add(new Ink(Rgb.Black, "أسود", 0, 0, 0));
                log.Add($"أسود: اتضاف حبر أسود لـ{greyShare:0.00}٪ بكسلات رمادية — من غيره كانت هتتوزّع على الألوان وتطبع صفر.");
            }
            else if (greyShare >= 2)
            {
                log.Add($"أسود: محتاج طبقة لـ{greyShare:0.00}٪ بكسلات رمادية، بس السقف {maxColors} حبر كامل — "
                    + "الرمادي بيتطبع على أقرب حبر (زوّد عدد الألوان لو عايزه شبلونة).");
            }
        }

        if (inks.Count == 0)
        {
            log.Add("كل الألوان تحت الحد الأدنى — مفيش حبر يتطبع.");
            notes = log;
            quality = new SeparationQuality(histogram.Count, inksBeforeMerge, 0, 0, 0, 0, 0);
            return Array.Empty<SeparationChannel>();
        }

        // توزيع البكسلات على الأحبار + نسبة التغطية من درجة اللون
        trace?.Invoke($"قبل الأقنعة: {inks.Count} حبر");
        var masks = new Mask[inks.Count];
        for (var i = 0; i < masks.Length; i++) masks[i] = new Mask(width, height);

        // sbyte بدل int: فهرس الحبر بين ‎-١ و٨ — بيوفر ١٠٨ ميجا على تصميم ٣٦ ميجا بكسل.
        trace?.Invoke("قبل assigned");
        var assigned = new sbyte[width * height];
        for (var i = 0; i < assigned.Length; i++) assigned[i] = -1;

        // السطور بتتقسم على الأنوية: كل بكسل مستقل، والقنوات بتتكتب في مكانها بس.
        System.Threading.Tasks.Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; x++)
            {
                if (image.GetAlpha(x, y) < 8) continue;
                var c = image.GetRgb(x, y);
                if (IsGarment(c, options)) continue;

                // Lab مرة واحدة للبكسل — مش مرة لكل حبر.
                var (l, a, b) = Rgb.ToLab(c);
                var chroma = Math.Sqrt(a * a + b * b);
                var hue = HueOf(a, b, chroma);

                var best = -1;
                var bestDistance = double.MaxValue;
                for (var i = 0; i < inks.Count; i++)
                {
                    var d = InkDistance(l, chroma, hue, inks[i]);
                    if (d < bestDistance) { bestDistance = d; best = i; }
                }

                if (best < 0) continue;
                masks[best][x, y] = ToneCoverage(c, l, chroma, inks[best]);
                assigned[y * width + x] = (sbyte)best;
            }
        });

        // خلط حبرين: اللون اللي حبر واحد مايقدرش يوصله بيتعمل من حبر أساسي + حبر مساعد
        // بنقطة مخففة — ده اللي المكبس بيعمله فعلاً، وبيقلل ΔE من عشرات لدرجات.
        if (options.Halftone.TwoInkMixing && inks.Count > 1)
        {
            ApplySecondInk(image, options, inks, masks, assigned, log);
        }

        // بكسلات الحواف: أي بكسل بينه وبين حبر تاني أقل من ٣ بكسل.
        // الحواف مخلوطة بلونين، فمش درجة — بتستبعد من قياس التدرّج.
        const int EdgeBand = 3;
        var lightness = new List<double>[inks.Count];
        for (var i = 0; i < lightness.Length; i++) lightness[i] = new List<double>();
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var index = assigned[y * width + x];
                if (index < 0) continue;
                if (IsEdge(assigned, width, height, x, y, EdgeBand)) continue;
                lightness[index].Add(Rgb.ToLab(image.GetRgb(x, y)).L);
            }

        var channels = new List<SeparationChannel>();
        for (var i = 0; i < inks.Count; i++)
        {
            var inked = masks[i].CountAtOrAbove(PrintThreshold);
            var share = inked * 100.0 / total;
            if (share < options.MinColorShare * 100)
            {
                log.Add($"{inks[i].Name} ({inks[i].Color.Hex}) مساحته {share:0.00}٪ — أقل من الحد، اتشال قبل الفيلم.");
                continue;
            }

            // التدرّج نسبي لمدى الحبر نفسه: من لونه لحد الورق.
            var spread = Spread(lightness[i]);
            var inkRange = Math.Max(8, 95 - inks[i].Lightness);
            var relative = spread / inkRange;
            log.Add(relative < 0.25
                ? $"{inks[i].Name}: تدرّج {spread:0.0} من {inkRange:0} = {relative:0.00} — حبر سادة."
                : $"{inks[i].Name}: تدرّج {spread:0.0} من {inkRange:0} = {relative:0.00} — فيه نقش/ظل، هافتون.");

            channels.Add(new SeparationChannel
            {
                IsFlat = relative < 0.25,
                Name = inks[i].Name,
                InkColor = inks[i].Color,
                Coverage = masks[i],
                Kind = inks[i].Color.Luminance < 0.12 ? ChannelKind.Black : ChannelKind.Color,
                AngleDegrees = inks[i].Color.Luminance < 0.12 ? 45 : options.Halftone.SpotAngle,
            });
        }

        quality = Measure(image, options, inks, channels, masks, assigned, histogram.Count, inksBeforeMerge);
        log.Add(quality.Summary);

        // سقف الألوان مش صامت: لو التصميم اتشوّه، الرقم بيتكتب للمستخدم قبل ما يطبع.
        if (quality.ShareOverThreePercent > 5)
        {
            log.Add($"تحذير: {quality.ShareOverThreePercent:0.0}٪ من بكسلات التصميم طالعة بفرق ΔE أكبر من 3 "
                + $"(متوسط {quality.MeanDeltaE:0.00}، P95 {quality.P95DeltaE:0.00}) — "
                + (channels.Count >= maxColors && options.MaxColors > 0
                    ? $"سقف الألوان {maxColors} أقل من ألوان التصميم. زوّد عدد الألوان، أو اعرف إن الأفلام دي مش التصميم بالظبط."
                    : "الألوان المختارة مش مكفية التصميم — راجع عدد الألوان قبل الطباعة."));
        }

        log.Add($"{histogram.Count} لون في الملف ← {clusters.Count} مجموعة ← {channels.Count} شبلونة.");
        notes = log;
        return channels;
    }

    /// <summary>
    /// دمج المجموعات المتقاربة بـΔE2000 قبل اختيار الأحبار: بيقلل عدد الألوان من غير
    /// ما يغيّر شكل التصميم، وكل دمج مكتوب في اللوج بالرقم.
    /// </summary>
    private static List<List<(Rgb Color, int Count)>> MergeCloseClusters(
        List<List<(Rgb Color, int Count)>> clusters, double mergeDeltaE, List<string> log)
    {
        if (mergeDeltaE <= 0 || clusters.Count < 2) return clusters;

        var working = clusters.Select(c => c.ToList()).ToList();
        var guard = 0;
        while (working.Count > 1 && guard++ < 32)
        {
            var bestI = -1;
            var bestJ = -1;
            var bestDelta = double.MaxValue;
            for (var i = 0; i < working.Count; i++)
            for (var j = i + 1; j < working.Count; j++)
            {
                var countI = working[i].Sum(p => (long)p.Count);
                var countJ = working[j].Sum(p => (long)p.Count);
                var delta = ColorDifference.DeltaE2000(Average(working[i], countI), Average(working[j], countJ));
                if (delta < bestDelta) { bestDelta = delta; bestI = i; bestJ = j; }
            }

            if (bestI < 0 || bestDelta >= mergeDeltaE) break;

            log.Add($"تقليل ألوان: مجموعتين ΔE بينهم {bestDelta:0.00} اتدمجوا (أقل من {mergeDeltaE:0.#}).");
            working[bestI].AddRange(working[bestJ]);
            working.RemoveAt(bestJ);
        }

        return working;
    }

    /// <summary>
    /// دمج الأحبار المتقاربة: بياخد أقرب اتنين ΔE2000 بينهم أقل من الحد، بيدمجهم في
    /// حبر واحد (متوسط مرجّح بعدد البكسلات)، وبيعيد لحد ما مفيش اتنين تحت الحد.
    /// كل دمج بيتكتب في اللوج بالرقم — مش دمج صامت.
    /// </summary>
    private static List<Ink> MergeCloseInks(List<Ink> inks, double mergeDeltaE, List<string> log)
    {
        if (mergeDeltaE <= 0 || inks.Count < 2) return inks;

        var working = new List<Ink>(inks);
        var guard = 0;
        while (working.Count > 1 && guard++ < 32)
        {
            var bestI = -1;
            var bestJ = -1;
            var bestDelta = double.MaxValue;
            for (var i = 0; i < working.Count; i++)
            for (var j = i + 1; j < working.Count; j++)
            {
                var delta = ColorDifference.DeltaE2000(working[i].Color, working[j].Color);
                if (delta < bestDelta) { bestDelta = delta; bestI = i; bestJ = j; }
            }

            if (bestI < 0 || bestDelta >= mergeDeltaE) break;

            var first = working[bestI];
            var second = working[bestJ];
            var mixed = Mix(first.Color, second.Color);
            var (ml, ma, mb) = Rgb.ToLab(mixed);
            var mixedChroma = Math.Sqrt(ma * ma + mb * mb);
            var merged = new Ink(mixed, InkName(mixed), HueOf(ma, mb, mixedChroma), mixedChroma, ml);

            log.Add($"دمج: {second.Name} {second.Color.Hex} اتدمج في {first.Name} {first.Color.Hex} — " +
                    $"ΔE {bestDelta:0.00} أقل من {mergeDeltaE:0.#}.");
            working.RemoveAt(Math.Max(bestI, bestJ));
            working.RemoveAt(Math.Min(bestI, bestJ));
            working.Add(merged);
        }

        return working;
    }

    /// <summary>متوسط اللونين في Lab (أقرب لطريقة العين من متوسط RGB).</summary>
    private static Rgb Mix(Rgb first, Rgb second)
    {
        var (l1, a1, b1) = Rgb.ToLab(first);
        var (l2, a2, b2) = Rgb.ToLab(second);
        return Rgb.FromLab((l1 + l2) / 2, (a1 + a2) / 2, (b1 + b2) / 2);
    }

    /// <summary>
    /// قياس الجودة: لكل بكسل، بنحسب اللون اللي هيطلع مطبوع فعلاً (خليط القماش مع الحبر
    /// بنسبة التغطية) وبنقيس فرقه ΔE2000 عن اللون الأصلي. البكسلات اللي حبرها اتشال
    /// تحت الحد مش داخلة في القياس، ومكتوب في اللوج إنها متستبعدة.
    /// </summary>
    /// <summary>
    /// لكل بكسل لونه بعيد عن حبره الأساسي: بندوّر على حبر تاني بتغطية تخفيف بتقرّب اللون
    /// أكتر، وبنكتب التغطية دي في قناته — يعني الفيلم بيطلع فيه النقطتين، مش حبر واحد.
    /// </summary>
    private static void ApplySecondInk(PixelBuffer image, SeparationOptions options, List<Ink> inks,
        Mask[] masks, sbyte[] assigned, List<string> log)
    {
        var garment = options.GarmentKnown ? options.GarmentColor : Rgb.White;
        var width = image.Width;
        // كاش على مصفوفة: ٤ بت لكل قناة × عدد الأحبار — أسرع من قاموس على ٣٦ مليون بكسل.
        // ٥ بت لكل قناة (٣٢×٣٢×٣٢) بدل ٤: ألوان كتير كانت بتقع في نفس الدلو فتاخد نفس
        // حل الخلط. على silenced.jpg ده نزّل البكسلات فوق ΔE ٣ من 24.18٪ لـ16.53٪.
        const int Buckets = 32 * 32 * 32;
        var cache = new (int Helper, byte PrimaryCoverage, byte HelperCoverage, double Before, bool Filled)[Buckets * inks.Count];
        long mixed = 0;
        long counted = 0;
        double sumBefore = 0;
        double sumAfter = 0;

        for (var y = 0; y < image.Height; y++)
        for (var x = 0; x < width; x++)
        {
            var index = assigned[y * width + x];
            if (index < 0) continue;
            var coverage = masks[index][x, y];
            if (coverage == 0) continue;

            var original = image.GetRgb(x, y);
            // البحث مرة واحدة لكل لون متكرر — ΔE2000 على ٣٦ مليون بكسل لوحده كان بياكل الوقت.
            var bucket = (((original.R >> 3) << 10) | ((original.G >> 3) << 5) | (original.B >> 3)) * inks.Count + index;
            var pick = cache[bucket];
            if (!pick.Filled)
            {
                var baseColor = Blend(garment, inks[index].Color, coverage / 255.0);
                var before = ColorDifference.DeltaE2000(original, baseColor);
                // النقط مش بتتراكب على الشبلونة: جزء من المساحة حبر أساسي وجزء حبر مساعد
                // والباقي قماش — فبنبحث في الاتنين مع بعض (تغطية الأساسي ممكن تقل).
                pick = (index, coverage, (byte)0, before, true);
                var bestDelta = before;
                for (var j = 0; j < inks.Count; j++)
                {
                    if (j == index) continue;
                    // شبكة ٠٫٠٥ بدل ٠٫١: خطأ اللون متركّز في النص-فاتح (L* ٢٠–٨٠)،
                    // وفيه الفرق بين تغطيتين قريبتين بيبان. القياس: بكسلات فوق ΔE ٣
                    // على silenced.jpg 16.53٪ ← (بيتقاس بعد التغيير).
                    for (var primaryStep = 20; primaryStep >= 1; primaryStep--)
                    {
                        var primary = primaryStep / 20.0;
                        for (var helperStep = 1; helperStep <= 19; helperStep++)
                        {
                            var helper = helperStep / 20.0;
                            if (primary + helper > 1.0) continue;
                            var printed = Mix(garment, inks[j].Color, helper, inks[index].Color, primary);
                            var delta = ColorDifference.DeltaE2000(original, printed);
                            if (delta < bestDelta - 0.25)
                            {
                                bestDelta = delta;
                                pick = (j, (byte)Math.Round(primary * 255), (byte)Math.Round(helper * 255), bestDelta, true);
                            }
                        }
                    }
                }

                cache[bucket] = pick;
            }

            counted++;
            sumBefore += pick.Before;
            var after = pick.Before;
            if (pick.HelperCoverage > 0)
            {
                masks[index][x, y] = pick.PrimaryCoverage;
                var helper = masks[pick.Helper][x, y];
                if (pick.HelperCoverage > helper) masks[pick.Helper][x, y] = pick.HelperCoverage;
                var printed = Mix(garment, inks[pick.Helper].Color, pick.HelperCoverage / 255.0,
                    inks[index].Color, pick.PrimaryCoverage / 255.0);
                after = ColorDifference.DeltaE2000(original, printed);
                mixed++;
            }

            sumAfter += after;
        }

        if (counted == 0) return;
        log.Add($"خلط حبرين: {(mixed).ToString("N0", CultureInfo.InvariantCulture)} بكسل من {(counted).ToString("N0", CultureInfo.InvariantCulture)} ({mixed * 100.0 / counted:0.0}٪) — "
            + $"ΔE متوسط {sumBefore / counted:0.00} ← {sumAfter / counted:0.00}.");
    }

    private static SeparationQuality Measure(PixelBuffer image, SeparationOptions options, List<Ink> inks,
        List<SeparationChannel> channels, Mask[] masks, sbyte[] assigned, int colorsInFile, int inksBeforeMerge)
    {
        if (channels.Count == 0) return new SeparationQuality(colorsInFile, inksBeforeMerge, 0, 0, 0, 0, 0);

        // حبر اتشال من الشبلونات؟ بنعرف من الاسم واللون.
        var kept = new bool[inks.Count];
        foreach (var channel in channels)
        {
            for (var i = 0; i < inks.Count; i++)
            {
                if (kept[i]) continue;
                if (inks[i].Name == channel.Name && inks[i].Color == channel.InkColor) { kept[i] = true; break; }
            }
        }

        var garment = options.GarmentKnown ? options.GarmentColor : Rgb.White;
        var width = image.Width;
        // عيّنة موزّعة على التصميم كله (مش أول الصفوف) عشان P95 يبقى معبّر فعلاً.
        const int MaxSamples = 200_000;
        var totalPixels = (long)image.Width * image.Height;
        var sampleEvery = Math.Max(1, totalPixels / MaxSamples);
        var deltas = new List<double>(4096);
        double sum = 0;
        var max = 0.0;
        long counted = 0;
        long over = 0;

        // القياس على عيّنة موزّعة (حتى ٢٠٠ ألف بكسل): ΔE2000 على ٣٦ مليون بكسل بياخد ثواني
        // من غير ما يغيّر الرقم فعليًا — والعيّنة بتتوزّع على التصميم كله.
        var stride = Math.Max(1, (int)Math.Sqrt((double)totalPixels / MaxSamples));
        for (var y = 0; y < image.Height; y += stride)
        for (var x = 0; x < width; x += stride)
        {
            var index = assigned[y * width + x];
            if (index < 0 || !kept[index]) continue;
            var original = image.GetRgb(x, y);
            // كل حبر ليه تغطية على البكسل ده بيتحسب بالترتيب — خلط حبرين بقى جزء من الحقيقة.
            var sumCoverage = 0.0;
            var red = 0.0;
            var green = 0.0;
            var blue = 0.0;
            for (var k = 0; k < inks.Count; k++)
            {
                if (!kept[k]) continue;
                var share = masks[k][x, y] / 255.0;
                if (share <= 0) continue;
                sumCoverage += share;
                red += inks[k].Color.R * share;
                green += inks[k].Color.G * share;
                blue += inks[k].Color.B * share;
            }

            var paper = Math.Max(0, 1 - sumCoverage);
            var printed = new Rgb(
                (byte)Math.Clamp(Math.Round(garment.R * paper + red), 0, 255),
                (byte)Math.Clamp(Math.Round(garment.G * paper + green), 0, 255),
                (byte)Math.Clamp(Math.Round(garment.B * paper + blue), 0, 255));
            var delta = ColorDifference.DeltaE2000(original, printed);
            sum += delta;
            if (delta > max) max = delta;
            counted++;
            if (delta > 3) over++;
            deltas.Add(delta);
        }

        if (counted == 0) return new SeparationQuality(colorsInFile, inksBeforeMerge, inks.Count, 0, 0, 0, 0);

        deltas.Sort();
        var p95 = deltas.Count == 0 ? 0 : deltas[(int)Math.Min(deltas.Count - 1, Math.Floor(deltas.Count * 0.95))];
        return new SeparationQuality(
            colorsInFile,
            inksBeforeMerge,
            channels.Count,
            sum / counted,
            p95,
            max,
            over * 100.0 / counted);
    }

    private static Rgb Blend(Rgb background, Rgb ink, double coverage)
    {
        var a = Math.Clamp(coverage, 0, 1);
        return new Rgb(
            (byte)Math.Round(background.R * (1 - a) + ink.R * a),
            (byte)Math.Round(background.G * (1 - a) + ink.G * a),
            (byte)Math.Round(background.B * (1 - a) + ink.B * a));
    }

    /// <summary>خلط نقط غير متراكبة: جزء حبر أ، جزء حبر ب، والباقي قماش.</summary>
    private static Rgb Mix(Rgb garment, Rgb inkA, double shareA, Rgb inkB, double shareB)
    {
        var a = Math.Clamp(shareA, 0, 1);
        var b = Math.Clamp(shareB, 0, 1);
        if (a + b > 1) b = 1 - a;
        var paper = 1 - a - b;
        return new Rgb(
            (byte)Math.Clamp(Math.Round(garment.R * paper + inkA.R * a + inkB.R * b), 0, 255),
            (byte)Math.Clamp(Math.Round(garment.G * paper + inkA.G * a + inkB.G * b), 0, 255),
            (byte)Math.Clamp(Math.Round(garment.B * paper + inkA.B * a + inkB.B * b), 0, 255));
    }

    private static bool IsGarment(Rgb c, SeparationOptions options)
    {
        if (!options.GarmentKnown) return false;
        return Rgb.Distance(c, options.GarmentColor) <= GarmentTolerance;
    }

    private sealed record Ink(Rgb Color, string Name, double Hue, double Chroma, double Lightness);

    /// <summary>أقرب حبر بالصبغة الأول: نفس العائلة اللونية أقرب من غريبة عنها.</summary>
    private static double InkDistance(Rgb c, Ink ink)
    {
        var (l, a, b) = Rgb.ToLab(c);
        var chroma = Math.Sqrt(a * a + b * b);
        return InkDistance(l, chroma, HueOf(a, b, chroma), ink);
    }

    /// <summary>نفس الحساب بس بـLab محسوب مرة واحدة للبكسل — التحويل هو أغلى حاجة في الفصل.</summary>
    private static double InkDistance(double l, double chroma, double hue, Ink ink)
    {
        var tone = Math.Abs(l - ink.Lightness) * 0.6;

        // رمادي قدام حبر ملوّن: مفيش تنافس على الصبغة، فالرمادي بيتفضل على الأسود/الرمادي.
        if (chroma < AchromaticChroma) return tone + ink.Chroma * 1.2;
        // لون مشبع قدام حبر رمادي: بيتفضل على صبغته، إلا لو غامق جدًا (وقتها الأسود بياخده).
        if (ink.Chroma < AchromaticChroma) return tone + chroma * (l < 22 ? 0.25 : 1.2);

        var hueDelta = Math.Abs(hue - ink.Hue);
        if (hueDelta > 180) hueDelta = 360 - hueDelta;
        return hueDelta * 1.2 + Math.Abs(chroma - ink.Chroma) * 0.4 + Math.Abs(l - ink.Lightness) * 0.25;
    }

    /// <summary>
    /// نسبة الحبر للبكسل: درجة اللون هي اللي بتحدد التغطية، والحبر بيوصل لكامل تغطيته
    /// عند أغمق درجة في عائلته. الهافتون بعد كده بيحوّل التغطية لنقط.
    /// </summary>
    private static byte ToneCoverage(Rgb c, Ink ink)
    {
        var (l, a, b) = Rgb.ToLab(c);
        var chroma = Math.Sqrt(a * a + b * b);
        return ToneCoverage(c, l, chroma, ink);
    }

    private static byte ToneCoverage(Rgb c, double l, double chroma, Ink ink)
    {
        double ratio;
        if (chroma < AchromaticChroma && ink.Chroma < AchromaticChroma)
        {
            // الرمادي: درجة الإضاءة هي التغطية. أغمق من الحبر = تغطية كاملة.
            ratio = (100 - l) / Math.Max(4, 100 - ink.Lightness);
        }
        else
        {
            // الملوّن: اللون اللي هو نفس الحبر بيتطبع كامل — الشكل في التصميم حبر سادة،
            // مش درجة. الدرجات الأفتح (صبغة أقل) بس هي اللي بتتطبع بنقط.
            var distance = Rgb.Distance(c, ink.Color);
            ratio = distance <= InkSolidDistance || chroma >= ink.Chroma * 0.8
                ? 1.0
                : chroma / Math.Max(6, ink.Chroma);
        }

        return (byte)Math.Clamp(ratio * 255, 0, 255);
    }

    private static double HueOf(double a, double b, double chroma)
    {
        if (chroma < 1e-6) return 0;
        var hue = Math.Atan2(b, a) * 180.0 / Math.PI;
        return hue < 0 ? hue + 360 : hue;
    }

    /// <summary>Median cut على الهيستوجرام، بعدين دمج درجات نفس العائلة في حبر واحد.</summary>
    private static List<Ink> BuildInks(List<List<(Rgb Color, int Count)>> clusters, long total, double minShare,
        List<string> log)
    {
        // العائلات: كل مجموعة بتتجمّع مع عائلتها في الصبغة، وبعدين الحبر بيتقرر من العائلة كلها.
        var families = new List<List<(Rgb Color, Rgb Dominant, long Count)>>();
        foreach (var cluster in clusters.OrderByDescending(c => c.Sum(p => (long)p.Count)))
        {
            var count = cluster.Sum(p => (long)p.Count);
            if (count * 100.0 / total < minShare * 100) continue;
            var color = Average(cluster, count);
            var dominant = cluster.OrderByDescending(p => p.Count).First().Color;
            var (l, a, b) = Rgb.ToLab(color);
            var chroma = Math.Sqrt(a * a + b * b);
            var hue = HueOf(a, b, chroma);

            var existing = families.FindIndex(f =>
            {
                var (famAvg, famHue, famChroma) = Describe(f);
                if (famChroma < AchromaticChroma && chroma < AchromaticChroma) return true;
                if (famChroma < AchromaticChroma || chroma < AchromaticChroma) return false;
                var delta = Math.Abs(famHue - hue);
                if (delta > 180) delta = 360 - delta;
                if (delta > HueTolerance) return false;
                // نفس الصبغة مش كفاية: لونين سادّين مختلفين بنفس العائلة (أحمر وأحمر برتقالي)
                // كانوا بيتدمجوا في شبلونة واحدة. بنضم بس الدرجة (تفتيح) أو لون فرقه ΔE صغير.
                var (famL, _, _) = Rgb.ToLab(famAvg);
                var isTint = chroma < famChroma * 0.85 && l > famL + 5;
                return isTint || ColorDifference.DeltaE2000(famAvg, color) <= FamilyDeltaE;
            });

            if (existing < 0)
            {
                families.Add(new List<(Rgb, Rgb, long)> { (color, dominant, count) });
                continue;
            }

            families[existing].Add((color, dominant, count));
            log.Add($"درجة {color.Hex} اتضمت لعائلة {InkName(families[existing][0].Dominant)} — نفس الصبغة، والهافتون هو اللي بيعمل الدرجة.");
        }

        var inks = new List<Ink>();
        foreach (var family in families)
        {
            var (avg, hue, chroma) = Describe(family);
            // الحبر: في العائلة الملوّنة أقوى درجة صبغة (هي اللي بتتحط في الشبلونة)،
            // وفي العائلة الرمادية أغمق درجة. الدرجات التانية بتتطبع بنقط على نفس الحبر.
            var pick = chroma >= AchromaticChroma
                ? family.Select(m => m.Dominant).OrderByDescending(c => ChromaOf(c)).First()
                : family.Select(m => m.Dominant).OrderBy(c => Rgb.ToLab(c).L).First();
            var (pl, pa, pb) = Rgb.ToLab(pick);
            var pickChroma = Math.Sqrt(pa * pa + pb * pb);
            inks.Add(new Ink(pick, InkName(pick), HueOf(pa, pb, pickChroma), pickChroma, pl));
            _ = avg;
        }

        // الترتيب: الأفتح الأول (تحت الإبرة) والأغمق آخر — زي ترتيب البرس
        var ordered = inks.OrderByDescending(i => i.Lightness).ToList();
        log.Add($"أحبار: {string.Join("، ", ordered.Select(i => $"{i.Name} {i.Color.Hex}"))}");
        return ordered;
    }

    private static (Rgb Average, double Hue, double Chroma) Describe(List<(Rgb Color, Rgb Dominant, long Count)> family)
    {
        var count = family.Sum(m => m.Count);
        var avg = Average(family.Select(m => (m.Color, (int)Math.Min(int.MaxValue, m.Count))).ToList(), count);
        var (l, a, b) = Rgb.ToLab(avg);
        _ = l;
        return (avg, HueOf(a, b, Math.Sqrt(a * a + b * b)), Math.Sqrt(a * a + b * b));
    }

    private static double ChromaOf(Rgb c)
    {
        var (_, a, b) = Rgb.ToLab(c);
        return Math.Sqrt(a * a + b * b);
    }

    /// <summary>بكسل على حد بين حبرين (أو بين حبر وفراغ)؟</summary>
    private static bool IsEdge(sbyte[] assigned, int width, int height, int x, int y, int band)
    {
        var mine = assigned[y * width + x];
        for (var dy = -band; dy <= band; dy++)
        {
            var ny = y + dy;
            if (ny < 0 || ny >= height) continue;
            for (var dx = -band; dx <= band; dx++)
            {
                var nx = x + dx;
                if (nx < 0 || nx >= width) continue;
                if (assigned[ny * width + nx] != mine) return true;
            }
        }

        return false;
    }

    /// <summary>مدى الإضاءة بين ١٠٪ و٩٠٪ من بكسلات الحبر — مقياس التدرّج في التصميم.</summary>
    private static double Spread(List<double> values)
    {
        if (values.Count < 10) return 0;
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[sorted.Count * 9 / 10] - sorted[sorted.Count / 10];
    }

    private static Rgb Average(List<(Rgb Color, int Count)> cluster, long count)
    {
        var r = (byte)Math.Round(cluster.Sum(p => p.Color.R * (double)p.Count) / count);
        var g = (byte)Math.Round(cluster.Sum(p => p.Color.G * (double)p.Count) / count);
        var b = (byte)Math.Round(cluster.Sum(p => p.Color.B * (double)p.Count) / count);
        return new Rgb(r, g, b);
    }

    private static List<List<(Rgb Color, int Count)>> PickClusters(Dictionary<int, int> histogram, int max)
    {
        var pixels = histogram
            .Select(kv => (Color: new Rgb((byte)(kv.Key >> 16), (byte)((kv.Key >> 8) & 0xFF), (byte)(kv.Key & 0xFF)),
                Count: kv.Value))
            .ToList();

        var buckets = new List<List<(Rgb Color, int Count)>> { pixels };
        while (buckets.Count < max)
        {
            var widest = buckets.Where(b => b.Count > 1).OrderByDescending(Range).FirstOrDefault();
            if (widest is null) break;
            var channel = WidestChannel(widest);
            var sorted = widest.OrderBy(p => channel switch
            {
                0 => p.Color.R,
                1 => p.Color.G,
                _ => p.Color.B,
            }).ToList();
            var half = sorted.Sum(p => (long)p.Count) / 2;
            long running = 0;
            var split = 1;
            for (var i = 0; i < sorted.Count - 1; i++)
            {
                running += sorted[i].Count;
                if (running >= half) { split = i + 1; break; }
            }

            buckets.Remove(widest);
            buckets.Add(sorted.Take(split).ToList());
            buckets.Add(sorted.Skip(split).ToList());
        }

        return buckets;
    }

    private static int Range(List<(Rgb Color, int Count)> bucket)
    {
        int rMin = 255, rMax = 0, gMin = 255, gMax = 0, bMin = 255, bMax = 0;
        foreach (var (c, _) in bucket)
        {
            rMin = Math.Min(rMin, c.R); rMax = Math.Max(rMax, c.R);
            gMin = Math.Min(gMin, c.G); gMax = Math.Max(gMax, c.G);
            bMin = Math.Min(bMin, c.B); bMax = Math.Max(bMax, c.B);
        }

        return Math.Max(rMax - rMin, Math.Max(gMax - gMin, bMax - bMin));
    }

    private static int WidestChannel(List<(Rgb Color, int Count)> bucket)
    {
        int rMin = 255, rMax = 0, gMin = 255, gMax = 0, bMin = 255, bMax = 0;
        foreach (var (c, _) in bucket)
        {
            rMin = Math.Min(rMin, c.R); rMax = Math.Max(rMax, c.R);
            gMin = Math.Min(gMin, c.G); gMax = Math.Max(gMax, c.G);
            bMin = Math.Min(bMin, c.B); bMax = Math.Max(bMax, c.B);
        }

        var dr = rMax - rMin;
        var dg = gMax - gMin;
        var db = bMax - bMin;
        return dr >= dg && dr >= db ? 0 : dg >= db ? 1 : 2;
    }

    /// <summary>اسم الحبر من صبغته — زوايا Lab: أحمر ٤٠، برتقالي ٦٠، أصفر ٩٠، أخضر ١٣٥، سماوي ٢٠٠، أزرق ٢٩٠، ماجنتا ٣٣٠.</summary>
    public static string InkName(Rgb c)
    {
        var (l, a, b) = Rgb.ToLab(c);
        var chroma = Math.Sqrt(a * a + b * b);
        if (chroma < 10) return l >= 65 ? "رمادي فاتح" : l >= 30 ? "رمادي" : "أسود";

        var hue = HueOf(a, b, chroma);
        return hue switch
        {
            < 18 => "أحمر غامق",
            < 50 => "أحمر",
            < 68 => "برتقالي",
            < 105 => "أصفر",
            < 165 => "أخضر",
            < 215 => "سماوي",
            < 285 => "أزرق",
            < 330 => "بنفسجي",
            _ => "ماجنتا",
        };
    }
}
