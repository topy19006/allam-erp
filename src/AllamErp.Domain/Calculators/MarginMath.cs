using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// الهامش: حساب واحد لكل الشاشات والتقارير والمحركات.
///
/// كان فيه ٧ سلوكيات مختلفة لنفس السؤال. لما التكلفة مش مسجّلة، ستة منهم كانوا بيطلّعوا
/// ١٠٠٪ (ربح كامل) وواحد ٠٪ — والاتنين كذب: ١٠٠٪ معناها «كسبت السعر كله»، و٠٪ معناها
/// «بعت بلا ربح». الحقيقة إننا منعرفش، والرقم الوحيد الصادق هو «مفيش نسبة».
///
/// القاعدة (قرار محمد، ٢ يناير ٢٠٢٧):
/// <list type="bullet">
/// <item>تكلفة غير مسجّلة ⇒ <c>null</c> («—»).</item>
/// <item>إيراد صفر وتكلفة مسجّلة ⇒ <c>-100</c> — صرفت فلوس ومجبتش حاجة، دي خسارة كاملة.</item>
/// <item>إيراد صفر وتكلفة صفر ⇒ <c>null</c> — مفيش حاجة تتحسب أصلاً.</item>
/// <item>سعر لسه ما اتحددش ⇒ <c>null</c> — «مش متسعّر» مش «بيخسر».</item>
/// </list>
///
/// لما التكلفة والإيراد الاتنين مسجّلين، الناتج هو نفس الرقم اللي كل الأماكن كانت بتطلّعه:
/// (الإيراد − التكلفة) ÷ الإيراد × ١٠٠. مفيش تغيير في الحالة دي.
/// </summary>
public static class MarginMath
{
    /// <summary>
    /// هامش الربح على سعر البيع. <c>null</c> لما النسبة مش معروفة (تكلفة مش مسجّلة أو سعر مش متحدد).
    /// </summary>
    /// <param name="revenue">الإيراد (سعر البيع × الكمية المسلَّمة/المفوترة).</param>
    /// <param name="cost">التكلفة المسجّلة اللي اتقاست عليها النسبة.</param>
    /// <param name="costRecorded">هل فيه تكلفة مسجّلة فعلاً؟ (صرف خامات أو أجور أو أي بند حقيقي).</param>
    /// <param name="revenueKnown">
    /// هل السعر متحدد؟ <c>false</c> في شاشات الحاسبة اللي لسه مكتوبش فيها سعر بيع — دي مش
    /// «إيراد صفر» زي أمر متسلّم ببلاش، دي سؤال لسه من غير جواب.
    /// </param>
    public static decimal? MarginPct(decimal revenue, decimal cost, bool costRecorded, bool revenueKnown = true)
    {
        if (!costRecorded) return null;
        if (!revenueKnown) return null;
        if (revenue <= 0m) return cost > 0m ? -100m : null;
        return RoundingPolicy.Percent((revenue - cost) / revenue * 100m);
    }
}
