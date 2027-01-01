using System.Windows;
using AllamErp.Application.Services;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views;
using Serilog;

namespace AllamErp.Wpf.Services;

/// <summary>
/// غلاف آمن لمعالجات الأحداث: بدل <c>async void</c> اللي أي استثناء جواه بيقفل البرنامج،
/// الشغل بيتشغّل في Task والاستثناء بيتحوّل لرسالة عربية برقم مرجعي على شريط الخطأ في الشل
/// (ونفس الرسالة على MessageBox لو الشل لسه مش جاهز)، والتفاصيل التقنية بتتسجل في سجل الأخطاء.
/// </summary>
public static class UiTask
{
    /// <summary>بيشغّل العملية في الخلفية من غير ما يمسك الواجهة — الاستثناء مش هيوصل للبرنامج.</summary>
    public static void Run(Func<Task> work, string screen = "Screen")
    {
        ArgumentNullException.ThrowIfNull(work);
        // نفس الشاشة ما بتتحمّلش مرتين في نفس الوقت (Loaded + تحديث + إعادة تحميل كاش)
        // لأن الاتنين بيقروا من نفس الـDbContext.
        var key = ScreenLoadGate.KeyOf(work.Target is FrameworkElement element ? element : (object)screen);
        _ = ScreenLoadGate.RunAsync(key, () => GuardAsync(work, screen));
    }

    /// <summary>
    /// قفل واحد لكل عمليات الشاشات: الـDbContext واحد لكل نطاق، و«عملية تانية ابدأت على نفس
    /// الـcontext» كانت بتوقع شاشات لما المستخدم يدوس بسرعة بين شاشتين.
    /// </summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static async Task GuardAsync(Func<Task> work, string screen)
    {
        await Gate.WaitAsync();
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            // المستخدم قفل الشاشة أو غيّر الفلتر — مفيش خطأ يستحق رسالة.
        }
        catch (Exception ex)
        {
            Report(ex, screen);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// تشغيل تحميل من جوه الـViewModel (تغيير فلتر، إعادة قراءة) بنفس معالجة الأخطاء —
    /// من غير بوابة UiTask.Run العامة. قبل كده كان `_ = LoadAsync()` بيسيب أي استثناء
    /// في Task محدش بيقراه، فالشاشة كانت تفضل فاضية والخطأ مايتقالش خالص.
    /// </summary>
    public static void Fire(Func<Task> work, string screen)
    {
        ArgumentNullException.ThrowIfNull(work);
        _ = FireAsync(work, screen);

        static async Task FireAsync(Func<Task> work, string screen)
        {
            try
            {
                await work();
            }
            catch (OperationCanceledException)
            {
                // المستخدم غيّر الفلتر أو قفل الشاشة — مفيش خطأ يستحق رسالة.
            }
            catch (Exception ex)
            {
                Report(ex, screen);
            }
        }
    }

    /// <summary>نفس المعالجة بس متاحة لو الشاشة عايزة تمسك الخطأ بنفسها.</summary>
    public static void Report(Exception exception, string screen)
    {
        var friendly = FriendlyErrors.Describe(exception, screen);
        Log.Error(exception, "UI handler {Screen} {Reference} loads={Loads}", screen, friendly.Reference,
            ScreenLoadGate.Snapshot());

        if (System.Windows.Application.Current?.MainWindow is ShellWindow { DataContext: ShellViewModel shell })
        {
            // الرسالة من غير الرقم المرجعي جواها — الرقم بيظهر في سطر لوحده تحت الرسالة
            // وبيكون هو نفسه اللي في السجل (قبل كده كان في رقمين مختلفين لنفس الخطأ).
            shell.ShowError($"{friendly.Message} — {friendly.Action}", null, friendly.Reference,
                string.IsNullOrWhiteSpace(AllamErp.Wpf.App.LogFolder) ? null : AllamErp.Wpf.App.LogFolder);
            return;
        }

        MessageBox.Show(friendly.Display, "علام تكستايل", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
