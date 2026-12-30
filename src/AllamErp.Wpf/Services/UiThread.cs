using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace AllamErp.Wpf.Services;

/// <summary>
/// تشغيل عملية على ثريد الواجهة بسياق تنفيذ مربوط بالـDispatcher: كل await جوه العملية بيرجع
/// على نفس الثريد، زي ما بيحصل في التطبيق لما الضغط بييجي من الشاشة.
/// الـViewModel بيطلب ده صراحةً بدل ما يستنى سياق عشوائي — من غير كده (مضيف مفيهوش
/// SynchronizationContext، زي أداة اللقطات اللي بتنادي الأمر بره لفة الـDispatcher) الـcontinuation
/// بيروح على ثريد من الـpool، وأي تعديل على ObservableCollection متربط بـCollectionView بيرمي
/// «This type of CollectionView does not support changes to its SourceCollection from a thread
/// different from the Dispatcher thread».
/// </summary>
public static class UiThread
{
    /// <summary>العملية بتتنفذ على الـDispatcher، وكل await جواها بيرجع عليه.</summary>
    public static Task RunAsync(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var dispatcher = UsableDispatcher();
        if (dispatcher is null) return work();
        if (dispatcher.CheckAccess()) return WithDispatcherContextAsync(work, dispatcher);

        return dispatcher.InvokeAsync(() => WithDispatcherContextAsync(work, dispatcher)).Task.Unwrap();
    }

    /// <summary>نفس <see cref="RunAsync(Func{Task})"/> بس بنتيجة.</summary>
    public static Task<T> RunAsync<T>(Func<Task<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var dispatcher = UsableDispatcher();
        if (dispatcher is null) return work();
        if (dispatcher.CheckAccess()) return WithDispatcherContextAsync(work, dispatcher);

        return dispatcher.InvokeAsync(() => WithDispatcherContextAsync(work, dispatcher)).Task.Unwrap();
    }

    /// <summary>
    /// الـDispatcher اللي بيتنفذ عليه الشغل: اللي مالك الثريد الحالي الأول (الشاشة والتطبيق
    /// وأي مضيف بيمشي على ثريد واجهة)، وبعده اللي مالك التطبيق. مايصحش نروح لـDispatcher
    /// ثريد تاني حتى لو Application.Current بيشاور عليه — الشغل بيتحط في طابوره ومحدش بيلفّه.
    /// </summary>
    private static Dispatcher? UsableDispatcher()
    {
        var current = Dispatcher.FromThread(Thread.CurrentThread);
        if (current is { HasShutdownStarted: false, HasShutdownFinished: false }) return current;

        var application = System.Windows.Application.Current?.Dispatcher;
        // الـDispatcher اللي ثريده خلص خلاص (زي مضيف اختبار قفل تطبيقه) مش هيشتغل أبدًا،
        // والشغل اللي بيتحط في طابوره بيعلّق للأبد — فمش بنروح له.
        return application is { HasShutdownStarted: false, HasShutdownFinished: false } && application.Thread.IsAlive
            ? application
            : null;
    }

    private static async Task WithDispatcherContextAsync(Func<Task> work, Dispatcher dispatcher)
    {
        var previous = SynchronizationContext.Current;
        var changed = previous is not DispatcherSynchronizationContext;
        if (changed) SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try
        {
            await work();
        }
        finally
        {
            if (changed) SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static async Task<T> WithDispatcherContextAsync<T>(Func<Task<T>> work, Dispatcher dispatcher)
    {
        var previous = SynchronizationContext.Current;
        var changed = previous is not DispatcherSynchronizationContext;
        if (changed) SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try
        {
            return await work();
        }
        finally
        {
            if (changed) SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}
