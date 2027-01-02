using System.Linq;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using AllamErp.Wpf.Views;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// شريط العنوان بتاع نوافذ الدخول والتفعيل. النافذتين <c>WindowStyle="None"</c>، يعني ويندوز
/// مابقاش بيعمل السحب ولا أزرار التصغير والقفل — والاختبارات دي هي الدليل إن اللي بدّلهم شغال.
///
/// <para>النوع الأول بيشغّل نافذة WPF حقيقية وينده <see cref="AuthWindowBar"/> ويتأكد من الحالة.
/// النوع التاني بيقرا الـXAML كملف ويتأكد إن كل زرار في الشريط متوصّل بميثود موجودة فعلًا —
/// عشان لو حد غيّر اسم handler في الـXAML، الزرار ميبقاش ميّت في صمت.</para>
/// </summary>
public sealed class AuthWindowBarTests
{
    [Fact]
    public void Minimize_puts_a_real_window_in_the_minimized_state()
    {
        UiTestThread.Run(() =>
        {
            var window = OpenTestWindow();
            try
            {
                AuthWindowBar.Minimize(window);
                window.WindowState.Should().Be(WindowState.Minimized);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void ToggleMaximize_switches_between_maximized_and_normal()
    {
        UiTestThread.Run(() =>
        {
            var window = OpenTestWindow();
            try
            {
                AuthWindowBar.ToggleMaximize(window);
                window.WindowState.Should().Be(WindowState.Maximized);

                AuthWindowBar.ToggleMaximize(window);
                window.WindowState.Should().Be(WindowState.Normal);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Double_click_on_the_title_bar_switches_between_normal_and_maximized()
    {
        UiTestThread.Run(() =>
        {
            var window = OpenTestWindow();
            try
            {
                // ضغطة واحدة: مش دبل-كليك، فمفيش تبديل.
                AuthWindowBar.OnTitleBarPressed(window, 1, null).Should().BeFalse();
                window.WindowState.Should().Be(WindowState.Normal);

                // دبل-كليك: تكبير، وبعدها ترجيع.
                AuthWindowBar.OnTitleBarPressed(window, 2, null).Should().BeTrue();
                window.WindowState.Should().Be(WindowState.Maximized);

                AuthWindowBar.OnTitleBarPressed(window, 2, null).Should().BeTrue();
                window.WindowState.Should().Be(WindowState.Normal);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Close_actually_closes_the_window()
    {
        UiTestThread.Run(() =>
        {
            var window = OpenTestWindow();
            var closed = false;
            window.Closed += (_, _) => closed = true;

            AuthWindowBar.Close(window);

            closed.Should().BeTrue();
            window.IsVisible.Should().BeFalse();
        });
    }

    [Theory]
    [InlineData("LoginWindow.xaml", typeof(LoginWindow), "691")]
    [InlineData("ActivationWindow.xaml", typeof(ActivationWindow), "751")]
    public void Title_bar_is_wired_to_methods_that_exist(string fileName, Type windowType, string expectedHeight)
    {
        var xaml = ReadWindowXaml(fileName);

        // النافذة لازم تكون بلا شريط ويندوز.
        xaml.Should().Contain("WindowStyle=\"None\"");

        // الشريط ٣١ بكسل — نفس ارتفاع شريط ويندوز، مش رقم اعتباطي.
        xaml.Should().Contain("<RowDefinition Height=\"31\" />");

        // الارتفاع = مساحة التصميم + ٣١.
        xaml.Should().Contain($"Height=\"{expectedHeight}\"");

        // كل زرار في الشريط ليه Click بيشاور على ميثود موجودة في الـcode-behind.
        var clicks = Regex.Matches(xaml, @"Click=""([A-Za-z_][A-Za-z0-9_]*)""")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToList();
        clicks.Should().NotBeEmpty("الشريط فيه أزرار تصغير وقفل على الأقل");

        foreach (var handler in clicks)
        {
            windowType.GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic)
                .Should().NotBeNull($"الزرار بينده {handler} ولازم تكون موجودة في {windowType.Name}");
        }

        // السحب على الشريط نفسه.
        var dragHandler = Regex.Match(xaml, @"MouseLeftButtonDown=""([A-Za-z_][A-Za-z0-9_]*)""");
        dragHandler.Success.Should().BeTrue("الشريط لازم يكون قابل للسحب");
        windowType.GetMethod(dragHandler.Groups[1].Value, BindingFlags.Instance | BindingFlags.NonPublic)
            .Should().NotBeNull();
    }

    /// <summary>
    /// الضغط الفعلي على الزرار — مش بس إن الـhandler موجودة. بنفتح نافذة الدخول الحقيقية من
    /// حاوية DI، وبناخد زرار التصغير بالاسم، وبنضغطه عن طريق <c>InvokePattern</c> زي ما قارئ
    /// الشاشة بيعمل بالظبط. لو الـClick مش موصّلة بالـhandler، الاختبار ده بيسقط.
    /// </summary>
    [Fact]
    public void Pressing_the_minimize_button_through_automation_minimizes_the_real_window()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            using var scope = host.CreateScope();
            var window = scope.ServiceProvider.GetRequiredService<LoginWindow>();
            window.Show();
            try
            {
                // لفة واحدة عشان Loaded والـlayout يخلصوا قبل ما نضغط.
                Flush(window.Dispatcher);

                var button = window.FindName("CaptionMinimize") as Button;
                button.Should().NotBeNull("زرار التصغير لازم يكون موجود في شجرة النافذة");

                var peer = new ButtonAutomationPeer(button!);
                var invoke = peer.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
                invoke.Should().NotBeNull("زرار لازم يدعم InvokePattern");

                invoke!.Invoke();
                Flush(window.Dispatcher);

                window.WindowState.Should().Be(WindowState.Minimized);
            }
            finally
            {
                window.WindowState = WindowState.Normal;
                window.Close();
            }
        });
    }

    /// <summary>بتلف رسايل الـDispatcher لحد ما اللي في الطابور يخلص.</summary>
    private static void Flush(Dispatcher dispatcher) =>
        dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>
    /// النافذة مش بتعكس نفسها بنفسها: مفيش <c>ScaleX=-1</c> ولا <c>LayoutTransform</c>.
    /// لو الصورة طلعت معكوسة يبقى السبب في التصوير (PrintWindow) مش في التصميم.
    /// </summary>
    [Theory]
    [InlineData("LoginWindow.xaml")]
    [InlineData("ActivationWindow.xaml")]
    public void Window_never_mirrors_itself(string fileName)
    {
        var xaml = ReadWindowXaml(fileName);
        xaml.Should().NotContain("ScaleX=\"-1\"");
        xaml.Should().NotContain("LayoutTransform");
    }

    private static Window OpenTestWindow()
    {
        var window = new Window { Width = 240, Height = 160, WindowStyle = WindowStyle.None };
        window.Show();
        return window;
    }

    private static string ReadWindowXaml(string fileName)
    {
        // الاختبار بيشتغل من bin، فبنطلع لمجلد الريبو ونقرا الملف الأصلي مش نسخة.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src")))
            dir = dir.Parent;

        dir.Should().NotBeNull("مش لاقي جذر الريبو");
        var path = Path.Combine(dir!.FullName, "src", "AllamErp.Wpf", "Views", fileName);
        File.Exists(path).Should().BeTrue($"{path} لازم تكون موجودة");
        return File.ReadAllText(path);
    }
}
