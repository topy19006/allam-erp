using System.Globalization;
using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Quality;

/// <summary>جودة شبلونة واحدة بالأرقام: مساحتها مقابل اللي التصميم طلبه، وتشتّتها، وغبارها.</summary>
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
/// تقييم الفصل من غير عين المستخدم: المرجع هو التصميم نفسه — كل بكسل بيتنسب لأقرب حبر،
/// وبنقارن ده بتغطية القناة الفعلية. الدرجة ٠–١٠٠ لكل قناة وللفصل كله.
/// </summary>
public sealed class ChannelQualityReport
{
    public required IReadOnlyList<ChannelQuality> Channels { get; init; }
    public required double OverallScore { get; init; }
    public required IReadOnlyList<string> Findings { get; init; }

    public ChannelQuality? Worst =>
        Channels.Count == 0 ? null : Channels.OrderBy(c => c.Score).First();

    public bool HasWeakChannel => Channels.Any(c => c.IsWeak);

    public string Summary =>
        $"جودة الفصل {OverallScore:0}٪ · " + string.Join(" · ", Channels.Select(c => $"{c.Name} {c.Score:0}"))
        + (Worst is not null && Worst.IsWeak ? $" · أضعف شبلونة: {Worst.Name} {Worst.Score:0}" : string.Empty);

    public static ChannelQualityReport Compute(IReadOnlyList<SeparationChannel> channels, PixelBuffer source,
        SeparationOptions options)
    {
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(source);
        var width = source.Width;
        var height = source.Height;
        var total = (double)width * height;
        var dpi = source.Dpi > 0 ? source.Dpi : 300;
        var speckMinPx = Math.Max(1.0, 0.5 * Math.Pow(dpi / 25.4, 2));   // ٠٫٥ مم²
        var garment = options.GarmentKnown ? options.GarmentColor : (Rgb?)null;

        // ١) المرجع: كل بكسل تصميم بيتنسب لأقرب حبر بلونه.
        var inks = channels.Where(c => c.Kind != ChannelKind.Underbase).ToList();
        var reference = new long[inks.Count];
        long designPixels = 0;
        if (inks.Count > 0)
        {
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if (source.GetAlpha(x, y) < 8) continue;
                var color = source.GetRgb(x, y);
                if (garment is { } g && Rgb.Distance(color, g) <= 4) continue;
                designPixels++;
                var best = 0;
                var bestDistance = double.MaxValue;
                for (var i = 0; i < inks.Count; i++)
                {
                    var d = Rgb.Distance(color, inks[i].InkColor);
                    if (d < bestDistance) { bestDistance = d; best = i; }
                }
                reference[best]++;
            }
        }

        var rows = new List<ChannelQuality>(channels.Count);
        var findings = new List<string>();
        var weighted = 0.0;
        var weightSum = 0.0;
        long silhouette = 0;
        foreach (var value in reference) silhouette += value;

        foreach (var channel in channels)
        {
            var mask = channel.Coverage;
            long inked = 0;
            for (var i = 0; i < mask.Data.Length; i++) if (mask.Data[i] != 0) inked++;
            var areaPercent = total <= 0 ? 0 : inked * 100.0 / total;
            var components = Components(mask, speckMinPx);
            var largestShare = inked == 0 ? 0 : components.Largest * 100.0 / inked;
            var speckShare = inked == 0 ? 0 : components.SpeckArea * 100.0 / inked;

            double referencePercent;
            double matchPercent;
            double score;
            if (channel.Kind == ChannelKind.Underbase)
            {
                // الأرضية مرجعها سيلويت الحبر: المفروض تطلع أصغر منه بالشوك (٠٫٨٥ نصيب متوقع).
                referencePercent = designPixels <= 0 ? 0 : silhouette * 100.0 / total;
                var ratio = referencePercent <= 0 ? 1 : areaPercent / referencePercent;
                matchPercent = ratio > 1 ? 100 : ratio * 100;
                var areaScore = 1 - Math.Min(1, Math.Abs(ratio - 0.85) / 0.30);
                score = 100 * (0.6 * Math.Max(0, areaScore) + 0.4 * SpeckScore(components, inked));
            }
            else
            {
                var index = inks.IndexOf(channel);
                referencePercent = designPixels <= 0 || index < 0 ? 0 : reference[index] * 100.0 / total;
                var ratio = referencePercent <= 0 ? (areaPercent <= 0 ? 1 : 0) : areaPercent / referencePercent;
                // المطابقة: نسبة بكسلات الشبلونة اللي التصميم نسبها للحبر ده.
                matchPercent = inked == 0 ? 0 : Math.Min(100, ratio * 100);
                var areaScore = referencePercent <= 0
                    ? (areaPercent <= 0 ? 1 : 0)
                    : 1 - Math.Min(1, Math.Abs(areaPercent - referencePercent) / Math.Max(referencePercent, 0.5));
                score = 100 * (0.5 * Math.Max(0, areaScore) + 0.3 * (matchPercent / 100.0)
                    + 0.2 * SpeckScore(components, inked));
            }

            var row = new ChannelQuality(channel.Name, channel.Kind, areaPercent, referencePercent,
                referencePercent <= 0 ? (areaPercent <= 0 ? 1 : 0) : areaPercent / referencePercent,
                components.Count, largestShare, components.SpeckCount, speckShare, matchPercent, score);
            rows.Add(row);
            weighted += score * Math.Max(areaPercent, 0.01);
            weightSum += Math.Max(areaPercent, 0.01);

            if (row.IsWeak)
                findings.Add($"{channel.Name}: {score:0}/100 — مساحة {areaPercent:0.0}٪ مقابل مرجع {referencePercent:0.0}٪");
            else if (channel.Kind != ChannelKind.Underbase && Math.Abs(row.AreaRatio - 1) > 0.15)
                findings.Add($"{channel.Name}: مساحتها {areaPercent:0.0}٪ مقابل {referencePercent:0.0}٪ في التصميم "
                    + $"({row.AreaRatio:0.00}× — فرق أكبر من 15٪)");
            if (speckShare > 1.5)
                findings.Add($"{channel.Name}: غبار {(components.SpeckCount).ToString("N0", CultureInfo.InvariantCulture)} نقطة صغيرة ({speckShare:0.0}٪ من الشبلونة)");
            if (components.Count > 40 && largestShare < 30)
                findings.Add($"{channel.Name}: متقطّع — {(components.Count).ToString("N0", CultureInfo.InvariantCulture)} قطعة وأكبر واحدة {largestShare:0}٪");
        }

        if (designPixels == 0)
            findings.Add("التصميم مفيهوش بكسلات حبر بعد استبعاد لون القماش — المرجع فاضي.");
        if (rows.Count == 0)
            findings.Add("مفيش شبلونات تتقيّم.");

        return new ChannelQualityReport
        {
            Channels = rows,
            OverallScore = weightSum <= 0 ? 0 : weighted / weightSum,
            Findings = findings,
        };
    }

    private sealed record ComponentsInfo(int Count, long Largest, int SpeckCount, long SpeckArea);

    /// <summary>الأشكال المتصلة في الشبلونة: عددها، أكبر واحد، والغبار (أصغر من ٠٫٥ مم²).</summary>
    private static ComponentsInfo Components(Mask mask, double speckMinPx)
    {
        var width = mask.Width;
        var height = mask.Height;
        var visited = new bool[width * height];
        var stack = new Stack<int>();
        var count = 0;
        long largest = 0;
        var speckCount = 0;
        long speckArea = 0;

        for (var i = 0; i < mask.Data.Length; i++)
        {
            if (mask.Data[i] == 0 || visited[i]) continue;
            count++;
            long area = 0;
            visited[i] = true;
            stack.Push(i);
            while (stack.Count > 0)
            {
                var index = stack.Pop();
                area++;
                var x = index % width;
                var y = index / width;
                void Take(int nx, int ny)
                {
                    var q = ny * width + nx;
                    if (visited[q] || mask.Data[q] == 0) return;
                    visited[q] = true;
                    stack.Push(q);
                }
                if (x > 0) Take(x - 1, y);
                if (x < width - 1) Take(x + 1, y);
                if (y > 0) Take(x, y - 1);
                if (y < height - 1) Take(x, y + 1);
            }

            if (area > largest) largest = area;
            if (area <= speckMinPx)
            {
                speckCount++;
                speckArea += area;
            }
        }

        return new ComponentsInfo(count, largest, speckCount, speckArea);
    }

    /// <summary>درجة الغبار ٠–١: كل ما الغبار أكتر، الدرجة أقل (١٪ غبار = خصم ٤٠٪).</summary>
    private static double SpeckScore(ComponentsInfo components, long inked)
    {
        if (inked <= 0) return 1;
        var share = components.SpeckArea / (double)inked;
        return Math.Max(0, 1 - share * 40);
    }
}
