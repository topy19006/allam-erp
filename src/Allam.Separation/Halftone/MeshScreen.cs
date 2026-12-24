namespace Allam.Separation.Halftone;

/// <summary>شبلونة معروفة في الورشة: عدد الخيوط واسمها التجاري ورقم الشبكة الأمريكي.</summary>
public sealed record MeshPreset(string Name, double LinesPerCm, int MeshPerInch)
{
    public double LinesPerInch => LinesPerCm * 2.54;
    public override string ToString() => $"{Name} ({MeshPerInch} mesh)";
}

/// <summary>
/// علاقة الشبلونة بالهافتون. النقطة مش هتتفتح لو عدد الخطوط أعلى من اللي الشبلونة تقدر
/// تحمله: القاعدة في ورش السلك سكرين إن خيوط الشبكة لازم تكون **٣٫٥ أضعاف** عدد الخطوط
/// على الأقل، فأعلى LPI آمن = خيوط/بوصة ÷ ٣٫٥.
/// </summary>
public static class MeshScreen
{
    /// <summary>أقل نسبة خيوط/خطوط مسموحة. ٣٫٥ هي القاعدة المتعارف عليها في طباعة المنسوجات
    /// (١١٠ شبكة ← ٣١ LPI، ١٥٦ ← ٤٤، ١٩٦ ← ٥٦، ٢٣٠ ← ٦٥).</summary>
    public const double MinMeshToLpiRatio = 3.5;

    /// <summary>الشبلونات الشائعة في ورش مصر: T = خيط/سم.</summary>
    public static readonly IReadOnlyList<MeshPreset> Presets = new[]
    {
        new MeshPreset("34T", 34, 86),
        new MeshPreset("43T", 43, 110),
        new MeshPreset("48T", 48, 122),
        new MeshPreset("62T", 62, 156),
        new MeshPreset("77T", 77, 196),
        new MeshPreset("90T", 90, 230),
        new MeshPreset("120T", 120, 305),
    };

    /// <summary>خيوط/بوصة من خيوط/سم.</summary>
    public static double ThreadsPerInch(double linesPerCm) => linesPerCm * 2.54;

    /// <summary>أعلى LPI آمن على شبلونة معيّنة (بيتقصّر على حدود الورشة ٣٥–٦٥).</summary>
    public static double SafeLpi(double linesPerCm, double minRatio = MinMeshToLpiRatio)
    {
        if (linesPerCm <= 0) return HalftoneSettings.DefaultLpi;
        double ratio = minRatio <= 0 ? MinMeshToLpiRatio : minRatio;
        double safe = Math.Round(ThreadsPerInch(linesPerCm) / ratio);
        return Math.Clamp(safe, HalftoneSettings.MinLpi, HalftoneSettings.MaxLpi);
    }

    /// <summary>أقرب شبلونة معروفة لعدد خيوط/سم (للعرض في الواجهة).</summary>
    public static MeshPreset? Nearest(double linesPerCm)
    {
        if (linesPerCm <= 0) return null;
        MeshPreset? best = null;
        double bestDelta = double.MaxValue;
        foreach (var preset in Presets)
        {
            double delta = Math.Abs(preset.LinesPerCm - linesPerCm);
            if (delta < bestDelta) { bestDelta = delta; best = preset; }
        }
        return best;
    }

    /// <summary>المسافة بين نقطتين متجاورتين على الفيلم (مم) عند LPI معيّن.</summary>
    public static double DotPitchMm(double lpi) => lpi <= 0 ? 0 : 25.4 / lpi;

    /// <summary>قطر النقطة الدائرية (مم) عند تغطية معيّنة: نفس مساحة النقطة داخل خلية
    /// مقاسها = المسافة بين النقطتين.</summary>
    public static double DotDiameterMm(double lpi, double percent)
    {
        double pitch = DotPitchMm(lpi);
        if (pitch <= 0) return 0;
        double share = Math.Clamp(percent, 0, 100) / 100.0;
        return pitch * Math.Sqrt(4.0 * share / Math.PI);
    }

    /// <summary>
    /// أقل درجة تقدر الشبلونة تحملها: النقطة لازم تكون بعرض فتحة خيط واحدة على الأقل.
    /// فتحة الشبكة ≈ ٠٫٦٥ من المسافة بين الخيوط (شبكات المنسوجات ٤٣T–٩٠T).
    /// </summary>
    public static double MinHoldablePercent(double lpi, double linesPerCm, double openingFactor = 0.65)
    {
        if (linesPerCm <= 0 || lpi <= 0) return HalftoneSettings.DefaultMinDotPercent;
        double openingMm = openingFactor * 25.4 / ThreadsPerInch(linesPerCm);
        double pitch = DotPitchMm(lpi);
        if (pitch <= 0) return HalftoneSettings.DefaultMinDotPercent;
        // قطر النقطة عند درجة p = pitch·sqrt(4p/π) ← نحل على p.
        double percent = Math.Pow(openingMm / pitch, 2) * Math.PI / 4.0 * 100.0;
        return Math.Clamp(percent, 0.5, 20);
    }
}
