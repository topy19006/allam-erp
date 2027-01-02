using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// المكان الواحد لأي تحويل مبلغ مستند للعملة الأساسية، وأي جمع فلوس في البرنامج.
///
/// المستند (فاتورة · سند · فاتورة مورد · دفعة) ممكن يكون بعملة أجنبية (`CurrencyCode`/`FxRate`)،
/// والأرصدة والتقارير والدفاتر بالجنيه. جمع `Total` أو `PaidAmount` أو `Subtotal` من غير تحويل
/// بيخلط عملات بصمت: فاتورة ١٠٠ دولار (×٥٠) بتتحسب ١٠٠ مش ٥٠٠٠.
///
/// البوابة `scripts/currency-sum-audit.py` بتمنع أي `.Sum(` على عمود فلوس من غير
/// <see cref="BaseOf"/> أو <see cref="ToBase"/> (أو الأسماء المسجّلة في القاعدة).
/// </summary>
public static class MoneySums
{
    /// <summary>
    /// مبلغ المستند بالعملة الأساسية: المعادل المخزّن لو موجود، وإلا المبلغ × سعر الصرف.
    /// سعر صرف صفر أو سالب معناه «مش مسجّل» ⇒ بناخد المبلغ زي ما هو بدل ما نصفّره.
    /// </summary>
    public static decimal BaseOf(decimal baseAmount, decimal documentAmount, decimal fxRate) =>
        baseAmount > 0m
            ? RoundingPolicy.Money(baseAmount)
            : ToBase(documentAmount, fxRate);

    /// <summary>تحويل مبلغ بعملة المستند للعملة الأساسية بسعر المستند.</summary>
    public static decimal ToBase(decimal documentAmount, decimal fxRate) =>
        RoundingPolicy.Money(documentAmount * (fxRate <= 0m ? 1m : fxRate));

    /// <summary>
    /// مستند بعملة غير الجنيه وسعر صرفه مش مسجّل. المبلغ بيتجمّع زي ما هو (مش بيتصفّر)،
    /// بس الرقم مش محوّل — فلازم يبان للمستخدم ويتعدّ في التقارير، مش يعدّي كأنه صح.
    /// </summary>
    public static bool IsFxMissing(string? currencyCode, decimal fxRate) =>
        !AllamErp.Domain.Entities.CurrencyCodes.IsBase(currencyCode) && fxRate <= 0m;
}
