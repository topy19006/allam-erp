using System.Windows;
using System.Windows.Threading;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Services;

/// <summary>
/// حارس الترخيص وقت التشغيل: البرنامج في المصنع بيفضل مفتوح من الصبح للمغرب، فلو الاشتراك خلص
/// وهو شغال، الشاشة لازم تطلع لوحدها — من غير ما حد يعمل حاجة ومن غير ما يقفل البرنامج ويفتحه.
/// بيتأكد كل دقيقة، وأول ما الحالة تبقى «مقفول» بيفتح شاشة القفل **فوق** الشاشة الحالية.
/// الشاشة اللي تحتها بتفضل زي ما هي (الفاتورة اللي في نص الإدخال مش بتضيع)، بس مش بتتقفل
/// غير بتفعيل ناجح.
/// </summary>
public static class LicenseLockWatcher
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    private static DispatcherTimer? _timer;
    private static bool _showing;

    public static void Start(IServiceScopeFactory scopes)
    {
        if (_timer is not null) return;

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Interval };
        _timer.Tick += (_, _) => Check(scopes);
        _timer.Start();
    }

    /// <summary>فحصة واحدة — بتتنادى من المؤقت، وبتستخدم في التست كمان.</summary>
    public static void Check(IServiceScopeFactory scopes)
    {
        if (_showing) return;

        try
        {
            using var scope = scopes.CreateScope();
            var license = scope.ServiceProvider.GetRequiredService<ILicenseService>();
            if (!license.IsReadOnly) return;

            _showing = true;
            try
            {
                // System.Windows.Application بالكامل: الملف فيه using لـAllamErp.Application فـApplication
                // بيتحلّ على الـnamespace بتاعنا مش على WPF.
                var owner = System.Windows.Application.Current?.MainWindow;
                var window = new LicenseLockWindow(license, scopes);
                if (owner is not null && owner.IsLoaded && !ReferenceEquals(owner, window)) window.Owner = owner;
                window.ShowDialog();
            }
            finally
            {
                _showing = false;
            }
        }
        catch (Exception ex)
        {
            // الحارس نفسه مايوقعش البرنامج: لو الفحص فشل، بنحاول تاني في الدقيقة اللي بعدها.
            _showing = false;
            Swallow.Note(ex, "LicenseLockWatcher.Check");
        }
    }

    public static void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }
}
