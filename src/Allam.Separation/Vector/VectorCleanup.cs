using Allam.Separation.Core;

namespace Allam.Separation.Vector;

/// <summary>نتيجة التنظيف: لوحة الألوان بعد الدمج، وإيه اللي اتدمج في إيه.</summary>
public sealed record CleanupResult(
    IReadOnlyList<VectorFill> Palette,
    IReadOnlyList<string> Merges,
    int Before,
    int After)
{
    public int Removed => Before - After;
}

/// <summary>
/// تنظيف المتجه: بيدمج الألوان اللي الفرق بينها أقل من التوليرانس في لون واحد
/// (الأكتر استخدامًا هو اللي بيفضل). مفيش أي تغيير غير لما المستخدم يحرّك التوليرانس.
/// </summary>
public static class VectorCleanup
{
    public static CleanupResult Merge(VectorArt art, double tolerance)
    {
        var before = art.Fills.Count;
        if (tolerance <= 0 || before == 0)
            return new CleanupResult(art.Fills.ToList(), Array.Empty<string>(), before, before);

        var ordered = art.Fills.OrderByDescending(f => f.Uses).ToList();
        var palette = new List<VectorFill>();
        var merges = new List<string>();

        foreach (var fill in ordered)
        {
            var target = palette.FirstOrDefault(p => VectorPreflight.Distance(p.Color, fill.Color) <= tolerance);
            if (target is null)
            {
                palette.Add(fill);
                continue;
            }

            var index = palette.IndexOf(target);
            palette[index] = target with { Uses = target.Uses + fill.Uses };
            merges.Add($"{fill.Color.Hex} ← {target.Color.Hex} (فرق {VectorPreflight.Distance(fill.Color, target.Color):0.0})");
        }

        return new CleanupResult(palette, merges, before, palette.Count);
    }
}
