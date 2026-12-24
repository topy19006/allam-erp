using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Quality;

/// <summary>
/// تنضيف قنوات الفصل قبل ما تتحول لشبلونات:
/// <list type="bullet">
/// <item>لونين قريبين (ΔE صغير) شبلونة واحدة — لونين مش بيتفرقوا بالعين على القماش.</item>
/// <item>قناة مساحتها أصغر من نص في المية شبلونة فاضية — بتندمج في أقرب قناة.</item>
/// </list>
/// الدمج مش أعمى: قناة الأبيض على قماش غامق هي الشبلونة الأساسية، والدمج الغلط أسوأ من
/// شبلونة زيادة — فلو القماش مش معروف، أو الدمج هيغيّر لون كبير، بنسيبه ونحذّر.
/// </summary>
public static class ChannelPruner
{
    /// <summary>أبعد مسافة لون نقبل عندها دمج تلقائي في مسار القنوات الصغيرة.</summary>
    public const double MaxMergeDeltaE = 5;

    /// <summary>فوق كده لونين مختلفين خلاص. بين الاتنين: تحذير بس والقرار للمستخدم.</summary>
    public const double NearDuplicateWarnDeltaE = 10;

    /// <summary>لون القماش ده غامق: الأبيض شبلونة أساسية ومش بيتدمج.</summary>
    private const double DarkGarmentLuminance = 0.6;

    /// <summary>
    /// لونين فرقهم أقل من <paramref name="maxDeltaE"/> مش بيتفرقوا بالعين على القماش — يعني
    /// شبلونتين لحاجة واحدة. بيتم دمج الأصغر في الأكبر، مع حمايتين: الأبيض ما بيتدمجش على قماش
    /// غامق أو مجهول (هو شبلونة الهاياليت)، ولو الدمج هيكبّر القناة الباقية أكتر من
    /// <paramref name="maxGrowthPercent"/> بنحذّر وماندمجش. الأرضية مش داخلة: دي نوعها مختلف، مش لون.
    /// </summary>
    public static int MergeNearDuplicates(
        List<SeparationChannel> channels,
        long designPixels,
        double maxDeltaE,
        double maxGrowthPercent,
        Rgb? garment = null,
        List<SeparationWarning>? warnings = null)
    {
        if (channels.Count <= 1 || designPixels <= 0 || maxDeltaE <= 0) return 0;

        int merged = 0;
        var skipped = new HashSet<SeparationChannel>();
        bool progress = true;
        while (progress)
        {
            progress = false;
            SeparationChannel? bestA = null, bestB = null;
            double bestDeltaE = double.MaxValue;

            var candidates = channels
                .Where(c => !skipped.Contains(c))
                .Where(c => c.Kind is ChannelKind.Color or ChannelKind.White or ChannelKind.Black)
                .ToList();
            for (int i = 0; i < candidates.Count; i++)
                for (int j = i + 1; j < candidates.Count; j++)
                {
                    double deltaE = ColorMath.DeltaE(candidates[i].InkColor, candidates[j].InkColor);
                    if (deltaE > NearDuplicateWarnDeltaE || deltaE >= bestDeltaE) continue;
                    bestDeltaE = deltaE;
                    bestA = candidates[i];
                    bestB = candidates[j];
                }

            if (bestA is null || bestB is null) break;

            var target = bestA.InkedPixels >= bestB.InkedPixels ? bestA : bestB;
            var thin = ReferenceEquals(target, bestA) ? bestB : bestA;
            double targetArea = target.InkedPixels;
            double thinArea = thin.InkedPixels;
            double growthPercent = targetArea <= 0 ? 100 : thinArea * 100.0 / targetArea;
            double thinShare = thinArea * 100.0 / designPixels;

            if (thin.Kind == ChannelKind.White && (garment is null || garment.Value.Luminance < DarkGarmentLuminance))
            {
                skipped.Add(thin);
                progress = true;
                warnings?.Add(new SeparationWarning(WarningSeverity.Info, "CHANNEL_KEPT",
                    garment is null
                        ? $"«{thin.Name}» لونها قريب من «{target.Name}» (ΔE {bestDeltaE:0.#}) بس القماش غير محدد — سيبتها زي ما هي."
                        : $"«{thin.Name}» لونها قريب من «{target.Name}» (ΔE {bestDeltaE:0.#}) بس القماش غامق — الأبيض شبلونة الهاياليت، مش هتندمج."));
                continue;
            }

            // النطاق اللي بين الاتنين: لونين قريبين بس باينين — القرار للمستخدم مش للمحرك.
            if (bestDeltaE > maxDeltaE && bestDeltaE <= NearDuplicateWarnDeltaE)
            {
                skipped.Add(thin);
                progress = true;
                warnings?.Add(new SeparationWarning(WarningSeverity.Warning, "CHANNEL_NEAR_DUPLICATE",
                    $"«{thin.Name}» ({thinShare:0.##}٪) لونها قريب من «{target.Name}» (ΔE {bestDeltaE:0.#}) — " +
                    "لو مش مقصود، تقدر تدمجهم وتوفّر شبلونة."));
                continue;
            }

            if (growthPercent > maxGrowthPercent)
            {
                skipped.Add(thin);
                progress = true;
                warnings?.Add(new SeparationWarning(WarningSeverity.Warning, "CHANNEL_MERGE_BLOCKED",
                    $"«{thin.Name}» ({thinShare:0.##}٪) لونها قريب من «{target.Name}» (ΔE {bestDeltaE:0.#}) بس دمجها هيكبّر " +
                    $"«{target.Name}» {growthPercent:0}٪ — أكتر من {maxGrowthPercent:0}٪. سيبتهم شبلونتين، راجعهم."));
                continue;
            }

            var mergedMask = target.Coverage.Or(thin.Coverage);
            Buffer.BlockCopy(mergedMask.Data, 0, target.Coverage.Data, 0, mergedMask.Data.Length);
            // لو الأسود اندمج، القناة الباقية تفضل «أسود» عشان ترتيب البرس.
            if (thin.Kind == ChannelKind.Black || target.Kind == ChannelKind.Black)
                target.Kind = ChannelKind.Black;

            channels.Remove(thin);
            merged++;
            progress = true;

            warnings?.Add(new SeparationWarning(WarningSeverity.Warning, "CHANNEL_MERGED",
                $"«{thin.Name}» ({thinShare:0.##}٪) لونها قريب من «{target.Name}» (ΔE {bestDeltaE:0.#}) — اتدمجت. " +
                "لونين مش بيتفرقوا بالعين على القماش، فشبلونة واحدة تكفي."));
        }

        return merged;
    }

    /// <summary>بيرجّع عدد القنوات اللي اتدفنت.</summary>
    public static int Prune(
        List<SeparationChannel> channels,
        long designPixels,
        double minSharePercent,
        Rgb? garment = null,
        List<SeparationWarning>? warnings = null)
    {
        if (channels.Count <= 1 || designPixels <= 0 || minSharePercent <= 0) return 0;

        // القنوات اللي اتقرر نسيبها زي ما هي — عشان ما نلفّش عليها تاني.
        var kept = new HashSet<SeparationChannel>();
        int pruned = 0;
        bool progress = true;
        while (progress)
        {
            progress = false;
            var thin = channels
                .Where(c => !kept.Contains(c))
                .Where(c => c.Kind is ChannelKind.Color or ChannelKind.White)
                .Where(c => c.InkedPixels * 100.0 / designPixels < minSharePercent)
                .OrderBy(c => c.InkedPixels)
                .FirstOrDefault();
            if (thin is null) break;

            double share = thin.InkedPixels * 100.0 / designPixels;

            // الأبيض على قماش غامق (أو قماش مش معروف) هو الشبلونة الأساسية — مش بيتدمج.
            if (thin.Kind == ChannelKind.White && (garment is null || garment.Value.Luminance < DarkGarmentLuminance))
            {
                kept.Add(thin);
                progress = true; // اتقرر نسيبها — نكمّل على اللي بعدها
                warnings?.Add(new SeparationWarning(WarningSeverity.Info, "CHANNEL_KEPT",
                    garment is null
                        ? $"«{thin.Name}» {share:0.##}٪ بس، ولون القماش غير محدد — سيبتها زي ما هي. حدّد لون القماش عشان المحرك يقرر."
                        : $"«{thin.Name}» {share:0.##}٪ بس، والقماش غامق — الأبيض هو شبلونة الهاياليت، مش هتندمج."));
                continue;
            }

            // الهدف: أقرب قناة باللون، وأولوية للقنوات اللي مساحتها معتبرة.
            var target = channels
                .Where(c => !ReferenceEquals(c, thin) && !kept.Contains(c))
                .Where(c => c.Kind is ChannelKind.Color or ChannelKind.White or ChannelKind.Black)
                .OrderBy(c => c.InkedPixels * 100.0 / designPixels < minSharePercent ? 1 : 0)
                .ThenBy(c => ColorMath.DeltaE(c.InkColor, thin.InkColor))
                .FirstOrDefault();
            if (target is null) break;

            double deltaE = ColorMath.DeltaE(target.InkColor, thin.InkColor);
            if (deltaE > MaxMergeDeltaE)
            {
                kept.Add(thin);
                progress = true;
                warnings?.Add(new SeparationWarning(WarningSeverity.Warning, "CHANNEL_TOO_SMALL",
                    deltaE <= NearDuplicateWarnDeltaE
                        ? $"«{thin.Name}» {share:0.##}٪ من التصميم ولونها قريب من «{target.Name}» (ΔE {deltaE:0.#}) — " +
                          "مش هتندمج لوحدها. لو مش مقصود، ادمجهم يدويًا ووفّر شبلونة."
                        : $"«{thin.Name}» {share:0.##}٪ من التصميم وأقرب قناة ليها فرقها ΔE {deltaE:0} — " +
                          "مش هتندمج (الدمج هيغيّر اللون). القناة صغيرة جدًا ومحتاجة مراجعة يدوية."));
                continue;
            }

            var merged = target.Coverage.Or(thin.Coverage);
            Buffer.BlockCopy(merged.Data, 0, target.Coverage.Data, 0, merged.Data.Length);
            channels.Remove(thin);
            pruned++;
            progress = true;

            warnings?.Add(new SeparationWarning(WarningSeverity.Warning, "CHANNEL_MERGED",
                $"«{thin.Name}» كانت {share:0.##}٪ من التصميم — أقل من {minSharePercent:0.#}٪، " +
                $"فاندفنت في «{target.Name}» بدل ما تطلع شبلونة فاضية (ΔE {deltaE:0})."));
        }

        return pruned;
    }
}
