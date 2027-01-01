using System.Windows.Controls;
using System.Windows.Threading;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.Theme;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// العدّاد القديم (<see cref="Counter"/>) بقى واجهة رقيقة فوق <see cref="AnimatedNumber"/>:
/// نفس التنسيق، نفس التوكنز، ونفس قاعدة أول ظهور. الافتراضي في <see cref="Counter"/>
/// لسه «لف من صفر» زي سلوكه القديم بالظبط — الشاشات اللي عليه مش بتفقد حركتها.
/// </summary>
public sealed class CounterTests
{
    [Fact]
    public void Counter_rolls_from_zero_on_first_value_by_default()
    {
        UiTestThread.Run(() =>
        {
            var text = new TextBlock();

            WithMotion(() => Counter.SetValue(text, 120));

            Counter.IsAnimatingForTests(text).Should().BeTrue("الافتراضي زي السلوك القديم: لف من صفر");
        });
    }

    [Fact]
    public void Counter_without_animate_on_load_starts_at_the_final_value()
    {
        UiTestThread.Run(() =>
        {
            var text = new TextBlock();
            Counter.SetAnimateOnLoad(text, false);

            Counter.SetValue(text, 1234.5);

            text.Text.Should().Be("1,234.50", "AnimateOnLoad=false معناها القيمة النهائية على طول");
            Counter.IsAnimatingForTests(text).Should().BeFalse();
        });
    }

    [Fact]
    public void Counter_rolls_when_the_value_changes()
    {
        UiTestThread.Run(() =>
        {
            var text = new TextBlock();
            Counter.SetAnimateOnLoad(text, false);
            Counter.SetValue(text, 100);
            Counter.IsAnimatingForTests(text).Should().BeFalse();

            WithMotion(() => Counter.SetValue(text, 480));

            Counter.IsAnimatingForTests(text).Should().BeTrue("القيمة اتغيّرت — الخانة بتلف");
        });
    }

    [Fact]
    public void Counter_does_not_animate_when_the_value_is_the_same()
    {
        UiTestThread.Run(() =>
        {
            var text = new TextBlock();
            Counter.SetAnimateOnLoad(text, false);
            Counter.SetValue(text, 250);

            WithMotion(() => Counter.SetValue(text, 250));

            Counter.IsAnimatingForTests(text).Should().BeFalse("الفرق صفر — مفيش حركة");
            text.Text.Should().Be("250");
        });
    }

    [Fact]
    public void Counter_uses_the_same_number_format_as_animated_number()
    {
        UiTestThread.Run(() =>
        {
            var text = new TextBlock();
            Counter.SetAnimateOnLoad(text, false);

            Counter.SetValue(text, 486320);

            text.Text.Should().Be(AnimatedNumber.FormatValue(486320m, "N0", parentheses: false));
            text.Text.Should().Be("486,320");
        });
    }

    [Fact]
    public void Counter_lands_on_the_exact_final_value_after_the_animation()
    {
        UiTestThread.Run(() =>
        {
            var text = new TextBlock();
            Counter.SetAnimateOnLoad(text, false);
            Counter.SetValue(text, 100);

            WithMotion(() => Counter.SetValue(text, 486940.25));

            // العدّاد القديم بيتحرك بـDispatcherTimer — بنلف رسايل الـDispatcher لحد ما يخلص.
            // لفة بمدة متغيرة (مش ٩٠٠ ثابتة): رانر مشغول بيأخر التايمرز.
            PumpUntil(() => !Counter.IsAnimatingForTests(text));

            text.Text.Should().Be("486,940.25", "العدّاد لازم يقف على القيمة الحقيقية مش على رقم في النص");
            Counter.IsAnimatingForTests(text).Should().BeFalse();
        });
    }

    /// <summary>بتلف رسايل الـDispatcher لحد ما الشرط يتحقق أو الوقت يخلص — زي لفة الواجهة.</summary>
    private static void PumpUntil(Func<bool> done, int maxMilliseconds = 2500)
    {
        var elapsed = 0;
        while (!done() && elapsed < maxMilliseconds)
        {
            Pump(100);
            elapsed += 100;
        }
    }

    /// <summary>بتلف رسايل الـDispatcher لمدة معروفة — زي لفة الواجهة في التطبيق.</summary>
    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(Math.Max(1, milliseconds))
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    /// <summary>بيشغّل الحركة في بيئة الاختبار (مفيش إعدادات ويندوز ولا جهاز حقيقي).</summary>
    private static void WithMotion(Action action)
    {
        ThemeService.AnimationOverride = true;
        AnimatedNumber.ForceReducedMotion = false;
        AnimatedNumber.ResetMotionForTests();
        try
        {
            action();
        }
        finally
        {
            ThemeService.AnimationOverride = null;
            AnimatedNumber.ForceReducedMotion = null;
        }
    }
}
