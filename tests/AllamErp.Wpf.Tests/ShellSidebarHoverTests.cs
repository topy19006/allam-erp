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
/// بوابة دائمة لعيب القائمة الجانبية: أنيميشنات الـXAML كانت بتستهدف
/// `(UIElement.RenderTransform)` من غير `Storyboard.TargetName`، فبتتنفذ على زرار
/// الـRenderTransform بتاعه null بدل جريد `Root`، وبترمي
/// InvalidOperationException: '[Unknown]' property does not point to a DependencyObject in path
/// أول ما الماوس يعدّي على بند والقائمة مفتوحة من محرر — والمستخدم يفقد اللي بيكتبه.
///
/// الاختبار بيعمل حاجتين: بيرفع MouseEnter على بنود القائمة زي ما بيحصل بالماوس،
/// وبيشغّل ستوري بورد الـTrigger بتاع IsMouseOver بنفس طريقة WPF (namescope القالب)
/// — وده بالظبط اللي كان بيرمي. وأي استثناء بيوقّع الاختبار.
/// </summary>
public sealed class ShellSidebarHoverTests
{
    [Fact]
    public void HoveringASidebarRow_RunsTheTemplateMotion_WithoutThrowing()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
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

            var rows = FindAll<Button>(sidebar).ToList();
            rows.Should().NotBeEmpty("القائمة لازم تكون ولّدت بنودها");

            var animationsStarted = 0;

            foreach (var row in rows)
            {
                // ١) الحدث زي ما الماوس بيبعته — كود الشريط بيسمعه (OnPointerEnter).
                var enter = new System.Windows.Input.MouseEventArgs(
                    System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount)
                {
                    RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent,
                    Source = row
                };
                row.RaiseEvent(enter);

                // ٢) الستوري بورد بتاع الـTrigger — نفس اللي WPF بينفّذه لما IsMouseOver يبقى true.
                var template = row.Template;
                if (template is null) continue;

                foreach (var trigger in template.Triggers.OfType<Trigger>())
                {
                    if (!ReferenceEquals(trigger.Property, UIElement.IsMouseOverProperty)) continue;
                    if (trigger.Value is not true) continue;

                    foreach (var begin in trigger.EnterActions.OfType<BeginStoryboard>())
                    {
                        var storyboard = begin.Storyboard;
                        if (storyboard is null) continue;

                        storyboard.Begin(row, template);
                        animationsStarted++;
                    }
                }
            }

            animationsStarted.Should().BeGreaterThan(0, "حركة تحويم الصف لازم تكون موجودة");
            viewModel.CurrentView.Should().BeSameAs(openView, "الشاشة المفتوحة لازم تفضل زي ما هي");
        });
    }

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
