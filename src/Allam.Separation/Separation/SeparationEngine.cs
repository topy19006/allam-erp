using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Cost;
using Allam.Separation.Halftone;
using Allam.Separation.Layout;
using Allam.Separation.Masks;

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

    public SeparationResult Separate(PixelBuffer source, SeparationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        options ??= new SeparationOptions();

        long pixels = (long)source.Width * source.Height;
        var budget = MemoryBudget.ForMegabytes(options.MemoryBudgetMb);
        // الصورة المصدر بتفضل في الذاكرة طول الفصل — بتتحسب من أول لحظة.
        budget.Reserve(pixels * 4, "الصورة المصدر");

        var warnings = new List<SeparationWarning>();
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

        return Finish(source, options, channels, warnings, preflight);
    }

    /// <summary>
    /// يكمّل الفصل من قنوات جاهزة (مسار الفيكتور بيبني القنوات بنفسه): الأرضية، التخويش،
    /// ترتيب البرس، الزوايا، هندسة الفيلم، وحساب الحبر. نفس منطق <see cref="Separate"/> بالحرف.
    /// </summary>
    public SeparationResult Finish(
        PixelBuffer source,
        SeparationOptions options,
        IReadOnlyList<SeparationChannel> inputChannels,
        List<SeparationWarning>? warnings = null,
        PreflightReport? preflight = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(inputChannels);
        warnings ??= new List<SeparationWarning>();
        preflight ??= Preflight.Analyze(source, options, warnings);

        var channels = inputChannels.Where(c => c is not null).ToList();
        if (channels.Count == 0)
            throw new InvalidOperationException("مفيش أي قناة تتطبع — مفيش أفلام تتطلع.");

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

        var underbase = BuildUnderbase(channels, source, options, warnings, budget);
        if (underbase is not null) channels.Insert(0, underbase);
        budget.Check("الأرضية");

        ApplyChoke(channels, source, options, warnings, budget);
        if (options.KnockoutWhite) ApplyKnockoutWhite(channels, warnings);
        budget.Check("التخويش");

        OrderChannels(channels, options, warnings);
        var adjustments = AssignScreens(channels, options, warnings);

        double designWmm = source.WidthMm * (options.Film.Scale <= 0 ? 1 : options.Film.Scale);
        double designHmm = source.HeightMm * (options.Film.Scale <= 0 ? 1 : options.Film.Scale);
        var layout = FilmLayout.Create(designWmm, designHmm, options, warnings);
        var ink = InkEstimate.Compute(channels, designWmm, designHmm, options.GramsPerCm2AtSolid);
        budget.Sample();

        return new SeparationResult
        {
            Channels = channels,
            Layout = layout,
            Options = options,
            Preflight = preflight,
            Warnings = warnings,
            Ink = ink,
            AngleAdjustments = adjustments,
            DesignWidthPx = source.Width,
            DesignHeightPx = source.Height,
            Dpi = source.Dpi,
            Memory = new MemoryBudgetUsage(budget.LimitBytes, budget.PeakBytes, budget.MeasuredPeakBytes),
        };
    }

    private static List<SeparationChannel> BuildChannels(PixelBuffer source, SeparationOptions options, List<SeparationWarning> warnings, MemoryBudget budget)
    {
        if (options.Mode == SeparationMode.Grayscale)
            return BuildGrayscaleChannels(source, options, budget);

        int target = Math.Clamp(options.TargetChannelCount, 1, Math.Max(1, options.MaxChannels));
        long pixels = (long)source.Width * source.Height;
        // الـQuantize بيبني فهرس int لكل بكسل (٤ بايت/بكسل) — بنحجزه قبل ما يتعمل.
        budget.Reserve(pixels * 4, "فهرس ألوان التصميم");
        var quantized = ColorQuantizer.Quantize(source, Math.Min(options.MaxChannels, target), 8, Math.Clamp(options.MinChannelPixelShare, 0, 0.2));
        if (quantized.Palette.Count == 0) return new List<SeparationChannel>();

        var buckets = new List<ColorBucket>();
        for (int i = 0; i < quantized.Palette.Count; i++)
            if (quantized.Counts[i] > 0) buckets.Add(new ColorBucket(quantized.Palette[i], quantized.Counts[i]));

        long totalPixels = buckets.Sum(b => b.PixelCount);
        double minShare = Math.Clamp(options.MinChannelPixelShare, 0, 0.2);
        var kept = buckets.Where(b => b.PixelCount >= totalPixels * minShare).ToList();
        if (kept.Count > 0) buckets = kept;

        var merged = ChannelMerger.MergeToTarget(buckets, target, out var merges);
        foreach (var m in merges)
        {
            if (m.DeltaE < options.MergeDeltaEMin)
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "MERGE_CLOSE",
                    $"دمج {m.MergedInto.ToHex()} مع {m.Merged.ToHex()} فرقهم ΔE {m.DeltaE:0.0} — أقل من {options.MergeDeltaEMin:0}."));
        }

        var palette = merged.Select(m => m.Color).ToList();
        // خريطة لون بايت واحد/بكسل بدل int[] تاني بحجم الصورة (٤ بايت/بكسل).
        // نفس حساب BuildIndex بالظبط (DeltaE2000) فالنتيجة ما بتتغيرش.
        byte[]? indexMap = palette.Count is > 0 and < 255
            ? ColorQuantizer.BuildIndexMap(source, palette, 8, deltaE2000: true)
            : null;
        budget.Reserve(indexMap is not null ? pixels : pixels * 4,
            indexMap is not null ? "خريطة ألوان التصميم" : "فهرس ألوان التصميم (٢)");
        var index = indexMap is null ? ColorQuantizer.BuildIndex(source, palette) : null;
        var channels = new List<SeparationChannel>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < palette.Count; i++)
        {
            budget.Reserve(pixels, $"ماسك القناة {i + 1}");
            Mask mask;
            if (indexMap is not null)
            {
                mask = new Mask(source.Width, source.Height);
                ColorQuantizer.FillMaskFromIndexMap(indexMap, i, mask);
            }
            else
            {
                mask = ColorQuantizer.MaskFor(index!, i);
            }
            if (mask.IsEmpty) continue;
            string name = UniqueName(ColorMath.NameOf(palette[i]), usedNames);
            channels.Add(new SeparationChannel
            {
                Name = name,
                InkColor = palette[i],
                Coverage = mask,
                Kind = palette[i].Luminance > 0.9 ? ChannelKind.White
                    : palette[i].Luminance < 0.12 ? ChannelKind.Black
                    : ChannelKind.Color,
            });
        }

        if (options.GenerateBlack && !IsBlackGarment(options.Garment.Color))
            AddGeneratedBlack(source, channels, options, warnings, budget);

        return channels;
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

    private static void AddGeneratedBlack(PixelBuffer source, List<SeparationChannel> channels, SeparationOptions options, List<SeparationWarning> warnings, MemoryBudget budget)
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

    private static SeparationChannel? BuildUnderbase(List<SeparationChannel> channels, PixelBuffer source, SeparationOptions options, List<SeparationWarning> warnings, MemoryBudget budget)
    {
        var underbaseOptions = options.Underbase;
        if (!underbaseOptions.Enabled) return null;
        bool garmentIsDark = options.Garment.Color.Luminance < 0.6;
        if (options.Garment.AutoUnderbase && !garmentIsDark) return null;

        var contributors = channels.Where(c => !underbaseOptions.ExcludedChannels.Contains(c.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        if (contributors.Count == 0) return null;

        long pixels = (long)source.Width * source.Height;
        // مساحة الحبر + مساحة الحبر الغامق + مساحة النتيجة = ٣ ماسكات شغّالة مع بعض،
        // وفوقهم تحويل المسافة (double ٨ + float ٤ بايت/بكسل) في كل نداء تقليص.
        using var working = budget.Scope(pixels * 4, "أرضية: مساحات الحبر");
        using var morph = budget.Scope(pixels * MorphologyTransientBytesPerPixel, "أرضية: تحويل المسافة");

        var artwork = Mask.UnionAll(contributors.Select(c => c.Coverage));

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

        // التضييق اللي المستخدم حدده (UnderbaseChokeMm) — والاسم القديم AmountMm لسه بيشتغل لو اتكتب صريح.
        double insetMm = options.ResolveUnderbaseChokeMm() + underbaseOptions.ExtraChokeMm;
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
                $"الأرضية أصغر بـ{insetMm:0.##} مم فاختفت — قلّل التضييق (UnderbaseChokeMm)."));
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
        var black = channels.FirstOrDefault(c => c.Kind == ChannelKind.Black);
        var rest = channels.Where(c => c.Kind != ChannelKind.Underbase && c.Kind != ChannelKind.Black).ToList();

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
        foreach (var ch in channels)
        {
            var ht = options.ChannelOverrides.TryGetValue(ch.Name, out var o) ? o : options.Halftone;
            ch.Lpi = ht.Lpi;
            ch.Shape = ht.Shape;
            ch.MinDotPercent = Math.Clamp(ht.MinDotPercent, 0, 50);
            ch.MaxDotPercent = Math.Clamp(ht.MaxDotPercent, 50, 100);

            if (ch.Kind == ChannelKind.Underbase || ch.Kind == ChannelKind.White)
            {
                ch.Style = HalftoneStyle.Solid;
                ch.AngleDegrees = 0;
                continue;
            }

            ch.Style = ht.Style;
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
        }

        if (options.MeshLinesPerCm is > 0)
        {
            double meshPerInch = options.MeshLinesPerCm.Value * 2.54;
            foreach (var ch in channels.Where(c => c.Style != HalftoneStyle.Solid && c.Kind != ChannelKind.Underbase))
            {
                double ratio = meshPerInch / ch.Lpi;
                if (ratio < MeshLpiRatioMinimum)
                {
                    double safeLpi = Math.Floor(meshPerInch / MeshLpiRatioMinimum);
                    warnings.Add(new SeparationWarning(WarningSeverity.Warning, "LPI_TOO_HIGH_FOR_MESH",
                        $"{ch.Name}: {ch.Lpi:0} LPI على شبكة {options.MeshLinesPerCm.Value:0} خط/سم (نسبة {ratio:0.0}) — النقطة مش هتتفتح، أقل عدد خطوط آمن {safeLpi:0} LPI."));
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
