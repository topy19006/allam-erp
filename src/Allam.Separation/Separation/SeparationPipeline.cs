using System.Globalization;
using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Output;

namespace Allam.Separation.Separation;

/// <summary>خط الإنتاج كامل: فصل ← مقاس الطباعة ← هافتون ← فيلم. مفيش خطوة بتتخطى.</summary>
public sealed class SeparationPipeline
{
    public sealed record ChannelFilm(SeparationChannel Channel, Mask Plate, Mask Screen, PixelBuffer Film);

    public List<string> Notes { get; } = new();

    /// <summary>تحذيرات إعدادات الهافتون (تردد مقصوص، زاوية غلط، شكل نقطة مش معروف…).</summary>
    public static IReadOnlyList<string> HalftoneWarnings(SeparationOptions options)
        => HalftoneScreen.Validate(options.Dpi, options.Halftone.Lpi, options.Halftone.SpotAngle,
            options.Halftone.DotGainPercent, options.Halftone.MinDotPercent, options.Halftone.MaxDotPercent,
            options.Halftone.DotShape, options.Halftone.OvalRatio);

    /// <summary>قياس جودة آخر تشغيل: عدد الألوان وخطأ ΔE — بيتعرض في الشاشة بالأرقام.</summary>
    public SeparationQuality? Quality { get; private set; }

    /// <summary>تقرير الترابينج لآخر تشغيل (لو الترابينج مفعّل).</summary>
    public TrapReport? Trap { get; private set; }

    /// <summary>تقرير الأرضية البيضا الأوتوماتيك لآخر تشغيل.</summary>
    public UnderbaseBuilder.UnderbaseReport? Underbase { get; private set; }

    /// <summary>تقرير الشظايا لآخر تشغيل.</summary>
    public FragmentCleaner.FragmentReport? Fragments { get; private set; }

    /// <summary>تقرير سد الفتحات الصغيرة لآخر تشغيل (لو المفتاح مفتوح).</summary>
    public Masks.HoleFillTotals? Holes { get; private set; }

    /// <summary>تقييم جودة القنوات لآخر تشغيل (لو ComputeChannelQuality مفتوح).</summary>
    public Quality.ChannelQualityReport? ChannelQuality { get; private set; }

    /// <summary>تقرير قياس الأفلام لآخر تصدير (±٠٫١ مم).</summary>
    public FilmMeasure.MeasureReport? Measure { get; private set; }

    /// <summary>التحويلات اللي اترفضت في آخر تشغيل (ورقة أصغر من التصميم) — أساس زر «صغّر للاتساع».</summary>
    public List<FilmLayout> BlockedLayouts { get; } = new();

    /// <summary>
    /// الشبلونة سادة ولا فيها تدرّج؟ الحبر السادة بيتطبع سادة — الشاشة للتصميم اللي فيه
    /// تدرّج فعلي (نقش، ظل، خامات). ده قرار لكل قناة، مش للشغل كله.
    /// </summary>
    public static bool IsTonal(Mask plate, out double midtoneShare)
    {
        long inked = 0;
        long mid = 0;
        foreach (var v in plate.Data)
        {
            if (v == 0) continue;
            inked++;
            if (v is > 40 and < 215) mid++;
        }

        midtoneShare = inked == 0 ? 0 : mid * 100.0 / inked;
        return midtoneShare >= 20;
    }

    public sealed record FilmFile(SeparationChannel Channel, int Width, int Height, string Path, long Bytes,
        FilmLayout? Layout = null);

    /// <summary>مخرج الفيلم: PDF هو الافتراضي للطباعة (ريك/مطبعة)، وPNG للمعاينة والطوارئ.</summary>
    public enum FilmOutputFormat { Png, Pdf, Tiff }

    /// <summary>
    /// كل قناة بتتكتب على القرص سطر سطر — الفيلم الكامل مش بيتحجز في الذاكرة أبدًا.
    /// A3 على ٧٢٠ DPI = ٩٣٢٣×١٣٦٩١ بكسل؛ لو اتحجز كامل يبقى ٥١٠ ميجا، وهنا بيبقى سطر واحد.
    /// </summary>
    public IReadOnlyList<FilmFile> RunToFiles(PixelBuffer image, SeparationOptions options,
        Func<SeparationChannel, string> pathFor, out IReadOnlyList<string> notes,
        FilmOutputFormat format = FilmOutputFormat.Png, Func<SeparationChannel, string>? maskPathFor = null,
        CancellationToken token = default, Action<string>? trace = null, bool releaseImage = false)
    {
        Notes.Clear();
        BlockedLayouts.Clear();
        Notes.AddRange(HalftoneWarnings(options));
        trace?.Invoke("قبل الفصل (الصورة محمّلة)");
        var channels = ProcessSeparator.Separate(image, options, out notes, out var quality, out var reports, trace);
        // بعد الفصل مفيش حاجة للصورة: كل قناة ماسكة قناعها. تحريرها بيوفر ٢٧٠ ميجا على ٢٨٠ مم.
        if (releaseImage) image.Release();
        Quality = quality;
        // تقارير التشغيل ده نفسه — مش من الحالة المشتركة في ProcessSeparator.
        Trap = reports.Trap;
        Underbase = reports.Underbase;
        Fragments = reports.Fragments;
        Holes = reports.Holes;
        ChannelQuality = reports.ChannelQuality;
        var files = new List<FilmFile>();
        var measurements = new List<FilmMeasure.FilmMeasurement>();

        foreach (var channel in channels)
        {
            // الإلغاء بيتفحص بين الألواح، وجوه الكتابة كمان — مش بعد ما كل حاجة تخلص.
            token.ThrowIfCancellationRequested();
            var (pw, ph) = channel.Coverage.PrintPixels(options.PrintWidthMm, options.Dpi);
            var plate = channel.Coverage.Resize(pw, ph);
            var screen = BuildScreen(channel, plate, options);
            Notes.Add(!channel.IsFlat
                ? $"{channel.Name}: شبكة هافتون (التصميم فيه تدرّج)."
                : $"{channel.Name}: فيلم سادة (مفيش تدرّج).");

            trace?.Invoke($"قناة {channel.Name}: قبل التخطيط");
            var rows = new FilmRows(options, screen, channel);
            var layout = rows.Layout;
            if (layout.Blocked)
            {
                // مفيش قص ومفيش تقسيم على أوراق: بنقول الأرقام وبنسيب القرار للمستخدم.
                BlockedLayouts.Add(layout);
                Notes.Add($"{channel.Name}: مفيش فيلم — {layout.Warning}");
                continue;
            }

            if (layout.Warning is not null) Notes.Add($"{channel.Name}: {layout.Warning}");
            var path = pathFor(channel);
            if (format == FilmOutputFormat.Pdf)
            {
                using var pdf = new FilmPdfWriter(path);
                pdf.AddPage(layout.SheetWidthMm, layout.SheetHeightMm, rows.Width, rows.Height, Guard(rows.Rows(), token),
                    channel.Name);
            }
            else if (format == FilmOutputFormat.Tiff)
            {
                // TIFF بيحمل الـDPI في وسومه — بيقبله ريك ومطبعة من غير أي إعداد.
                FilmTiffWriter.Write(path, rows.Width, rows.Height, options.Dpi, Guard(rows.Rows(), token));
            }
            else
            {
                PngGrayWriter.Write(path, rows.Width, rows.Height, options.Dpi, Guard(rows.Rows(), token));
            }

            var bytes = new FileInfo(path).Length;
            // قياس ±٠٫١ مم: المفروض من العرض المطلوب، والفعلي من بكسلات الملف والـDPI.
            // القياس من الملف المكتوب نفسه: الـDPI من pHYs/وسوم TIFF/الـMediaBox — مش من الإعدادات.
            measurements.Add(FilmMeasure.MeasureFile(channel.Name, layout, path, format,
                pw, ph, rows.Width, rows.Height, InkWidth(plate), InkHeight(plate)));
            // قناع الحبر (الـmask) بيتكتب كمان عشان «عرض الحبر» في الشاشة.
            if (maskPathFor is not null)
            {
                var maskPath = maskPathFor(channel);
                var maskRows = new List<byte[]>(screen.Height);
                for (var y = 0; y < screen.Height; y++)
                {
                    token.ThrowIfCancellationRequested();
                    var row = new byte[screen.Width];
                    for (var x = 0; x < screen.Width; x++) row[x] = screen[x, y] == 0 ? (byte)255 : (byte)0;
                    maskRows.Add(row);
                }

                PngGrayWriter.Write(maskPath, screen.Width, screen.Height, options.Dpi, maskRows);
            }

            files.Add(new FilmFile(channel, rows.Width, rows.Height, path, bytes, layout));
            var formatLabel = format switch
            {
                FilmOutputFormat.Pdf => "PDF",
                FilmOutputFormat.Tiff => "TIFF",
                _ => "PNG",
            };
            Notes.Add($"{channel.Name}: {formatLabel} " +
                      $"{layout.SheetLabel} {layout.SheetWidthMm:0.0}×{layout.SheetHeightMm:0.0} مم، " +
                      $"التصميم مطبوع 1:1 = {layout.PrintedWidthMm:0.0} مم — {bytes / 1024} كيلو على القرص.");

            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
        }

        notes = notes.Concat(Notes).ToList();
        Measure = new FilmMeasure.MeasureReport(measurements, options.Dpi);
        Notes.Add(Measure.Summary);
        return files;
    }

    /// <summary>صفوف الفيلم بتمر قدام فحص الإلغاء — الإلغاء بيوقف الكتابة في نص اللوح.</summary>
    private static IEnumerable<byte[]> Guard(IEnumerable<byte[]> rows, CancellationToken token)
    {
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            yield return row;
        }
    }

    /// <summary>عرض الحبر الفعلي في القناع (بكسل) — مش عرض الورقة.</summary>
    private static double InkWidth(Mask plate)
    {
        var (left, right) = InkBounds(plate);
        return right - left + 1;
    }

    private static double InkHeight(Mask plate)
    {
        var (top, bottom) = InkBoundsVertical(plate);
        return bottom - top + 1;
    }

    private static (int Left, int Right) InkBounds(Mask plate)
    {
        var left = plate.Width;
        var right = -1;
        for (var y = 0; y < plate.Height; y++)
        for (var x = 0; x < plate.Width; x++)
        {
            if (plate[x, y] == 0) continue;
            if (x < left) left = x;
            if (x > right) right = x;
        }

        return right < 0 ? (0, 0) : (left, right);
    }

    private static (int Top, int Bottom) InkBoundsVertical(Mask plate)
    {
        var top = plate.Height;
        var bottom = -1;
        for (var y = 0; y < plate.Height; y++)
        for (var x = 0; x < plate.Width; x++)
        {
            if (plate[x, y] == 0) continue;
            if (y < top) top = y;
            if (y > bottom) bottom = y;
        }

        return bottom < 0 ? (0, 0) : (top, bottom);
    }

    /// <summary>
    /// كل قناة لوحدها: الشبلونة والشبكة والفيلم بيتعملوا ويتسلّموا ويتفضّوا قبل اللي بعدها.
    /// ده اللي بيخلي A3 على ٧٢٠ DPI يعدي من غير ما الذاكرة تتخنق.
    /// </summary>
    public void RunStreaming(PixelBuffer image, SeparationOptions options, Action<ChannelFilm> onFilm,
        out IReadOnlyList<string> notes)
    {
        Notes.Clear();
        Notes.AddRange(HalftoneWarnings(options));
        var channels = ProcessSeparator.Separate(image, options, out notes);
        var renderer = new FilmRenderer(options);
        foreach (var channel in channels)
        {
            var (pw, ph) = channel.Coverage.PrintPixels(options.PrintWidthMm, options.Dpi);
            var plate = channel.Coverage.Resize(pw, ph);
            var tonal = !channel.IsFlat;
            var midtoneShare = 0.0;
            Notes.Add(tonal
                ? $"{channel.Name}: الشبلونة فيها تدرّج ({midtoneShare:0.0}٪ درجات وسط) — بتتطبع هافتون."
                : $"{channel.Name}: الشبلونة سادة ({midtoneShare:0.0}٪ درجات وسط) — بتتطبع سادة من غير شبكة.");

            var screen = tonal
                ? HalftoneScreen.Screen(plate, options.Dpi, options.Halftone.EffectiveLpi, channel.AngleDegrees,
                    options.Halftone.DotGainPercent, options.Halftone.MinDotPercent, options.Halftone.MaxDotPercent,
                    options.Halftone.DotShape, options.Halftone.OvalRatio)
                : HalftoneScreen.Solid(plate);
            if (tonal)
            {
                var flipped = HalftoneScreen.PreserveThinLines(plate, screen,
                    options.Dpi / Math.Max(1, options.Halftone.Lpi));
                Notes.Add($"{channel.Name}: خطوط رفيعة اتطبعَت صلب جوّه الشبلونة المنقّطة — {(flipped).ToString("N0", CultureInfo.InvariantCulture)} بكسل.");
            }
            var layout = FilmLayout.Compute(options, screen.Width, screen.Height);
            if (layout.Blocked)
            {
                Notes.Add($"{channel.Name}: مفيش فيلم — {layout.Warning}");
                continue;
            }

            if (layout.Warning is not null) Notes.Add($"{channel.Name}: {layout.Warning}");
            var film = renderer.Render(channel, screen);
            onFilm(new ChannelFilm(channel, plate, screen, film));
            // الفيلم والشبلونة بيبقوا قمامة بعد الكتابة؛ بنجبر التنضيف قبل القناة اللي بعدها
            // عشان قناتين كبار ميتلاقوش في الذاكرة.
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            Notes.Add($"{channel.Name}: اتكتب الفيلم، والذاكرة اتفضّت.");
        }

        notes = notes.Concat(Notes).ToList();
    }

    /// <summary>
    /// ملف PDF واحد فيه صفحة لكل فيلم، كل صفحة بمقاس الورقة الحقيقي بالمليمتر —
    /// ده المخرج اللي بيتبعت للريك أو للمطبعة. PNG بيفضل للمعاينة.
    /// </summary>
    public FilmFile RunToPdf(PixelBuffer image, SeparationOptions options, string path,
        out IReadOnlyList<string> notes)
    {
        Notes.Clear();
        Notes.AddRange(HalftoneWarnings(options));
        var channels = ProcessSeparator.Separate(image, options, out notes);
        var pages = 0;
        var width = 0;
        var height = 0;
        using (var pdf = new FilmPdfWriter(path))
        {
            foreach (var channel in channels)
            {
                var (pw, ph) = channel.Coverage.PrintPixels(options.PrintWidthMm, options.Dpi);
                var plate = channel.Coverage.Resize(pw, ph);
                var tonal = !channel.IsFlat;
                var screen = tonal
                    ? HalftoneScreen.Screen(plate, options.Dpi, options.Halftone.EffectiveLpi, channel.AngleDegrees,
                        options.Halftone.DotGainPercent, options.Halftone.MinDotPercent, options.Halftone.MaxDotPercent,
                    options.Halftone.DotShape, options.Halftone.OvalRatio)
                    : HalftoneScreen.Solid(plate);
                if (tonal)
                    HalftoneScreen.PreserveThinLines(plate, screen, options.Dpi / Math.Max(1, options.Halftone.Lpi));

            var rows = new FilmRows(options, screen, channel);
                if (rows.Layout.Blocked)
                {
                    Notes.Add($"{channel.Name}: مفيش صفحة — {rows.Layout.Warning}");
                    continue;
                }

                if (rows.Layout.Warning is not null) Notes.Add($"{channel.Name}: {rows.Layout.Warning}");
                pdf.AddPage(rows.Layout.SheetWidthMm, rows.Layout.SheetHeightMm, rows.Width, rows.Height,
                    rows.Rows(), channel.Name);
                pages++;
                width = rows.Width;
                height = rows.Height;
                Notes.Add($"{channel.Name}: صفحة {rows.Layout.SheetLabel} " +
                          $"{rows.Layout.SheetWidthMm:0.0}×{rows.Layout.SheetHeightMm:0.0} مم، " +
                          $"التصميم مطبوع 1:1 = {rows.Layout.PrintedWidthMm:0.0} مم.");
            }
        }

        var bytes = new FileInfo(path).Length;
        Notes.Add($"PDF: {pages} صفحة، {bytes / 1024} كيلو.");
        notes = notes.Concat(Notes).ToList();
        return new FilmFile(channels.Count > 0 ? channels[0] : throw new InvalidOperationException("مفيش قنوات"),
            width, height, path, bytes, null);
    }

    /// <summary>
    /// شاشة القناة: سادة لو اللوحة مسطّحة، وهافتون بزاويتها لو فيها تدرّج. مكان واحد بيتشارك
    /// بين التوليد الكامل وإعادة رسم لوحة واحدة، عشان الفيلم المعاد رسمه يطلع بنفس قواعد التوليد.
    /// </summary>
    private static Mask BuildScreen(SeparationChannel channel, Mask plate, SeparationOptions options)
        => channel.IsFlat
            ? HalftoneScreen.Solid(plate)
            : HalftoneScreen.Screen(plate, options.Dpi, options.Halftone.EffectiveLpi, channel.AngleDegrees,
                options.Halftone.DotGainPercent, options.Halftone.MinDotPercent, options.Halftone.MaxDotPercent,
                options.Halftone.DotShape, options.Halftone.OvalRatio);

    /// <summary>
    /// إعادة رسم فيلم لوحة واحدة على القرص بنفس مسار التوليد (نفس المقاس ونفس الشبكة ونفس العلامات).
    /// بيتنادى بعد أي تغيير على اللوحة نفسها — دمج أو تبديل لون حبر — عشان اللي بيتطبع في المطبعة
    /// يبقى هو اللي على الشاشة، مش نسخة قديمة.
    /// </summary>
    public static FilmFile RenderChannelToPng(SeparationChannel channel, SeparationOptions options, string path)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(options);
        var (pw, ph) = channel.Coverage.PrintPixels(options.PrintWidthMm, options.Dpi);
        var plate = channel.Coverage.Resize(pw, ph);
        var screen = BuildScreen(channel, plate, options);
        var rows = new FilmRows(options, screen, channel);
        if (rows.Layout.Blocked)
            throw new InvalidOperationException(rows.Layout.Warning ?? "مفيش فيلم — الورقة أصغر من التصميم.");
        PngGrayWriter.Write(path, rows.Width, rows.Height, options.Dpi, rows.Rows());
        return new FilmFile(channel, rows.Width, rows.Height, path, new FileInfo(path).Length, rows.Layout);
    }

    public IReadOnlyList<ChannelFilm> Run(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes)
    {
        Notes.Clear();
        Notes.AddRange(HalftoneWarnings(options));
        // نفس `RunToFiles`: التقارير بترجع مع التشغيل ده، مش بتتقرا من الحالة المشتركة.
        var channels = ProcessSeparator.Separate(image, options, out notes, out var quality, out var reports);
        Quality = quality;
        Trap = reports.Trap;
        Underbase = reports.Underbase;
        Fragments = reports.Fragments;
        Holes = reports.Holes;
        ChannelQuality = reports.ChannelQuality;
        var films = new List<ChannelFilm>();
        var renderer = new FilmRenderer(options);

        foreach (var channel in channels)
        {
            var (pw, ph) = channel.Coverage.PrintPixels(options.PrintWidthMm, options.Dpi);
            var plate = channel.Coverage.Resize(pw, ph);
            var tonal = !channel.IsFlat;
            var midtoneShare = 0.0;
            Notes.Add(tonal
                ? $"{channel.Name}: الشبلونة فيها تدرّج ({midtoneShare:0.0}٪ درجات وسط) — بتتطبع هافتون."
                : $"{channel.Name}: الشبلونة سادة ({midtoneShare:0.0}٪ درجات وسط) — بتتطبع سادة من غير شبكة.");

            var screen = tonal
                ? HalftoneScreen.Screen(plate, options.Dpi, options.Halftone.EffectiveLpi, channel.AngleDegrees,
                    options.Halftone.DotGainPercent, options.Halftone.MinDotPercent, options.Halftone.MaxDotPercent,
                    options.Halftone.DotShape, options.Halftone.OvalRatio)
                : HalftoneScreen.Solid(plate);
            // الخطوط الرفيعة بتتحفظ صلب قبل الفيلم — مش بعد ما تتقطع نقط.
            var flipped = HalftoneScreen.PreserveThinLines(plate, screen, options.Dpi / Math.Max(1, options.Halftone.Lpi));
            Notes.Add($"{channel.Name}: خطوط رفيعة اتطبعَت صلب — {(flipped).ToString("N0", CultureInfo.InvariantCulture)} بكسل.");
            var layout = FilmLayout.Compute(options, screen.Width, screen.Height);
            if (layout.Blocked)
            {
                Notes.Add($"{channel.Name}: مفيش فيلم — {layout.Warning}");
                continue;
            }

            if (layout.Warning is not null) Notes.Add($"{channel.Name}: {layout.Warning}");
            var film = renderer.Render(channel, screen);
            films.Add(new ChannelFilm(channel, plate, screen, film));
        }

        notes = notes.Concat(Notes).ToList();
        return films;
    }
}
