using System.Windows;

namespace AllamErp.Wpf.Services;

/// <summary>
/// تحميل واحد بس لكل شاشة في نفس اللحظة، وتحميل واحد بس على مستوى البرنامج.
/// الشاشة بتتحمّل من أكتر من مسار (Loaded، زرار تحديث، إعادة تحميل الشاشة الكاشة)،
/// وكل المسارات دي بتقرا من نفس الـDbContext، فلو اتنين اشتغلوا مع بعض EF بيرمي
/// «A second operation was started on this context instance». هنا التحميل التاني
/// بيستنى نفس الـTask الشغّال بدل ما يبدأ من جديد — والانتظار async فمفيش تعليق للواجهة.
/// المفتاح هو الـViewModel (أو الشاشة لو مفيش DataContext)، فشاشة متستناش شاشة تانية
/// في نفس الـViewModel، لكن كل التحميلات بتصطف ورا بعضها عشان الـDbContext واحد.
/// </summary>
public static class ScreenLoadGate
{
    private static readonly object Sync = new();

    // الشاشات بتتقاسم نفس الـDbContext (لوحة التحكم بتتحمّل مع الشاشة اللي بتفتح)،
    // فتحميل واحد بس بيشتغل في نفس اللحظة على مستوى البرنامج. الانتظار async —
    // الواجهة مش بتتعلّق، الشاشة بتستنى دورها وخلاص.
    private static readonly SemaphoreSlim OneLoadAtATime = new(1, 1);

    private static readonly Dictionary<object, Task> InFlight = new(ReferenceEqualityComparer.Instance);

    /// <summary>الشاشات اللي ليها تحميل شغّال دلوقتي — للتشخيص في سجل الأخطاء.</summary>
    public static string Snapshot()
    {
        lock (Sync)
        {
            return InFlight.Count == 0
                ? "none"
                : string.Join(", ", InFlight.Select(pair =>
                    $"{pair.Key.GetType().Name}#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(pair.Key)}:{(pair.Value.IsCompleted ? "done" : "running")}"));
        }
    }

    /// <summary>مفتاح الشاشة: الـDataContext لو المتاح، وإلا العنصر نفسه.</summary>
    public static object KeyOf(object? candidate) =>
        candidate is FrameworkElement element && element.DataContext is { } viewModel
            ? viewModel
            : candidate ?? typeof(ScreenLoadGate);

    /// <summary>
    /// بيشغّل <paramref name="work"/> إلا لو فيه شغل شغّال لنفس المفتاح — ساعتها بيرجع نفس الـTask.
    /// </summary>
    public static Task RunAsync(object key, Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(work);

        lock (Sync)
        {
            if (InFlight.TryGetValue(key, out var running) && !running.IsCompleted)
            {
                Serilog.Log.Debug("load-gate coalesce {Key} {Hash}", key.GetType().Name,
                    System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key));
                return running;
            }

            Serilog.Log.Debug("load-gate start {Key} {Hash}", key.GetType().Name,
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key));
            var task = ExecuteAsync(key, work);
            InFlight[key] = task;
            return task;
        }
    }

    /// <summary>
    /// تحميل بعد التحميل الشغّال — مش بيتخطى زي RunAsync، بس بيستنى اللي قبله يخلص.
    /// ده للتحميلات اللي بتتولد من تغيير اختيار (فلتر/عميل/صنف) جوه الشاشة نفسها.
    /// </summary>
    public static Task EnqueueAsync(object key, Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(work);

        lock (Sync)
        {
            var previous = InFlight.TryGetValue(key, out var running) ? running : Task.CompletedTask;
            var next = RunAfterAsync(key, previous, work);
            InFlight[key] = next;
            return next;
        }
    }

    private static async Task RunAfterAsync(object key, Task previous, Func<Task> work)
    {
        try
        {
            await previous.ConfigureAwait(true);
        }
        catch
        {
            // فشل التحميل السابق بيتسجل في الشل، ومش بيمنع اللي بعده.
        }

        await ExecuteAsync(key, work).ConfigureAwait(true);
    }

    private static async Task ExecuteAsync(object key, Func<Task> work)
    {
        // الخروج من القفل قبل ما الشغل يبدأ: الحجز بيحصل جوه RunAsync، والتنفيذ بعديها.
        await Task.Yield();
        await OneLoadAtATime.WaitAsync().ConfigureAwait(true);
        try
        {
            await work();
        }
        finally
        {
            Serilog.Log.Debug("load-gate end {Key} {Hash}", key.GetType().Name,
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key));
            OneLoadAtATime.Release();
            lock (Sync) InFlight.Remove(key);
        }
    }
}
