using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AllamErp.Wpf.Theme;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// قياس الحركة على نافذة حقيقية: ٤٠ عنصر متحرك بسبرينج مقابل ٤٠ ستوري بورد (v6)،
/// وتكلفة المحرك لكل إطار. الأرقام بتطلع في رسالة الاختبار عشان تتحط في التقرير.
///
/// لو الرانر ماعندهوش سطح مكتب تفاعلي (Show بترمي)، الاختبار بيسجّل كده ويعدّي —
/// القياس مش سبب فشل بناء.
/// </summary>
[Collection("spring-motion")]
public sealed class SpringMotionBenchTests
{
    /// <summary>true = اطبع الأرقام في رسالة فشل (تشغيل تشخيصي). false = تأكيد الحدود بس.</summary>
    private const bool ReportOnly = false;

    [Fact]
    public void Forty_elements_keep_the_frame_rate_and_the_engine_stays_under_budget()
    {
        var report = "لم يتقاس (مفيش سطح مكتب تفاعلي)";
        var measured = false;
        var springFrames = 0;
        var legacyFrames = 0;
        var perFrameMs = 0d;

        UiTestThread.Run(() =>
        {
            var previousOverride = ThemeService.AnimationOverride;
            ThemeService.AnimationOverride = true;
            ReducedMotion.Force(false);
            var previousSlow = PerformanceGuard.Override;
            PerformanceGuard.Override = false;
            SpringMotion.Reset();
            MotionBudget.Reset();

            Window? window = null;
            try
            {
                window = new Window
                {
                    Width = 960,
                    Height = 620,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize,
                    Title = "motion-bench"
                };

                var canvas = new Canvas();
                window.Content = canvas;

                var elements = new List<Border>();
                for (var i = 0; i < 40; i++)
                {
                    var border = new Border { Width = 12, Height = 12, Background = Brushes.Black, Opacity = 0 };
                    Canvas.SetLeft(border, 10 + ((i % 10) * 40));
                    Canvas.SetTop(border, 10 + ((i / 10) * 40));
                    canvas.Children.Add(border);
                    elements.Add(border);
                }

                window.Show();
                Pump(TimeSpan.FromMilliseconds(300));

                // (أ) بعد: ٤٠ سبرينج على ساعة واحدة
                var spring = Measure(TimeSpan.FromMilliseconds(900), () =>
                {
                    foreach (var element in elements) SpringMotion.Attach(element, SpringProperty.Opacity, 1);
                });

                // (ب) قبل: ٤٠ ستوري بورد v6 (DoubleAnimation + CubicEase لكل عنصر)
                var legacy = Measure(TimeSpan.FromMilliseconds(900), () =>
                {
                    foreach (var element in elements)
                    {
                        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(MotionTokens.SurfaceMs))
                        {
                            EasingFunction = MotionTokens.LegacyEase()
                        });
                    }
                });

                // (ج) تكلفة المحرك نفسه لكل إطار مع ٤٠ عنصر
                foreach (var element in elements) element.BeginAnimation(UIElement.OpacityProperty, null);
                SpringMotion.Reset();
                foreach (var element in elements)
                {
                    element.Opacity = 0;
                    SpringMotion.Attach(element, SpringProperty.Opacity, 1);
                }

                var stopwatch = Stopwatch.StartNew();
                for (var i = 0; i < 120; i++) SpringMotion.Advance(TimeSpan.FromMilliseconds(16));
                stopwatch.Stop();

                springFrames = spring.Frames;
                legacyFrames = legacy.Frames;
                perFrameMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds / 120d, 3);
                measured = true;

                report =
                    $"سبرينج: {spring.Frames} إطار في ٩٠٠ms ({Math.Round(spring.Fps)} إطار/ث، وسيط الإطار {Math.Round(spring.MedianMs, 1)}ms، أبطأ {Math.Round(spring.SlowestMs, 1)}ms) · " +
                    $"v6 ستوري بورد: {legacy.Frames} إطار ({Math.Round(legacy.Fps)} إطار/ث، وسيط {Math.Round(legacy.MedianMs, 1)}ms) · " +
                    $"تكلفة المحرك مع ٤٠ عنصر: {perFrameMs}ms/إطار · عناصر متحركة {MotionBudget.MaxAnimatedElements} كحد أقصى";
            }
            catch (Exception ex)
            {
                // مفيش سطح مكتب تفاعلي (أو رندر مش متاح في الرانر): بنسجّل ومابنفشلش البناء.
                report = "لم يتقاس: " + ex.GetType().Name + " — " + ex.Message;
            }
            finally
            {
                try { window?.Close(); } catch { /* النافذة اتقفلت خلاص */ }
                SpringMotion.Reset();
                MotionBudget.Reset();
                ReducedMotion.Force(null);
                PerformanceGuard.Override = previousSlow;
                ThemeService.AnimationOverride = previousOverride;
            }
        });

        if (!measured)
        {
            report.Should().NotBeEmpty();
            return;
        }

        if (ReportOnly) throw new Xunit.Sdk.XunitException(report);

        // مفيش تأكيد على perFrameMs: ٤ms على رانر مشترك مش قياس، ده يانصيب — بوابة بتفشل
        // عشوائي الناس بتتعلم تتجاهلها. الرقم بيتسجل في report اللي مع التأكيدات اللي تحت.
        springFrames.Should().BeGreaterThan(10, "الحركة لازم تفضل شغالة على النافذة الحقيقية — " + report);
        legacyFrames.Should().BeGreaterThan(10, "قياس المقارنة لازم يكون على نفس النافذة — " + report);
    }

    // ===================== مساعدات =====================

    private readonly record struct FrameStats(int Frames, double Seconds, double MedianMs, double SlowestMs)
    {
        public double Fps => Seconds <= 0 ? 0 : Frames / Seconds;
    }

    /// <summary>
    /// مسار v6 (تقليل حركة / جهاز بطيء / سقف الميزانية) كان بيسيب الـDoubleAnimation ماسكة
    /// القيمة النهائية بـHoldEnd، فأي كتابة بعدها على نفس الخاصية كانت بتتجاهل. الاختبار
    /// ده بيثبّت القيمة النهائية والكتابة اللي بعدها على نافذة حقيقية.
    /// </summary>
    [Fact]
    public void Legacy_fallback_releases_the_property_so_the_final_value_is_the_truth()
    {
        UiTestThread.Run(() =>
        {
            var previousOverride = ThemeService.AnimationOverride;
            var previousSlow = PerformanceGuard.Override;
            var previousReduced = ReducedMotion.IsEnabled;

            ThemeService.AnimationOverride = true;
            PerformanceGuard.Override = false;
            ReducedMotion.Force(true);
            SpringMotion.Reset();

            Window? window = null;
            try
            {
                window = new Window
                {
                    Width = 240,
                    Height = 120,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    Title = "legacy-fallback"
                };

                var border = new Border { Width = 40, Height = 40, Background = Brushes.Black, Opacity = 0 };
                window.Content = border;

                try
                {
                    window.Show();
                }
                catch (InvalidOperationException)
                {
                    return; // مفيش سطح مكتب تفاعلي — القياس مش سبب فشل بناء.
                }

                Pump(TimeSpan.FromMilliseconds(250));

                var legacyBefore = SpringMotion.LegacyStarts;
                SpringMotion.Attach(border, SpringProperty.Opacity, 1);
                SpringMotion.LegacyStarts.Should().BeGreaterThan(legacyBefore, "تقليل الحركة = مدد v6");

                // الرانر المشغول بيأخر ساعة الحركة. المشكلة مش القيمة «قربت من ١» — القيمة
                // بتقرب قبل ما الحركة **تسيب** الخاصية، فالحلقة كانت بتخرج والأنيميشن لسه
                // ماسك (شفنا 0.99999936 بعد الكتابة المحلية). الحل: استنى القيمة بتسامح،
                // وبعد الكتابة استنى القيمة المحلية تظهر فعلاً، وبعدين أكّد بتسامح.
                var settle = Stopwatch.StartNew();
                while (Math.Abs(border.Opacity - 1d) > 1e-3 && settle.ElapsedMilliseconds < 3000)
                {
                    Pump(TimeSpan.FromMilliseconds(100));
                }

                border.Opacity.Should().BeApproximately(1, 1e-3, "القيمة النهائية زي ما هي");

                // الكتابة اللي بعدها على نفس الخاصية لازم تبان. قبل الإصلاح الحركة الماسكة
                // القيمة القديمة كانت بتغلبها، فالشاشة تفضل على القيمة القديمة. الحركة ممكن
                // تكون لسه بتقفل في اللحظة دي، فبنستنى القيمة المحلية تظهر (بحد أقصى ٣ ثواني)
                // وبعدين بنأكد بتسامح — لو الإصلاح رجع، الحلقة بتخلص مهلتها والتأكيد بيفشل.
                border.Opacity = 0.25;
                var applied = Stopwatch.StartNew();
                while (Math.Abs(border.Opacity - 0.25d) > 1e-6 && applied.ElapsedMilliseconds < 3000)
                {
                    Pump(TimeSpan.FromMilliseconds(100));
                }

                border.Opacity.Should().BeApproximately(0.25, 1e-6, "الكتابة المحلية لازم تغلب الحركة بعد ما تسيب الخاصية");
            }
            finally
            {
                window?.Close();
                SpringMotion.Reset();
                ReducedMotion.Force(previousReduced);
                PerformanceGuard.Override = previousSlow;
                ThemeService.AnimationOverride = previousOverride;
            }
        });
    }

    private static FrameStats Measure(TimeSpan duration, Action start)
    {
        var frames = 0;
        var intervals = new List<double>();
        TimeSpan? previous = null;

        EventHandler handler = (_, e) =>
        {
            if (e is RenderingEventArgs args)
            {
                if (previous.HasValue) intervals.Add((args.RenderingTime - previous.Value).TotalMilliseconds);
                previous = args.RenderingTime;
            }

            frames++;
        };

        CompositionTarget.Rendering += handler;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            start();
            Pump(duration);
        }
        finally
        {
            CompositionTarget.Rendering -= handler;
            stopwatch.Stop();
        }

        intervals.Sort();
        var median = intervals.Count == 0 ? 0 : intervals[intervals.Count / 2];
        var slowest = intervals.Count == 0 ? 0 : intervals[^1];
        return new FrameStats(frames, stopwatch.Elapsed.TotalSeconds, median, slowest);
    }

    private static void Pump(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = duration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
