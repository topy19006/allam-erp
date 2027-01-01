using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Xml.Linq;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Theme;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة أرقام الحركة v7 «ملموس»: سبرينج A من غير تجاوز وبيوصل عند ٢٦٠ms،
/// سبرينج B بتجاوز ٤٪، الـfallback مدد v6، وورقة ShellMotion.xaml مطابقة للكود.
/// </summary>
public sealed class ShellMotionSpecTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void SpringA_ReachesTheTargetBy260ms_WithoutOvershoot()
    {
        var samples = Enumerable.Range(0, ShellMotionSpec.ScreenEnterMs + 1)
            .Select(ms => ShellMotionSpec.SpringValue(ms / 1000.0))
            .ToArray();

        samples.Max().Should().BeLessThanOrEqualTo(1.0000001, "سبرينج A ممنوع يتجاوز الهدف");
        samples.Min().Should().BeGreaterThanOrEqualTo(0);
        samples[^1].Should().BeApproximately(1, 0.001, "لازم يكون واصل عند ٢٦٠ms");
        samples[130].Should().BeGreaterThan(0.85, "لازم يكون قطع أغلب المسافة في نص المدة");
    }

    [Fact]
    public void SpringA_NeverGoesBackwards()
    {
        var samples = Enumerable.Range(0, ShellMotionSpec.ScreenEnterMs + 1)
            .Select(ms => ShellMotionSpec.SpringValue(ms / 1000.0))
            .ToArray();

        for (var i = 1; i < samples.Length; i++)
            samples[i].Should().BeGreaterThanOrEqualTo(samples[i - 1] - 1e-9, $"رجوع لورا عند {i}ms");
    }

    [Fact]
    public void SpringB_OvershootsByFourPercent()
    {
        var peak = Enumerable.Range(0, ShellMotionSpec.ScreenEnterMs + 1)
            .Select(ms => ShellMotionSpec.SpringValue(ms / 1000.0,
                ShellMotionSpec.SpringBStiffness, ShellMotionSpec.SpringBDamping, clamp: false))
            .Max();

        peak.Should().BeApproximately(1.04, 0.005, "سبرينج B تجاوزه ٤٪ بالظبط");
    }

    [Fact]
    public void SpringAnimation_RunsFor260ms_AndEndsOnTheTarget()
    {
        var animation = ShellMotionSpec.SpringA(0, 1, ShellMotionSpec.ScreenEnterMs);

        animation.Duration.TimeSpan.TotalMilliseconds.Should().Be(260);
        animation.KeyFrames.Count.Should().BeGreaterThan(0);
        animation.KeyFrames[^1].Value.Should().BeApproximately(1, 0.0001);
        animation.KeyFrames.Count.Should().BeGreaterThan(10, "منحنى السبرينج لازم يتعيّن كفاية عشان يبان ناعم");
    }

    [Fact]
    public void Fallback_UsesTheV6Durations()
    {
        ShellMotionSpec.FallbackFastMs.Should().Be(90);
        ShellMotionSpec.FallbackBaseMs.Should().Be(140);
        ShellMotionSpec.FallbackSlowMs.Should().Be(220);

        ShellMotionSpec.ExitMsFor(spring: true).Should().Be(90);
        ShellMotionSpec.EnterMsFor(spring: true).Should().Be(260);
        ShellMotionSpec.ExitMsFor(spring: false).Should().Be(140);
        ShellMotionSpec.EnterMsFor(spring: false).Should().Be(220);
    }

    [Fact]
    public void SlowDevice_IsAnythingBelowFullAcceleration()
    {
        ShellMotionSpec.SlowDeviceFor(0).Should().BeTrue();
        ShellMotionSpec.SlowDeviceFor(1).Should().BeTrue();
        ShellMotionSpec.SlowDeviceFor(2).Should().BeFalse();
    }

    [Fact]
    public void AnimatedElementBudget_IsFortyAndTheTransitionStaysUnderIt()
    {
        ShellMotionSpec.MaxAnimatedElements.Should().Be(40);
        ShellTransition.AnimatedElements.Should().BeLessThanOrEqualTo(ShellMotionSpec.MaxAnimatedElements);
    }

    [Fact]
    public void XamlTokens_MatchTheCode()
    {
        var document = XDocument.Load(FindSource("Theme", "ShellMotion.xaml"));

        double Number(string key) => double.Parse(
            document.Descendants().First(e => (string?)e.Attribute(Xaml + "Key") == key).Value,
            CultureInfo.InvariantCulture);

        int Milliseconds(string key) => (int)TimeSpan.Parse(
            document.Descendants().First(e => (string?)e.Attribute(Xaml + "Key") == key).Value,
            CultureInfo.InvariantCulture).TotalMilliseconds;

        Number("ShellSpringAStiffness").Should().Be(ShellMotionSpec.SpringAStiffness);
        Number("ShellSpringADamping").Should().Be(ShellMotionSpec.SpringADamping);
        Number("ShellSpringBStiffness").Should().Be(ShellMotionSpec.SpringBStiffness);
        Number("ShellSpringBDamping").Should().Be(ShellMotionSpec.SpringBDamping);

        Milliseconds("ShellScreenExit").Should().Be(ShellMotionSpec.ScreenExitMs);
        Milliseconds("ShellScreenEnter").Should().Be(ShellMotionSpec.ScreenEnterMs);
        Number("ShellScreenOffset").Should().Be(ShellMotionSpec.ScreenOffsetPx);

        Milliseconds("ShellFallbackFast").Should().Be(ShellMotionSpec.FallbackFastMs);
        Milliseconds("ShellFallbackBase").Should().Be(ShellMotionSpec.FallbackBaseMs);
        Milliseconds("ShellFallbackSlow").Should().Be(ShellMotionSpec.FallbackSlowMs);

        Number("ShellMaxAnimatedElements").Should().Be(ShellMotionSpec.MaxAnimatedElements);
    }

    [Fact]
    public void MotionV3_DurationsAreTheShortMotionTokens_NotLiteralNumbers()
    {
        // pack://application بيحتاج Application.ResourceAssembly مسجّل، والـResourceDictionary
        // محتاج ثريد STA. من غير الاتنين التست بيعدّي أو يفشل حسب ترتيب تشغيل الاختبارات —
        // يعني بيدّي إشارة كاذبة. بنجهّز الاتنين هنا بدل ما نستنى تست تاني يعملها.
        UiTestThread.Run(() =>
        {
            WpfThemeResources.Ensure();

            var dictionary = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AllamErp;component/Theme/MotionV3.xaml")
            };

            // MotionV3.xaml بيحط المدة كـMsDuration (MarkupExtension بياخد الرقم من MotionTokens)،
        // مش Duration خام. القيمة اللي بتتحفظ في الـResourceDictionary هي الـMsDuration نفسه.
        // الاختبار بيسأل عن **الرقم** مش عن طريقة التخزين: التوكن ممكن يكون MsDuration
        // (MarkupExtension) أو Duration خام أو رقم، والقيمة اللي بتتحفظ هي اللي بتتقرا.
        int Ms(string key) => dictionary[key] switch
        {
            MsDuration token => token.Value,
            Duration duration => (int)duration.TimeSpan.TotalMilliseconds,
            TimeSpan span => (int)span.TotalMilliseconds,
            int ms => ms,
            double ms => (int)ms,
            var other => throw new InvalidOperationException(
                $"مدة غير معروفة في MotionV3.xaml: {key} → {other?.GetType().Name ?? "null"}")
        };

            Ms("MotionQuick").Should().Be(MotionTokens.HoverMs);
            Ms("MotionBase").Should().Be(MotionTokens.NavBaseMs);
            Ms("MotionMove").Should().Be(MotionTokens.NavMoveMs);
            Ms("MotionPanel").Should().Be(MotionTokens.NavPanelMs);

            MotionTokens.HoverMs.Should().Be(150);
            MotionTokens.NavBaseMs.Should().Be(180);
            MotionTokens.NavMoveMs.Should().Be(200);
            MotionTokens.NavPanelMs.Should().Be(250);
        });
    }

    [Fact]
    public void ReducedMotion_DisablesTheTransition_ButTheCheckOverrideDoesNot()
    {
        // تقليل الحركة من ويندوز: الانتقال بيتقفل خالص.
        ShellMotionSpec.TransitionsDisabled(reducedMotionOverride: null, animationOverride: null, animationsEnabled: false)
            .Should().BeTrue();

        // تجاوز الفحص (AnimationOverride=false) بيفضل يشغّل الانتقال بمدد v6 — عشان الفحص يقيسه.
        ShellMotionSpec.TransitionsDisabled(null, false, false).Should().BeFalse();
        ShellMotionSpec.TransitionsDisabled(null, true, false).Should().BeFalse();

        // الحركة شغالة عادي.
        ShellMotionSpec.TransitionsDisabled(null, null, true).Should().BeFalse();

        // تجاوز صريح للفحص بيغلب إعدادات النظام.
        ShellMotionSpec.TransitionsDisabled(true, null, true).Should().BeTrue();
        ShellMotionSpec.TransitionsDisabled(false, null, false).Should().BeFalse();
    }

    private static string FindSource(params string[] parts)

    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            var candidate = Path.Combine(new[] { directory.FullName, "src", "AllamErp.Wpf" }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException("مش لاقي " + Path.Combine(parts) + " من " + AppContext.BaseDirectory);
    }
}
