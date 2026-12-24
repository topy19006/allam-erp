using Allam.Separation.Separation;

namespace Allam.Separation.Cost;

public sealed record ChannelInkEstimate(string Channel, double AreaCm2, double CoveragePercent, double InkGrams);

public sealed class InkEstimate
{
    public required IReadOnlyList<ChannelInkEstimate> Channels { get; init; }
    public double TotalInkGrams { get; init; }
    /// <summary>Ink weight of one square centimetre at 100% coverage (from the workshop cost inputs).</summary>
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
            if (ch.Kind == ChannelKind.Underbase) continue;
            double coverage = areaCm2 <= 0 ? 0 : Math.Min(100.0, ch.InkedPixels / (double)Math.Max(1, ch.Coverage.Data.Length) * 100.0);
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
}
