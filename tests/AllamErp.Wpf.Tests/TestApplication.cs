using System;
using System.Windows.Threading;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// تطبيق WPF واحد للاختبارات كلها: الشاشات بتقرا موارد الثيم (AppFont وغيره) وقت التحميل،
/// ومينفعش يتعمل أكتر من Application واحد في نفس الـAppDomain. الاختبارات بتاخد نفس
/// الـApplication وبتسيب بعض، واللي عمله هو اللي بيقفله في الآخر.
/// </summary>
internal static class TestApplication
{
    private static bool _created;

    public static System.Windows.Application Ensure()
    {
        if (System.Windows.Application.Current is { } existing)
        {
            WpfThemeResources.Merge(existing);
            return existing;
        }

        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        WpfThemeResources.Merge(app);
        _created = true;
        return app;
    }

    /// <summary>بيقفل الـApplication اللي الاختبارات عملته، ويسيب أي واحد جاهز من بره.</summary>
    public static void ShutdownIfCreatedByTests(System.Windows.Application app)
    {
        if (!_created) return;

        _created = false;
        app.Shutdown();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    }
}
