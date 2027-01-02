namespace AllamErp.Domain.Calculators;

/// <summary>أعمار الديون بأربع خانات: ٠-٣٠ / ٣١-٦٠ / ٦١-٩٠ / أكتر من ٩٠ يوم.</summary>
public sealed record AgingBuckets(decimal Current, decimal Days1To30, decimal Days31To60, decimal Days61To90,
    decimal Over90)
{
    public decimal Total => Current + Days1To30 + Days31To60 + Days61To90 + Over90;

    public static AgingBuckets Empty => new(0m, 0m, 0m, 0m, 0m);

    public AgingBuckets Add(AgingBuckets other) => new(
        Current + other.Current, Days1To30 + other.Days1To30, Days31To60 + other.Days31To60,
        Days61To90 + other.Days61To90, Over90 + other.Over90);

    /// <summary>نسبة كل خانة من الإجمالي (٠ لو مفيش رصيد).</summary>
    public decimal PercentOf(decimal part) =>
        Total <= 0m ? 0m : Math.Round(part / Total * 100m, 1, MidpointRounding.AwayFromZero);
}

/// <summary>
/// تقسيم المتبقي على المستندات حسب تاريخ الاستحقاق. المستند اللي لسه مااستحقش (أو من غير تاريخ)
/// بيتحسب «حالي»، والباقي بيتوزع على ٣٠/٦٠/٩٠/أكتر.
/// </summary>
public static class PartyAging
{
    /// <param name="storedBalance">
    /// الرصيد المخزّن للطرف (رصيد افتتاحي أو دفعة مقدمة). الجزء اللي مالهوش مستند مفتوح بيتحسب
    /// «حالي» — من غير كده الرصيد بيظهر في عمود الرصيد ومجموع الخانات بيطلع صفر، والتقرير
    /// اللي بيتسلّم للعميل أو للمحاسب مابيقفلش.
    /// </param>
    public static AgingBuckets Bucket(IEnumerable<(DateOnly? DueDate, decimal Remaining)> documents, DateOnly asOf,
        decimal storedBalance = 0m)
    {
        var current = 0m;
        var d30 = 0m;
        var d60 = 0m;
        var d90 = 0m;
        var over = 0m;

        var explained = 0m;
        foreach (var (dueDate, remaining) in documents)
        {
            if (remaining <= 0m) continue;
            explained += remaining;

            if (dueDate is null)
            {
                current += remaining;
                continue;
            }

            var overdueDays = asOf.DayNumber - dueDate.Value.DayNumber;
            if (overdueDays <= 0) current += remaining;
            else if (overdueDays <= 30) d30 += remaining;
            else if (overdueDays <= 60) d60 += remaining;
            else if (overdueDays <= 90) d90 += remaining;
            else over += remaining;
        }

        // المستندات هي الحقيقة. الرصيد المخزّن بيزوّد **بس** الجزء اللي مش مغطّى بمستند مفتوح
        // (رصيد افتتاحي). الطرح المطلق كان بيخصم المستندات من نفسها: عميل رصيده المخزّن صفر
        // وعليه فاتورة ١٠٠٠ كان بيطلع صفر ويختفي صفه من التقرير.
        // استثناء واحد: مفيش مستندات خالص والرصيد سالب (دفعة مقدمة) — بيتعرض بالسالب.
        // الرصيد المخزّن **السالب** (دفعة مقدمة/رصيد دائن) بيتطبق دايمًا — هو فلوس العميل،
        // ومش مغطّى بمستند. الموجب بيزوّد الجزء غير المغطّى بس، عشان المستند يفضل هو الحقيقة.
        var uncovered = storedBalance - explained;
        if (uncovered > 0m || storedBalance < 0m) current += uncovered;

        return new AgingBuckets(Round(current), Round(d30), Round(d60), Round(d90), Round(over));
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
