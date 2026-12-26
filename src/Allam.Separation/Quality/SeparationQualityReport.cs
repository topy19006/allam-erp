using System.Buffers;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Allam.Separation.Trace;

namespace Allam.Separation.Quality;

/// <summary>
/// أرقام شبلونة واحدة كما يقيسها التقييم الذاتي: مساحتها مقابل اللي التصميم طالبه،
/// عدد الأشكال المتقطّعة، أكبر شكل، والنقط الصغيرة (غبار على الشبلونة).
/// </summary>
public sealed record ChannelQuality(
    string Name,
    ChannelKind Kind,
    double AreaPercent,
    double ReferencePercent,
    double AreaRatio,
    int ComponentCount,
    double LargestComponentShare,
    int SpeckCount,
    double SpeckSharePercent,
    double MatchPercent,
    double Score)
{
    /// <summary>الشبلونة دي محتاجة تدخّل — دي اللي بتسحب الدرجة الكلية لتحت.</summary>
    public bool IsWeak => Score < 60;
}

/// <summary>
/// تقييم الفصل من غير عين المستخدم: لكل قناة مساحة مقابل مرجع التصميم، تشتّت الشكل،
/// ونقط صغيرة، وفي الآخر درجة ٠–١٠٠ للقناة وللفصل كله. كل الأرقام محسوبة من البكسلات
/// نفسها — مفيش خدمة خارجية ولا موديل.
/// </summary>
public sealed class SeparationQualityReport
{
    /// <summary>تغطية ٥٠٪ = البكسل بيتطبع. أقل من كده حافة ناعمة مش بتحبر الفيلم.</summary>
    public const byte PrintThreshold = 128;

    public required IReadOnlyList<ChannelQuality> Channels { get; init; }
    /// <summary>درجة الفصل كله ٠–١٠٠ (متوسط مرجّح بمساحة كل حبر).</summary>
    public required double OverallScore { get; init; }
    public required double TargetScore { get; init; }
    /// <summary>عدد المحاولات اللي المحرك عملها للوصول للنتيجة دي.</summary>
    public required int Attempts { get; init; }
    /// <summary>الإعدادات اللي كسبت (وصف قصير بالعربي).</summary>
    public required string AppliedSettings { get; init; }
    /// <summary>سطر واحد يظهر في الشاشة.</summary>
    public required string Summary { get; init; }
    /// <summary>المشاكل المحددة اللي اتلقطت — كل واحدة قابلة للعرض لوحدها.</summary>
    public required IReadOnlyList<string> Findings { get; init; }
    /// <summary>سجل المحاولات: «المحاولة ١ (إعداداتك): ٦٤» …</summary>
    public IReadOnlyList<string> AttemptTrace { get; init; } = Array.Empty<string>();

    public bool MeetsTarget => OverallScore >= TargetScore;

    /// <summary>لون القماش اللي المرجع اتحسب عليه — مدخل من المستخدم، مش تخمين.</summary>
    public Rgb? Garment { get; init; }

    /// <summary>true لو المستخدم حدّد لون القماش؛ false معناها المرجع مبناش على قماش معروف.</summary>
    public bool GarmentKnown { get; init; }

    /// <summary>
    /// هل فيه عيب الحلقة تقدر تصلحه؟ الغبار والتقطيع بيتصلحوا بالتنضيف والتسميك؛
    /// فرق المساحة أو الشبلونة الفاضية مش بيتصلحوا بإعادة المحاولة، فمش بنحرق وقت عليهم.
    /// </summary>
    public bool HasFixableDefect => Channels.Any(c =>
        c.SpeckSharePercent > 1.5 || (c.ComponentCount > 40 && c.LargestComponentShare < 30));

    public ChannelQuality? Worst =>
        Channels.Count == 0 ? null : Channels.OrderBy(c => c.Score).First();

    public ChannelQuality? For(string name) =>
        Channels.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// يقيس نتيجة فصل. <paramref name="source"/> هي الصورة اللي اتنفذ عليها الفصل فعليًا
    /// (بعد إزالة الخلفية لو كانت شغالة)، لأنها المرجع اللي القنوات المفروض تمثّلها.
    /// </summary>
    public static SeparationQualityReport Compute(
        SeparationResult result,
        PixelBuffer source,
        double targetScore = 85,
        int attempts = 1,
        string appliedSettings = "",
        IReadOnlyList<string>? attemptTrace = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(source);

        int w = source.Width, h = source.Height;
        double designPixels = (double)w * h;
        double speckMinPx = Math.Max(1.0, 0.5 * Math.Pow(source.Dpi / 25.4, 2)); // ٠٫٥ مم²

        var channels = result.Channels;
        var inkChannels = channels.Where(c => c.Kind != ChannelKind.Underbase).ToList();

        // ١) الأشكال المتقطّعة والنقط الصغيرة لكل قناة — على الماسك كامل الدقة.
        var components = new Components[channels.Count];
        for (int i = 0; i < channels.Count; i++)
            components[i] = MeasureComponents(channels[i].Coverage, speckMinPx);

        // ٢) المرجع: كل بكسل في التصميم بيتنسب لأقرب حبر، ونقارن ده باللي القناة غطّته فعلاً.
        //    البكسل اللي لونه لون القماش بيتحسب «من غير حبر» — الأبيض في تصميم على قميص
        //    أبيض مش شبلونة، القماش هو اللي بيبان.
        Rgb? garment = result.Options.Garment.IsColorSpecified ? result.Options.Garment.Color : null;
        var reference = ReferencePass(source, inkChannels, garment,
            result.Options.Underbase.KnockoutDarkInks, result.Options.Underbase.DarkInkLuminanceThreshold);

        var rows = new List<ChannelQuality>(channels.Count);
        var findings = new List<string>();

        for (int i = 0; i < channels.Count; i++)
        {
            var ch = channels[i];
            // البكسل بيتحسب حبر لو تغطيته ٥٠٪ أو أكتر — نفس عتبة الفيلم. الحواف الناعمة
            // (تغطية أقل من النص) مش بتتطبع، وكان عدّها بينفخ مساحة الشبلونة ويوهّم إن الخط أعرض من الأصل.
            long inked = 0;
            var data = ch.Coverage.Data;
            for (int p = 0; p < data.Length; p++) if (data[p] >= PrintThreshold) inked++;

            double areaPercent = designPixels <= 0 ? 0 : inked * 100.0 / designPixels;
            var comp = components[i];

            double referencePercent, matchPercent, score;
            if (ch.Kind == ChannelKind.Underbase)
            {
                // الأرضية مش حبر تصميم: مرجعها البكسلات اللي محتاجة أرضية (الأحبار الغامقة
                // بتتشال من تحتها بـKnockout، فمش داخلة في المرجع).
                referencePercent = reference.UnderbaseRefPercent;
                double ratio = referencePercent <= 0 ? 1 : areaPercent / referencePercent;
                matchPercent = ratio > 1 ? 100 : ratio * 100;
                // الأرضية بتطلع أصغر من الحبر بمقدار التضييق — ٠٫٨٥ هو النصيب المتوقع.
                double areaScore = 1 - Math.Min(1, Math.Abs(ratio - 0.85) / 0.30);
                double speckScore = SpeckScore(comp, inked);
                score = 100 * (0.6 * Math.Max(0, areaScore) + 0.4 * speckScore);
            }
            else
            {
                int index = reference.IndexByName(channels, ch);
                referencePercent = index < 0 ? 0 : reference.RefPercent(index);
                matchPercent = index < 0 ? 0 : reference.MatchPercent(index);
                double areaScore = referencePercent <= 0
                    ? (areaPercent <= 0 ? 1 : 0)
                    : 1 - Math.Min(1, Math.Abs(areaPercent - referencePercent) / Math.Max(referencePercent, 0.5));
                double speckScore = SpeckScore(comp, inked);
                score = 100 * (0.45 * Math.Max(0, areaScore) + 0.35 * (matchPercent / 100.0) + 0.20 * speckScore);
            }

            double largestShare = inked == 0 ? 0 : comp.Largest * 100.0 / inked;
            double speckShare = inked == 0 ? 0 : comp.SpeckArea * 100.0 / inked;
            double areaRatio = referencePercent <= 0 ? (areaPercent <= 0 ? 1 : 0) : areaPercent / referencePercent;

            rows.Add(new ChannelQuality(
                ch.Name, ch.Kind,
                Math.Round(areaPercent, 2),
                Math.Round(referencePercent, 2),
                Math.Round(areaRatio, 2),
                comp.Count,
                Math.Round(largestShare, 1),
                comp.Specks,
                Math.Round(speckShare, 1),
                Math.Round(matchPercent, 1),
                Math.Round(score, 1)));

            if (ch.Kind != ChannelKind.Underbase)
                AddChannelFindings(findings, ch, areaPercent, referencePercent, comp, largestShare, speckShare, score);
        }

        double overall = WeightedScore(rows);
        var summary = BuildSummary(overall, targetScore, rows);

        return new SeparationQualityReport
        {
            Channels = rows,
            OverallScore = Math.Round(overall, 1),
            TargetScore = targetScore,
            Attempts = Math.Max(1, attempts),
            AppliedSettings = appliedSettings,
            Summary = summary,
            Findings = findings,
            Garment = garment,
            GarmentKnown = garment is not null,
            AttemptTrace = attemptTrace ?? Array.Empty<string>(),
        };
    }

    private static double SpeckScore(in Components comp, long inked)
    {
        if (inked <= 0) return 1;
        double speckShare = comp.SpeckArea / (double)inked;
        // ٥٪ من مساحة الشبلونة غبار = صفر. أقل من كده بيتناقص بالتناسب.
        return 1 - Math.Min(1, speckShare / 0.05);
    }

    /// <summary>الأحبار الصغيرة وزنها أقل، والأرضية وزنها مسقوف عشان ما تسحبش الدرجة لوحدها.</summary>
    private static double WeightedScore(IReadOnlyList<ChannelQuality> rows)
    {
        double sum = 0, weight = 0;
        foreach (var row in rows)
        {
            double w = Math.Max(0.5, row.ReferencePercent);
            if (row.Kind == ChannelKind.Underbase) w = Math.Min(w, 5);
            sum += row.Score * w;
            weight += w;
        }
        return weight <= 0 ? 0 : sum / weight;
    }

    private static string BuildSummary(double overall, double target, IReadOnlyList<ChannelQuality> rows)
    {
        var worst = rows.OrderBy(r => r.Score).FirstOrDefault();
        var head = overall >= target
            ? $"جودة الفصل {overall:0}/100 — فوق الهدف ({target:0})."
            : $"جودة الفصل {overall:0}/100 — أقل من الهدف ({target:0}).";
        return worst is null ? head : $"{head} أضعف شبلونة: {worst.Name} {worst.Score:0}.";
    }

    private static void AddChannelFindings(List<string> findings, SeparationChannel ch,
        double areaPercent, double referencePercent, in Components comp, double largestShare, double speckShare, double score)
    {
        if (comp.Count == 0)
        {
            findings.Add($"{ch.Name}: الشبلونة فاضية — مفيش أي بكسل عليه حبر.");
            return;
        }

        if (referencePercent > 0.05 && Math.Abs(areaPercent - referencePercent) / referencePercent > 0.25)
        {
            var direction = areaPercent < referencePercent ? "ناقصة" : "زيادة";
            findings.Add($"{ch.Name}: مساحتها {areaPercent:0.#}٪ مقابل {referencePercent:0.#}٪ في التصميم — {direction} " +
                         $"{Math.Abs(areaPercent - referencePercent) / referencePercent * 100:0}٪.");
        }

        if (comp.Specks > 0 && speckShare > 1.5)
            findings.Add($"{ch.Name}: {comp.Specks} نقطة صغيرة (أقل من ٠٫٥ مم²) = {speckShare:0.#}٪ من الشبلونة — غبار بيتطبع.");

        if (comp.Count >= 40 && largestShare < 8 && ch.Kind != ChannelKind.White)
            findings.Add($"{ch.Name}: {comp.Count} شكل وأكبرهم {largestShare:0.#}٪ بس — الشكل متقطّع.");

        if (score < 45)
            findings.Add($"{ch.Name}: درجة {score:0}/100 — الشبلونة دي محتاجة مراجعة قبل الحرق.");
    }

    // ————— المرجع: أقرب حبر لكل بكسل —————

    private sealed class ReferenceResult
    {
        public required int Samples { get; init; }
        public required long[] RefCount { get; init; }
        public required long[] CoverCount { get; init; }
        public required long[] AgreeCount { get; init; }
        public required List<SeparationChannel> Inks { get; init; }
        /// <summary>بكسلات التصميم اللي المفروض تتحط تحتها أرضية.</summary>
        public long UnderbaseCovered { get; init; }

        public double UnderbaseRefPercent => Samples <= 0 ? 0 : UnderbaseCovered * 100.0 / Samples;

        public double RefPercent(int index) =>
            Samples <= 0 ? 0 : RefCount[index] * 100.0 / Samples;

        public double MatchPercent(int index)
        {
            long union = CoverCount[index] + RefCount[index] - AgreeCount[index];
            return union <= 0 ? 100 : AgreeCount[index] * 100.0 / union;
        }

        public int IndexByName(IReadOnlyList<SeparationChannel> all, SeparationChannel channel)
        {
            for (int i = 0; i < Inks.Count; i++) if (ReferenceEquals(Inks[i], channel)) return i;
            return -1;
        }
    }

    private static ReferenceResult ReferencePass(PixelBuffer source, List<SeparationChannel> inks,
        Rgb? garment, bool knockoutDark, double darkThreshold)
    {
        int w = source.Width, h = source.Height;
        int stride = Math.Max(1, (int)Math.Sqrt(w * (double)h / 40_000.0));

        int k = inks.Count;
        var refCount = new long[k];
        var coverCount = new long[k];
        var agreeCount = new long[k];
        var labs = new Lab[k];
        var dark = new bool[k];
        for (int i = 0; i < k; i++)
        {
            labs[i] = ColorMath.ToLab(inks[i].InkColor);
            dark[i] = inks[i].InkColor.Luminance < darkThreshold;
        }
        Lab? garmentLab = garment is null ? null : ColorMath.ToLab(garment.Value);

        long samples = 0, underbaseCovered = 0;
        for (int y = 0; y < h; y += stride)
            for (int x = 0; x < w; x += stride)
            {
                samples++;
                int p = y * w + x;
                if (source.Data[p * 4 + 3] < 8) continue; // شفاف = قماش، مش حبر

                int nearest = -1;
                double best = double.MaxValue;
                Lab? pixelLab = null;
                if (k > 0)
                {
                    pixelLab = ColorMath.ToLab(source.GetRgb(x, y));
                    for (int i = 0; i < k; i++)
                    {
                        double d = ColorMath.DeltaE76(pixelLab.Value, labs[i]);
                        if (d < best) { best = d; nearest = i; }
                    }
                }
                // لون القماش = مفيش حبر مطلوب هناك (الأبيض على قميص أبيض) — بس بشرط إن القماش
                // يكون أقرب للبكسل من أي حبر بفرق واضح. من غير الشرط ده، الأسود على قميص غامق
                // كان بيتحسب «قماش» فشبلونة الأسود تطلع من غير مرجع ودرجتها ٢٠ دايمًا.
                if (nearest >= 0 && garmentLab is not null && pixelLab is not null)
                {
                    double toGarment = ColorMath.DeltaE76(pixelLab.Value, garmentLab.Value);
                    // قريب من لون القميص (ΔE ≤ ١٠) AND القميص مش أبعد من أقرب حبر: بكده الأبيض
                    // على قميص أبيض يفضل «من غير حبر»، والأسود على قميص غامق ياخد شبلونته.
                    if (toGarment <= 10 && toGarment <= best + 2.0)
                        nearest = -1;
                }

                if (nearest >= 0) refCount[nearest]++;

                for (int i = 0; i < k; i++)
                {
                    if (inks[i].Coverage.Data[p] == 0) continue;
                    coverCount[i]++;
                    if (nearest == i) agreeCount[i]++;
                }

                // الأرضية مطلوبة تحت كل حبر ما عدا الغامق (اللي بيتطبع على القماش مباشرة).
                if (nearest >= 0 && !(knockoutDark && dark[nearest])) underbaseCovered++;
            }

        return new ReferenceResult
        {
            Samples = (int)samples,
            RefCount = refCount,
            CoverCount = coverCount,
            AgreeCount = agreeCount,
            Inks = inks,
            UnderbaseCovered = underbaseCovered,
        };
    }

    // ————— الأشكال المتصلة —————

    private readonly record struct Components(int Count, long Largest, int Specks, long SpeckArea);

    /// <summary>يعدّ المكوّنات المتصلة (٨ اتجاهات، زي تنضيف المحرك) من غير مصفوفة تسميات.</summary>
    private static Components MeasureComponents(Mask mask, double speckMinPx)
    {
        int w = mask.Width, h = mask.Height, n = w * h;
        var visited = ArrayPool<byte>.Shared.Rent(n);
        var queue = new ComponentQueue(n);
        int count = 0, specks = 0;
        long largest = 0, speckArea = 0;
        try
        {
            Array.Clear(visited, 0, n);
            for (int start = 0; start < n; start++)
            {
                if (visited[start] != 0 || mask.Data[start] < PrintThreshold) continue;
                queue.Clear();
                queue.Add(start);
                visited[start] = 1;
                for (int qi = 0; qi < queue.Count; qi++)
                {
                    int p = queue[qi];
                    int px = p % w, py = p / w;
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int ny = py + oy;
                        if (ny < 0 || ny >= h) continue;
                        int row = ny * w;
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            if (ox == 0 && oy == 0) continue;
                            int nx = px + ox;
                            if (nx < 0 || nx >= w) continue;
                            int q = row + nx;
                            if (visited[q] != 0 || mask.Data[q] < PrintThreshold) continue;
                            visited[q] = 1;
                            queue.Add(q);
                        }
                    }
                }

                long area = queue.Count;
                count++;
                if (area > largest) largest = area;
                if (area < speckMinPx)
                {
                    specks++;
                    speckArea += area;
                }
            }
        }
        finally
        {
            queue.Dispose();
            ArrayPool<byte>.Shared.Return(visited);
        }
        return new Components(count, largest, specks, speckArea);
    }
}
