using System.Windows;

namespace AllamErp.Wpf.Services;

/// <summary>
/// تحميل واحد بس لكل شاشة في نفس اللحظة.
/// الشاشة بتتحمّل من أكتر من مسار (Loaded، زرار تحديث، إعادة تحميل الشاشة الكاشة)،
/// وكل المسارات دي بتقرا من نفس الـDbContext، فلو اتنين اشتغلوا مع بعض EF بيرمي
/// «A second operation was started on this context instance». هنا التحميل التاني
/// لنفس المفتاح بيستنى نفس الـTask الشغّال بدل ما يبدأ من جديد — والانتظار async
/// فمفيش تعليق للواجهة. المفتاح هو الـViewModel (أو الشاشة لو مفيش DataContext).
/// كل شاشة ليها scope وDbContext خاص بيها (NavigationService)، فشاشات مختلفة
/// بتحمّل بالتوازي؛ الحد الأقصى للتوازي بيمنع تزاحم عشرات التحميلات على SQLite
/// والمعالج لما المستخدم يتنقل بسرعة، من غير ما يصفّ كل حاجة ورا تحميل بطيء واحد.
/// </summary>
public static class ScreenLoadGate
{
    private static readonly object Sync = new();

    // حد أقصى للتحميلات المتوازية من شاشات مختلفة (كل شاشة ليها DbContext خاص).
    // الانتظار async — الواجهة مش بتتعلّق.
    private const int MaxParallelLoads = 4;
    private static readonly SemaphoreSlim ParallelLoads = new(MaxParallelLoads, MaxParallelLoads);

    private static readonly Dictionary<object, Task> InFlight = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// علامة كل تنفيذ شغّال. الإخلاء من <see cref="InFlight"/> بيحصل بالعلامة مش بالمفتاح:
    /// تنفيذ قديم بيخلص بعد ما واحد جديد سجّل نفسه مكانه كان بيشيل الجديد من البوابة،
    /// فالبوابة تقول «مفيش تحميل شغّال» وفي الحقيقة فيه تحميل شغّال على نفس الشاشة.
    /// </summary>
    private static readonly Dictionary<object, object> Tokens = new(ReferenceEqualityComparer.Instance);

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

    /// <summary>فيه تحميل شغّال للمفتاح ده دلوقتي؟ — كاش الشاشات بيستخدمه قبل إخلاء شاشة.</summary>
    public static bool IsInFlight(object key)
    {
        lock (Sync)
        {
            return InFlight.TryGetValue(key, out var running) && !running.IsCompleted;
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
                LoadTrace.Gate("coalesce", key);
                return running;
            }

            Serilog.Log.Debug("load-gate start {Key} {Hash}", key.GetType().Name,
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key));
            LoadTrace.Gate("start", key);
            var token = new object();
            var task = ExecuteAsync(key, token, work);
            InFlight[key] = task;
            Tokens[key] = token;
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
            var token = new object();
            var next = RunAfterAsync(key, token, previous, work);
            InFlight[key] = next;
            Tokens[key] = token;
            return next;
        }
    }

    private static async Task RunAfterAsync(object key, object token, Task previous, Func<Task> work)
    {
        try
        {
            await previous.ConfigureAwait(true);
        }
        catch
        {
            // فشل التحميل السابق بيتسجل في الشل، ومش بيمنع اللي بعده.
        }

        await ExecuteAsync(key, token, work).ConfigureAwait(true);
    }

    private static async Task ExecuteAsync(object key, object token, Func<Task> work)
    {
        // الخروج من القفل قبل ما الشغل يبدأ: الحجز بيحصل جوه RunAsync، والتنفيذ بعديها.
        await Task.Yield();
        await ParallelLoads.WaitAsync().ConfigureAwait(true);
        try
        {
            await work();

            // الشاشة خلصت تحميل: دي الحالة الأصلية اللي Esc بيقارن بيها.
            // النداء هنا مرة واحدة، مش في ٣٧ شاشة — عشان محدش ينسى يسجّل البصمة.
            (key as AllamErp.Wpf.Shell.IUnsavedWork)?.MarkClean();
        }
        finally
        {
            Serilog.Log.Debug("load-gate end {Key} {Hash}", key.GetType().Name,
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key));
            LoadTrace.Gate("end", key);
            ParallelLoads.Release();
            lock (Sync)
            {
                // بس لو التنفيذ ده هو اللي مسجّل دلوقتي — تنفيذ قديم بيخلص متأخر
                // مايشيلش التنفيذ الجديد من البوابة.
                if (Tokens.TryGetValue(key, out var current) && ReferenceEquals(current, token))
                {
                    Tokens.Remove(key);
                    InFlight.Remove(key);
                }
            }
        }
    }
}
