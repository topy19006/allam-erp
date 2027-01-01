using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.Theme;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// ملكية الترانسفورم في محرك السبرينج: المحرك مايلمسش ترانسفورم مش بتاعه.
///
/// العيب اللي حصل في العدّاد: المحرك كان بياخد أي TranslateTransform على العنصر
/// (حتى اللي مصمّم لتمركز المحتوى) ويحرّكه، فالعنصر يقف على صفر أو في مكان غلط.
/// القاعدة دلوقتي: اللي المحرك أنشأه بيتحرّك، واللي مصمّم في الشاشة بيفضل مكانه.
/// </summary>
[Collection("AnimatedNumber")]
public sealed class TransformOwnershipTests : IDisposable
{
    private readonly bool? _animations;
    private readonly bool? _slow;
    private readonly bool? _reduced;

    public TransformOwnershipTests()
    {
        _animations = ThemeService.AnimationOverride;
        _slow = PerformanceGuard.Override;
        _reduced = AnimatedNumber.ForceReducedMotion;

        ThemeService.AnimationOverride = true;
        PerformanceGuard.Override = false;
        AnimatedNumber.ForceReducedMotion = false;
        SpringMotion.Reset();
    }

    public void Dispose()
    {
        SpringMotion.Reset();
        ThemeService.AnimationOverride = _animations;
        PerformanceGuard.Override = _slow;
        AnimatedNumber.ForceReducedMotion = _reduced;
    }

    [Fact]
    public void Engine_does_not_adopt_a_designed_translate()
    {
        UiTestThread.Run(() =>
        {
            var designed = new TranslateTransform { Y = 40 };
            var element = new Border { Width = 40, Height = 40, RenderTransform = designed };

            var engine = SpringMotion.EnsureOwnTranslate(element);

            engine.Should().NotBeNull();
            engine.Should().NotBeSameAs(designed, "الإزاحة المصمّمة ملك الشاشة مش ملك المحرك");
            designed.Y.Should().Be(40, "قيمة التمركز المصمّمة ممنوع تتغيّر");
            element.RenderTransform.Should().BeOfType<TransformGroup>("الاتنين لازم يفضلوا شغالين مع بعض");

            // القياس الحقيقي: إزاحة العنصر الفعلية = المصمّمة + بتاعة المحرك.
            engine!.Y = 12;
            element.RenderTransform!.Value.OffsetY.Should().BeApproximately(52, 0.001,
                "الترانسفورم اللي بيتحرّك هو بتاع المحرك، والمصمّم بيفضل مكانه");
            engine.Y = 0;
            element.RenderTransform.Value.OffsetY.Should().BeApproximately(40, 0.001);
        });
    }

    [Fact]
    public void Engine_creates_one_when_the_element_has_none_and_reuses_it()
    {
        UiTestThread.Run(() =>
        {
            var element = new Border { Width = 40, Height = 40 };

            var first = SpringMotion.EnsureOwnTranslate(element);
            var second = SpringMotion.EnsureOwnTranslate(element);

            first.Should().NotBeNull();
            second.Should().BeSameAs(first, "المحرك بيرجع ترانسفورم بتاعه هو، مش واحد جديد كل مرة");
            SpringMotion.OwnedTranslate(element).Should().BeSameAs(first, "المحرك بيسجّل اللي ركّبه على العنصر");

            // القياس الحقيقي: العنصر بيتزح فعلاً بقيمة ترانسفورم المحرك — سواء الترانسفورم
            // اتحط لوحده أو جوه TransformGroup.
            var baseline = element.RenderTransform!.Value.OffsetY;
            first!.Y = 24;
            element.RenderTransform!.Value.OffsetY.Should().BeApproximately(baseline + 24, 0.001,
                "الإزاحة الفعلية للعنصر لازم تتبع ترانسفورم المحرك");
            first.Y = 0;
            element.RenderTransform!.Value.OffsetY.Should().BeApproximately(baseline, 0.001,
                "والعنصر بيرجع لمكانه لما المحرك يرجع لصفر");
        });
    }

    [Fact]
    public void Adopted_transform_is_the_one_the_engine_moves()
    {
        UiTestThread.Run(() =>
        {
            var own = new TranslateTransform { Y = -24 };
            var element = new Border { Width = 40, Height = 40, RenderTransform = own };

            SpringMotion.Adopt(element, own);

            SpringMotion.EnsureOwnTranslate(element).Should().BeSameAs(own,
                "الكنترول اللي بيسجّل ترانسفورمه هو اللي بيتحرّك — زي شريط الرقم جوه الخانة");
        });
    }

    [Fact]
    public void Engine_does_not_adopt_a_designed_scale()
    {
        UiTestThread.Run(() =>
        {
            var designed = new ScaleTransform { ScaleX = 0.4, ScaleY = 1 };
            var element = new Border { Width = 40, Height = 40, RenderTransform = designed };

            var engine = SpringMotion.EnsureOwnScale(element);

            engine.Should().NotBeNull();
            engine.Should().NotBeSameAs(designed);
            designed.ScaleX.Should().Be(0.4, "عرض الشريط المصمّم ممنوع يتصفّر");
        });
    }

    [Fact]
    public void Entrance_motion_leaves_a_designed_offset_where_it_was()
    {
        UiTestThread.Run(() =>
        {
            var designed = new TranslateTransform { Y = 40 };
            var card = new Border { Width = 200, Height = 40, RenderTransform = designed };
            var root = new StackPanel();
            root.Children.Add(card);
            root.Measure(new Size(400, 400));
            root.Arrange(new Rect(0, 0, 400, 400));

            EntranceMotion.Play(root);
            for (var i = 0; i < 80; i++) SpringMotion.Advance(TimeSpan.FromMilliseconds(16));

            designed.Y.Should().Be(40, "الكارت بيفضل في مكانه المصمّم بعد حركة الدخول");
            card.RenderTransform!.Value.OffsetY.Should().BeApproximately(40, 0.5,
                "الإزاحة الفعلية للكارت هي المصمّمة بس — المحرك رجع بتاعه لصفر");
            card.Opacity.Should().BeApproximately(1, 0.001);
            var engine = SpringMotion.OwnedTranslate(card);
            engine.Should().NotBeNull();
            engine!.Y.Should().BeApproximately(0, 0.5, "حركة الدخول بترجع لصفر على ترانسفورم المحرك بس");
        });
    }
}
