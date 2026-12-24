using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Separation;

public sealed record PreflightItem(string Title, bool Passed, string Detail, WarningSeverity Severity);

public sealed class PreflightReport
{
    public required IReadOnlyList<PreflightItem> Items { get; init; }
    public int Score => Items.Count == 0 ? 0 : (int)Math.Round(Items.Count(i => i.Passed) * 100.0 / Items.Count);
    public bool HasErrors => Items.Any(i => i.Severity == WarningSeverity.Error && !i.Passed);
}

/// <summary>File readiness check that runs before any separation work.</summary>
public static class Preflight
{
    public static PreflightReport Analyze(PixelBuffer source, SeparationOptions options, List<SeparationWarning> warnings)
    {
        var items = new List<PreflightItem>();

        bool dpiOk = source.Dpi >= 300 - 0.01;
        items.Add(new PreflightItem(
            "دقة الصورة",
            dpiOk,
            $"{source.Dpi:0} DPI — {(dpiOk ? "مقبولة" : "أقل من 300 DPI، الفيلم هيطلع مش نضيف")}",
            WarningSeverity.Warning));
        if (!dpiOk)
            warnings.Add(new SeparationWarning(WarningSeverity.Warning, "DPI_LOW",
                $"دقة الصورة {source.Dpi:0} DPI أقل من 300 DPI — ارفع الدقة قبل الفصل."));

        bool hasAlpha = false;
        for (int y = 0; y < source.Height && !hasAlpha; y += Math.Max(1, source.Height / 64))
            for (int x = 0; x < source.Width; x += Math.Max(1, source.Width / 64))
                if (source.GetAlpha(x, y) < 250) { hasAlpha = true; break; }

        items.Add(new PreflightItem("الشفافية", true, hasAlpha ? "الملف فيه شفافية — بتتحفظ عند الفتح" : "ملف بدون شفافية", WarningSeverity.Info));

        double nearest = NearestColorDistance(source);
        bool colorsOk = nearest >= options.MergeDeltaEMin;
        items.Add(new PreflightItem(
            "أقرب لونين (ΔE)",
            colorsOk,
            $"ΔE = {nearest:0.0} — {(colorsOk ? "آمن" : $"أقل من {options.MergeDeltaEMin:0}، في خطر دمج")}",
            WarningSeverity.Warning));
        if (!colorsOk)
            warnings.Add(new SeparationWarning(WarningSeverity.Warning, "MERGE_CLOSE",
                $"أقرب لونين في الملف فرقهم ΔE {nearest:0.0} — أقل من {options.MergeDeltaEMin:0}."));

        double edgeMm = EstimatedEdgeWidthMm(source);
        bool edgesOk = edgeMm <= 0.3;
        items.Add(new PreflightItem(
            "نضافة الحواف",
            edgesOk,
            $"عرض الحافة ≈ {edgeMm:0.00} مم — {(edgesOk ? "أنضف من 0.3 مم" : "أسمك من 0.3 مم، حواف الفيلم هتبان")}",
            WarningSeverity.Info));

        items.Add(new PreflightItem(
            "فيكتور قبل النقطي",
            false,
            "الملف نقطي (صورة) — القاعدة الأولى: يتحول فيكتور الأول قبل الفصل النهائي",
            WarningSeverity.Info));

        return new PreflightReport { Items = items };
    }

    private static double NearestColorDistance(PixelBuffer source)
    {
        var hist = new Dictionary<int, int>();
        int step = Math.Max(1, (int)Math.Sqrt((long)source.Width * source.Height / 40000.0));
        for (int y = 0; y < source.Height; y += step)
            for (int x = 0; x < source.Width; x += step)
            {
                if (source.GetAlpha(x, y) < 8) continue;
                var c = source.GetRgb(x, y);
                int key = (c.R << 16) | (c.G << 8) | c.B;
                hist[key] = hist.TryGetValue(key, out var n) ? n + 1 : 1;
            }

        var top = hist.OrderByDescending(kv => kv.Value).Take(12)
            .Select(kv => new Rgb((byte)((kv.Key >> 16) & 0xFF), (byte)((kv.Key >> 8) & 0xFF), (byte)(kv.Key & 0xFF)))
            .ToList();
        if (top.Count < 2) return 100;

        double best = double.MaxValue;
        for (int i = 0; i < top.Count; i++)
            for (int j = i + 1; j < top.Count; j++)
                best = Math.Min(best, ColorMath.DeltaE(top[i], top[j]));
        return best == double.MaxValue ? 100 : best;
    }

    private static double EstimatedEdgeWidthMm(PixelBuffer source)
    {
        // Antialiased edge pixels sit between two solid colours; their share of the boundary
        // gives an edge width estimate in millimetres.
        long boundary = 0, soft = 0;
        int step = Math.Max(1, (int)Math.Sqrt((long)source.Width * source.Height / 60000.0));
        for (int y = 1; y < source.Height - 1; y += step)
            for (int x = 1; x < source.Width - 1; x += step)
            {
                var c = source.GetRgb(x, y);
                var r = source.GetRgb(x + 1, y);
                double d = ColorMath.DeltaE(c, r);
                if (d < 2) continue;
                boundary++;
                if (d > 2 && d < 25) soft++;
            }
        if (boundary == 0) return 0;
        double share = soft / (double)boundary;
        return share * source.PxToMm(2.0);
    }
}
