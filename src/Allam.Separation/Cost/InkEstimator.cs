using Allam.Separation.Separation;

namespace Allam.Separation.Cost;

public sealed record ChannelInkEstimate(string Channel, double AreaCm2, double CoveragePercent, double InkGrams);

public sealed class InkEstimate
{
    public required IReadOnlyList<ChannelInkEstimate> Channels { get; init; }
    public double TotalInkGrams { get; init; }
    /// <summary>
    /// وزن الحبر للسم² عند تغطية ١٠٠٪. القيمة جاية من إعدادات البرنامج
    /// (`Printing.InkGramsPerCm2`، وبتتظبط من شاشة فصل الألوان) — مش رقم مثبت في المحرك.
    /// </summary>
    public double GramsPerCm2AtSolid { get; init; }
    public double DesignAreaCm2 { get; init; }

    /// <summary>Ink and cost for one piece; the cost engine feeds these numbers into the cost sheet.</summary>
    public static InkEstimate Compute(IEnumerable<SeparationChannel> channels, double designWidthMm, double designHeightMm, double gramsPerCm2AtSolid)
    {
        double areaCm2 = designWidthMm / 10.0 * (designHeightMm / 10.0);
        var list = new List<ChannelInkEstimate>();
        double total = 0;
        foreach (var ch in channels)
        {
            // الأرضية البيضا حبر برضه — وهي أغزر شبلونة في السلك سكرين (بتغطي التصميم كله).
            // استثناؤها كان بيقلل تقدير الحبر للقطعة (ومن ثم التكلفة) بشكل كبير.
            // Tonal coverage counts as its share: a 40% halftone lays down 40% of the ink, not 100%.
            double coverage = areaCm2 <= 0 ? 0 : Math.Min(100.0, CoveragePercent(ch.Coverage));
            double grams = areaCm2 * (coverage / 100.0) * gramsPerCm2AtSolid;
            total += grams;
            list.Add(new ChannelInkEstimate(ch.Name, Math.Round(areaCm2, 2), Math.Round(coverage, 1), Math.Round(grams, 3)));
        }
        return new InkEstimate
        {
            Channels = list,
            TotalInkGrams = Math.Round(total, 3),
            GramsPerCm2AtSolid = gramsPerCm2AtSolid,
            DesignAreaCm2 = Math.Round(areaCm2, 2),
        };
    }

    /// <summary>Mean coverage of a map in percent — the ink a screen really lays down.</summary>
    private static double CoveragePercent(Core.Mask mask)
    {
        var data = mask.Data;
        if (data.Length == 0) return 0;
        long sum = 0;
        for (int i = 0; i < data.Length; i++) sum += data[i];
        return sum * 100.0 / 255.0 / data.Length;
    }
}
