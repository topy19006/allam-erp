using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Quality;

/// <summary>
/// قناة مساحتها أقل من نص في المية من التصميم مش شبلونة — دي شبلونة فاضية بتتحرق وتتعلّق
/// على البرس من غير فايدة. بدل ما تطلع لوحدها، بتندمج في أقرب قناة ليها باللون.
/// </summary>
public static class ChannelPruner
{
    /// <summary>بيرجّع عدد القنوات اللي اتدفنت.</summary>
    public static int Prune(
        List<SeparationChannel> channels,
        long designPixels,
        double minSharePercent,
        List<SeparationWarning>? warnings = null)
    {
        if (channels.Count <= 1 || designPixels <= 0 || minSharePercent <= 0) return 0;

        int pruned = 0;
        bool changed = true;
        while (changed)
        {
            changed = false;
            var thin = channels
                .Where(c => c.Kind is ChannelKind.Color or ChannelKind.White)
                .Where(c => c.InkedPixels * 100.0 / designPixels < minSharePercent)
                .OrderBy(c => c.InkedPixels)
                .FirstOrDefault();
            if (thin is null) break;

            // الهدف: أقرب قناة باللون، وأولوية للقنوات اللي مساحتها معتبرة.
            var target = channels
                .Where(c => !ReferenceEquals(c, thin) && c.Kind is ChannelKind.Color or ChannelKind.White or ChannelKind.Black)
                .OrderBy(c => c.InkedPixels * 100.0 / designPixels < minSharePercent ? 1 : 0)
                .ThenBy(c => ColorMath.DeltaE(c.InkColor, thin.InkColor))
                .FirstOrDefault();
            if (target is null) break;

            var merged = target.Coverage.Or(thin.Coverage);
            Buffer.BlockCopy(merged.Data, 0, target.Coverage.Data, 0, merged.Data.Length);
            channels.Remove(thin);
            pruned++;
            changed = true;

            warnings?.Add(new SeparationWarning(WarningSeverity.Warning, "CHANNEL_MERGED",
                $"«{thin.Name}» كانت {thin.InkedPixels * 100.0 / designPixels:0.##}٪ من التصميم — أقل من {minSharePercent:0.#}٪، " +
                $"فاندفنت في «{target.Name}» بدل ما تطلع شبلونة فاضية (ΔE {ColorMath.DeltaE(target.InkColor, thin.InkColor):0})."));
        }

        return pruned;
    }
}
