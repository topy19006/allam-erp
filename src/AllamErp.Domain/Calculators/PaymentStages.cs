using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// مرحلة دفع واحدة: نسبة من إجمالي الفاتورة، وعدد الأيام بعد تاريخ الفاتورة اللي بتبقى فيها مستحقة.
/// النسب والأيام كلها مدخلة من الشاشة — مفيش نسبة ثابتة في الحساب.
/// </summary>
public sealed record PaymentStage(decimal Percent, int DaysAfterInvoice);

/// <summary>
/// شروط الدفع المرحلي (٣٠/٤٠/٣٠ وأي شرط يدخله المستخدم): تقسيم إجمالي الفاتورة على مراحل بنسب،
/// كل مرحلة بتتقرّب مرة واحدة، والمرحلة الأخيرة بتاخد فرق التقريب عشان مجموع المراحل يساوي الإجمالي بالقرش.
/// </summary>
public static class PaymentStages
{
    /// <summary>مجموع النسب المطلوب: ١٠٠٪ بالظبط.</summary>
    public const decimal FullPercent = 100m;

    /// <summary>
    /// العُرف الشائع ٣٠٪ مع الطلب · ٤٠٪ قبل التسليم · ٣٠٪ بعد التسليم.
    /// ده **عرض أولي في الشاشة بس** — المستخدم بيعدّله، والحساب بيمشي على اللي في الحقل.
    /// </summary>
    public static IReadOnlyList<PaymentStage> ThirtyFortyThirty { get; } = new[]
    {
        new PaymentStage(30m, 0),
        new PaymentStage(40m, 30),
        new PaymentStage(30m, 60)
    };

    /// <summary>أقصى عدد مراحل في الجدول الواحد — حماية من الإدخال الغلط.</summary>
    public const int MaxStages = 12;

    /// <summary>كل اللي مانع الجدول، بالعربي وجاهز للعرض. فاضي يعني الجدول سليم.</summary>
    public static IReadOnlyList<string> Validate(IReadOnlyList<PaymentStage>? stages)
    {
        var problems = new List<string>();
        if (stages is null || stages.Count < 2)
        {
            problems.Add("شروط الدفع المرحلي محتاجة مرحلتين على الأقل — للدفعة الواحدة فيه تاريخ استحقاق واحد.");
            return problems;
        }

        if (stages.Count > MaxStages)
            problems.Add($"أقصى عدد مراحل {MaxStages} — العدد الحالي {stages.Count}.");

        for (var i = 0; i < stages.Count; i++)
        {
            var stage = stages[i];
            if (stage.Percent <= 0m)
                problems.Add($"المرحلة {i + 1}: النسبة لازم تكون أكبر من صفر.");
            if (stage.DaysAfterInvoice < 0)
                problems.Add($"المرحلة {i + 1}: عدد الأيام مش ممكن يكون بالسالب.");
        }

        var total = RoundingPolicy.Percent(stages.Sum(s => s.Percent));
        if (Math.Abs(total - FullPercent) > 0.001m)
            problems.Add($"مجموع النسب {total:0.##}٪ — لازم يساوي ١٠٠٪ بالظبط.");

        for (var i = 1; i < stages.Count; i++)
        {
            if (stages[i].DaysAfterInvoice < stages[i - 1].DaysAfterInvoice)
            {
                problems.Add($"المرحلة {i + 1} مستحقة قبل المرحلة {i} — رتّب المراحل بالتاريخ.");
                break;
            }
        }

        return problems;
    }

    /// <summary>
    /// يقسّم الإجمالي على المراحل. كل مرحلة بتتقرّب مرة واحدة (منزلتين للفلوس)،
    /// والمرحلة الأخيرة بتاخد الباقي عشان المجموع يساوي الإجمالي بالظبط.
    /// </summary>
    public static IReadOnlyList<decimal> Split(decimal total, IReadOnlyList<PaymentStage> stages)
    {
        var problems = Validate(stages);
        if (problems.Count > 0)
            throw new ArgumentException(string.Join(" | ", problems), nameof(stages));

        var amount = RoundingPolicy.Money(total);
        var amounts = new decimal[stages.Count];
        var allocated = 0m;

        for (var i = 0; i < stages.Count; i++)
        {
            var share = i == stages.Count - 1
                ? RoundingPolicy.Cash(amount - allocated)
                : RoundingPolicy.Cash(amount * stages[i].Percent / FullPercent);
            amounts[i] = share;
            allocated = RoundingPolicy.Cash(allocated + share);
        }

        return amounts;
    }

    /// <summary>تواريخ الاستحقاق لكل مرحلة محسوبة من تاريخ الفاتورة.</summary>
    public static IReadOnlyList<DateOnly> DueDates(DateOnly invoiceDate, IReadOnlyList<PaymentStage> stages) =>
        stages.Select(stage => invoiceDate.AddDays(stage.DaysAfterInvoice)).ToList();
}
