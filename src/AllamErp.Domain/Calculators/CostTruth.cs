using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// قاعدة واحدة للتكلفة المجهولة: **مش مسجّلة مش صفر**.
///
/// الرقم اللي بيطلع من غير ما يقول إنه مش عارف رقم كاذب — سواء قال صفر (يائس) أو قال
/// «ربح كامل وهامش ١٠٠٪» (متفائل بكذب). الاتنين بيخلّوا المستخدم ياخد قرار على رقم مش موجود.
///
/// الاستخدام: الخدمة بتحوّل التكلفة لـ<c>null</c> لما تكون مش مسجّلة، والعرض بيحوّلها «—»
/// مع سبب مكتوب (<see cref="Note"/>). الشرطة لوحدها بتخلّي المستخدم يسأل «ليه؟».
/// </summary>
public static class CostTruth
{
    /// <summary>النص اللي بيتعرض مكان الرقم المجهول.</summary>
    public const string Placeholder = "—";

    /// <summary>
    /// التكلفة لو معروفة، و<c>null</c> لو مش مسجّلة.
    /// إيراد موجود وتكلفة صفر = مفيش تكلفة متسجّلة، مش تكلفة صفر.
    /// </summary>
    public static decimal? Known(decimal revenue, decimal cost) =>
        revenue > 0m && cost == 0m ? null : cost;

    /// <summary>نسبة الربح لو التكلفة معروفة، و<c>null</c> لو مش معروفة أو الإيراد صفر.</summary>
    public static decimal? MarginPct(decimal revenue, decimal? cost)
    {
        if (cost is null || revenue <= 0m) return null;
        return RoundingPolicy.Percent((revenue - cost.Value) / revenue * 100m);
    }

    /// <summary>الربح لو التكلفة معروفة، و<c>null</c> لو مش معروفة.</summary>
    public static decimal? Profit(decimal revenue, decimal? cost) =>
        cost is null ? null : RoundingPolicy.Money(revenue - cost.Value);

    /// <summary>السبب المكتوب جنب الشرطة — «مفيش بيانات» مش «البرنامج باظ».</summary>
    public static string Note(int missingRows, int totalRows) => missingRows <= 0
        ? string.Empty
        : missingRows >= totalRows
            ? "التكلفة مش مسجّلة على كل الأوامر المعروضة — مفيش ربح ولا هامش بيتحسبوا"
            : $"التكلفة غير مكتملة لـ{missingRows} من {totalRows} أمر — الربح محسوب على الباقي";
}
