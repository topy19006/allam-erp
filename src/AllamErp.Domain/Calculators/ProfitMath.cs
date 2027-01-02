namespace AllamErp.Domain.Calculators;

/// <summary>أساس رقم الربح: فعلي (تكلفة مقاسة)، تقديري (أمر لسه شغال)، أو غير مسجّل (مفيش تكلفة).</summary>
public enum ProfitBasis
{
    Actual = 0,
    Estimated = 1,
    Unrecorded = 2
}

/// <summary>
/// رقم ربح واحد مع أساسه. الأساس هو اللي بيمنع رقمين لنفس البيع: أي سطح بيعرض الرقم
/// لازم يعرض معاه <see cref="BasisLabel"/> — «فعلي» مش زي «تقديري» ومش زي «غير مسجّل».
/// </summary>
public sealed record ProfitFigure(decimal Revenue, decimal Cost, decimal Profit, decimal? MarginPct,
    ProfitBasis Basis)
{
    public string BasisLabel => Basis switch
    {
        ProfitBasis.Actual => "فعلي",
        ProfitBasis.Estimated => "تقديري",
        _ => "غير مسجّل"
    };
}

/// <summary>
/// التعريف الوحيد للربح في البرنامج: إيراد − تكلفة، والهامش من <see cref="MarginMath"/>.
/// كل سطح (فاتورة/أمر/تقرير) بيبني أرقامه من هنا وبس، وبيرجّع الأساس مع الرقم.
/// </summary>
public static class ProfitMath
{
    /// <param name="closed">الأمر/المستند مقفول — تكلفته الفعلية مثبّتة ومش بتتحسب تاني.</param>
    public static ProfitFigure Compute(decimal revenue, decimal cost, bool costRecorded, bool closed)
    {
        var basis = !costRecorded
            ? ProfitBasis.Unrecorded
            : closed ? ProfitBasis.Actual : ProfitBasis.Estimated;
        return new ProfitFigure(revenue, cost, revenue - cost, MarginMath.MarginPct(revenue, cost, costRecorded),
            basis);
    }
}
