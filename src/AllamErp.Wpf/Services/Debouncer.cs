namespace AllamErp.Wpf.Services;

/// <summary>
/// تأخير البحث (بند ٨٢): البحث بيستنى ٢٠٠ مللي بعد آخر حرف، ومابيشغّلش استعلام
/// على كل ضغطة — والحد الأدنى حرفين عشان الاستعلام يبقى مفيد.
/// </summary>
public sealed class Debouncer : IDisposable
{
    private readonly TimeSpan _delay;
    private CancellationTokenSource? _pending;

    public Debouncer(TimeSpan? delay = null) => _delay = delay ?? TimeSpan.FromMilliseconds(200);

    public static int MinimumLength => 2;

    /// <summary>بينفّذ الإجراء بعد التأخير، وأي نداء جديد بيلغي اللي قبله.</summary>
    public void Run(Func<Task> action)
    {
        _pending?.Cancel();
        var source = new CancellationTokenSource();
        _pending = source;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(_delay, source.Token);
                if (source.IsCancellationRequested) return;
                await action();
            }
            catch (OperationCanceledException)
            {
                // اتنادى بحث أحدث — ده الطبيعي
            }
            catch (Exception)
            {
                // الخطأ بيظهر في الشاشة نفسها لما التحميل ينفذ
            }
        });
    }

    public void Dispose()
    {
        _pending?.Cancel();
        _pending?.Dispose();
    }
}
