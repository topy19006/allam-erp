using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.Theme;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة مؤثرات «ملموس»: ورقتا الأرقام (Effects.xaml / EffectsOff.xaml) لازم يفضلوا
/// متطابقين في المفاتيح، وأرقام السبرينج هي المتفق عليها (520/38 وتجاوز 4٪ للأزرار بس)،
/// وميزانية الحركة مابتعديش ٤٠ عنصر، والهيكل الرمادي بيحتفظ بشكله في وضع تقليل الحركة.
/// </summary>
public sealed class EffectsTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Both_effect_sheets_define_the_same_keys()
    {
        var on = Keys("Effects.xaml");
        var off = Keys("EffectsOff.xaml");

        on.Should().NotBeEmpty();
        off.Should().BeEquivalentTo(on, "وضع تقليل الحركة بيغيّر المدد بس — الشكل والفرش زي ما هما");
    }

    [Fact]
    public void Spring_numbers_match_the_approved_motion_spec()
    {
        var sheet = Sheet("Effects.xaml");

        Number(sheet, "FxSpringStiffness").Should().Be(520);
        Number(sheet, "FxSpringDamping").Should().Be(38);
        Number(sheet, "FxButtonOvershoot").Should().Be(0.04, "سبرينج B للأزرار بس: نفس السرعة بتجاوز ٤٪");
        Number(sheet, "FxMaxAnimated").Should().Be(40, "أقصى ٤٠ عنصر متحرك في اللحظة");
    }

    [Fact]
    public void Reduced_motion_sheet_falls_back_to_the_v6_durations()
    {
        var sheet = Sheet("EffectsOff.xaml");

        Milliseconds(sheet, "FxSpotlightFadeIn").Should().Be(90);
        Milliseconds(sheet, "FxSpotlightFadeOut").Should().Be(140);
        Milliseconds(sheet, "FxShimmerDuration").Should().Be(220);
    }

    [Fact]
    public void Effect_sheets_contain_no_storyboards()
    {
        foreach (var name in new[] { "Effects.xaml", "EffectsOff.xaml" })
        {
            Sheet(name).Descendants()
                .Where(element => element.Name.LocalName is "Storyboard" or "DoubleAnimation" or "DoubleAnimationUsingKeyFrames")
                .Should().BeEmpty($"{name}: الحركة في الكود بس — أنيميشن جوه ستايل بيرمي وقت التشغيل");
        }
    }

    [Fact]
    public void Motion_budget_stops_at_forty_animated_elements()
    {
        UiTestThread.Run(() =>
        {
            Effects.ResetForTests();
            ThemeService.AnimationOverride = true;
            Effects.SlowDeviceOverride = false;
            try
            {
                var granted = 0;
                for (var index = 0; index < 60; index++)
                {
                    if (Effects.TryEnter()) granted++;
                }

                granted.Should().Be(40);
                Effects.LiveAnimated.Should().Be(40);

                for (var index = 0; index < 40; index++) Effects.Leave();
                Effects.LiveAnimated.Should().Be(0);
            }
            finally
            {
                ThemeService.AnimationOverride = null;
                Effects.SlowDeviceOverride = null;
                Effects.ResetForTests();
            }
        });
    }

    [Fact]
    public void Motion_budget_returns_to_zero_when_a_screen_is_left_mid_entrance()
    {
        UiTestThread.Run(() =>
        {
            Effects.ResetForTests();
            ThemeService.AnimationOverride = true;
            Effects.SlowDeviceOverride = false;

            // إيجار المقعد بيتظبط على ٥٠ مللي بدل الافتراضي: الاختبار مايتعلقش بساعة النظام.
            var lease = TangibleMotion.SeatLease;
            TangibleMotion.SeatLease = TimeSpan.FromMilliseconds(50);
            try
            {
                // الـhost لازم يكون Panel: TangibleMotion بيقرا الأبناء من Panel/ScrollViewer/ContentControl
                // بس — Border (Decorator) مش من دول، فمفيش أهداف ومفيش حركة.
                var host = new Grid { Width = 600, Height = 200 };
                for (var index = 0; index < 3; index++)
                {
                    host.Children.Add(new Border { Height = 20 });
                }

                host.Measure(new Size(600, 200));
                host.Arrange(new Rect(0, 0, 600, 200));

                TangibleMotion.SetEntrance(host, true);
                host.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                Effects.LiveAnimated.Should().Be(3, "تلات عناصر دخلوا الميزانية");

                // «تنقّل»: الأنيميشن بيتلغى قبل ما يخلص، فـCompleted عمره ما بيتنادى.
                // قبل الإصلاح المقاعد كانت بتفضل محجوزة، وبعد ٤٠ تنقّل الحركة تقف خالص.
                foreach (var child in host.Children.OfType<Border>())
                {
                    child.BeginAnimation(UIElement.OpacityProperty, null);
                }

                // بنلف لحد ما المقاعد ترجع (بحد أقصى ٢ ثانية) — الرانر المشغول بيأخر التايمرز.
                var settle = DateTime.UtcNow.AddSeconds(2);
                while (Effects.LiveAnimated > 0 && DateTime.UtcNow < settle)
                {
                    UiTestThread.PumpUntil(
                        Dispatcher.CurrentDispatcher,
                        Task.Delay(TimeSpan.FromMilliseconds(100)));
                }

                Effects.LiveAnimated.Should().Be(
                    0,
                    "أي مسار دخل الميزانية لازم يخرج منها، حتى لو الأنيميشن اتلغى في نصه");
            }
            finally
            {
                ThemeService.AnimationOverride = null;
                Effects.SlowDeviceOverride = null;
                TangibleMotion.SeatLease = lease;
                Effects.ResetForTests();
            }
        });
    }

    [Fact]
    public void Skeleton_keeps_its_shape_and_runs_no_sweep_when_motion_is_reduced()
    {
        UiTestThread.Run(() =>
        {
            Effects.ResetForTests();
            ThemeService.AnimationOverride = false;
            Effects.SlowDeviceOverride = null;
            try
            {
                var skeleton = Host(new Skeleton { Rows = 4, RowHeight = 30 });

                Effects.Enabled.Should().BeFalse();
                Effects.LiveAnimated.Should().Be(0, "مفيش موجة في وضع تقليل الحركة");
                Bars(skeleton).Should().BeGreaterThan(4, "الأعمدة نفسها لازم تفضل موجودة — الشكل مايتغيّرش");
            }
            finally
            {
                ThemeService.AnimationOverride = null;
                Effects.ResetForTests();
            }
        });
    }

    [Fact]
    public void Skeleton_starts_exactly_one_sweep_when_motion_is_enabled()
    {
        UiTestThread.Run(() =>
        {
            Effects.ResetForTests();
            ThemeService.AnimationOverride = true;
            Effects.SlowDeviceOverride = false;
            try
            {
                var skeleton = Host(new Skeleton { Rows = 3, RowHeight = 30 });

                Effects.Enabled.Should().BeTrue();
                Effects.LiveAnimated.Should().Be(1, "الهيكل الواحد = عنصر متحرك واحد بس (شريط الموجة)");
                Bars(skeleton).Should().BeGreaterThan(3);
            }
            finally
            {
                ThemeService.AnimationOverride = null;
                Effects.SlowDeviceOverride = null;
                Effects.ResetForTests();
            }
        });
    }

    [Fact]
    public void Skeleton_card_variant_keeps_the_card_shape()
    {
        UiTestThread.Run(() =>
        {
            Effects.ResetForTests();
            ThemeService.AnimationOverride = false;
            try
            {
                var skeleton = Host(new Skeleton { Variant = SkeletonVariant.Card, RowHeight = 34 });

                Bars(skeleton).Should().BeGreaterThan(3, "كارت الهيكل: عنوان + رقم + سطرين");
            }
            finally
            {
                ThemeService.AnimationOverride = null;
                Effects.ResetForTests();
            }
        });
    }

    [Fact]
    public void Spotlight_without_an_adorner_layer_reports_false_and_never_throws()
    {
        UiTestThread.Run(() =>
        {
            Effects.ResetForTests();
            var card = new Border { Width = 200, Height = 100 };
            Spotlight.SetOn(card, true);

            Spotlight.ShowAt(card, new Point(50, 50), 0.5).Should().BeFalse("عنصر مش جوه نافذة: مفيش طبقة Adorner");
            Effects.LiveAnimated.Should().Be(0);
        });
    }

    private static Skeleton Host(Skeleton skeleton)
    {
        var host = new Border { Child = skeleton, Width = 700, Height = 260 };
        host.Measure(new Size(700, 260));
        host.Arrange(new Rect(0, 0, 700, 260));
        skeleton.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        return skeleton;
    }

    private static int Bars(DependencyObject root)
    {
        var count = 0;
        var children = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < children; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is Border) count++;
            count += Bars(child);
        }

        return count;
    }

    private static XDocument Sheet(string name) =>
        XDocument.Parse(File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Theme", name)));

    private static List<string> Keys(string name) => Sheet(name).Descendants()
        .Select(element => (string?)element.Attribute(Xaml + "Key"))
        .Where(key => !string.IsNullOrEmpty(key))
        .Select(key => key!)
        .ToList();

    private static double Number(XDocument sheet, string key) =>
        double.Parse(ValueOf(sheet, key), CultureInfo.InvariantCulture);

    private static double Milliseconds(XDocument sheet, string key) =>
        TimeSpan.Parse(ValueOf(sheet, key), CultureInfo.InvariantCulture).TotalMilliseconds;

    private static string ValueOf(XDocument sheet, string key) => sheet.Descendants()
        .First(element => (string?)element.Attribute(Xaml + "Key") == key)
        .Value
        .Trim();

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "AllamErp.Wpf", "Theme", "Effects.xaml");
            if (File.Exists(candidate)) return directory.FullName;
        }

        throw new DirectoryNotFoundException("مش لاقي جذر المشروع من " + AppContext.BaseDirectory);
    }
}
