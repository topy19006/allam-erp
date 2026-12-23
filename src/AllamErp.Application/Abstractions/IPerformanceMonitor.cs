namespace AllamErp.Application.Abstractions;

/// <summary>زمن تحميل شاشة واحدة (بند ٧٤) مع عدد استعلاماتها.</summary>
public sealed record ScreenTiming(string Screen, DateTime At, double Milliseconds, int Queries, string? UserName)
{
    /// <summary>أي شاشة تعدّي ٢ ثانية بتتحسب بطيئة وبتظهر في التقرير (بند ٨٤).</summary>
    public bool IsSlow => Milliseconds > 2000;
}

/// <summary>استعلام بطيء أو ثقيل (بند ٨٦ و٨٨).</summary>
public sealed record QueryTiming(string Sql, DateTime At, double Milliseconds)
{
    public bool IsSlow => Milliseconds > 1000;
}

/// <summary>لقطة أداء مجمّعة للتقرير وشاشة التشخيص.</summary>
public sealed record PerformanceSnapshot(
    int ScreenLoads,
    int Queries,
    double AverageScreenMs,
    double AverageQueryMs,
    IReadOnlyList<ScreenTiming> SlowestScreens,
    IReadOnlyList<QueryTiming> SlowestQueries);

/// <summary>
/// عدّاد أداء داخلي: كل شاشة وكل استعلام بيتسجلوا، والتقرير بيطلع أبطأ ٢٠ شاشة (بند ٧٤)
/// وأبطأ الاستعلامات (بند ٨٨) — القياس بيحصل في الكود نفسه، مش بالتخمين.
/// </summary>
public interface IPerformanceMonitor
{
    int QueryCount { get; }

    int ScreenCount { get; }

    void RecordScreen(string screen, double milliseconds, int queries);

    void RecordQuery(string sql, double milliseconds);

    /// <summary>زمن إصدار رقم مستند (بند ٨٩) — الترقيم بيتقاس لوحده لأنه بيتنفذ مع كل مستند.</summary>
    void RecordNumbering(double milliseconds);

    IReadOnlyList<double> NumberingSamples { get; }

    PerformanceSnapshot Snapshot(int top = 20);

    void Reset();
}
