using System.Collections.Concurrent;
using AllamErp.Application.Abstractions;

namespace AllamErp.Infrastructure.Performance;

/// <summary>
/// عدّاد الأداء الفعلي (بند ٧٤ و٨٨): كل شاشة بتتسجل بزمنها وعدد استعلاماتها،
/// وكل استعلام بيتسجل بزمنه. البيانات في حلقة محدودة (آخر ٥٠٠) فمش بتاكل ذاكرة.
/// </summary>
public sealed class PerformanceMonitor : IPerformanceMonitor
{
    private const int Capacity = 500;

    private readonly ConcurrentQueue<ScreenTiming> _screens = new();
    private readonly ConcurrentQueue<QueryTiming> _queries = new();
    private readonly ConcurrentQueue<double> _numbering = new();
    private int _queryCount;
    private int _screenCount;

    public int QueryCount => Volatile.Read(ref _queryCount);

    public int ScreenCount => Volatile.Read(ref _screenCount);

    public IReadOnlyList<double> NumberingSamples => _numbering.ToArray();

    public void RecordScreen(string screen, double milliseconds, int queries)
    {
        Interlocked.Increment(ref _screenCount);
        _screens.Enqueue(new ScreenTiming(screen, DateTime.Now, Math.Round(milliseconds, 1), queries, null));
        Trim(_screens);
    }

    public void RecordQuery(string sql, double milliseconds)
    {
        Interlocked.Increment(ref _queryCount);
        // بنسجل البطيء بس عشان الحلقة تفضل مفيدة (كل استعلام في اللقطة بيبقى ضوضاء).
        if (milliseconds < 200) return;

        _queries.Enqueue(new QueryTiming(Shorten(sql), DateTime.Now, Math.Round(milliseconds, 1)));
        Trim(_queries);
    }

    public void RecordNumbering(double milliseconds)
    {
        _numbering.Enqueue(Math.Round(milliseconds, 2));
        while (_numbering.Count > Capacity) _numbering.TryDequeue(out _);
    }

    public PerformanceSnapshot Snapshot(int top = 20)
    {
        var screens = _screens.ToArray();
        var queries = _queries.ToArray();

        return new PerformanceSnapshot(
            ScreenCount,
            QueryCount,
            screens.Length == 0 ? 0 : Math.Round(screens.Average(s => s.Milliseconds), 1),
            queries.Length == 0 ? 0 : Math.Round(queries.Average(q => q.Milliseconds), 1),
            screens.OrderByDescending(s => s.Milliseconds).Take(top).ToList(),
            queries.OrderByDescending(q => q.Milliseconds).Take(top).ToList());
    }

    public void Reset()
    {
        while (_screens.TryDequeue(out _)) { }
        while (_queries.TryDequeue(out _)) { }
        while (_numbering.TryDequeue(out _)) { }
        Interlocked.Exchange(ref _queryCount, 0);
        Interlocked.Exchange(ref _screenCount, 0);
    }

    private static void Trim<T>(ConcurrentQueue<T> queue)
    {
        while (queue.Count > Capacity) queue.TryDequeue(out _);
    }

    private static string Shorten(string sql)
    {
        var text = string.Join(' ', sql.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= 400 ? text : text[..400] + "…";
    }
}
