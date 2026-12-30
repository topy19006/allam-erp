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
/// الاختبار بيفحص كل ستايلات أزرار الشريط بنيويًا (مش بالماوس، لأن IsMouseOver مش بيتفعّل
/// من حدث صناعي): أي أنيميشن على مسار RenderTransform لازم يكون له TargetName، وأي TargetName
/// لازم يكون موجود فعلاً في القالب المطبّق. وكمان بيتأكد إن الشريط بيتبني والشاشة المفتوحة
/// بتفضل زي ما هي.
/// </summary>
public sealed class ShellSidebarHoverTests
{
    private static readonly string[] ButtonStyles =
    {
        "SbRowButton", "SbChildButton", "SbGroupButton", "SbQuickButton",
        "SbPrimaryQuick", "SbIconButton", "SbSearchButton", "SbChevronButton"
    };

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

            var frame = new Border { Child = sidebar, Width = 1280, Height = 800 };
            frame.Measure(new Size(1280, 800));
            frame.Arrange(new Rect(0, 0, 1280, 800));
            frame.UpdateLayout();

            // السيناريو الأصلي: محرر مفتوح.
            viewModel.ShowScreen("ItemCard");
            frame.UpdateLayout();
            var openView = viewModel.CurrentView;

            var problems = new List<string>();
            var motionAnimations = 0;

            foreach (var key in ButtonStyles)
            {
                if (sidebar.TryFindResource(key) is not Style style) continue;

                var template = style.Setters.OfType<Setter>()
                    .FirstOrDefault(setter => ReferenceEquals(setter.Property, Control.TemplateProperty))
                    ?.Value as ControlTemplate;
                if (template is null) continue;

                // عنصر تحكم حقيقي بالقالب ده — عشان FindName يشتغل على namescope مطبّق.
                var probe = new Button { Style = style };
                probe.Measure(new Size(240, 40));
                probe.Arrange(new Rect(0, 0, 240, 40));
                probe.ApplyTemplate();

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
                                problems.Add($"{key}: أنيميشن على «{path}» من غير Storyboard.TargetName");
                                continue;
                            }

                            if (template.FindName(target, probe) is null)
                            {
                                problems.Add($"{key}: TargetName=\"{target}\" مش موجود في القالب");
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
}
