using Allam.Separation.Core;
using Allam.Separation.Masks;
using Allam.Separation.Separation;
using Allam.Separation.Trace;

namespace Allam.Separation.Quality;

/// <summary>تنضيف اختياري على ماسكات القنوات بعد الفصل (بيتطبق في إعادة المحاولة بس).</summary>
[Flags]
public enum ChannelCleanup
{
    None = 0,
    /// <summary>يشيل المكوّنات الأصغر من ٠٫٥ مم² — الغبار اللي بيتطبع على الشبلونة.</summary>
    Despeckle = 1,
    /// <summary>يقفل الفتحات اللي بعرض أقل من ٠٫٠٨ مم — الشكل المقطّع يرجع متصل.</summary>
    CloseGaps = 2,
}

/// <summary>
/// تنضيف ماسكات القنوات في مكانه. مش بيلمس المحرك ولا عدّاد الألوان: بيشتغل على النتيجة
/// بعد ما تطلع، عشان المحاولة البديلة تبقى تغيير في الإعدادات مش نسخة تانية من المنطق.
/// </summary>
public static class ChannelCleaner
{
    public static void Apply(SeparationResult result, ChannelCleanup cleanup, double dpi)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (cleanup == ChannelCleanup.None) return;

        // البكسل الواحد المعزول والتنين المتلاصقين بس — مش أي شكل صغير.
        // على ٦٧ DPI النقطة اللي مساحتها ٠٫٥ مم² هي ٣ بكسل، يعني التفصيلة الحقيقية
        // والغبار نفس الحجم — فالتنضيف بيقف عند الغبار الواضح بدل ما ياكل التصميم.
        double speckPx = Math.Max(1.5, Math.Min(4.0, 0.05 * Math.Pow(dpi / 25.4, 2)));
        double gapPx = 0.08 * dpi / 25.4;

        foreach (var channel in result.Channels)
        {
            if (cleanup.HasFlag(ChannelCleanup.CloseGaps) && gapPx >= 0.75)
            {
                var closed = Morphology.Close(channel.Coverage, gapPx);
                Buffer.BlockCopy(closed.Data, 0, channel.Coverage.Data, 0, closed.Data.Length);
            }

            if (cleanup.HasFlag(ChannelCleanup.Despeckle))
                ContourTracer.RemoveSmallComponents(channel.Coverage, speckPx);
        }
    }
}

/// <summary>
/// حلقة التقييم الذاتي: بتحسب درجة الفصل، ولو أقل من الهدف بتعيد المحاولة بإعدادات أقوى
/// (دمج أقوى، تسميك، تنضيف) وتختار أحسن محاولة. الحد الأقصى ٣ محاولات — السرعة جزء من الجودة.
/// </summary>
public static class SelfTuningLoop
{
    public const string DefaultSettingsLabel = "الإعدادات اللي إنت حطّتها";

    /// <summary>
    /// بيشغّل المحاولة الأولى بإعدادات المستخدم، وبعدين بيجرّب بدائل لحد ما الدرجة توصل
    /// للهدف أو المحاولات تخلص. بيرجّع أحسن نتيجة، و<b>بيعدّل</b> <paramref name="options"/>
    /// على الإعدادات اللي كسبت عشان النتيجة تعكس اللي اتنفذ فعلًا.
    /// </summary>
    public static SeparationResult Run(
        PixelBuffer source,
        SeparationOptions options,
        ImageDiagnostics diagnostics,
        Func<SeparationOptions, SeparationResult> attempt)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(attempt);

        var settings = options.Quality;
        int maxAttempts = Math.Clamp(settings.MaxAttempts, 1, 3);
        var trace = new List<string>();

        var best = attempt(options);
        double bestScore = best.Quality?.OverallScore ?? 0;
        double firstScore = bestScore;
        var applied = DefaultSettingsLabel;
        trace.Add($"المحاولة ١ ({DefaultSettingsLabel}): {bestScore:0}");

        var ink = options.Ink;
        var original = (ink.MinInkShare, ink.SolidToleranceDeltaE, ink.MergeStrength);
        var winner = original;

        for (int attemptIndex = 1; attemptIndex < maxAttempts && bestScore < settings.TargetScore; attemptIndex++)
        {
            // لو العيب مش من النوع اللي إعادة المحاولة بتصلحه، مفيش فايدة من الوقت الزيادة.
            if (best.Quality is { HasFixableDefect: false }) break;

            string label;
            ChannelCleanup cleanup;
            if (attemptIndex == 1)
            {
                ink.MinInkShare = Math.Min(0.02, Math.Max(original.MinInkShare, original.MinInkShare * 1.5));
                ink.SolidToleranceDeltaE = Math.Min(12, original.SolidToleranceDeltaE + 2);
                label = "تنضيف: دمج أقوى للنقط الصغيرة";
                cleanup = ChannelCleanup.Despeckle;
            }
            else
            {
                // المحاولة التالتة للحالة اللي فاضلة: الشكل متقطّع (مكوّنات كتير وأكبرهم صغير).
                // لو المشكلة مش كده، مش هنحرق وقت على محاولة مش هتفيد.
                var worst = best.Quality?.Worst;
                bool fragmented = worst is not null && worst.ComponentCount > 40 && worst.LargestComponentShare < 30;
                if (!fragmented) break;

                ink.MinInkShare = Math.Min(0.02, Math.Max(original.MinInkShare * 2, 0.012));
                ink.SolidToleranceDeltaE = Math.Min(14, original.SolidToleranceDeltaE + 3);
                ink.MergeStrength = 1.0;
                label = "تسميك: دمج أقوى + تقفيل الفتحات";
                cleanup = ChannelCleanup.Despeckle | ChannelCleanup.CloseGaps;
            }

            var candidate = attempt(options);
            // التقييم على الصورة اللي الفصل اتنفذ عليها فعلًا (بعد إزالة الخلفية).
            var scoring = candidate.AnalyzedSource ?? source;
            ChannelCleaner.Apply(candidate, cleanup, scoring.Dpi);
            var report = SeparationQualityReport.Compute(candidate, scoring, settings.TargetScore,
                attemptIndex + 1, label, trace);
            candidate.Quality = report;

            trace.Add($"المحاولة {attemptIndex + 1} ({label}): {report.OverallScore:0}");

            if (report.OverallScore > bestScore + 0.5)
            {
                best = candidate;
                bestScore = report.OverallScore;
                applied = label;
                winner = (ink.MinInkShare, ink.SolidToleranceDeltaE, ink.MergeStrength);
            }
            else if (attemptIndex == 1)
            {
                // المحاولة التانية ما فرقتش — مش هنحرق محاولة تالتة على نفس السبب.
                break;
            }
        }

        // الإعدادات اللي في النتيجة لازم تكون اللي كسبت فعلًا.
        ink.MinInkShare = winner.MinInkShare;
        ink.SolidToleranceDeltaE = winner.SolidToleranceDeltaE;
        ink.MergeStrength = winner.MergeStrength;

        int attemptsRun = trace.Count;
        var final = SeparationQualityReport.Compute(best, best.AnalyzedSource ?? source, settings.TargetScore,
            attemptsRun, applied, trace);
        best.Quality = final;

        var warnings = best.Warnings.ToList();
        if (attemptsRun > 1)
        {
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "SELF_TUNED",
                $"المحرك جرّب {attemptsRun} إعدادات واختار «{applied}» — الدرجة {firstScore:0} ← {final.OverallScore:0}/100."));
        }

        if (!final.MeetsTarget)
        {
            var worst = final.Worst;
            warnings.Add(new SeparationWarning(WarningSeverity.Warning, "QUALITY_LOW",
                $"جودة الفصل {final.OverallScore:0}/100 — أقل من الهدف {settings.TargetScore:0}. " +
                (worst is null ? "" : $"أضعف شبلونة: {worst.Name} ({worst.Score:0}/100). ") +
                "راجع الإعدادات أو هات ملف أنضف."));
        }

        foreach (var finding in final.Findings.Take(4))
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "QUALITY_FINDING", finding));

        best.Warnings = warnings;
        return best;
    }
}
