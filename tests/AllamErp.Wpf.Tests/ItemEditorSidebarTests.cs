using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AllamErp.Application.Services;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// عيب تشغيل حقيقي (REF-20261230-124031-704C): فتح محرر الصنف والكتابة في «كود الصنف»
/// كان بيرمي InvalidOperationException بالمسار '(0).(1)[0].(2)' — يعني
/// (UIElement.RenderTransform).(TransformGroup.Children)[0].(ScaleTransform.ScaleX).
/// السبب: أنيميشن الـhover في قوالب أزرار القائمة الجانبية (ShellSidebar.xaml) كان بيحدد
/// TargetProperty من غير Storyboard.TargetName، فبيتنفّذ على الـButton (اللي RenderTransform
/// بتاعه null) بدل الجريد المسمّى اللي جواه الـTransformGroup. الشل بيعرض بانر الخطأ والمحرر بيتقفل.
///
/// الاختبارين هنا: واحد بيعيد سيناريو المستخدم على المحرر الحقيقي، وواحد بيحرس القاعدة نفسها
/// في XAML القائمة الجانبية — ده اللي كان هيمنع العيب من الأول.
/// </summary>
public sealed class ItemEditorSidebarTests
{
    [Fact]
    public void Item_editor_opens_and_typing_in_sku_keeps_it_open()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            var app = EnsureApplication();
            var dispatcher = Dispatcher.CurrentDispatcher;

            using var scope = host.CreateScope();
            var viewModel = new ItemEditorViewModel(scope.ServiceProvider.GetRequiredService<ItemService>());
            var window = new ItemEditorWindow(viewModel)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0
            };

            window.Show();
            UiTestThread.PumpUntil(dispatcher, Task.Delay(300));

            var sku = Find<TextBox>(window, box =>
                AutomationProperties.GetName(box) == "كود الصنف");
            sku.Should().NotBeNull("محرر الصنف لازم يكون فيه خانة «كود الصنف»");

            // الكتابة نفسها: الخانة مربوطة بـUpdateSourceTrigger=PropertyChanged
            sku!.Text = "SKU-0001";
            UiTestThread.PumpUntil(dispatcher, Task.Delay(200));

            viewModel.Sku.Should().Be("SKU-0001");
            window.IsVisible.Should().BeTrue("المحرر لازم يفضل مفتوح بعد الكتابة");
            viewModel.Message.Should().BeNullOrEmpty();

            window.Close();
            GC.KeepAlive(app);
        });
    }

    /// <summary>
    /// أي DoubleAnimation بيحرّك RenderTransform لازم يسمّي هدفه جوه القالب.
    /// من غيره WPF بيحاول يحرّك RenderTransform بتاع الـtemplated parent ويرمي
    /// InvalidOperationException وقت الـhover — ده العيب اللي وصل لمحمد في الفيديو.
    /// </summary>
    [Fact]
    public void Sidebar_render_transform_animations_must_name_their_target()
    {
        var file = FindRepoFile(Path.Combine("src", "AllamErp.Wpf", "Views", "ShellSidebar.xaml"));
        file.Should().NotBeNull("الاختبار لازم يلاقي ShellSidebar.xaml في الشجرة");

        var xaml = File.ReadAllText(file!);
        var offenders = Regex.Matches(xaml, "<DoubleAnimation\\b[^>]*>")
            .Select(match => match.Value)
            .Where(tag => tag.Contains("TargetProperty=\"(UIElement.RenderTransform)", StringComparison.Ordinal))
            .Where(tag => !tag.Contains("Storyboard.TargetName=", StringComparison.Ordinal))
            .ToList();

        offenders.Should().BeEmpty(
            "كل أنيميشن RenderTransform في ShellSidebar لازم يكون عليه Storyboard.TargetName "
            + "وإلا الـhover بيرمي InvalidOperationException بالمسار (0).(1)[0].(2). "
            + $"الأنيميشنات الناقصة: {offenders.Count}");
    }

    // «Application» هنا لازم تكون System.Windows.Application — فيه namespace اسمه AllamErp.Application
    // ومستورد فوق، فبيدوّر على النوع ويلاقي الـnamespace (CS0118).
    private static System.Windows.Application EnsureApplication()
    {
        if (System.Windows.Application.Current is { } running) return running;

        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        WpfThemeResources.Merge(app);
        return app;
    }

    private static T? Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        if (root is T typed && match(typed)) return typed;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = Find(VisualTreeHelper.GetChild(root, i), match);
            if (found is not null) return found;
        }

        return null;
    }

    private static string? FindRepoFile(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }

        return null;
    }
}
