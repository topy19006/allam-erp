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
    /// <summary>قيمة اللي لسه ما اتسلّمش (الكمية المطلوبة − المسلّمة × السعر) — بتتعرض كسطر جانب الربح.</summary>
    public decimal Undelivered { get; init; }

    /// <summary>مكوّنات تكلفة اتسجلت بعد إغلاق الأمر — الفرق اللي كان بيطلع رقمين متعارضين.</summary>
    public decimal CostAfterClose { get; init; }

    /// <summary>
    /// الأمر لسه ما اتسلّمش: الإيراد صفر لأن البيع ما اتحققش بعد، مش لأن الأمر خسران.
    /// الهامش <c>null</c> (مش −١٠٠٪) والربح بيتعرض «—» لحد أول تسليم.
    /// </summary>
    public bool InProgress { get; init; }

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
    /// <summary>
    /// ربح أمر تشغيل — التعريف الوحيد اللي الكارت والتقرير بيقروا منه.
    /// الإيراد على **المسلّم** بس (أمر لسه في الورشة إيراده صفر، والفرق بيظهر في
    /// <see cref="ProfitFigure.Undelivered"/>). التكلفة: الأمر المقفول بياخد <c>ActualCost</c>
    /// المثبّت، والمفتوح بياخد المكوّنات المرحّلة فعلًا. الفرق بين المكوّنات و`ActualCost`
    /// بعد الإغلاق بيطلع في <see cref="ProfitFigure.CostAfterClose"/> مش في رقم تاني.
    /// </summary>
    public static ProfitFigure ForOrder(decimal unitPrice, decimal deliveredQty, decimal orderedQty,
        decimal componentsCost, decimal actualCost, bool closed, decimal estimatedCost = 0m)
    {
        var revenue = unitPrice * deliveredQty;
        var recorded = componentsCost > 0m || (closed && actualCost > 0m);
        // مفيش مكوّنات مرحّلة: التكلفة التقديرية المحفوظة على الأمر هي البديل — وبتتعرض
        // «تقديري» مش «فعلي»، ومن غيرها كان الأمر بيطلع تكلفة صفر (الفرق ١٢٣ جنيه اللي طلع).
        var cost = closed && actualCost > 0m
            ? actualCost
            : recorded ? componentsCost : Math.Max(0m, estimatedCost);
        var basis = !recorded
            ? (estimatedCost > 0m ? ProfitBasis.Estimated : ProfitBasis.Unrecorded)
            : closed ? ProfitBasis.Actual : ProfitBasis.Estimated;
        // «قيد التنفيذ» للأمر **المفتوح** اللي ما اتسلّمش: أمر مقفول من غير تسليم شذوذ،
        // وبيتعرض بأرقامه عشان يبان إنه اتقفل من غير تسليم.
        var inProgress = !closed && deliveredQty <= 0m && orderedQty > 0m;
        return new ProfitFigure(revenue, cost, revenue - cost,
            inProgress ? null : MarginMath.MarginPct(revenue, cost, recorded), basis)
        {
            InProgress = inProgress,
            Undelivered = unitPrice * Math.Max(0m, orderedQty - deliveredQty),
            CostAfterClose = closed && actualCost > 0m && componentsCost > actualCost
                ? componentsCost - actualCost
                : 0m
        };
    }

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
