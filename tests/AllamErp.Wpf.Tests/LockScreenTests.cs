using System.Windows;
using System.Windows.Threading;
using AllamErp.Wpf.Views;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// شاشة القفل (بند ٨) شاشة ما قبل الدخول: لو وقعت، الشاشة بتقفل ومفيش طريق لفك القفل.
/// الاختبار بيفتحها فعلاً (Show) بموارد الثيم زي التطبيق، ويتأكد إنها ظاهرة، وبعدين يقفلها.
/// </summary>
public sealed class LockScreenTests
{
    [Fact]
    public void LockScreen_Opens_WithTheInjectedScopeFactory()
    {
        using var host = new ScreenHost();
        UiTestThread.Run(() =>
        {
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            WpfThemeResources.Merge(app);

            var dispatcher = Dispatcher.CurrentDispatcher;
            using var scope = host.CreateScope();
            var window = new LockWindow(scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>())
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0
            };

            window.Show();
            UiTestThread.PumpUntil(dispatcher, Task.Delay(400));

            window.IsVisible.Should().BeTrue();
            window.Close();
            app.Shutdown();
        });
    }
}
