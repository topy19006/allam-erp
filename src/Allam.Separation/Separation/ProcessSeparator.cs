using System.Globalization;
using Allam.Separation.Core;

namespace Allam.Separation.Separation;

/// <summary>
/// العمليات الأربع اللي في الرافعة. كل واحدة ليها مفصولها، وبعد كده نفس الخط:
/// مقاس الطباعة ← شبكة أو سادة ← فيلم. العملية كانت بتتقرأ في الشاشة ومحدش بيستخدمها،
/// فكل الاختيارات كانت بتطلّع أفلام سبوت — ده اللي بيتصلح هنا.
/// </summary>
public static class ProcessSeparator
{
    /// <summary>لون قريب من حبر بالمسافة دي بيتحسب حبر سادة مش درجة.</summary>
    private const double GarmentDistance = 16;

    /// <summary>أرضية التصميم بتتشال قبل أي فصل — وإلا بتطلع حبر ضعيف في كل قناة.</summary>
    private const double PaperTolerance = 42;

    /// <summary>أي قيمة تحت الحد الأدنى للنقطة مش هتطبع، فبتتصفّر بدل ما تتقري حبر.</summary>
    private static void ClipBelowMinDot(Mask mask, byte minDot)
    {
        if (minDot == 0) return;
        var data = mask.Data;
        for (var i = 0; i < data.Length; i++)
            if (data[i] < minDot) data[i] = 0;
    }

    public static IReadOnlyList<SeparationChannel> Separate(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes)
        => Separate(image, options, out notes, out _);

    // التقارير دي داخلية بقصد: أي كود إنتاج بره مكتبة الفصل بيتعمله خطأ كومبايل لو حاول
    // يقراها — لأنها حالة مشتركة على مستوى العملية وأي فصلين متوازيين بيكتبوا فوق بعض.
    // المستهلك بياخد التقارير من `SeparationResult` (نفس التشغيل) أو من خصائص البايبلاين.
    // التيستات بتشوفها عن طريق `InternalsVisibleTo`.

    /// <summary>تقرير ترابينج آخر تشغيل (لو الترابينج مفعّل).</summary>
    internal static TrapReport? LastTrap { get; private set; }

    /// <summary>تقرير الأرضية البيضا الأوتوماتيك آخر تشغيل.</summary>
    internal static UnderbaseBuilder.UnderbaseReport? LastUnderbase { get; private set; }

    /// <summary>تقرير الشظايا آخر تشغيل.</summary>
    internal static FragmentCleaner.FragmentReport? LastFragments { get; private set; }

    /// <summary>تقرير سد الفتحات الصغيرة آخر تشغيل (لو المفتاح مفتوح).</summary>
    internal static Masks.HoleFillTotals? LastHoles { get; private set; }

    /// <summary>تقييم جودة القنوات آخر تشغيل (لو ComputeChannelQuality مفتوح).</summary>
    internal static Quality.ChannelQualityReport? LastChannelQuality { get; private set; }

    /// <summary>
    /// تقارير التشغيل الواحد: الترابينج والأرضية والشظايا والفتحات وجودة القنوات.
    ///
    /// الحقول الـstatic في النوع ده (`LastTrap` …) حالة مشتركة على مستوى العملية — أي فصلين
    /// بيتشغّلوا في نفس الوقت بيكتبوا فوق بعض. النسخة دي بترجّع التقارير مع نتيجة نفس التشغيل،
    /// فأي مستهلك (زي `SeparationPipeline`) مابيقراش من الحالة المشتركة خالص.
    /// </summary>
    public sealed record SeparationResult(
        IReadOnlyList<SeparationChannel> Channels,
        TrapReport? Trap,
        UnderbaseBuilder.UnderbaseReport? Underbase,
        FragmentCleaner.FragmentReport? Fragments,
        Masks.HoleFillTotals? Holes,
        Quality.ChannelQualityReport? ChannelQuality);

    /// <summary>نفس الفصل، بس التقارير بترجع مع النتيجة بدل ما تتقرا من حقول static.</summary>
    public static IReadOnlyList<SeparationChannel> Separate(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes, out SeparationQuality? quality, out SeparationResult reports,
        Action<string>? trace = null)
        => SeparateCore(image, options, out notes, out quality, out reports, trace);

    public static IReadOnlyList<SeparationChannel> Separate(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes, out SeparationQuality? quality, Action<string>? trace = null)
        => SeparateCore(image, options, out notes, out quality, out _, trace);

    private static IReadOnlyList<SeparationChannel> SeparateCore(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes, out SeparationQuality? quality, out SeparationResult reports,
        Action<string>? trace)
    {
        quality = null;
        reports = new SeparationResult(Array.Empty<SeparationChannel>(), null, null, null, null, null);
        LastTrap = null;
        LastUnderbase = null;
        LastFragments = null;
        LastHoles = null;
        LastChannelQuality = null;
        var paper = PaperDetector.Detect(image);
        // الأرضية بتتشال بس لو لونها قريب من لون القماش المطلوب. تصميم ملاصق للحواف
        // (بوستر خلفيته غامقة) حدوده هي لون التصميم نفسه — شيلها معناه شيل نصف التصميم.
        var paperIsGarment = Rgb.Distance(paper, options.GarmentColor) <= 60;
        long clearedPixels = 0;
        var paperNote = paperIsGarment
            ? $"الأرضية: {paper.Hex} — اتشالت {(clearedPixels).ToString("N0", CultureInfo.InvariantCulture)} بكسل قبل الفصل."
            : $"التصميم ملاصق للحواف (حدوده {paper.Hex}) — مفيش أرضية اتشالت.";
        if (paperIsGarment)
        {
            image = PaperDetector.ClearPaper(image, paper, PaperTolerance, out clearedPixels, inPlace: true);
            trace?.Invoke("بعد ClearPaper");
            paperNote = $"الأرضية: {paper.Hex} — اتشالت {(clearedPixels).ToString("N0", CultureInfo.InvariantCulture)} بكسل قبل الفصل.";
        }

        // تصميم مفتوح كطبقات (PSD): كل طبقة حبر باسمها، مفيش فصل ألوان — المصمم سمّى الأحبار.
        trace?.Invoke("قبل الفصل");
        var result = options.Layers is { Count: > 0 } layers
            ? LayersAsChannels(layers, image, options, out notes, out quality)
            : SeparateProcess(image, options, out notes, out quality, trace);
        trace?.Invoke($"بعد الفصل ({result.Count} قناة)");
        var log = new List<string> { paperNote };
        log.AddRange(notes);

        // حبر أقل من نص بالمئة مش بيبان على المكبس، لكنه بيكلّف شبلونة وورق ووقت.
        // بيتشال بالكامل — والقرار مكتوب في اللوج، مش مخفي.
        const double MinPrintableInk = 0.5;
        var kept = new List<SeparationChannel>();
        foreach (var channel in result)
        {
            var ink = channel.InkPercent;
            if (ink < MinPrintableInk)
            {
                log.Add($"{channel.Name}: {ink:0.00}٪ حبر — أقل من 0.5٪، اتشال ومش هيتطبع.");
                continue;
            }
            kept.Add(channel);
        }

        // نسخة «قبل» للمعاينة: بتاخد الشكل قبل الترابينج والتنضيف وسد الفتحات والتخين.
        trace?.Invoke($"بعد الفصل: {kept.Count} حبر");
        if (options.KeepBeforePreview)
            foreach (var channel in kept)
                channel.BeforeCoverage = channel.Coverage.Clone();

        // الترابينج على الحواف المشتركة — بيتطبق على الأحبار المختارة قبل أي طبقة تانية.
        TrapReport? trapReport = null;
        if (options.Trap.Enabled && kept.Count > 1)
        {
            trace?.Invoke("قبل الترابينج");
            var (trapped, report) = Trapper.Apply(kept, image, options, options.Trap.Mm);
            trace?.Invoke("بعد الترابينج");
            kept = trapped.ToList();
            trapReport = report;
            LastTrap = report;
            log.Add(report.Summary);
        }

        // رافعة Layer Options: طبقة رمادي وطبقة أسود (Gray / Black Layer).
        if (options.Process is SeparationProcess.SpotColor or SeparationProcess.VectorFlatArt)
        {
            if (options.Spot.IncludeGray)
            {
                var grey = new Mask(image.Width, image.Height);
                for (var y = 0; y < image.Height; y++)
                    for (var x = 0; x < image.Width; x++)
                    {
                        if (image.GetAlpha(x, y) < 8) continue;
                        var c = image.GetRgb(x, y);
                        var (l, a, b) = Rgb.ToLab(c);
                        if (Math.Sqrt(a * a + b * b) >= 12) continue;
                        grey[x, y] = (byte)Math.Clamp(Math.Round((1 - l / 100.0) * 255), 0, 255);
                    }

                var greyShare = Share(grey);
                if (greyShare >= MinPrintableInk)
                {
                    kept.Add(new SeparationChannel
                    {
                        Name = "رمادي",
                        InkColor = new Rgb(128, 128, 128),
                        Coverage = grey,
                        Kind = ChannelKind.Color,
                        PressOrder = kept.Count + 1,
                        AngleDegrees = options.Halftone.SpotAngle,
                        IsFlat = false,
                    });
                    log.Add($"رمادي: طبقة رمادي اتضافت — {greyShare:0.00}٪.");
                }
                else
                {
                    log.Add($"رمادي: {greyShare:0.00}٪ أقل من الحد — مفيش طبقة.");
                }
            }

            if (options.Spot.BlackLayer)
            {
                var threshold = Math.Clamp(options.Spot.BlackThreshold, 0, 255);
                var strength = Math.Clamp(options.Spot.BlackStrengthPercent, 0, 100) / 100.0;
                var black = new Mask(image.Width, image.Height);
                for (var y = 0; y < image.Height; y++)
                    for (var x = 0; x < image.Width; x++)
                    {
                        if (image.GetAlpha(x, y) < 8) continue;
                        var l = Rgb.ToLab(image.GetRgb(x, y)).L;
                        var level = l / 100.0 * 255;
                        if (level <= threshold) black[x, y] = (byte)Math.Round(255 * strength);
                    }

                var blackShare = Share(black);
                if (blackShare >= MinPrintableInk)
                {
                    kept.Add(new SeparationChannel
                    {
                        Name = "أسود طبقة",
                        InkColor = Rgb.Black,
                        Coverage = black,
                        Kind = ChannelKind.Black,
                        PressOrder = kept.Count + 1,
                        AngleDegrees = options.Halftone.SpotAngle,
                        IsFlat = true,
                    });
                    log.Add($"أسود طبقة: حد {threshold} وقوة {options.Spot.BlackStrengthPercent:0}٪ — {blackShare:0.00}٪.");
                }
                else
                {
                    log.Add($"أسود طبقة: {blackShare:0.00}٪ أقل من الحد — مفيش طبقة.");
                }
            }
        }

        // صفر شظايا: الجزر الصغيرة والبكسلات المعزولة بتتشال قبل أي أرضية أو فيلم.
        if (options.Cleanup.Enabled && kept.Count > 0)
        {
            trace?.Invoke("قبل تنظيف الشظايا");
            var fragments = FragmentCleaner.CleanAll(kept, options.Cleanup);
            trace?.Invoke("بعد تنظيف الشظايا");
            LastFragments = fragments;
            log.Add(fragments.Summary);
        }

        // سد الفتحات الصغيرة (اختياري، مقفول افتراضيًا): فراغ محبوس جوه الحبر بيطبع
        // نقطة بيضا على الشبلونة. بيتسد بس اللي أصغر من الحد، وكل رقم مكتوب في اللوج.
        if (options.Cleanup.FillSmallHolesMm > 0 && kept.Count > 0)
        {
            var holeDpi = image.Dpi > 0 ? image.Dpi : 300;
            var threshold = options.Cleanup.FillSmallHolesMm;
            var found = 0;
            var filledHoles = 0;
            long filledPixels = 0;
            var largestFilled = 0.0;
            var largestHole = 0.0;
            foreach (var channel in kept)
            {
                var sealedMask = Masks.HoleFiller.Fill(channel.Coverage, threshold, holeDpi, out var report);
                Array.Copy(sealedMask.Data, channel.Coverage.Data, channel.Coverage.Data.Length);
                found += report.HolesFound;
                filledHoles += report.HolesFilled;
                filledPixels += report.PixelsFilled;
                largestFilled = Math.Max(largestFilled, report.LargestFilledMm);
                largestHole = Math.Max(largestHole, report.LargestHoleMm);
            }

            var totals = new Masks.HoleFillTotals(threshold, kept.Count, found, filledHoles, filledPixels,
                largestFilled, largestHole, threshold > Masks.HoleFiller.LettersRiskMm);
            LastHoles = totals;
            log.Add(totals.Summary);
            if (totals.LettersAtRisk)
                log.Add($"تحذير: حد سد الفتحات {threshold:0.00} مم كبير — ممكن يقفل بطن الحروف زي O و ب. "
                    + "لو الحروف باينة مقفولة، قلّل الحد أو اقفل المفتاح.");
        }

        // حد أدنى لعرض الخط (اختياري، مقفول افتراضيًا): خط أرفع من الشوك بيختفي على
        // الشبلونة، والتخين بيضمن إنه يفتح. الأجزاء التخينة ما بتتغيّرش.
        if (options.Cleanup.Enabled && options.Cleanup.MinStrokeMm > 0 && kept.Count > 0)
        {
            var strokeDpi = image.Dpi > 0 ? image.Dpi : 300;
            long inkBefore = 0;
            long inkAfter = 0;
            foreach (var channel in kept)
            {
                inkBefore += channel.InkedPixels;
                var thickened = Masks.Reconstruction.EnforceMinimumStroke(channel.Coverage,
                    options.Cleanup.MinStrokeMm, strokeDpi);
                Array.Copy(thickened.Data, channel.Coverage.Data, channel.Coverage.Data.Length);
                inkAfter += channel.InkedPixels;
            }
            log.Add($"حد أدنى لعرض الخط {options.Cleanup.MinStrokeMm:0.00} مم: حبر {(inkBefore).ToString("N0", CultureInfo.InvariantCulture)} ← {(inkAfter).ToString("N0", CultureInfo.InvariantCulture)} بكسل "
                + $"(+{(inkAfter - inkBefore) * 100.0 / Math.Max(1, inkBefore):0.0}٪).");
        }

        // زوايا الهافتون: كل حبر بياخد زاوية من المجموعة (٢٢٫٥/٦٧٫٥ أو ٤٥/٧٥) عشان النقط ماتعملش مواريه.
        var angleIndex = 0;
        foreach (var channel in kept)
        {
            if (channel.Kind == ChannelKind.Underbase) continue;
            channel.AngleDegrees = options.Halftone.AngleFor(angleIndex++);
        }

        // أرضية بيضا أوتوماتيك من شفافية التصميم — بتتحط قبل الأرضية السادة في الترتيب.
        if (options.Underbase.AutoFromTransparency && kept.Count > 0)
        {
            trace?.Invoke("قبل الأرضية");
            var autoUnderbase = UnderbaseBuilder.Build(image, options, kept, out var underbaseReport);
            trace?.Invoke("بعد الأرضية");
            LastUnderbase = underbaseReport;
            var autoDpi = image.Dpi > 0 ? image.Dpi : 300;
            if (autoUnderbase is not null && autoUnderbase.CountAtOrAbove(1) == 0)
            {
                // الشوك شال السيلويت كله (خطوط أرفع من ٢ مم): فيلم أرضية فاضي مش مخرج.
                log.Add("أرضية بيضا: الشوك شال السيلويت كله (خطوط أرفع من الشوك) — مفيش فيلم أرضية.");
                autoUnderbase = null;
            }

            if (autoUnderbase is not null)
            {
                kept.Insert(0, new SeparationChannel
                {
                    Name = "أرضية بيضا",
                    InkColor = Rgb.White,
                    Coverage = autoUnderbase,
                    Kind = ChannelKind.Underbase,
                    PressOrder = 0,
                    AngleDegrees = options.Underbase.Angle,
                    IsFlat = true,
                });
                log.Add($"أرضية بيضا من الشفافية: {Share(autoUnderbase):0.00}٪ — سيلويت "
                    + $"{(underbaseReport.SilhouettePixels).ToString("N0", CultureInfo.InvariantCulture)} بكسل، بعد شوك {underbaseReport.ShrinkMm:0.0#} مم "
                    + $"({underbaseReport.ShrinkPx} بكسل على {autoDpi:0} DPI) {(underbaseReport.ShrunkPixels).ToString("N0", CultureInfo.InvariantCulture)} بكسل "
                    + $"(اتشال {(underbaseReport.ShrinkRemovedPixels).ToString("N0", CultureInfo.InvariantCulture)} من الحد"
                    + (underbaseReport.EffectiveShrinkPx != underbaseReport.ShrinkPx
                        ? $"، الشوك الفعلي {underbaseReport.EffectiveShrinkPx} بكسل عشان حد المساحة {underbaseReport.FloorPercent}٪"
                        : "")
                    + ").");
            }
            else
            {
                log.Add($"أرضية بيضا: اتخطّت — {underbaseReport.Reason}.");
            }
        }

        // أرضية صلبة (Solid Underbase): تغطية موحّدة لكل التصميم، متشوكّة للداخل.
        if (options.Underbase.Solid && kept.Count > 0)
        {
            var union = new Mask(image.Width, image.Height);
            foreach (var channel in kept)
                for (var i = 0; i < union.Data.Length; i++)
                    if (channel.Coverage.Data[i] > union.Data[i]) union.Data[i] = channel.Coverage.Data[i];

            for (var i = 0; i < union.Data.Length; i++) union.Data[i] = union.Data[i] > 0 ? (byte)255 : (byte)0;

            var dpi = image.Dpi > 0 ? image.Dpi : 300;
            var chokePx = Math.Max(1, (int)Math.Round(options.Underbase.ChokeMm / 25.4 * dpi));
            var choked = Erode(union, chokePx);
            if (choked.CountAtOrAbove(1) == 0)
            {
                log.Add($"أرضية سادة: الشوك {options.Underbase.ChokeMm:0.00} مم شال السيلويت كله — مفيش فيلم أرضية.");
            }
            else
            {
            kept.Add(new SeparationChannel
            {
                Name = "أرضية سادة",
                InkColor = Rgb.White,
                Coverage = choked,
                Kind = ChannelKind.Underbase,
                PressOrder = 0,
                AngleDegrees = options.Underbase.Angle,
                IsFlat = true,
            });
            log.Add($"أرضية سادة: {Share(choked):0.00}٪ بعد شوك {options.Underbase.ChokeMm:0.00} مم ({chokePx} بكسل على {dpi:0} DPI).");
            }
        }

        // فيلم بقناع فاضي مش مخرج: بيتشال وبيتكتب في اللوج، مش بيتبعت للريك صفحة بيضا.
        var emptied = kept.Where(c => c.InkedPixels == 0).ToList();
        foreach (var channel in emptied)
            log.Add($"{channel.Name}: القناع فاضي — مفيش فيلم.");
        if (emptied.Count > 0) kept = kept.Except(emptied).ToList();

        // ترتيب الطباعة: الأرضية الأول، بعدها الألوان من الأفتح للأغمق، والأسود آخر حبر.
        // طبقات PSD: المصمم سمّى الأحبار ورتّبها بنفسه — مفيش إعادة ترتيب.
        if (options.Process is SeparationProcess.SpotColor or SeparationProcess.VectorFlatArt
            && kept.Count > 1 && options.Layers is not { Count: > 0 })
        {
            var underbases = kept.Where(c => c.Kind == ChannelKind.Underbase).ToList();
            var inks = kept.Where(c => c.Kind != ChannelKind.Underbase)
                .OrderByDescending(c => c.InkColor.Luminance)
                .ThenBy(c => c.Name, StringComparer.Ordinal)
                .ToList();
            var blacks = inks.Where(c => c.InkColor.Luminance < 0.12).ToList();
            inks = inks.Where(c => c.InkColor.Luminance >= 0.12).Concat(blacks).ToList();
            kept = underbases.Concat(inks).ToList();
            for (var i = 0; i < kept.Count; i++) kept[i].PressOrder = i;
            log.Add("ترتيب الطباعة: " + string.Join(" ← ", kept.Select(c => $"{c.PressOrder + 1}. {c.Name}")));
        }

        log.Add($"الأفلام النهائية: {kept.Count} من {result.Count}.");

        // تقييم القناة الواحدة: المرجع هو التصميم نفسه (أقرب حبر لكل بكسل).
        if (options.ComputeChannelQuality && kept.Count > 0)
        {
            var report = Quality.ChannelQualityReport.Compute(kept, image, options);
            LastChannelQuality = report;
            log.Add(report.Summary);
            foreach (var finding in report.Findings) log.Add(finding);
        }

        notes = log;
        // التقارير بتتقري هنا مرة واحدة وبترجع مع النتيجة — من غير ما حد يقراها بعد كده من static.
        reports = new SeparationResult(kept, LastTrap, LastUnderbase, LastFragments, LastHoles, LastChannelQuality);
        return kept;
    }

    /// <summary>
    /// طبقات PSD كأحبار: اسم الطبقة = اسم الحبر، وتغطيتها = ألفا الطبقة، ولونها = متوسط
    /// ألوانها. الطبقة المخفية أو الفاضية بتتخطى ومكتوب السبب في اللوج.
    /// </summary>
    private static IReadOnlyList<SeparationChannel> LayersAsChannels(
        IReadOnlyList<Import.PsdReader.PsdLayer> layers, PixelBuffer canvas, SeparationOptions options,
        out IReadOnlyList<string> notes, out SeparationQuality? quality)
    {
        quality = null;
        var log = new List<string>();
        var channels = new List<SeparationChannel>();
        foreach (var layer in layers)
        {
            if (layer.Width <= 0 || layer.Height <= 0)
            {
                log.Add($"طبقة «{layer.Name}»: مقاس صفر — اتخطّت.");
                continue;
            }

            var mask = new Mask(canvas.Width, canvas.Height);
            long opaque = 0;
            double red = 0;
            double green = 0;
            double blue = 0;
            for (var y = 0; y < layer.Height; y++)
            {
                var canvasY = layer.Top + y;
                if (canvasY < 0 || canvasY >= canvas.Height) continue;
                for (var x = 0; x < layer.Width; x++)
                {
                    var canvasX = layer.Left + x;
                    if (canvasX < 0 || canvasX >= canvas.Width) continue;
                    var alpha = layer.Image.GetAlpha(x, y);
                    if (alpha < 8) continue;
                    mask[canvasX, canvasY] = alpha;
                    var colour = layer.Image.GetRgb(x, y);
                    red += colour.R;
                    green += colour.G;
                    blue += colour.B;
                    opaque++;
                }
            }

            if (opaque == 0)
            {
                log.Add($"طبقة «{layer.Name}»: فاضية — اتخطّت.");
                continue;
            }

            var ink = new Rgb((byte)Math.Round(red / opaque), (byte)Math.Round(green / opaque),
                (byte)Math.Round(blue / opaque));
            channels.Add(new SeparationChannel
            {
                Name = layer.Name,
                InkColor = ink,
                Coverage = mask,
                Kind = ink.Luminance < 0.12 ? ChannelKind.Black : ChannelKind.Color,
                IsFlat = true,
                PressOrder = channels.Count,
            });
            log.Add($"طبقة «{layer.Name}» → حبر {ink.Hex} ({(mask.CountNonZero()).ToString("N0", CultureInfo.InvariantCulture)} بكسل).");
        }

        log.Add($"طبقات PSD: {channels.Count} حبر من {layers.Count} طبقة — اسم الطبقة هو اسم الحبر.");
        notes = log;
        return channels;
    }

    private static IReadOnlyList<SeparationChannel> SeparateProcess(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes, out SeparationQuality? quality, Action<string>? trace = null)
    {
        quality = null;
        switch (options.Process)
        {
            case SeparationProcess.CmykHalftone:
                return Cmyk(image, options, out notes);
            case SeparationProcess.MonotoneHalftone:
                return Monotone(image, options, out notes);
            case SeparationProcess.VectorFlatArt:
            {
                var vector = Vector(image, options, out notes, out var vectorQuality, trace);
                quality = vectorQuality;
                return vector;
            }
            default:
                return SpotSeparator.Separate(image, options, out notes, out quality);
        }
    }

    private static bool IsGarment(Rgb c, SeparationOptions options)
        => options.GarmentKnown && Rgb.Distance(c, options.GarmentColor) <= GarmentDistance;

    /// <summary>
    /// تقليص القناع للداخل بعدد بكسلات (الشوك) — بعنصر بنية دايرة من Morphology،
    /// فالحافة المستقيمة بتتشوك بنفس المقدار والقطر ما بيتشوكش ١٫٤١ ضعف.
    /// </summary>
    internal static Mask Erode(Mask source, int radius) => Morphology.Erode(source, radius);

    private static double Share(Mask mask)
        => mask.Width * mask.Height == 0 ? 0 : mask.CountAtOrAbove(1) * 100.0 / (mask.Width * mask.Height);

    /// <summary>
    /// CMYK هافتون: تحويل GCR — الأسود بياخد أكبر قدر مشترك من التلاتة،
    /// والباقي بيتوزّع على C/M/Y. من غير ICC لحد ما الترخيص يتأكد، والفيلم بيقول كده.
    /// </summary>
    private static IReadOnlyList<SeparationChannel> Cmyk(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes)
    {
        var log = new List<string>();
        var w = image.Width;
        var h = image.Height;
        var masks = new[] { new Mask(w, h), new Mask(w, h), new Mask(w, h), new Mask(w, h) };

        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                if (image.GetAlpha(x, y) < 8) continue;
                var c = image.GetRgb(x, y);
                if (IsGarment(c, options)) continue;

                var r = c.R / 255.0;
                var g = c.G / 255.0;
                var b = c.B / 255.0;
                var k = Math.Min(1 - r, Math.Min(1 - g, 1 - b));

                double cc, mm, yy;
                // في المناطق الغامقة جدًا (1-k) صغير، والقسمة عليه بتكبّر ضوضاء الـJPEG
                // لدرجة إن الأسود شبه الصافي كان بيطلع M/Y بنسبة ٤٠٪+. تحت الحد ده مفيش لون.
                if (k >= 0.90) { cc = mm = yy = 0; }
                else
                {
                    var under = 1 - k;
                    cc = (1 - r - k) / under;
                    mm = (1 - g - k) / under;
                    yy = (1 - b - k) / under;
                }

                masks[0][x, y] = (byte)Math.Clamp(Math.Round(cc * 255), 0, 255);
                masks[1][x, y] = (byte)Math.Clamp(Math.Round(mm * 255), 0, 255);
                masks[2][x, y] = (byte)Math.Clamp(Math.Round(yy * 255), 0, 255);
                masks[3][x, y] = (byte)Math.Clamp(Math.Round(k * 255), 0, 255);
            }

        // CMY Only: الأسود بيتوزّع على التلاتة ولوح K بيختفي (blackAmount = 0 عند البرنامج).
        if (options.Cmyk.CmyOnly)
        {
            for (var i = 0; i < masks[0].Data.Length; i++)
            {
                var k = masks[3].Data[i] / 255.0;
                if (k <= 0) continue;
                for (var c = 0; c < 3; c++)
                {
                    var v = masks[c].Data[i] / 255.0;
                    masks[c].Data[i] = (byte)Math.Clamp(Math.Round((v + k * (1 - v)) * 255), 0, 255);
                }
                masks[3].Data[i] = 0;
            }
            log.Add("CMYK: CMY Only شغّال — الأسود اتوزّع على C/M/Y ولوح K اتشال.");
        }

        // Max Ink: مجموع الحبر في البكسل مايزيدش عن الحد (افتراضي ٢٤٠٪).
        if (options.Cmyk.MaxTotalInkPercent > 0)
        {
            var limit = options.Cmyk.MaxTotalInkPercent * 255 / 100.0;
            var clamped = 0;
            for (var i = 0; i < masks[0].Data.Length; i++)
            {
                var sum = masks[0].Data[i] + masks[1].Data[i] + masks[2].Data[i] + masks[3].Data[i];
                if (sum <= limit) continue;
                var scale = limit / sum;
                masks[0].Data[i] = (byte)(masks[0].Data[i] * scale);
                masks[1].Data[i] = (byte)(masks[1].Data[i] * scale);
                masks[2].Data[i] = (byte)(masks[2].Data[i] * scale);
                masks[3].Data[i] = (byte)(masks[3].Data[i] * scale);
                clamped++;
            }
            log.Add($"CMYK: Max Ink {options.Cmyk.MaxTotalInkPercent:0}٪ — اتقصّ {(clamped).ToString("N0", CultureInfo.InvariantCulture)} بكسل.");
        }

        var minDot = (byte)Math.Max(1, Math.Round(options.Halftone.MinDotPercent * 255 / 100.0));
        foreach (var mask in masks) ClipBelowMinDot(mask, minDot);

        var angles = options.Halftone.CmykAngles;
        var defs = new (string Name, Rgb Ink)[]
        {
            ("سماوي (C)", new Rgb(0, 174, 239)),
            ("أرجواني (M)", new Rgb(236, 0, 140)),
            ("أصفر (Y)", new Rgb(255, 241, 0)),
            ("أسود (K)", Rgb.Black),
        };

        var channels = new List<SeparationChannel>();
        for (var i = 0; i < 4; i++)
        {
            var share = Share(masks[i]);
            if (share <= 0) { log.Add($"{defs[i].Name}: مفيش تغطية — الفيلم اتشال."); continue; }
            channels.Add(new SeparationChannel
            {
                Name = defs[i].Name,
                InkColor = defs[i].Ink,
                Coverage = masks[i],
                Kind = i == 3 ? ChannelKind.Black : ChannelKind.Color,
                PressOrder = i + 1,
                AngleDegrees = angles.Length > i ? angles[i] : 45,
                IsFlat = false,
            });
            log.Add($"{defs[i].Name}: تغطية {share:0.00}٪ — هافتون بزاوية {(angles.Length > i ? angles[i] : 45):0}°.");
        }

        log.Add("CMYK: تحويل GCR من غير بروفايل ICC — الأرقام دي على sRGB مباشرة.");
        notes = log;
        return channels;
    }

    /// <summary>مونوتون: حبر واحد، والتغطية من سطوع البكسل — الأغمق أكتر حبر.</summary>
    private static IReadOnlyList<SeparationChannel> Monotone(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes)
    {
        var log = new List<string>();
        var w = image.Width;
        var h = image.Height;
        var mask = new Mask(w, h);

        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                if (image.GetAlpha(x, y) < 8) continue;
                var c = image.GetRgb(x, y);
                if (IsGarment(c, options)) continue;
                mask[x, y] = (byte)Math.Clamp(Math.Round((1 - c.Gray) * 255), 0, 255);
            }

        ClipBelowMinDot(mask, (byte)Math.Max(1, Math.Round(options.Halftone.MinDotPercent * 255 / 100.0)));
        var share = Share(mask);
        if (share <= 0)
        {
            log.Add("مونوتون: مفيش تغطية في التصميم.");
            notes = log;
            return Array.Empty<SeparationChannel>();
        }

        // البرنامج بيطلّع الموجب والسالب مع بعض — الفني مش بيختار.
        var negative = new Mask(w, h);
        for (var i = 0; i < mask.Data.Length; i++) negative.Data[i] = (byte)(255 - mask.Data[i]);
        var negativeShare = Share(negative);

        log.Add($"مونوتون: موجب {share:0.00}٪ وسالب {negativeShare:0.00}٪ — هافتون بزاوية {options.Halftone.SpotAngle:0}°.");
        notes = log;
        if (negativeShare <= 0)
        {
            // تصميم غامق بالكامل: السالب فاضي — فيلم فاضي مش مخرج.
            log.Add("مونوتون: السالب فاضي (التصميم غامق بالكامل) — الفيلم اتشال.");
            notes = log;
            return new[]
            {
                new SeparationChannel
                {
                    Name = "أسود موجب",
                    InkColor = Rgb.Black,
                    Coverage = mask,
                    Kind = ChannelKind.Black,
                    PressOrder = 1,
                    AngleDegrees = options.Halftone.SpotAngle,
                    IsFlat = false,
                },
            };
        }

        return new[]
        {
            new SeparationChannel
            {
                Name = "أسود موجب",
                InkColor = Rgb.Black,
                Coverage = mask,
                Kind = ChannelKind.Black,
                PressOrder = 1,
                AngleDegrees = options.Halftone.SpotAngle,
                IsFlat = false,
            },
            new SeparationChannel
            {
                Name = "أسود سالب",
                InkColor = Rgb.Black,
                Coverage = negative,
                Kind = ChannelKind.Black,
                PressOrder = 2,
                AngleDegrees = options.Halftone.SpotAngle,
                IsFlat = false,
            },
        };
    }

    /// <summary>فيكتور: نفس تجميع الألوان، بس كل حبر بيتطبع سادة — مفيش شبكة خالص.</summary>
    private static IReadOnlyList<SeparationChannel> Vector(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes)
        => Vector(image, options, out notes, out _);

    private static IReadOnlyList<SeparationChannel> Vector(PixelBuffer image, SeparationOptions options,
        out IReadOnlyList<string> notes, out SeparationQuality? quality, Action<string>? trace = null)
    {
        var spot = SpotSeparator.Separate(image, options, out var spotNotes, out quality, trace);
        var log = spotNotes.ToList();
        if (spot.Count == 0)
        {
            log.Add("فيكتور: مفيش ألوان تتطبع.");
            notes = log;
            return spot;
        }

        var channels = new List<SeparationChannel>();
        foreach (var channel in spot)
        {
            // الفيكتور حدود صلبة: البكسل يا حبر يا مش حبر.
            var solid = new Mask(channel.Coverage.Width, channel.Coverage.Height);
            var data = channel.Coverage.Data;
            for (var i = 0; i < data.Length; i++) solid.Data[i] = data[i] >= 128 ? (byte)255 : (byte)0;
            var share = Share(solid);
            if (share <= 0) continue;
            channels.Add(new SeparationChannel
            {
                Name = channel.Name,
                InkColor = channel.InkColor,
                Coverage = solid,
                Kind = channel.Kind,
                PressOrder = channel.PressOrder,
                AngleDegrees = channel.AngleDegrees,
                IsFlat = true,
            });
            log.Add($"{channel.Name}: فيكتور سادة — تغطية {share:0.00}٪، مفيش شبكة.");
        }

        notes = log;
        return channels;
    }
}
