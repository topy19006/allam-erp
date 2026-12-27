namespace AllamErp.Domain.Common;

/// <summary>
/// نتيجة تطبيع فترة التقرير: البداية والنهاية بعد التصحيح، وهل التواريخ كانت مقلوبة، وهل كانت فاضية.
/// </summary>
public sealed record ReportPeriodRange(DateOnly From, DateOnly To, bool WasReversed, bool WasEmpty)
{
    /// <summary>رسالة التنبيه اللي تتعرض للمستخدم لو الفترة اتظبطت لوحدها.</summary>
    public string? Notice => WasReversed
        ? $"التواريخ اتقلبت — الفترة بقت من {From:dd/MM/yyyy} إلى {To:dd/MM/yyyy}."
        : null;
}

/// <summary>
/// تطبيع فترة التقرير بدل ما نوقف المستخدم برسالة خطأ:
/// التواريخ المقلوبة بتتقلب لوحدها، والفترة الفاضية بترجع الشهر الحالي.
/// (قرار ٢٧ ديسمبر: المستخدم مش عايز يفكر في التواريخ.)
/// </summary>
public static class ReportPeriod
{
    public static ReportPeriodRange Normalize(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var wasEmpty = from is null || to is null;

        var start = from ?? monthStart;
        var end = to ?? today;

        if (start > end)
        {
            (start, end) = (end, start);
            return new ReportPeriodRange(start, end, WasReversed: true, wasEmpty);
        }

        return new ReportPeriodRange(start, end, WasReversed: false, wasEmpty);
    }
}
