namespace Allam.Separation.Separation;

/// <summary>
/// جودة الفصل بالأرقام: عدد الألوان قبل الدمج وبعده، وخطأ إعادة بناء التصميم
/// بالأحبار المختارة (ΔE2000 بين لون البكسل واللون اللي هيطلع مطبوع فعلاً).
/// </summary>
public sealed record SeparationQuality(
    int ColorsInFile,
    int InksBeforeMerge,
    int InksAfterMerge,
    double MeanDeltaE,
    double P95DeltaE,
    double MaxDeltaE,
    double ShareOverThreePercent)
{
    public string Summary =>
        $"ألوان الملف {ColorsInFile} ← أحبار قبل الدمج {InksBeforeMerge} ← بعد الدمج {InksAfterMerge} · " +
        $"ΔE متوسط {MeanDeltaE:0.00} · P95 {P95DeltaE:0.00} · أقصى {MaxDeltaE:0.00} · " +
        $"بكسلات فوق ΔE ٣: {ShareOverThreePercent:0.00}٪";
}
