using System.Windows.Controls;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.Theme;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// العدّاد القديم (<see cref="Counter"/>) بقى واجهة رقيقة فوق <see cref="AnimatedNumber"/>،
/// فلازم ياخد نفس قاعدة أول ظهور: AnimateOnLoad=false يعني القيمة النهائية على طول.
/// </summary>
public sealed class CounterTests
{
    [Fact]
    public void Counter_without_animate_on_load_starts_at_the_final_value()
    {
        UiTestThread.Run(() =>
        {
            var text = new TextBlock();

            Counter.SetValue(text, 1234.5);

            text.Text.Should().Be("1,234.50", "أول قيمة بتظهر على طول — مفيش لف من صفر");
            Counter.IsAnimatingForTests(text).Should().BeFalse();
        });
    }

    [Fact]
    public void Counter_with_animate_on_load_rolls_from_zero()
    {
        UiTestThread.Run(() =>
        {
            var text = new TextBlock();
            Counter.SetAnimateOnLoad(text, true);

            WithMotion(() => Counter.SetValue(text, 120));

            Counter.IsAnimatingForTests(text).Should().BeTrue("AnimateOnLoad=true يعني لف من صفر");
        });
    }

    [Fact]
    public void Counter_rolls_when_the_value_changes()
    {
        UiTestThread.Run(() =>
        {
            var text = new TextBlock();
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
            Counter.SetValue(text, 250);

            Counter.SetValue(text, 250);

            Counter.IsAnimatingForTests(text).Should().BeFalse();
            text.Text.Should().Be("250");
        });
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

    [Fact]
    public void Counter_uses_the_same_number_format_as_animated_number()
    {
        UiTestThread.Run(() =>
        {
            var text = new TextBlock();

            Counter.SetValue(text, 486320);

            text.Text.Should().Be(AnimatedNumber.FormatValue(486320m, "N0", parentheses: false));
            text.Text.Should().Be("486,320");
        });
    }
}
