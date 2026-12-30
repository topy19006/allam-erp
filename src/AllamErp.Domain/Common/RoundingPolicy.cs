namespace AllamErp.Domain.Common;

/// <summary>
/// Every rounding in the system passes through here. Final results only:
/// line net, tax, and final totals. MidpointRounding.AwayFromZero as the spec requires.
/// </summary>
public static class RoundingPolicy
{
    public const int MoneyDecimals = 4;
    public const int QuantityDecimals = 3;
    public const int PercentDecimals = 2;

    /// <summary>
    /// معامل التخزين على SQLite (١٠^٤). أي ضرب بين عمودين عشريين جوه استعلام SQL لازم يقسم
    /// كل عامل على المعامل ده الأول — الأعمدة نفسها مخزّنة ×١٠^٤، فمن غير القسمة الناتج بيطلع ×١٠^٨.
    /// </summary>
    public const double SqlStorageScale = 10000.0;

    /// <summary>
    /// أقصى قيمة عشرية يقدر التخزين يحتفظ بها (٦٤ بت بوحدة ١٠^-٤). أي رقم أكبر منه بيترفض
    /// برسالة واضحة بدل ما يتخزن غلط أو يرمي OverflowException من جوه الحفظ.
    /// </summary>
    public static decimal MaxStorable => long.MaxValue / 10000m;

    /// <summary>هل القيمة داخلة في مدى التخزين؟</summary>
    public static bool IsStorable(decimal value) => value <= MaxStorable && value >= -MaxStorable;

    public static decimal Money(decimal value) => Round(value, MoneyDecimals);
    public static decimal Quantity(decimal value) => Round(value, QuantityDecimals);
    public static decimal Percent(decimal value) => Round(value, PercentDecimals);

    public static decimal Round(decimal value, int decimals) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero);

    /// <summary>Rounds to the smallest currency unit (2 decimals by default) for cash settlement.</summary>
    public static decimal Cash(decimal value, int decimals = 2) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero);
}
