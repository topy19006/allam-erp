using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AllamErp.Wpf.Theme;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// محرك السبرينج (v7): الأرقام اللي في ورقة الحركة، والمدد المقاسة من التكامل نفسه،
/// وسقف الأربعين عنصر، وطريق الرجوع لمدد v6 لما الحركة الجديدة ماتقدرش تشتغل،
/// وانتقال الشاشة على مسار السبرينج.
///
/// الساعة بتتمشي بإيد الاختبار (SpringMotion.Advance) فالمدد بتتقاس بساعة المحرك
/// نفسها — مفيش انتظار ولا اعتماد على معدل إطارات الماكينة.
/// </summary>
[Collection("spring-motion")]
public sealed class SpringMotionTests
{
    [Fact]
    public void MotionTokens_match_the_approved_sheet()
    {
        // سبرينج A
        MotionTokens.SurfaceStiffness.Should().Be(520);
        MotionTokens.SurfaceDamping.Should().Be(38);
        // سبرينج B — نفس السرعة بتجاوز ٤٪
        MotionTokens.ButtonStiffness.Should().Be(520);
        MotionTokens.ButtonOvershoot.Should().Be(0.04);
        // انتقال الشاشة
        MotionTokens.ScreenMs.Should().Be(260);
        MotionTokens.ScreenExitMs.Should().Be(90);
        MotionTokens.ScreenOffsetPx.Should().Be(12);
        // مدد v6 — طريق الرجوع
        MotionTokens.LegacyFastMs.Should().Be(90);
        MotionTokens.LegacyBaseMs.Should().Be(140);
        MotionTokens.LegacySlowMs.Should().Be(220);
    }

    [Fact]
    public void Surface_spring_reaches_its_target_in_about_260ms_without_overshoot()
    {
        // القياس الفعلي لـ520/38: ٢١٦ms على خطوات ٤ms (الورقة بتقول ٢٦٠).
        var settle = MotionTokens.SettleMs(SpringProfile.Surface);
        settle.Should().BeInRange(180, 290, "سبرينج A لازم يوصل في حدود ٢٦٠ms المعتمدة");

        var overshoot = SpringSolver.PeakOvershoot(MotionTokens.SurfaceStiffness, MotionTokens.SurfaceDamping);
        overshoot.Should().BeLessThan(0.01, "سبرينج A من غير تجاوز (أقل من ١٪)");
    }

    [Fact]
    public void Button_spring_overshoots_by_about_four_percent()
    {
        var (stiffness, damping) = MotionTokens.For(SpringProfile.Button);
        var overshoot = SpringSolver.PeakOvershoot(stiffness, damping);

        overshoot.Should().BeInRange(0.03, 0.05, "سبرينج B تجاوزه ٤٪ زي الورقة");
        MotionTokens.SettleMs(SpringProfile.Button).Should().BeInRange(250, 340,
            "B نفس سرعة A — أطول شوية بس لأن التجاوز بياخد وقت يهدى");
    }

    [Fact]
    public void Attach_moves_opacity_to_the_target_and_releases_the_element()
    {
        WithMotion(() =>
        {
            var border = new Border { Opacity = 0 };
            var finished = false;

            SpringMotion.Attach(border, SpringProperty.Opacity, 1, SpringProfile.Surface, 0, () => finished = true);

            SpringMotion.ActiveElements.Should().Be(1);
            SpringMotion.SpringsStarted.Should().Be(1);
            border.Opacity.Should().Be(0, "الحركة بتبدأ من القيمة الحالية");

            Advance(40);

            border.Opacity.Should().BeApproximately(1, 0.001);
            finished.Should().BeTrue("onCompleted لازم تتنادى لما السبرينج يستقر");
            SpringMotion.IsRunning.Should().BeFalse("المحرك بيسيب العنصر بعد ما يخلص");
        });
    }

    [Fact]
    public void No_more_than_40_elements_animate_at_once()
    {
        WithMotion(() =>
        {
            var elements = new List<Border>();
            for (var i = 0; i < 45; i++)
            {
                var border = new Border { Opacity = 0 };
                elements.Add(border);
                SpringMotion.Attach(border, SpringProperty.Opacity, 1);
            }

            PerformanceGuard.MaxAnimatedElements.Should().Be(40);
            SpringMotion.ActiveElements.Should().Be(40, "السقف ٤٠ عنصر متحرك في اللحظة");
            SpringMotion.SpringsStarted.Should().Be(40);
            SpringMotion.LegacyStarts.Should().Be(5, "الخمسة اللي عدّوا السقف أخدوا مدد v6");
            PerformanceGuard.Rejected.Should().Be(5);
        });
    }

    [Fact]
    public void ReducedMotion_uses_the_v6_durations_from_the_sheet()
    {
        WithMotion(() =>
        {
            ReducedMotion.Force(true);
            ReducedMotion.IsEnabled.Should().BeTrue();

            // الورقة الشغّالة (Motion.xaml) بتقول 90/140/220
            MotionTokens.LegacyDuration(SpringProfile.Button).TimeSpan.TotalMilliseconds.Should().Be(90);
            MotionTokens.LegacyDuration(SpringProfile.Surface).TimeSpan.TotalMilliseconds.Should().Be(140);
            MotionTokens.LegacyDuration(SpringProfile.Screen).TimeSpan.TotalMilliseconds.Should().Be(220);

            var border = new Border { Opacity = 0 };
            SpringMotion.Attach(border, SpringProperty.Opacity, 1, SpringProfile.Surface);

            SpringMotion.SpringsStarted.Should().Be(0, "مفيش سبرينج لما «تقليل الحركة» مفعّل");
            SpringMotion.LegacyStarts.Should().Be(1);
            SpringMotion.SpringsAvailable.Should().BeFalse();
        });
    }

    [Fact]
    public void ASlowDevice_falls_back_to_the_v6_durations()
    {
        WithMotion(() =>
        {
            PerformanceGuard.ForceSlowDevice(true);

            var border = new Border { Opacity = 0 };
            SpringMotion.Attach(border, SpringProperty.Opacity, 1, SpringProfile.Button);

            SpringMotion.SpringsStarted.Should().Be(0);
            SpringMotion.LegacyStarts.Should().Be(1);
        });
    }

    [Fact]
    public void A_streak_of_slow_frames_marks_the_device_slow()
    {
        WithMotion(() =>
        {
            PerformanceGuard.SlowDevice.Should().BeFalse();

            for (var i = 0; i < PerformanceGuard.SlowFrameStreak; i++)
                PerformanceGuard.Observe(TimeSpan.FromMilliseconds(50));

            PerformanceGuard.SlowDevice.Should().BeTrue("٢٤ إطار أبطأ من ٣٦ms = جهاز بطيء");
            PerformanceGuard.LastFrameMs.Should().Be(50);
        });
    }

    [Fact]
    public void SpringEasingFunction_eases_with_the_spring_curve()
    {
        WithMotion(() =>
        {
            var ease = new SpringEasingFunction
            {
                Stiffness = MotionTokens.SurfaceStiffness,
                Damping = MotionTokens.SurfaceDamping
            };

            ease.Ease(0).Should().BeApproximately(0, 1e-6);
            ease.Ease(1).Should().BeApproximately(1, 1e-6);
            ease.Ease(0.5).Should().BeApproximately(
                SpringCurve.Value(0.5, MotionTokens.SurfaceStiffness, MotionTokens.SurfaceDamping), 1e-6,
                "منحنى XAML لازم يطابق منحنى المحرك بالظبط");
        });
    }

    [Fact]
    public void ScreenTransition_ends_at_identity_and_reports_the_spring_duration()
    {
        WithMotion(() =>
        {
            var (host, ghost) = TransitionHosts();
            var reported = -1;
            void OnCompleted(int milliseconds) => reported = milliseconds;

            MotionEngine.TransitionCompleted += OnCompleted;
            try
            {
                MotionEngine.Transition(host, ghost, null);
                Advance(40);
            }
            finally
            {
                MotionEngine.TransitionCompleted -= OnCompleted;
            }

            reported.Should().BeInRange(190, 340, "انتقال الشاشة سبرينج ٢٦٠ms (المقاس ٢١٦)");
            SpringMotion.SpringsStarted.Should().BeGreaterOrEqualTo(4);

            host.Opacity.Should().BeApproximately(1, 0.001);
            ghost.Source.Should().BeNull("اللقطة بتتمسح بعد الانتقال");

            var group = host.RenderTransform as TransformGroup;
            group.Should().NotBeNull();
            ((TranslateTransform)group!.Children[0]).Y.Should().BeApproximately(0, 0.01);
            ((ScaleTransform)group.Children[1]).ScaleX.Should().BeApproximately(1, 0.001);
        });
    }

    [Fact]
    public void ScreenTransition_uses_the_v6_storyboard_when_motion_is_reduced()
    {
        WithMotion(() =>
        {
            ReducedMotion.Force(true);
            var (host, ghost) = TransitionHosts();

            MotionEngine.Transition(host, ghost, null);

            SpringMotion.SpringsStarted.Should().Be(0, "طريق الرجوع مش سبرينج");
            // في طريق v6 الشاشة القديمة بتخرج من فوق ٨px والشاشة الجديدة بتبدأ مخفية
            host.Opacity.Should().Be(0);
        });
    }

    [Fact]
    public void The_motion_sheet_uses_the_spring_curve_and_has_no_cubic_ease()
    {
        var theme = Path.Combine(RepoRoot(), "src", "AllamErp.Wpf", "Theme");

        var sheet = File.ReadAllText(Path.Combine(theme, "Motion.xaml"));
        sheet.Should().Contain("SpringEasingFunction", "ورقة الحركة بقت على منحنى السبرينج");
        sheet.Should().NotContain("<CubicEase", "مفيش عنصر CubicEase في ورقة الحركة");

        // ورقة «تقليل الحركة» بتفضل فيها نفس المفاتيح عشان التبديل يشتغل من غير كسر
        var reduced = File.ReadAllText(Path.Combine(theme, "MotionOff.xaml"));
        reduced.Should().Contain("x:Key=\"EaseOut\"");
    }

    // ===================== مساعدات =====================

    /// <summary>يشغّل الجسم على خيط STA بحركة مفعّلة وساعة محرك يدوية، وبيرجّع كل حاجة زي ما كانت.</summary>
    private static void WithMotion(Action body)
    {
        UiTestThread.Run(() =>
        {
            var previousOverride = ThemeService.AnimationOverride;
            ThemeService.AnimationOverride = true;
            ReducedMotion.Force(false);
            SpringMotion.Reset();
            PerformanceGuard.Reset();

            try
            {
                body();
            }
            finally
            {
                MotionEngine.FinishActive();
                SpringMotion.Reset();
                PerformanceGuard.Reset();
                ReducedMotion.Force(null);
                ThemeService.AnimationOverride = previousOverride;
            }
        });
    }

    private static void Advance(int frames)
    {
        for (var i = 0; i < frames; i++) SpringMotion.Advance(TimeSpan.FromMilliseconds(16));
    }

    private static (ContentControl Host, Image Ghost) TransitionHosts()
    {
        var host = new ContentControl();
        host.Measure(new Size(800, 600));
        host.Arrange(new Rect(0, 0, 800, 600));

        var ghost = new Image { Source = BlankBitmap() };
        return (host, ghost);
    }

    private static BitmapSource BlankBitmap()
    {
        var pixels = new byte[4 * 4 * 4];
        return BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, pixels, 4 * 4);
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AllamErp.sln"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
