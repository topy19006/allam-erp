using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Films;

/// <summary>قياس الحبر في التصميم وفي الشبلونة: عدد البكسلات وعرض الخط، بنفس الوحدة.</summary>
public static class Measure
{
    public sealed record Result(long Total, long Inked, double SharePercent, double MedianRunMm, double P90RunMm)
    {
        public override string ToString() =>
            $"بكسلات {Inked.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}/{Total.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} = {SharePercent:0.00}٪، عرض الخط الوسيط {MedianRunMm:0.000} مم (٩٠٪ ≤ {P90RunMm:0.000} مم)";
    }

    /// <summary>يقيس القناع: النسبة، وعرض الخط الأفقي الوسيط بالمليمتر.</summary>
    public static Result Of(Mask mask, byte threshold, double mmPerPixel)
    {
        long inked = 0;
        var runs = new List<int>();
        for (var y = 0; y < mask.Height; y++)
        {
            var run = 0;
            for (var x = 0; x < mask.Width; x++)
            {
                if (mask[x, y] >= threshold)
                {
                    run++;
                    inked++;
                }
                else if (run > 0)
                {
                    runs.Add(run);
                    run = 0;
                }
            }

            if (run > 0) runs.Add(run);
        }

        var total = (long)mask.Width * mask.Height;
        return new Result(total, inked, total == 0 ? 0 : inked * 100.0 / total, Median(runs) * mmPerPixel,
            Percentile(runs, 0.9) * mmPerPixel);
    }

    private static double Median(List<int> values) => Percentile(values, 0.5);

    private static double Percentile(List<int> values, double p)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToList();
        var index = (int)Math.Clamp(Math.Round(p * (sorted.Count - 1)), 0, sorted.Count - 1);
        return sorted[index];
    }
}
