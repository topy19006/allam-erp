using System.Globalization;
using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// تحقق مزدوج على المبالغ: ممنوع صفر أو سالب، وحد أقصى لكل مستند من الإعدادات،
/// وتأكيد صريح للمبالغ الكبيرة فوق حد بيتحدد في الإعدادات.
/// </summary>
public static class AmountPolicy
{
    public const string ZeroOrNegative = "المبلغ لازم يكون أكبر من صفر";
    public const string Negative = "المبلغ لا يكون سالبًا";

    public static IReadOnlyList<string> Validate(decimal amount, decimal maxAmount = 0m,
        decimal confirmThreshold = 0m, bool confirmed = false, bool allowZero = false)
    {
        var errors = new List<string>();

        if (amount < 0m) errors.Add(Negative);
        else if (amount == 0m && !allowZero) errors.Add(ZeroOrNegative);

        if (maxAmount > 0m && amount > maxAmount)
            errors.Add($"المبلغ {(RoundingPolicy.Money(amount)).ToString("N2", CultureInfo.InvariantCulture)} أكبر من الحد الأقصى للمستند ({(maxAmount).ToString("N2", CultureInfo.InvariantCulture)})");

        if (confirmThreshold > 0m && amount >= confirmThreshold && !confirmed)
            errors.Add($"المبلغ {(RoundingPolicy.Money(amount)).ToString("N2", CultureInfo.InvariantCulture)} فوق حد التأكيد ({(confirmThreshold).ToString("N2", CultureInfo.InvariantCulture)}) — لازم تأكيد صريح");

        return errors;
    }

    public static bool IsValid(decimal amount, decimal maxAmount = 0m, decimal confirmThreshold = 0m,
        bool confirmed = false, bool allowZero = false) =>
        Validate(amount, maxAmount, confirmThreshold, confirmed, allowZero).Count == 0;
}
