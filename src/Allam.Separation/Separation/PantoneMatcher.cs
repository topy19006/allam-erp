using Allam.Separation.Core;

namespace Allam.Separation.Separation;

/// <summary>
/// أقرب Pantone لكل حبر بـΔE2000، وقائمة الألوان اللي مالهاش مطابق قريب.
/// «قريب» يعني ΔE أقل من أو يساوي الحد (٥ افتراضيًا) — فوق كده اللون بيطلع في القائمة.
/// </summary>
public static class PantoneMatcher
{
    public sealed record Match(string InkName, Rgb InkColour, string PantoneName, Rgb PantoneColour, double DeltaE)
    {
        public bool Covered(double threshold) => DeltaE <= threshold;
    }

    public sealed record PantoneReport(IReadOnlyList<Match> Matches, double Threshold)
    {
        public IReadOnlyList<Match> Uncovered =>
            Matches.Where(m => !m.Covered(Threshold)).ToList();

        public int CoveredCount => Matches.Count - Uncovered.Count;

        public string Summary
        {
            get
            {
                if (Matches.Count == 0) return "Pantone: مفيش أحبار.";
                var worst = Matches.OrderByDescending(m => m.DeltaE).First();
                var uncovered = Uncovered.Count == 0
                    ? "كل الأحبار ليها مطابق"
                    : $"{Uncovered.Count} بدون مطابق قريب: {string.Join("، ", Uncovered.Select(m => m.InkName))}";
                return $"Pantone: {CoveredCount}/{Matches.Count} مطابق (ΔE ≤ {Threshold:0.#}) · {uncovered} · "
                    + $"أبعد فرق {worst.DeltaE:0.00} ({worst.InkName} ↔ {worst.PantoneName})";
            }
        }
    }

    public static PantoneReport Build(IReadOnlyList<SeparationChannel> channels, double threshold = 5.0)
    {
        var matches = new List<Match>();
        foreach (var channel in channels)
        {
            var best = Nearest(channel.InkColor);
            if (best is null) continue;
            matches.Add(new Match(channel.Name, channel.InkColor, best.Value.Entry.Name, best.Value.Entry.Colour, best.Value.DeltaE));
        }

        return new PantoneReport(matches, threshold);
    }

    public static (PantoneLibrary.Entry Entry, double DeltaE)? Nearest(Rgb colour)
    {
        PantoneLibrary.Entry? best = null;
        var bestDelta = double.MaxValue;
        foreach (var entry in PantoneLibrary.All)
        {
            var delta = ColorDifference.DeltaE2000(colour, entry.Colour);
            if (delta >= bestDelta) continue;
            bestDelta = delta;
            best = entry;
        }

        return best is null ? null : (best, bestDelta);
    }
}
