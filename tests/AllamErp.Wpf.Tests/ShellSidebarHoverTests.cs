using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة دائمة لعيب القائمة الجانبية (v2.0.0): أنيميشنات الـXAML كانت بتستهدف
/// `(UIElement.RenderTransform)` من غير `Storyboard.TargetName`، فبتتنفذ على زرار
/// الـRenderTransform بتاعه null بدل جريد `Root`، وبترمي
/// InvalidOperationException: '[Unknown]' property does not point to a DependencyObject in path
/// أول ما الماوس يعدّي على بند والقائمة مفتوحة من محرر — والمستخدم يفقد اللي بيكتبه.
///
/// الاختبار بيمشي على كل قوالب أزرار القائمة ويتحقق من قاعدتين:
///  ١) أي أنيميشن على مسار RenderTransform لازم يكون له TargetName.
///  ٢) أي TargetName في ستوري بورد لازم يكون موجود فعلاً في القالب المطبّق.
/// وكمان بيرفع MouseEnter على البنود ويتأكد إن الشاشة المفتوحة فضلت زي ما هي.
/// </summary>
public sealed class ShellSidebarHoverTests
{
    [Fact]
    public void SidebarMotion_HasResolvableTargets_AndHoverKeepsTheOpenEditor()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            // الشريط بيقرأ موارد التطبيق (خط/ألوان/حركة)، فلازم نفس سلّم App.xaml قبل ما يتعمل.
            var app = System.Windows.Application.Current;
            if (app is null)
            {
                app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                WpfThemeResources.Merge(app);
            }
            else if (app.Resources.MergedDictionaries.Count == 0)
            {
                WpfThemeResources.Merge(app);
            }

            using var scope = host.CreateScope();
            var viewModel = scope.ServiceProvider.GetRequiredService<ShellViewModel>();
            var sidebar = new ShellSidebar { DataContext = viewModel };

            // من غير نافذة: قياس وترتيب على لوحة offscreen بيفكّ القوالب ويولّد بنود القائمة.
            var frame = new Border { Child = sidebar, Width = 1280, Height = 800 };
            frame.Measure(new Size(1280, 800));
            frame.Arrange(new Rect(0, 0, 1280, 800));
            frame.UpdateLayout();

            // السيناريو الأصلي: محرر مفتوح، وبعدها الماوس بيعدّي على بند.
            viewModel.ShowScreen("ItemCard");
            frame.UpdateLayout();
            var openView = viewModel.CurrentView;

            var buttons = FindAll<Button>(sidebar).ToList();
            buttons.Should().NotBeEmpty("القائمة لازم تكون ولّدت بنودها");

            var problems = new List<string>();
            var motionAnimations = 0;

            foreach (var button in buttons)
            {
                // ١) الحدث زي ما الماوس بيبعته — كود الشريط بيسمعه (OnPointerEnter).
                var enter = new System.Windows.Input.MouseEventArgs(
                    System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount)
                {
                    RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent,
                    Source = button
                };
                button.RaiseEvent(enter);

                var template = button.Template;
                if (template is null) continue;

                foreach (var trigger in template.Triggers.OfType<Trigger>())
                {
                    foreach (var begin in trigger.EnterActions.OfType<BeginStoryboard>()
                                 .Concat(trigger.ExitActions.OfType<BeginStoryboard>()))
                    {
                        var storyboard = begin.Storyboard;
                        if (storyboard is null) continue;

                        foreach (var timeline in storyboard.Children)
                        {
                            var path = Storyboard.GetTargetProperty(timeline)?.Path ?? string.Empty;
                            if (!path.Contains("RenderTransform", StringComparison.Ordinal)) continue;

                            motionAnimations++;
                            var target = Storyboard.GetTargetName(timeline);

                            if (string.IsNullOrEmpty(target))
                            {
                                problems.Add($"{Describe(button)}: أنيميشن على «{path}» من غير Storyboard.TargetName");
                                continue;
                            }

                            if (template.FindName(target, button) is null)
                            {
                                problems.Add($"{Describe(button)}: TargetName=\"{target}\" مش موجود في القالب");
                            }
                        }
                    }
                }
            }

            motionAnimations.Should().BeGreaterThan(0, "حركة تحويم الصف لازم تكون موجودة");
            problems.Should().BeEmpty("كل أنيميشن حركة لازم يستهدف عنصر موجود في القالب:\n" + string.Join("\n", problems));
            viewModel.CurrentView.Should().BeSameAs(openView, "الشاشة المفتوحة لازم تفضل زي ما هي");
        });
    }

    private static string Describe(Button button) =>
        $"{button.Name}{(string.IsNullOrEmpty(button.Name) ? "" : " ")}[{button.Style?.GetHashCode()}]";

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindAll<T>(child)) yield return nested;
        }
    }
}
