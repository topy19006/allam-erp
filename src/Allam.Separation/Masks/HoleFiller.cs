using System.Globalization;
using Allam.Separation.Core;

namespace Allam.Separation.Masks;

/// <summary>
/// تقرير سد الفتحات لقناة واحدة — كل الأرقام من البكسلات نفسها.
/// </summary>
public sealed record HoleReport(
    double ThresholdMm,
    int HolesFound,
    int HolesFilled,
    long PixelsFilled,
    double LargestFilledMm,
    double LargestHoleMm,
    bool LettersAtRisk)
{
    public string Summary =>
        $"فتحات: {(HolesFilled).ToString("N0", CultureInfo.InvariantCulture)} اتسدت من {(HolesFound).ToString("N0", CultureInfo.InvariantCulture)} · {(PixelsFilled).ToString("N0", CultureInfo.InvariantCulture)} بكسل · "
        + $"أكبر فتحة اتسدت {LargestFilledMm:0.00} مم (الحد {ThresholdMm:0.00} مم)";
}

/// <summary>تقرير السد على كل قنوات الشغل.</summary>
public sealed record HoleFillTotals(
    double ThresholdMm,
    int Channels,
    int HolesFound,
    int HolesFilled,
    long PixelsFilled,
    double LargestFilledMm,
    double LargestHoleMm,
    bool LettersAtRisk)
{
    public string Summary =>
        $"سد الفتحات الصغيرة {ThresholdMm:0.00} مم: {(HolesFilled).ToString("N0", CultureInfo.InvariantCulture)} فتحة اتسدت من {(HolesFound).ToString("N0", CultureInfo.InvariantCulture)} "
        + $"على {Channels} شبلونة · {(PixelsFilled).ToString("N0", CultureInfo.InvariantCulture)} بكسل · أكبر فتحة اتسدت {LargestFilledMm:0.00} مم";
}

/// <summary>
/// سد الفتحات الصغيرة: الفتحة هي فراغ محبوس جوه الحبر (مش متوصل بحدود الشبلونة).
/// بيتسد بس اللي قطره المكافئ (٢×جذر(المساحة/ط)) أقل من الحد — عشان بطن الحروف
/// زي O و ب و ق ما يتقفلش. الحد صفر = مقفول.
/// </summary>
public static class HoleFiller
{
    /// <summary>فوق الحد ده بنحذّر إن بطن الحروف ممكن يتقفل.</summary>
    public const double LettersRiskMm = 0.5;

    public static Mask Fill(Mask mask, double thresholdMm, double dpi, out HoleReport report)
    {
        ArgumentNullException.ThrowIfNull(mask);
        var result = mask.Clone();
        if (thresholdMm <= 0 || dpi <= 0)
        {
            report = new HoleReport(thresholdMm, 0, 0, 0, 0, 0, false);
            return result;
        }

        var width = mask.Width;
        var height = mask.Height;
        var outside = new bool[width * height];
        var stack = new Stack<int>();

        void Seed(int x, int y)
        {
            var index = y * width + x;
            if (outside[index] || mask.Data[index] != 0) return;
            outside[index] = true;
            stack.Push(index);
        }

        for (var x = 0; x < width; x++) { Seed(x, 0); Seed(x, height - 1); }
        for (var y = 0; y < height; y++) { Seed(0, y); Seed(width - 1, y); }
        while (stack.Count > 0)
        {
            var index = stack.Pop();
            var x = index % width;
            var y = index / width;
            if (x > 0) Seed(x - 1, y);
            if (x < width - 1) Seed(x + 1, y);
            if (y > 0) Seed(x, y - 1);
            if (y < height - 1) Seed(x, y + 1);
        }

        var visited = new bool[width * height];
        var filledCount = 0;
        long filledPixels = 0;
        var largestFilled = 0.0;
        var largestHole = 0.0;
        var holesFound = 0;
        var mmPerPx = 25.4 / dpi;

        for (var i = 0; i < width * height; i++)
        {
            if (mask.Data[i] != 0 || outside[i] || visited[i]) continue;
            var hole = new List<int>();
            visited[i] = true;
            stack.Push(i);
            while (stack.Count > 0)
            {
                var index = stack.Pop();
                hole.Add(index);
                var x = index % width;
                var y = index / width;
                void Take(int nx, int ny)
                {
                    var q = ny * width + nx;
                    if (visited[q] || mask.Data[q] != 0 || outside[q]) return;
                    visited[q] = true;
                    stack.Push(q);
                }
                if (x > 0) Take(x - 1, y);
                if (x < width - 1) Take(x + 1, y);
                if (y > 0) Take(x, y - 1);
                if (y < height - 1) Take(x, y + 1);
            }

            holesFound++;
            var diameterMm = 2 * Math.Sqrt(hole.Count / Math.PI) * mmPerPx;
            if (diameterMm > largestHole) largestHole = diameterMm;
            if (diameterMm > thresholdMm) continue;
            filledCount++;
            filledPixels += hole.Count;
            if (diameterMm > largestFilled) largestFilled = diameterMm;
            foreach (var index in hole) result.Data[index] = 255;
        }

        report = new HoleReport(thresholdMm, holesFound, filledCount, filledPixels, largestFilled,
            largestHole, thresholdMm > LettersRiskMm);
        return result;
    }
}
