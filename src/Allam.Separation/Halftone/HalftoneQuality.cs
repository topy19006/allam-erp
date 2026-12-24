using Allam.Separation.Core;

namespace Allam.Separation.Halftone;

/// <summary>درجة واحدة في منحنى الدرجات: اللي التصميم طالبه، واللي على الفيلم، والمتوقع مطبوع.</summary>
public sealed record HalftoneTonePoint(double RequestedPercent, double FilmPercent, double PrintedPercent);

/// <summary>
/// تقرير الهافتون لقناة واحدة قبل الطباعة: عدد الخطوط والزاوية والشكل، وأقل وأكبر نقطة،
/// والدرجات اللي هتتطبع فعلًا، والمساحات اللي هتضيع تحت الحد الأدنى، والدرجات اللي هتقفل.
/// ده اللي بيخلّي المشغّل يشوف النتيجة قبل ما يحرق شبلونة.
/// </summary>
public sealed record HalftoneChannelReport(
    string Channel,
    double Lpi,
    double AngleDegrees,
    DotShape Shape,
    double MinDotPercent,
    double MaxDotPercent,
    double DotGainPercent,
    double DotStrengthPercent,
    double DotPitchMm,
    double SmallestDotMm,
    double CutoffTonePercent,
    double SolidTonePercent,
    double RequestedInkShare,
    double FilmInkShare,
    double PredictedPrintedShare,
    double LostBelowMinShare,
    double ClippedAboveMaxShare,
    double MaxToneErrorPercent,
    IReadOnlyList<HalftoneTonePoint> Ramp,
    bool Halftone = true)
{
    public string ShapeName => HalftoneSettings.ShapeName(Shape);
}

public static class HalftoneQuality
{
    /// <summary>منحنى الدرجات اللي المستخدم هيشوفه: من ٠٪ ل١٠٠٪ بخطوة ٥٪ (٢١ نقطة).</summary>
    public static IReadOnlyList<HalftoneTonePoint> Ramp(HalftonePlan plan, double step = 5)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (step <= 0) step = 5;

        var points = new List<HalftoneTonePoint>();
        for (double percent = 0; percent <= 100.0001; percent += step)
        {
            byte coverage = (byte)Math.Clamp((int)Math.Round(percent / 100.0 * 255.0), 0, 255);
            points.Add(new HalftoneTonePoint(
                coverage * 100.0 / 255.0,
                plan.FilmCoverage(coverage) * 100.0 / 255.0,
                plan.PredictedPrinted(coverage) * 100.0));
        }
        return points;
    }

    /// <summary>تحليل قناة كاملة: نسب الحبر المطلوبة/على الفيلم/المتوقعة مطبوعة، والمساحات
    /// اللي هتضيع أو تقفل، وأكبر خطأ في الدرجات.</summary>
    public static HalftoneChannelReport Analyse(string channel, HalftonePlan plan, Mask? coverage, long designPixels)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (designPixels <= 0 && coverage is not null) designPixels = (long)coverage.Width * coverage.Height;

        double requested = 0, film = 0, printed = 0, lost = 0, clipped = 0;

        if (coverage is not null)
        {
            // هيستوجرام ٢٥٦ خانة: مسحة واحدة على القناة، وبعدها الحساب على الخانات.
            var histogram = new long[256];
            foreach (byte v in coverage.Data) histogram[v]++;

            long inked = 0;
            for (int v = 1; v < 256; v++)
            {
                long count = histogram[v];
                if (count == 0) continue;
                inked += count;
                byte filmByte = plan.FilmCoverage((byte)v);
                requested += count * (v / 255.0);
                film += count * (filmByte / 255.0);
                printed += count * plan.PredictedPrinted((byte)v);
                if (filmByte == 0) lost += count;
                else if (filmByte == 255 && v < 255) clipped += count;
            }

            long total = Math.Max(1, designPixels);
            requested /= total;
            film /= total;
            printed /= total;
            lost = inked == 0 ? 0 : lost / (double)inked;
            clipped = inked == 0 ? 0 : clipped / (double)inked;
        }

        return new HalftoneChannelReport(
            channel,
            plan.Lpi,
            plan.AngleDegrees,
            plan.Shape,
            plan.MinDotPercent,
            plan.MaxDotPercent,
            plan.DotGainPercent,
            plan.DotStrengthPercent,
            plan.DotPitchMm,
            plan.SmallestDotMm,
            plan.CutoffTonePercent,
            plan.SolidTonePercent,
            requested,
            film,
            printed,
            lost,
            clipped,
            plan.MaxToneErrorPercent,
            Ramp(plan),
            plan.IsHalftone);
    }

    /// <summary>سطر عربي واحد يلخّص القناة للمشغّل.</summary>
    public static string Describe(HalftoneChannelReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (!report.Halftone)
            return $"{report.Channel}: شبلونة سادة (من غير هافتون) — الحبر {report.RequestedInkShare * 100:0.#}%";
        return $"{report.Channel}: {report.Lpi:0} LPI {report.AngleDegrees:0}° {report.ShapeName} — " +
               $"نقط من {report.CutoffTonePercent:0.#}% لـ{report.SolidTonePercent:0.#}%، " +
               $"أصغر نقطة {report.SmallestDotMm:0.##} مم، " +
               $"الحبر المطلوب {report.RequestedInkShare * 100:0.#}% ← على الفيلم {report.FilmInkShare * 100:0.#}% ← مطبوع متوقع {report.PredictedPrintedShare * 100:0.#}%";
    }
}
