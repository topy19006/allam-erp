using Allam.Separation.Separation;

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
        double Dpi,
        bool Measured = true,
        string Source = "",
        double? SheetErrorMm = null)
    {
        public double WidthErrorMm => ActualWidthMm - ExpectedWidthMm;
        public double HeightErrorMm => ActualHeightMm - ExpectedHeightMm;
        public double MaxErrorMm => Math.Max(Math.Abs(WidthErrorMm), Math.Abs(HeightErrorMm));
        /// <summary>داخل المسموح يعني: اتقاس من الملف فعلًا، ومفيش فرق أكبر من ٠٫١ مم.</summary>
        public bool WithinTolerance => Measured && MaxErrorMm <= ToleranceMm;
    }

    public sealed record MeasureReport(IReadOnlyList<FilmMeasurement> Films, double Dpi)
    {
        public double MaxErrorMm => Films.Count == 0 ? 0 : Films.Max(f => f.MaxErrorMm);
        public int OutOfTolerance => Films.Count(f => !f.WithinTolerance);
        public int NotMeasured => Films.Count(f => !f.Measured);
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

    /// <summary>
    /// القياس الحقيقي: الـDPI بيتقرا من **الملف المكتوب** (pHYs للـPNG، وسوم 282/283/296
    /// للـTIFF، والـMediaBox للـPDF) — مش من إعدادات التشغيل. لو الملف مفيهوش DPI
    /// أو مقاسه مش مطابق، القياس بيتعلّم «مش مقيس» وبيعتبر خارج المسموح.
    /// </summary>
    public static FilmMeasurement MeasureFile(string channel, FilmLayout layout, string path,
        SeparationPipeline.FilmOutputFormat format, int plateWidthPx, int plateHeightPx,
        int filmWidthPx, int filmHeightPx, double inkWidthPx, double inkHeightPx)
    {
        FilmFileProbe.Probe probe;
        try
        {
            probe = format switch
            {
                SeparationPipeline.FilmOutputFormat.Tiff => FilmFileProbe.ReadTiff(path),
                SeparationPipeline.FilmOutputFormat.Pdf => FilmFileProbe.ReadPdf(path),
                _ => FilmFileProbe.ReadPng(path),
            };
        }
        catch (Exception ex)
        {
            return new FilmMeasurement(channel, layout.PrintedWidthMm, layout.PrintedHeightMm,
                0, 0, 0, 0, plateWidthPx, plateHeightPx, filmWidthPx, filmHeightPx, 0,
                false, $"الملف مش مقروء: {ex.Message}");
        }

        // الـPDF مالوش DPI: مقاس الصفحة نفسه هو المقاس الفعلي، وبنقارنه بمقاس الورقة المطلوب.
        if (format == SeparationPipeline.FilmOutputFormat.Pdf)
        {
            var sheetW = probe.SheetWidthMm ?? 0;
            var sheetH = probe.SheetHeightMm ?? 0;
            var sheetErr = Math.Max(Math.Abs(sheetW - layout.SheetWidthMm), Math.Abs(sheetH - layout.SheetHeightMm));
            return new FilmMeasurement(channel, layout.SheetWidthMm, layout.SheetHeightMm,
                sheetW, sheetH, 0, 0, plateWidthPx, plateHeightPx, filmWidthPx, filmHeightPx, 0,
                true, probe.Source, sheetErr);
        }

        if (probe.DpiX is null || probe.DpiY is null || probe.DpiX < 1 || probe.DpiY < 1)
        {
            return new FilmMeasurement(channel, layout.PrintedWidthMm, layout.PrintedHeightMm,
                0, 0, 0, 0, plateWidthPx, plateHeightPx, filmWidthPx, filmHeightPx, 0,
                false, probe.Source);
        }

        var fileDpi = probe.DpiX.Value;
        var mmPerPxX = 25.4 / probe.DpiX.Value;
        var mmPerPxY = 25.4 / probe.DpiY.Value;
        // الورقة كاملة (اللي اتكتبت فعلًا) — بتكشف لو الـpHYs غلط.
        var sheetError = Math.Max(
            Math.Abs(filmWidthPx * mmPerPxX - layout.SheetWidthMm),
            Math.Abs(filmHeightPx * mmPerPxY - layout.SheetHeightMm));
        return new FilmMeasurement(channel,
            layout.PrintedWidthMm, layout.PrintedHeightMm,
            plateWidthPx * mmPerPxX, plateHeightPx * mmPerPxY,
            inkWidthPx * mmPerPxX, inkHeightPx * mmPerPxY,
            plateWidthPx, plateHeightPx, filmWidthPx, filmHeightPx, fileDpi,
            true, probe.Source, sheetError);
    }

    /// <summary>القياس القديم من الذاكرة — بيفضل للاختبارات، ومش بيثبت حاجة عن الملف.</summary>
    public static FilmMeasurement Measure(string channel, FilmLayout layout, double dpi,
        int plateWidthPx, int plateHeightPx, int filmWidthPx, int filmHeightPx,
        double inkWidthPx, double inkHeightPx)
    {
        var mmPerPx = 25.4 / dpi;
        return new FilmMeasurement(channel,
            layout.PrintedWidthMm, layout.PrintedHeightMm,
            plateWidthPx * mmPerPx, plateHeightPx * mmPerPx,
            inkWidthPx * mmPerPx, inkHeightPx * mmPerPx,
            plateWidthPx, plateHeightPx, filmWidthPx, filmHeightPx, dpi, false, "ذاكرة (مش من الملف)");
    }
}
