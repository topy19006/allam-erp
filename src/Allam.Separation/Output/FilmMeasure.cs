namespace Allam.Separation.Output;

/// <summary>
/// قياس الفيلم: المقاس اللي المفروض يطلع من العرض المطلوب، مقابل المقاس الفعلي
/// المحسوب من بكسلات الملف والـDPI، ومقاس الحبر المرسوم جوّه الشيت.
/// المسموح ±٠٫١ مم — أي فرق أكبر بيتعلّم ويظهر في تقرير القياس.
/// </summary>
public static class FilmMeasure
{
    public const double ToleranceMm = 0.1;

    public sealed record FilmMeasurement(
        string Channel,
        double ExpectedWidthMm,
        double ExpectedHeightMm,
        double ActualWidthMm,
        double ActualHeightMm,
        double InkWidthMm,
        double InkHeightMm,
        int PlateWidthPx,
        int PlateHeightPx,
        int FilmWidthPx,
        int FilmHeightPx,
        double Dpi)
    {
        public double WidthErrorMm => ActualWidthMm - ExpectedWidthMm;
        public double HeightErrorMm => ActualHeightMm - ExpectedHeightMm;
        public double MaxErrorMm => Math.Max(Math.Abs(WidthErrorMm), Math.Abs(HeightErrorMm));
        public bool WithinTolerance => MaxErrorMm <= ToleranceMm;
    }

    public sealed record MeasureReport(IReadOnlyList<FilmMeasurement> Films, double Dpi)
    {
        public double MaxErrorMm => Films.Count == 0 ? 0 : Films.Max(f => f.MaxErrorMm);
        public int OutOfTolerance => Films.Count(f => !f.WithinTolerance);
        public bool AllWithinTolerance => OutOfTolerance == 0;

        public string Summary => Films.Count == 0
            ? "قياس الفيلم: مفيش أفلام."
            : $"قياس الفيلم: {Films.Count} فيلم · أقصى فرق {MaxErrorMm:0.000} مم (المسموح ±{ToleranceMm:0.0}) · "
              + (AllWithinTolerance ? "كله داخل المسموح" : $"{OutOfTolerance} خارج المسموح");

        /// <summary>مقاس ورقة الفيلم (معلومة مش قياس) — للتوضيح في التقرير.</summary>
        public string SheetNote(FilmMeasurement film) => $"ورق الفيلم {film.FilmWidthPx}×{film.FilmHeightPx} بكسل";

        public IReadOnlyList<string> ToLines()
        {
            var lines = new List<string>
            {
                "تقرير قياس الأفلام",
                $"الـDPI: {Dpi:0} · المسموح: ±{ToleranceMm:0.0#} مم",
                "الحبر | المفروض (مم) | الفعلي (مم) | الفرق (مم) | الحبر المرسوم (مم) | داخل المسموح",
            };
            foreach (var film in Films)
            {
                lines.Add($"{film.Channel} | {film.ExpectedWidthMm:0.00}×{film.ExpectedHeightMm:0.00} | "
                    + $"{film.ActualWidthMm:0.00}×{film.ActualHeightMm:0.00} | "
                    + $"{film.WidthErrorMm:+0.000;-0.000;0.000}/{film.HeightErrorMm:+0.000;-0.000;0.000} | "
                    + $"{film.InkWidthMm:0.00}×{film.InkHeightMm:0.00} | "
                    + (film.WithinTolerance ? "أيوه" : "لأ"));
            }

            lines.Add(Summary);
            return lines;
        }
    }

    public static FilmMeasurement Measure(string channel, FilmLayout layout, double dpi,
        int plateWidthPx, int plateHeightPx, int filmWidthPx, int filmHeightPx,
        double inkWidthPx, double inkHeightPx)
    {
        // الفعلي = مقاس الشبلونة (اللي بيطبع) مش مقاس ورق الفيلم — الورق بيبقى أكبر من الرسمة.
        var mmPerPx = 25.4 / dpi;
        return new FilmMeasurement(channel,
            layout.PrintedWidthMm, layout.PrintedHeightMm,
            plateWidthPx * mmPerPx, plateHeightPx * mmPerPx,
            inkWidthPx * mmPerPx, inkHeightPx * mmPerPx,
            plateWidthPx, plateHeightPx, filmWidthPx, filmHeightPx, dpi);
    }
}
