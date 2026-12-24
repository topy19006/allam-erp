using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Masks;

namespace Allam.Separation.Separation;

/// <summary>
/// Turns a design into press channels through the ink plan: the inks the design really needs, and
/// the coverage of each one on every pixel. Kept out of <see cref="SeparationEngine"/> so the
/// engine file stays a pipeline and the ink rules stay in one place.
/// </summary>
public static class InkChannelBuilder
{
    /// <summary>Channels in press-independent order (the engine orders the press afterwards).</summary>
    public static List<SeparationChannel> Build(PixelBuffer source, SeparationOptions options, List<SeparationWarning> warnings, MemoryBudget budget)
    {

        int target = Math.Clamp(options.TargetChannelCount, 1, Math.Max(1, options.MaxChannels));
        var inkOptions = options.Ink.Clone();
        inkOptions.MaxInkCount = Math.Min(inkOptions.MaxInkCount <= 0 ? target : inkOptions.MaxInkCount, target);
        inkOptions.Garment ??= options.Garment.Color;

        // ماسك لكل حبر (بايت/بكسل) — بنحجزهم قبل ما يتعملوا عشان ميزانية الذاكرة توقف بدري.
        long pixels = (long)source.Width * source.Height;
        budget.Reserve(pixels * Math.Clamp(options.TargetChannelCount, 1, Math.Max(1, options.MaxChannels)), "ماسكات الأحبار");
        var plan = InkQuantizer.Plan(source, inkOptions);
        budget.Check("خطة الأحبار");
        if (plan.Inks.Count == 0) return new List<SeparationChannel>();

        foreach (var merge in plan.Merges)
        {
            if (merge.Reason == InkMergeRecord.DuplicateReason)
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "INK_DUPLICATE",
                    $"لونين فرقهم ΔE {merge.DeltaE:0.0} — اتجمعوا في حبر واحد ({merge.Into})."));
            else if (merge.Reason == InkMergeRecord.MixReason)
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "INK_AS_MIX",
                    $"{merge.Dropped} بيتطبع كخليط بين حبرين — مش شبلونة لوحده."));
            else
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "INK_MERGED",
                    $"{merge.Dropped} كان {merge.Share:0.00}% من التصميم — اندمج في {merge.Into} (ΔE {merge.DeltaE:0.0})."));
        }

        if (plan.CandidateCount > plan.Inks.Count)
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "INK_COUNT",
                $"{plan.CandidateCount} لون في الملف ← {plan.Inks.Count} أحبار."));
        if (plan.TonalPercent > 0.5)
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "TONAL_INKS",
                $"{plan.TonalPercent:0.#}% من المساحات المطبوعة تدرّج — بتطلع نقط هافتون على نفس الشبلونة، مش شبلونة زيادة."));

        var channels = new List<SeparationChannel>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long designPixels = (long)source.Width * source.Height;

        for (int i = 0; i < plan.Inks.Count; i++)
        {
            var color = plan.Inks[i];
            var mask = plan.Coverage[i];
            if (mask.IsEmpty) continue;

            // تنضيف القناة: نقفل الفتحات الأصغر من ٠٫١٥ مم ونرفّع أنحف خط لـ٠٫٣ مم،
            // كل قناة على نسختها. الأرقام ٠/٢٥٥ بس للشكل؛ التغطية بتفضل ٨ بت.
            mask = CleanCoverage(mask, options, source.Dpi, out _);

            long solid = 0, tonal = 0;
            foreach (var v in mask.Data)
            {
                if (v == 0) continue;
                if (v == 255) solid++; else tonal++;
            }
            var style = tonal * 100.0 / Math.Max(1, solid + tonal) < 0.5
                ? HalftoneStyle.Solid
                : solid * 100.0 / Math.Max(1, solid + tonal) < 0.5 ? HalftoneStyle.Halftone : HalftoneStyle.Mixed;

            channels.Add(new SeparationChannel
            {
                Name = UniqueName(ColorMath.NameOf(color), usedNames),
                InkColor = color,
                Coverage = mask,
                Kind = color.Luminance > 0.9 ? ChannelKind.White : ChannelKind.Color,
                Style = style,
            });
        }

        // One screen is "the black": the neutral dark ink. A dark red stays a colour, and it is
        // never dropped from the press order.
        var blackCandidate = channels
            .Where(c => c.Kind == ChannelKind.Color && c.InkColor.Luminance < 0.12)
            .OrderBy(c => Chroma(c.InkColor))
            .ThenByDescending(c => c.InkedPixels)
            .FirstOrDefault();
        if (blackCandidate is not null && Chroma(blackCandidate.InkColor) <= 0.12)
            blackCandidate.Kind = ChannelKind.Black;

        if (options.GenerateBlack && !IsBlackGarment(options.Garment.Color))
            SeparationEngine.AddGeneratedBlack(source, channels, options, warnings, budget);

        // كل قناة تمتلك البافر بتاعها: مفيش مصفوفة واحدة مشتركة بين قناتين.
        return EnsureOwnBuffers(channels);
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

    /// <summary>How much hue a colour carries, 0 = neutral grey.</summary>
    private static double Chroma(Rgb color)
    {
        int max = Math.Max(color.R, Math.Max(color.G, color.B));
        int min = Math.Min(color.R, Math.Min(color.G, color.B));
        return (max - min) / 255.0;
    }

    private static bool IsBlackGarment(Rgb color) => color.Luminance < 0.04;

    /// <summary>
    /// تنضيف ماسك قناة: closing بالـreconstruction (بيسدّ الفتحات الأصغر من
    /// <see cref="SeparationOptions.CloseGapMm"/> ومايغيّرش الحد الخارجي)، وبعدها حد أدنى
    /// لعرض الخط. الشكل بيتقرر ثنائي، لكن <b>التغطية بتفضل ٨ بت</b>: البكسلات الأصلية
    /// بتحتفظ بقيمتها، والبكسلات اللي التنضيف ضافها بتاخد تغطية أقرب بكسل مطبوع.
    /// </summary>
    internal static Mask CleanCoverage(Mask mask, SeparationOptions options, double dpi, out bool changed)
    {
        changed = false;
        if (dpi <= 0) return mask;

        double pxPerMm = dpi / 25.4;
        double gapPx = options.CloseGapsByReconstruction ? Math.Max(0, options.CloseGapMm) * pxPerMm : 0;
        double minStrokeMm = Math.Max(0, options.MinStrokeMm);
        if (gapPx <= 0 && minStrokeMm <= 0) return mask;

        var shape = gapPx > 0 ? Reconstruction.CloseByReconstruction(mask, gapPx) : mask.Clone();
        if (minStrokeMm > 0) shape = Reconstruction.EnforceMinimumStroke(shape, minStrokeMm, dpi);

        var result = new Mask(mask.Width, mask.Height);
        var queue = new Queue<int>();

        for (int i = 0; i < mask.Data.Length; i++)
        {
            if (mask.Data[i] == 0 || shape.Data[i] == 0) continue;
            result.Data[i] = mask.Data[i];
            queue.Enqueue(i);
        }

        // انتشار القيمة من البكسلات الأصلية جوه الشكل المنضّف (بدل ٢٥٥ ثابتة).
        int w = mask.Width, h = mask.Height;
        while (queue.Count > 0)
        {
            int p = queue.Dequeue();
            int x = p % w, y = p / w;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    int q = ny * w + nx;
                    if (result.Data[q] != 0 || shape.Data[q] == 0) continue;
                    result.Data[q] = result.Data[p];
                    queue.Enqueue(q);
                }
        }

        for (int i = 0; i < result.Data.Length; i++)
        {
            if (result.Data[i] == mask.Data[i]) continue;
            changed = true;
            break;
        }
        return result;
    }

    /// <summary>لو قناتين بيشاركوا نفس مصفوفة التغطية، نفصلهم بنسخة مستقلة.</summary>
    internal static List<SeparationChannel> EnsureOwnBuffers(List<SeparationChannel> channels)
    {
        var seen = new HashSet<byte[]>(ReferenceEqualityComparer.Instance);
        var result = new List<SeparationChannel>(channels.Count);
        foreach (var c in channels)
        {
            if (seen.Add(c.Coverage.Data))
            {
                result.Add(c);
                continue;
            }
            var copy = c.Clone();
            copy.MinDotPercent = c.MinDotPercent;
            copy.MaxDotPercent = c.MaxDotPercent;
            seen.Add(copy.Coverage.Data);
            result.Add(copy);
        }
        return result;
    }
}
