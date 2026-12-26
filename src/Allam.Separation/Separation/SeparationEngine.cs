using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Cost;
using Allam.Separation.Halftone;
using Allam.Separation.Layout;
using Allam.Separation.Masks;
using Allam.Separation.Quality;

namespace Allam.Separation.Separation;

/// <summary>
/// The separation engine: image in, press-ready channels out. No UI, no database — the ERP
/// screens call this and get back channels, layout, warnings and an ink estimate.
/// </summary>
public sealed class SeparationEngine
{
    /// <summary>تكلفة نداء Erode/Dilate الواحد فوق ماسك، غير ماسك النتيجة: شبكة double (٨ بايت/بكسل)
    /// + float (٤ بايت/بكسل). دي أغلى حاجة في الفصل بعد ماسكات القنوات.</summary>
    private const int MorphologyTransientBytesPerPixel = 12;

    /// <param name="foreground">The design's silhouette from the background removal (255 = prints).
    /// The white underbase is built from it, so the base covers the whole design instead of only the
    /// areas some channel happens to ink. When it is null the engine works it out itself.</param>
    /// <summary>
    /// الفصل. **ما بيرميش استثناء ذاكرة أبدًا**: لو التصميم أكبر من الميزانية المحرك بيخفّض
    /// دقة العمل الداخلية بنفسه (مقياس محسوب)، بيفصل على النسخة الأصغر، بيرجّع الماسكات لمقاس
    /// التصميم، وبيحط تحذير <c>MEMORY_REDUCED</c> بالقيمة اللي نزل لها. الفيلم بيطلع دايمًا.
    /// </summary>
    public SeparationResult Separate(PixelBuffer source, SeparationOptions? options = null, Mask? foreground = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        options ??= new SeparationOptions();

        // عرض الطباعة هو مصدر الحقيقة: بنطبّع دقة البفر على مقاس القماش قبل أي حساب،
        // فالتنضيف والتخويش والأرضية والتحبير ومقاس الفيلم كلهم بالمليمتر الحقيقي.
        source = NormalizeToPrintWidth(source, options);

        double scale = FitScale((long)source.Width * source.Height, options);
        if (scale >= 0.999) return SeparateCore(source, options, foreground);

        var small = Resampler.Downscale(source, scale);
        var smallForeground = foreground is null
            ? null
            : Resampler.ResizeMask(foreground, small.Width, small.Height);
        var result = SeparateCore(small, options, smallForeground);
        return UpscaleResult(result, source, scale);
    }

    /// <summary>
    /// دقة البفر بقت من عرض الطباعة: العرض بالبكسل ÷ العرض بالبوصة. البفر بعد كده عرضه
    /// بالمليمتر = عرض الطباعة بالظبط، فأي إعداد بالمليمتر بيتحسب على القماش مش على الملف.
    /// </summary>
    private static PixelBuffer NormalizeToPrintWidth(PixelBuffer source, SeparationOptions options)
    {
        var quality = options.Quality;
        if (quality.PrintWidthMm <= 0 || source.Width <= 0) return source;

        double printDpi = source.Width / (quality.PrintWidthMm / 25.4);
        if (printDpi <= 0 || double.IsNaN(printDpi) || double.IsInfinity(printDpi)) return source;
        if (Math.Abs(printDpi - source.Dpi) < 0.01) return source;

        return source.WithDpi(printDpi);
    }

    /// <summary>
    /// أعلى مقياس يقدر المحرك يشتغل بيه جوه الميزانية. 1 = المقاس الكامل.
    /// الحساب على السقف المعلن بس (مش على الذاكرة الحرة) عشان النتيجة تبقى حتمية.
    /// </summary>
    private static double FitScale(long pixels, SeparationOptions options)
    {
        var budget = MemoryBudget.ForMegabytes(options.MemoryBudgetMb);
        if (budget.IsUnlimited || pixels <= 0) return 1.0;

        // «٠ = تلقائي» معناها إن المحرك ممكن يطلع لحد MaxInkCount شبلونة — الحساب لازم
        // ياخد الاحتمال الأكبر، وإلا الميزانية بتتحسب على شبلونة واحدة والذاكرة بتخلص في النص.
        int requested = options.TargetChannelCount > 0 ? options.TargetChannelCount : options.Ink.MaxInkCount;
        int channels = Math.Clamp(requested, 1, Math.Max(1, options.MaxChannels));
        // صورة ٤ + فهرس ٤ + خريطة ١ + ماسك لكل قناة + أرضية (٤ + مسافة ٨ + ١) + تخويش (٤ + ٨)
        long perPixel = 4 + 4 + 1 + channels + 13 + 12;
        long needed = MemoryBudget.Charge(pixels * perPixel);
        if (needed <= budget.LimitBytes) return 1.0;

        return Math.Clamp(Math.Sqrt((double)budget.LimitBytes / needed), 0.15, 1.0);
    }

    /// <summary>بيرجّع الماسكات لمقاس التصميم الأصلي بعد الفصل على نسخة أصغر.</summary>
    private static SeparationResult UpscaleResult(SeparationResult small, PixelBuffer original, double scale)
    {
        var channels = new List<SeparationChannel>(small.Channels.Count);
        foreach (var channel in small.Channels)
        {
            channels.Add(new SeparationChannel
            {
                Name = channel.Name,
                InkColor = channel.InkColor,
                Coverage = Resampler.ResizeMask(channel.Coverage, original.Width, original.Height),
                Kind = channel.Kind,
                PressOrder = channel.PressOrder,
                AngleDegrees = channel.AngleDegrees,
                Lpi = channel.Lpi,
                Shape = channel.Shape,
                Style = channel.Style,
                Visible = channel.Visible,
                MinDotPercent = channel.MinDotPercent,
                MaxDotPercent = channel.MaxDotPercent,
                // خطة الهافتون بتفضل مع القناة: من غيرها الفيلم والمعاينة بيبنوا خطة تانية
                // بإعدادات مختلفة (زاوية/شكل/تعويض انتشار) والنتيجة تختلف عن التقرير.
                Plan = channel.Plan,
            });
        }

        var warnings = small.Warnings.ToList();
        warnings.Add(new SeparationWarning(WarningSeverity.Warning, "MEMORY_REDUCED",
            $"الفيلم طلع بدقة أقل ({scale:P0} من المقاس الأصلي) وجاهز للطبع. " +
            "لو عايز الدقة الكاملة: اقفل البرامج التانية، واقفل البرنامج وافتحه تاني، وجرّب من جديد."));

        return new SeparationResult
        {
            Channels = channels,
            Layout = small.Layout,
            Options = small.Options,
            Preflight = small.Preflight,
            Warnings = warnings,
            Ink = small.Ink,
            AngleAdjustments = small.AngleAdjustments,
            // تقرير الهافتون والتقييم الذاتي وتشخيص التصميم بيتنقلوا زي ما هم: الفصل على نسخة
            // أصغر (MEMORY_REDUCED) هو بالظبط الحالة اللي المشغّل محتاج فيها التقرير والدرجة.
            Halftone = small.Halftone,
            Trap = small.Trap,
            Diagnostics = small.Diagnostics,
            Quality = small.Quality,
            DesignWidthPx = original.Width,
            DesignHeightPx = original.Height,
            Dpi = original.Dpi,
            Memory = small.Memory,
        };
    }

    /// <summary>
    /// محاولة واحدة. <see cref="SeparateCore"/> هو اللي بيقرر يعيد المحاولة ولا لأ،
    /// فالدالة دي ما بتناديش نفسها أبدًا.
    /// </summary>
    /// <summary>الفصل + التقييم الذاتي: بيقيس النتيجة، ولو الدرجة وطيت بيعيد المحاولة.</summary>
    private SeparationResult SeparateCore(PixelBuffer source, SeparationOptions options, Mask? foreground)
    {
        var quality = options.Quality;
        if (!quality.Enabled) return SeparateAttempt(source, options, foreground, null);

        // قراية التصميم قبل الفصل: الدقة الحقيقية على مقاس الطباعة ونوع التصميم.
        var diagnostics = ImageDiagnostics.Analyze(source, options);
        long pixelCount = (long)source.Width * source.Height;
        if (!quality.AutoRetry || pixelCount > quality.MaxRetryPixels)
            return SeparateAttempt(source, options, foreground, diagnostics);

        return SelfTuningLoop.Run(source, options, diagnostics, o => SeparateAttempt(source, o, foreground, diagnostics));
    }

    private SeparationResult SeparateAttempt(PixelBuffer source, SeparationOptions options, Mask? foreground,
        ImageDiagnostics? diagnostics)
    {
        ArgumentNullException.ThrowIfNull(source);

        long pixels = (long)source.Width * source.Height;
        var budget = MemoryBudget.ForMegabytes(options.MemoryBudgetMb);
        // الصورة المصدر بتفضل في الذاكرة طول الفصل — بتتحسب من أول لحظة.
        budget.Reserve(pixels * 4, "الصورة المصدر");

        var warnings = new List<SeparationWarning>();

        if (diagnostics is not null)
        {
            if (diagnostics.ResolutionWarning is not null)
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "PRINT_DPI_LOW", diagnostics.ResolutionWarning));
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "DESIGN_KIND",
                $"نوع التصميم: {diagnostics.KindLabel} — دقة الطباعة الفعلية {diagnostics.EffectiveDpi:0} DPI على {diagnostics.PrintWidthMm:0} مم."));
        }

        // مصدر الحقيقة للمقاس: الإعدادات بالمليمتر كلها اتحسبت على مقاس القماش ده، مش على DPI الملف.
        if (options.Quality.PrintWidthMm > 0)
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "PRINT_SCALE",
                $"المقاس على القماش {source.WidthMm:0.#}×{source.HeightMm:0.#} مم — التنضيف والتخويش والأرضية والتحبير ومقاس الفيلم كلهم اتحسبوا على المقاس ده."));

        // خلفية التصميم مش شبلونة: بتتشال قبل أي عدّ ألوان، وإلا بقت فيلم أسود/أبيض كبير.
        if (options.RemoveBackground)
        {
            // نسخة واحدة من إزالة الخلفية في المكتبة: Trace.BackgroundRemover (أوضاع + island removal).
            var background = Trace.BackgroundRemover.Remove(source);
            // أمان: لو الإزالة هتاخد التصميم كله (تصميم ماليك الصورة أو خلفية = الشكل)،
            // بنرجّع الأصل بدل ما الفصل يطلع فاضي.
            long foregroundPixels = background.Foreground.CountNonZero();
            bool wipesDesign = foregroundPixels * 100 < (long)source.Width * source.Height;
            if (background.RemovedPercent > 0.5 && !background.OverRemovalDetected && !wipesDesign)
            {
                source = background.Output;
                // الخلفية = القميص: لو المستخدم مكتبش لون القماش، بناخده من الخلفية اللي اتشالت.
                // من غير كده الأرضية مش بتطلع على التصاميم الغامقة (SILENCED كان بيطلع ٣ أفلام).
                if (!options.Garment.IsColorSpecified && background.RemovedPercent >= 20)
                {
                    options.Garment.Color = background.DetectedColor;
                    warnings.Add(new SeparationWarning(WarningSeverity.Info, "GARMENT_FROM_BACKGROUND",
                        $"لون القماش اتحدد من خلفية التصميم (#{background.DetectedColor.R:X2}{background.DetectedColor.G:X2}{background.DetectedColor.B:X2})."));
                }

                warnings.Add(new SeparationWarning(WarningSeverity.Info, "BACKGROUND_REMOVED",
                    $"اتشالت خلفية التصميم (#{background.DetectedColor.R:X2}{background.DetectedColor.G:X2}{background.DetectedColor.B:X2}) " +
                    $"قبل العدّ — {background.RemovedPercent:0.#}% من الصورة (وضع {background.ModeUsed})."));

                // نسبة غريبة (شبه كل الصورة أو شبه مفيش) معناها الخلفية مش واضحة — المستخدم لازم يعرف.
                if (background.RemovedPercent > 95 || background.RemovedPercent < 5)
                    warnings.Add(new SeparationWarning(WarningSeverity.Warning, "BACKGROUND_UNCERTAIN",
                        $"الخلفية مش واضحة: الإزالة شالت {background.RemovedPercent:0.#}% من الصورة — راجع التصميم قبل الطباعة."));
            }
            else if (background.RemovedPercent > 0.5)
            {
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "BACKGROUND_UNCERTAIN",
                    $"الإزالة كانت هتاخد {background.RemovedPercent:0.#}% من الصورة فاتلغت ورجّعنا الأصل — الخلفية مش واضحة."));
            }
        }

        var preflight = Preflight.Analyze(source, options, warnings);

        if (options.DetectGradient)
        {
            var gradient = Analysis.GradientDetector.Analyze(source);
            if (gradient.HasGradient)
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "GRADIENT_DESIGN",
                    $"{gradient.Message} ({gradient.SmoothShare:P0} من الجيران بتدرّج ناعم، {gradient.UniqueColors} لون)."));
        }

        var channels = BuildChannels(source, options, warnings, budget);
        budget.Check("بناء القنوات");
        if (channels.Count == 0)
            throw new InvalidOperationException("التصميم مفيش فيه أي لون ظاهر — مفيش قنوات تتطلع.");

        if (channels.Count > options.PressStations)
        {
            warnings.Add(new SeparationWarning(WarningSeverity.Warning, "TOO_MANY_CHANNELS",
                $"{channels.Count} شبلونة والبرس {options.PressStations} محطات — لازم دمج أو برس أكبر."));
            if (!options.ColorCrunch)
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "COLOR_CRUNCH_SUGGESTED",
                    "ممكن تفعّل ColorCrunch — يدمج أقرب الألوان تلقائيًا لحد عدد المحطات."));
        }

        if (options.ColorCrunch) CrunchToPress(channels, options, warnings);

        ApplyMergeRequests(channels, options, warnings);

        if (IsBlackGarment(options.Garment.Color))
        {
            var blacks = channels.Where(c => c.Kind == ChannelKind.Black).ToList();
            foreach (var black in blacks) channels.Remove(black);
            if (blacks.Count > 0)
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "BLACK_DISABLED",
                    "الخام أسود — شبلونة الأسود اتقفلت تلقائي."));
        }

        var underbase = BuildUnderbase(channels, source, options, warnings, budget, foreground);
        if (underbase is not null) channels.Insert(0, underbase);
        budget.Check("الأرضية");

        ApplyChoke(channels, source, options, warnings, budget);

        // شبلونة فاضية مش شبلونة: بعد التخويش بتظهر المساحة الحقيقية، فأي قناة أقل من
        // نص في المية من التصميم بتندمج في أقرب قناة بدل ما تطلع شبلونة فاضية.
        if (options.Quality.PruneThinChannels)
            ChannelPruner.Prune(channels, pixels, options.Quality.MinChannelSharePercent,
                options.Garment.IsColorSpecified ? options.Garment.Color : null, warnings);

        if (options.KnockoutWhite) ApplyKnockoutWhite(channels, warnings);

        // أبيض على قميص أبيض: شبلونة الأبيض مش بتطبع حاجة — بتتشال وبنقول السبب،
        // بدل ما تتسلّم للمشغّل شبلونة فاضية أو مليانة نقط مش بتطبع.
        ApplyWhiteOnWhite(channels, options, warnings);
        budget.Check("التخويش");

        OrderChannels(channels, options, warnings);

        // Trapping في الآخر خالص: بعد التخويش والـknockout، وإلا التنضيف بيمسحه.
        var trap = TrapOutcome.None;
        if (options.TrapUnder)
        {
            var requestedPx = options.TrapMm * source.Dpi / 25.4;
            var applied = InkChannelBuilder.ApplyTrapUnder(channels, options.TrapMm, source.Dpi);
            trap = new TrapOutcome(true, options.TrapMm, applied, requestedPx < 1.0);
            if (requestedPx < 1.0)
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "TRAP_BELOW_PIXEL",
                    $"التحبير المطلوب {options.TrapMm:0.##} مم أقل من بكسل واحد على {source.Dpi:0.#} DPI — " +
                    (applied > 0
                        ? $"اتطبّق {applied:0.##} مم (بكسل واحد) عشان ما يبقاش صفر."
                        : "مفيش قناة اتوسّعت.")));
        }

        // despeckle آخر خطوة: التخويش والـtrap بيغيّروا الماسك، فأي تنضيف قبلهم بيرجع
        // يتلخبط. بيتنفذ كمان تاني لو حاجة غيّرت الماسك بعد أول تمرير.
        if (options.Despeckle)
        {
            int removed = InkChannelBuilder.Despeckle(channels, options, source.Dpi, warnings);
            if (removed > 0)
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "DESPECKLE",
                    $"اتشال {removed:N0} بكسل نويز (أجزاء أصغر من {options.DespeckleMinAreaMm2:0.##} مم²)."));

            // غبار على مستوى القناة: أجزاء صغيرة كتير + أغلب المساحة فيها = دي مش شبلونة.
            InkChannelBuilder.DropDustChannels(channels, options.DespeckleMinAreaMm2, source.Dpi,
                options.DustMinComponents, options.DustAreaSharePercent, warnings);
        }

        // قناة شقيقة صغيرة (Red 2 / Black 2) بتندمج في الأم: شبلونة زيادة لمساحة صغيرة مش مستاهلة.
        InkChannelBuilder.MergeSiblings(channels, pixels, options.MergeSiblingMaxSharePercent, warnings);

        // آخر خطوة قبل الشاشات: لونين مش بيتفرقوا بالعين = شبلونة واحدة، والقناة اللي
        // مساحتها أصغر من نص في المية بتندمج بدل ما تطلع شبلونة فاضية.
        Rgb? garment = options.Garment.IsColorSpecified ? options.Garment.Color : null;
        if (options.Quality.MergeNearDuplicates)
            ChannelPruner.MergeNearDuplicates(channels, pixels, options.Quality.MergeDeltaE,
                options.Quality.MaxMergeGrowthPercent, garment, warnings);
        if (options.Quality.PruneThinChannels)
            ChannelPruner.Prune(channels, pixels, options.Quality.MinChannelSharePercent, garment, warnings);

        var adjustments = AssignScreens(channels, options, warnings);
        var halftone = BuildHalftoneReports(channels, source, options, warnings);

        // المقاس الطبيعي للتصميم بس — FilmLayout.Create هو اللي بيضرب في Film.Scale مرة واحدة.
        // الضرب هنا كمان كان بيضاعف المقاس (٢٨٠ مم بقت ١٢٥٨ مم والصفحة اتمدّت لـ١٢٧٩ مم).
        var layout = FilmLayout.Create(source.WidthMm, source.HeightMm, options, warnings);
        var ink = InkEstimate.Compute(channels, layout.DesignWidthMm, layout.DesignHeightMm, options.GramsPerCm2AtSolid);
        budget.Sample();

        var result = new SeparationResult
        {
            Channels = channels,
            Layout = layout,
            Options = options,
            Preflight = preflight,
            Warnings = warnings,
            Ink = ink,
            AngleAdjustments = adjustments,
            Halftone = halftone,
            DesignWidthPx = source.Width,
            DesignHeightPx = source.Height,
            Dpi = source.Dpi,
            Diagnostics = diagnostics,
            Trap = trap,
            AnalyzedSource = source,
            Memory = new MemoryBudgetUsage(budget.LimitBytes, budget.PeakBytes, budget.MeasuredPeakBytes),
        };

        // تقييم ذاتي: المحرك بيقيس شغله قبل ما المستخدم يشوفه.
        if (options.Quality.Enabled)
            result.Quality = SeparationQualityReport.Compute(result, source, options.Quality.TargetScore);

        return result;
    }

    private static List<SeparationChannel> BuildChannels(PixelBuffer source, SeparationOptions options, List<SeparationWarning> warnings, MemoryBudget budget)
    {
        if (options.Mode == SeparationMode.Grayscale)
            return BuildGrayscaleChannels(source, options, budget);

        return InkChannelBuilder.Build(source, options, warnings, budget);
    }

    private static List<SeparationChannel> BuildGrayscaleChannels(PixelBuffer source, SeparationOptions options, MemoryBudget budget)
    {
        int w = source.Width, h = source.Height;
        budget.Reserve((long)w * h * 2, "مساحات الرمادي والهاياليت");
        var gray = new Mask(w, h);
        var highlight = new Mask(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (source.GetAlpha(x, y) < 8) continue;
                double l = source.GetRgb(x, y).Luminance;
                gray.Data[y * w + x] = (byte)Math.Round(Math.Clamp(1 - l, 0, 1) * 255);
                if (l > 0.85) highlight.Data[y * w + x] = 255;
            }

        var channels = new List<SeparationChannel>
        {
            new() { Name = "Gray", InkColor = new Rgb(128, 128, 128), Coverage = gray, Kind = ChannelKind.Color },
        };
        if (!highlight.IsEmpty)
            channels.Add(new SeparationChannel { Name = "White Highlight", InkColor = Rgb.White, Coverage = highlight, Kind = ChannelKind.White });
        return channels;
    }

    internal static void AddGeneratedBlack(PixelBuffer source, List<SeparationChannel> channels, SeparationOptions options, List<SeparationWarning> warnings, MemoryBudget budget)
    {
        long pixels = (long)source.Width * source.Height;
        // الأسود المولّد + اتحاد القنوات — ماسكان مؤقتان.
        using var working = budget.Scope(pixels * 4, "الأسود المولّد");
        var tone = GenerateBlackTone(source, options.BlackLevel, options.BlackStrengthPercent);
        var artwork = Mask.UnionAll(channels.Select(c => c.Coverage));
        tone = tone.And(artwork);
        if (tone.IsEmpty) return;

        var existing = channels.FirstOrDefault(c => c.Kind == ChannelKind.Color && c.InkColor.Luminance < 0.12);
        if (existing is not null)
        {
            var combined = existing.Coverage.Or(tone);
            channels.Remove(existing);
            channels.Insert(0, new SeparationChannel
            {
                Name = existing.Name,
                InkColor = existing.InkColor,
                Coverage = combined,
                Kind = ChannelKind.Black,
            });
        }
        else
        {
            channels.Insert(0, new SeparationChannel
            {
                Name = "Black",
                InkColor = Rgb.Black,
                Coverage = tone,
                Kind = ChannelKind.Black,
            });
        }

        warnings.Add(new SeparationWarning(WarningSeverity.Info, "BLACK_GENERATED",
            $"أسود مولّد بدرجة {options.BlackLevel} — بيتطبع بعد الأرضية على طول (WOW)."));
    }

    /// <summary>Three black-generation levels tuned by garment shade.</summary>
    public static Mask GenerateBlackTone(PixelBuffer source, BlackLevel level, double strengthPercent = 100)
    {
        double strength = Math.Clamp(strengthPercent, 0, 100) / 100.0;
        int w = source.Width, h = source.Height;
        var mask = new Mask(w, h);
        double ceiling = level switch
        {
            BlackLevel.Skeletal => 0.32,
            BlackLevel.Detailed => 0.58,
            BlackLevel.Sharper => 0.88,
            _ => 0.58,
        };

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (source.GetAlpha(x, y) < 8) continue;
                double l = source.GetRgb(x, y).Luminance;
                if (l >= ceiling) continue;
                double t = (ceiling - l) / ceiling;
                mask.Data[y * w + x] = (byte)Math.Round(Math.Clamp(t, 0, 1) * strength * 255);
            }
        return mask;
    }

    private static SeparationChannel? BuildUnderbase(List<SeparationChannel> channels, PixelBuffer source, SeparationOptions options, List<SeparationWarning> warnings, MemoryBudget budget, Mask? foreground)
    {
        var underbaseOptions = options.Underbase;
        if (!underbaseOptions.Enabled) return null;

        // الزرار بثلاث حالات: تلقائي / دايمًا / أبدًا.
        var mode = underbaseOptions.Mode;
        if (mode == UnderbaseMode.Auto && !options.Garment.AutoUnderbase)
            mode = UnderbaseMode.Never; // المفتاح القديم لسه شغال كـ«أبدًا»

        if (mode == UnderbaseMode.Never)
        {
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "UNDERBASE_OFF",
                "فيلم الأرضية مقفول من إعدادات الشغل."));
            return null;
        }

        var garmentColor = options.Garment.GarmentColor;
        if (mode == UnderbaseMode.Auto)
        {
            if (garmentColor is null)
            {
                // الافتراضي الآمن: من غير لون قماش بنطلّع الأرضية ونقول للمستخدم ليه.
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "GARMENT_COLOR_UNKNOWN",
                    "لون القماش غير محدد، الأرضية اتطلعت احتياطيًا."));
            }
            else if (garmentColor.Value.Luminance >= 0.6)
            {
                return null; // قماش فاتح: الأرضية مش محتاجة
            }
        }

        var contributors = channels.Where(c => !underbaseOptions.ExcludedChannels.Contains(c.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        if (contributors.Count == 0) return null;

        long pixels = (long)source.Width * source.Height;
        // مساحة الحبر + مساحة الحبر الغامق + مساحة النتيجة = ٣ ماسكات شغّالة مع بعض،
        // وفوقهم تحويل المسافة (double ٨ + float ٤ بايت/بكسل) في كل نداء تقليص.
        using var working = budget.Scope(pixels * 4, "أرضية: مساحات الحبر");
        using var morph = budget.Scope(pixels * MorphologyTransientBytesPerPixel, "أرضية: تحويل المسافة");

        // The white base prints under the whole design, not only under the areas a channel inks: it
        // is the silhouette the background removal left, so no garment shows through the artwork.
        Mask artwork;
        if (foreground is not null)
        {
            artwork = foreground;
        }
        else
        {
            artwork = Silhouette(source);
            if (artwork.CountSolid() >= pixels)
            {
                // The design still has its background: take it off here so the base follows the
                // artwork and not the rectangle of the sheet.
                var removal = Trace.BackgroundRemover.Remove(source);
                if (removal.RemovedPercent > 0.5 && !removal.OverRemovalDetected)
                {
                    var cleaned = removal.Output;
                    artwork = Mask.FromPredicate(source.Width, source.Height,
                        (x, y) => cleaned.GetAlpha(x, y) >= 128 ? (byte)255 : (byte)0);
                    warnings.Add(new SeparationWarning(WarningSeverity.Info, "UNDERBASE_SILHOUETTE",
                        $"الأرضية اتبنت من silhouette التصميم — الخلفية ({removal.DetectedColor.ToHex()}) اتشالت ({removal.RemovedPercent:0.#}%) قبل حساب الأرضية."));
                }
            }
        }

        // Rule from the shops: a dark ink sits straight on the garment, so the white base is
        // knocked out under it instead of printing white and then dark on top of it.
        var darkInks = contributors
            .Where(c => c.Kind != ChannelKind.Underbase && c.InkColor.Luminance < underbaseOptions.DarkInkLuminanceThreshold)
            .ToList();
        if (underbaseOptions.KnockoutDarkInks && darkInks.Count > 0 && darkInks.Count < contributors.Count)
        {
            artwork = artwork.Minus(Mask.UnionAll(darkInks.Select(c => c.Coverage)));
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "UNDERBASE_DARK_KNOCKOUT",
                $"الأرضية اتشالت من تحت {string.Join(", ", darkInks.Select(c => c.Name))} — الحبر الغامق بيتطبع على الخام مباشرة."));
        }

        double insetMm = underbaseOptions.UnderbaseChokeMm + underbaseOptions.ExtraChokeMm;
        double insetPx = insetMm * source.Dpi / 25.4;
        // ماسك الأرضية اللي بيرجع في النتيجة — بيبقى مع القنوات لآخر الفصل.
        budget.Reserve(pixels, "أرضية: ماسك القناة");

        Mask coverage = underbaseOptions.Style switch
        {
            HalftoneStyle.Solid => Morphology.Erode(artwork, insetPx),
            HalftoneStyle.Halftone => Morphology.ErodeTonal(artwork, insetPx),
            _ => BuildMixedUnderbase(artwork, insetPx, source.Dpi),
        };

        if (coverage.IsEmpty)
        {
            warnings.Add(new SeparationWarning(WarningSeverity.Error, "UNDERBASE_EMPTY",
                $"الأرضية أصغر بـ{insetMm:0.##} مم فاختفت — قلل المقدار."));
            return null;
        }

        return new SeparationChannel
        {
            Name = "Underbase",
            InkColor = Rgb.White,
            Coverage = coverage,
            Kind = ChannelKind.Underbase,
            Style = HalftoneStyle.Solid,
        };
    }

    private static Mask BuildMixedUnderbase(Mask artwork, double insetPx, double dpi)
    {
        var tonal = Morphology.ErodeTonal(artwork, insetPx);
        var core = Morphology.Erode(artwork, insetPx + 1.0 * dpi / 25.4);
        return tonal.Or(core);
    }

    private static void ApplyChoke(List<SeparationChannel> channels, PixelBuffer source, SeparationOptions options, List<SeparationWarning> warnings, MemoryBudget budget)
    {
        if (!options.Choke.Enabled || options.Choke.UnderBlackMm <= 0) return;
        var black = channels.FirstOrDefault(c => c.Kind == ChannelKind.Black);
        if (black is null) return;

        long pixels = (long)source.Width * source.Height;
        // ماسك الأسود الصلب + المقلوب + النتيجة المتمددة، وتحويل المسافة جواهم.
        using var working = budget.Scope(pixels * 4, "تخويش: ماسك الأسود");
        using var morph = budget.Scope(pixels * MorphologyTransientBytesPerPixel, "تخويش: تحويل المسافة");

        double chokePx = options.Choke.UnderBlackMm * source.Dpi / 25.4;
        var blackSolid = ToBinary(black.Coverage);
        var grown = Morphology.Dilate(blackSolid, chokePx);

        // التقليص بيتعمل في مكانه جوه ماسك القناة نفسها: مفيش ماسك جديد لكل قناة
        // (كان ده بيضيف بايت/بكسل × عدد القنوات في ذروة الذاكرة).
        for (int i = 0; i < channels.Count; i++)
        {
            var ch = channels[i];
            if (ch.Kind == ChannelKind.Black) continue;
            ch.Coverage.SubtractInPlace(grown);
        }

        warnings.Add(new SeparationWarning(WarningSeverity.Info, "CHOKE_APPLIED",
            $"تخويش {options.Choke.UnderBlackMm:0.##} مم تحت الأسود على كل القنوات."));
    }

    /// <summary>
    /// القميص فاتح (أبيض/فاتح جدًا) ومفيش أرضية: شبلونة الأبيض مالها شغل — القماش نفسه هو الأبيض.
    /// بتتشال، ولو المشغّل عايز هايلايت أبيض بيطلبها صريح من إعداد KnockoutWhite المقفول.
    /// </summary>
    private static void ApplyWhiteOnWhite(List<SeparationChannel> channels, SeparationOptions options,
        List<SeparationWarning> warnings)
    {
        if (!options.Garment.IsColorSpecified) return;
        if (options.Garment.Color.Luminance < 0.80) return;      // قميص غامق أو متوسط: الأبيض له شغل
        if (options.Underbase.Enabled) return;                    // فيه أرضية: الأبيض جزء من الخطة
        if (options.KnockoutWhite) return;                        // المشغّل قافل الأبيض بنفسه أصلًا

        var whites = channels.Where(c => c.Kind == ChannelKind.White).ToList();
        if (whites.Count == 0) return;
        foreach (var w in whites) channels.Remove(w);
        warnings.Add(new SeparationWarning(WarningSeverity.Info, "WHITE_ON_WHITE_DROPPED",
            "القميص أبيض ومفيش أرضية — شبلونة الأبيض اتشالت لأنها مش هتطبع حاجة. " +
            "لو عايز هايلايت أبيض، شغّل «Knockout White» أو أضف حبر أبيض بالإيد."));
    }

    private static void ApplyKnockoutWhite(List<SeparationChannel> channels, List<SeparationWarning> warnings)
    {
        var whites = channels.Where(c => c.Kind == ChannelKind.White).ToList();
        if (whites.Count == 0) return;
        foreach (var w in whites) channels.Remove(w);
        warnings.Add(new SeparationWarning(WarningSeverity.Info, "KNOCKOUT_WHITE",
            "Knockout White مفتوح — شبلونة الأبيض اتلغت والأرضية هي اللي بتعمل الهاياليت."));
    }

    /// <summary>
    /// Press order used by the shop: underbase → colours (dark → light) → black last.
    /// The software guide's order (black straight after the base) stays available as BlackEarly.
    /// </summary>
    private static void OrderChannels(List<SeparationChannel> channels, SeparationOptions options, List<SeparationWarning> warnings)
    {
        var underbase = channels.FirstOrDefault(c => c.Kind == ChannelKind.Underbase);
        var black = channels.Where(c => c.Kind == ChannelKind.Black)
            .OrderBy(c => c.InkColor.Luminance)
            .FirstOrDefault();
        // Any other dark screen is a colour in its own right: it used to be dropped here.
        var rest = channels.Where(c => c.Kind != ChannelKind.Underbase && !ReferenceEquals(c, black)).ToList();

        var ordered = new List<SeparationChannel>();
        if (underbase is not null) ordered.Add(underbase);
        if (black is not null && options.BlackEarly) ordered.Add(black);

        var specials = rest.Where(c => c.Kind == ChannelKind.Special).ToList();
        var colours = rest.Except(specials).OrderBy(c => c.InkColor.Luminance).ToList();
        ordered.AddRange(colours);
        ordered.AddRange(specials);

        if (black is not null && !options.BlackEarly) ordered.Add(black);

        for (int i = 0; i < ordered.Count; i++) ordered[i].PressOrder = i + 1;

        if (black is not null)
        {
            warnings.Add(options.BlackEarly
                ? new SeparationWarning(WarningSeverity.Info, "BLACK_EARLY",
                    "الأسود بعد الأرضية على طول (ترتيب دليل البرنامج — WOW). ده مش ترتيب الورشة الافتراضي.")
                : new SeparationWarning(WarningSeverity.Info, "BLACK_LAST",
                    "الأسود آخر لون في الترتيب (ترتيب ورشة محمد)."));
        }

        channels.Clear();
        channels.AddRange(ordered);
    }

    private static List<AngleAdjustment> AssignScreens(List<SeparationChannel> channels, SeparationOptions options, List<SeparationWarning> warnings)
    {
        var taken = new List<double>();
        var adjustments = new List<AngleAdjustment>();
        double filmDpi = options.Dpi > 0 ? options.Dpi : 600;
        double meshLinesPerCm = options.MeshLinesPerCm ?? 0;

        // الأسود بياخد ٤٥° الأول دايمًا، وبعده الألوان — وإلا لون غامق ممكن ياخد ٤٥ ويطرد
        // الأسود لزاوية تانية، والزاوية دي هي أهم زاوية في الشغل كله.
        var assignOrder = channels
            .OrderBy(c => c.Kind == ChannelKind.Black ? 0
                : c.Kind is ChannelKind.Underbase or ChannelKind.White ? 2 : 1)
            .ToList();

        foreach (var ch in assignOrder)
        {
            var ht = options.ChannelOverrides.TryGetValue(ch.Name, out var o) ? o : options.Halftone;
            double lpi = ht.Lpi;
            bool screened = ch.Kind != ChannelKind.Underbase && ch.Kind != ChannelKind.White;

            // الشبلونة بتحدد أعلى عدد خطوط ممكن. لو الطلب أعلى منها النقطة مش هتتفتح،
            // فبننزّل الرقم ونقول للمشغّل ليه — بدل ما الشبلونة تطلع فاشلة بعد الحرق.
            if (screened && ht.AutoLpiFromMesh && meshLinesPerCm > 0)
            {
                double safe = MeshScreen.SafeLpi(meshLinesPerCm, ht.MinMeshToLpiRatio);
                if (lpi > safe + 0.01)
                {
                    var mesh = MeshScreen.Nearest(meshLinesPerCm);
                    string meshName = mesh is null ? string.Empty : " (" + mesh + ")";
                    string meshNote = ch.Name + ": " + lpi.ToString("0") + " LPI أعلى من قدرة الشبلونة " +
                                      meshLinesPerCm.ToString("0") + " خط/سم" + meshName + " — نزّلناه لـ" +
                                      safe.ToString("0") + " LPI.";
                    warnings.Add(new SeparationWarning(WarningSeverity.Info, "LPI_FROM_MESH", meshNote));
                    lpi = safe;
                }
            }

            ch.Lpi = lpi;
            ch.Shape = ht.Shape;
            ch.MinDotPercent = Math.Clamp(ht.MinDotPercent, 0, 50);
            ch.MaxDotPercent = Math.Clamp(ht.MaxDotPercent, 50, 100);

            if (!screened)
            {
                ch.Style = HalftoneStyle.Solid;
                ch.AngleDegrees = 0;
                ch.Plan = HalftonePlan.Solid(filmDpi);
                continue;
            }

            if (!ht.AutoStyle) ch.Style = ht.Style;
            double preferred = ht.AngleDegrees ?? AngleAssigner.ForInk(ch.Name, ch.InkColor.Luminance, taken);
            double angle = options.SpreadAngles ? AngleAssigner.Spread(preferred, taken) : preferred;
            if (Math.Abs(angle - preferred) > 0.01)
            {
                adjustments.Add(new AngleAdjustment(ch.Name, preferred, angle));
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "ANGLE_SPREAD",
                    $"{ch.Name}: الزاوية {preferred:0}° ← {angle:0}° عشان تبقى 30° بعيد عن الباقي."));
            }
            ch.AngleDegrees = angle;
            taken.Add(angle);

            ch.Plan = HalftonePlan.Build(filmDpi, ch.Lpi, ch.AngleDegrees, ch.Shape,
                ch.MinDotPercent, ch.MaxDotPercent,
                ht.DotGainPercent, ht.DotStrengthPercent, ht.ResolveCurve(),
                ch.Style != HalftoneStyle.Solid);
        }

        if (meshLinesPerCm > 0)
        {
            double meshPerInch = meshLinesPerCm * 2.54;
            double ratioFloor = options.Halftone.MinMeshToLpiRatio <= 0 ? MeshLpiRatioMinimum : options.Halftone.MinMeshToLpiRatio;
            foreach (var ch in channels.Where(c => c.Style != HalftoneStyle.Solid && c.Kind != ChannelKind.Underbase))
            {
                double ratio = meshPerInch / ch.Lpi;
                if (ratio < ratioFloor)
                {
                    double safeLpi = Math.Floor(meshPerInch / ratioFloor);
                    warnings.Add(new SeparationWarning(WarningSeverity.Warning, "LPI_TOO_HIGH_FOR_MESH",
                        $"{ch.Name}: {ch.Lpi:0} LPI على شبكة {meshLinesPerCm:0} خط/سم (نسبة {ratio:0.0}) — النقطة مش هتتفتح، أقل عدد خطوط آمن {safeLpi:0} LPI."));
                }
            }
        }

        foreach (var moire in MoireAnalyzer.Check(channels
                     .Where(c => c.Style != HalftoneStyle.Solid)
                     .Select(c => (c.Name, c.AngleDegrees))))
        {
            warnings.Add(new SeparationWarning(WarningSeverity.Warning, "ANGLE_MOIRE",
                $"{moire.First} و{moire.Second} فرق زواياهم {moire.Difference:0}° — أقل من 30°."));
        }

        return adjustments;
    }

    /// <summary>
    /// تقرير الهافتون لكل شبلونة قبل الطباعة: الدرجات اللي هتتطبع، والمساحات اللي هتضيع
    /// تحت أقل نقطة أو تقفل فوق أكبر نقطة، وأكبر فرق بين المطلوب والمطبوع.
    /// </summary>
    private static List<HalftoneChannelReport> BuildHalftoneReports(List<SeparationChannel> channels, PixelBuffer source, SeparationOptions options, List<SeparationWarning> warnings)
    {
        long designPixels = (long)source.Width * source.Height;
        var reports = new List<HalftoneChannelReport>();

        foreach (var ch in channels)
        {
            if (ch.Plan is null) continue;
            var report = HalftoneQuality.Analyse(ch.Name, ch.Plan, ch.Coverage, designPixels);
            reports.Add(report);
            if (!ch.Plan.IsHalftone) continue;

            if (report.LostBelowMinShare >= 0.02)
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "DOT_LOSS",
                    $"{ch.Name}: {report.LostBelowMinShare * 100:0.#}% من مساحة الحبر نقطها أصغر من {report.MinDotPercent:0.#}% — مش هتطبع. لو التفاصيل دي مهمة نزّل أقل نقطة."));
            if (report.ClippedAboveMaxShare >= 0.02)
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "DOT_CLIP",
                    $"{ch.Name}: {report.ClippedAboveMaxShare * 100:0.#}% من مساحة الحبر فوق {report.MaxDotPercent:0.#}% — هتتطبع مساحة سادة."));
            if (report.MaxToneErrorPercent > 2)
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "TONE_CURVE",
                    $"{ch.Name}: منحنى الدرجات بيطلع فرق {report.MaxToneErrorPercent:0.#} نقطة عن المطلوب — راجع التعويض."));
        }

        var screened = reports.Where(r => r.Halftone).ToList();
        if (screened.Count > 0)
        {
            var first = screened[0];
            string angles = string.Join(" / ", screened.Select(r => r.Channel + " " + r.AngleDegrees.ToString("0") + "°"));
            string summary = "هافتون " + first.Lpi.ToString("0") + " LPI — زوايا: " + angles +
                             "؛ تعويض انتشار " + first.DotGainPercent.ToString("0") + "٪، قوة النقطة " +
                             first.DotStrengthPercent.ToString("0") + "٪، الدرجات من " +
                             first.CutoffTonePercent.ToString("0.#") + "٪ لـ" + first.SolidTonePercent.ToString("0.#") + "٪.";
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "HALFTONE_PLAN", summary));
        }

        return reports;
    }

    /// <summary>NXT "Color Crunch": merge the closest channels until the job fits the press.</summary>
    private static void CrunchToPress(List<SeparationChannel> channels, SeparationOptions options, List<SeparationWarning> warnings)
    {
        int guard = 0;
        while (channels.Count > options.PressStations && guard++ < 32)
        {
            int bi = -1, bj = -1;
            double best = double.MaxValue;
            for (int i = 0; i < channels.Count; i++)
            {
                for (int j = i + 1; j < channels.Count; j++)
                {
                    if (channels[i].Kind != channels[j].Kind) continue;
                    double d = ColorMath.DeltaE(channels[i].InkColor, channels[j].InkColor);
                    if (d < best) { best = d; bi = i; bj = j; }
                }
            }
            if (bi < 0) break;

            var keep = channels[bi];
            var drop = channels[bj];
            var merged = new SeparationChannel
            {
                Name = keep.Name,
                InkColor = keep.InkColor,
                Coverage = keep.Coverage.Or(drop.Coverage),
                Kind = keep.Kind,
                AngleDegrees = keep.AngleDegrees,
                Lpi = keep.Lpi,
                Shape = keep.Shape,
                Style = keep.Style,
                Visible = keep.Visible,
                MinDotPercent = keep.MinDotPercent,
                MaxDotPercent = keep.MaxDotPercent,
            };
            channels[bi] = merged;
            channels.RemoveAt(bj);
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "COLOR_CRUNCH",
                $"ColorCrunch: {drop.Name} اندمج في {keep.Name} (ΔE {best:0.0})."));
        }
    }

    /// <summary>NXT "Power Merge": fold the chosen channels into a target channel.</summary>
    private static void ApplyMergeRequests(List<SeparationChannel> channels, SeparationOptions options, List<SeparationWarning> warnings)
    {
        foreach (var request in options.MergeRequests)
        {
            var target = channels.FirstOrDefault(c => string.Equals(c.Name, request.Target, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "MERGE_TARGET_MISSING",
                    $"الدمج اليدوي: القناة الهدف «{request.Target}» مش موجودة."));
                continue;
            }

            var coverage = target.Coverage;
            var merged = new List<string>();
            foreach (var sourceName in request.Sources)
            {
                var source = channels.FirstOrDefault(c => string.Equals(c.Name, sourceName, StringComparison.OrdinalIgnoreCase));
                if (source is null || ReferenceEquals(source, target)) continue;
                coverage = coverage.Or(source.Coverage);
                channels.Remove(source);
                merged.Add(source.Name);
            }

            if (merged.Count == 0) continue;
            var index = channels.IndexOf(target);
            channels[index] = new SeparationChannel
            {
                Name = target.Name,
                InkColor = target.InkColor,
                Coverage = coverage,
                Kind = target.Kind,
                AngleDegrees = target.AngleDegrees,
                Lpi = target.Lpi,
                Shape = target.Shape,
                Style = target.Style,
                Visible = target.Visible,
                MinDotPercent = target.MinDotPercent,
                MaxDotPercent = target.MaxDotPercent,
            };
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "POWER_MERGE",
                $"دمج يدوي: {string.Join(" + ", merged)} ← {target.Name}."));
        }
    }

    private static bool IsBlackGarment(Rgb color) => color.Luminance < 0.04;

    /// <summary>What prints: every pixel the background removal left opaque.</summary>
    private static Mask Silhouette(PixelBuffer source)
    {
        var mask = new Mask(source.Width, source.Height);
        for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
                if (source.GetAlpha(x, y) >= 128) mask.Data[y * source.Width + x] = 255;
        return mask;
    }

    /// <summary>Mesh lines per screen line: below about 3.5 the dots cannot open on the mesh.</summary>
    public const double MeshLpiRatioMinimum = 3.5;

    private static Mask ToBinary(Mask mask)
    {
        var result = new Mask(mask.Width, mask.Height);
        for (int i = 0; i < mask.Data.Length; i++) result.Data[i] = mask.Data[i] > 127 ? (byte)255 : (byte)0;
        return result;
    }

    private static string UniqueName(string baseName, HashSet<string> used)
    {
        if (used.Add(baseName)) return baseName;
        for (int i = 2; ; i++)
        {
            string candidate = $"{baseName} {i}";
            if (used.Add(candidate)) return candidate;
        }
    }
}
