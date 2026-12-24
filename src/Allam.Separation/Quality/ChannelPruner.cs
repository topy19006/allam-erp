using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Quality;

/// <summary>
/// قناة مساحتها أقل من نص في المية من التصميم مش شبلونة — دي شبلونة فاضية بتتحرق وتتعلّق
/// على البرس من غير فايدة. بدل ما تطلع لوحدها، بتندمج في أقرب قناة ليها باللون.
/// الدمج مش أعمى: قناة الأبيض على قماش غامق هي الشبلونة الأساسية، والدمج الغلط أسوأ من
/// قناة صغيرة — فلو القماش مش معروف، أو أقرب قناة بعيدة، بنسيبه ونحذّر بدل ما ندمج.
/// </summary>
public static class ChannelPruner
{
    /// <summary>أبعد مسافة لون نقبل الدمج عندها. أبعد من كده الدمج بيغيّر لون التصميم.</summary>
    public const double MaxMergeDeltaE = 10;

    /// <summary>لون القماش ده غامق: الأبيض شبلونة أساسية ومش بيتدمج.</summary>
    private const double DarkGarmentLuminance = 0.6;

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
                    $"«{thin.Name}» {share:0.##}٪ من التصميم وأقرب قناة ليها فرقها ΔE {deltaE:0} — " +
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
