using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.Theme;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// عدّاد الأرقام (NumberFlow): رقم بيتحرك من قيمته القديمة للجديدة بخانة خانة.
/// الاختبارات بتدور ساعة محرك السبرينج المشترك بنفسها (SpringMotion.Advance) بخطوة
/// معروفة، فمفيش اعتماد على مؤقت ولا على سرعة الجهاز.
/// </summary>
[Collection("AnimatedNumber")]
public sealed class AnimatedNumberTests : IDisposable
{
    private readonly bool? _animations;
    private readonly bool? _slow;
    private readonly bool? _reduced;

    public AnimatedNumberTests()
    {
        _animations = ThemeService.AnimationOverride;
        _slow = PerformanceGuard.Override;
        _reduced = AnimatedNumber.ForceReducedMotion;

        // الاختبار بيقيس مسار السبرينج نفسه: حركة مفتوحة، جهاز مش بطيء، مفيش تقليل حركة.
        ThemeService.AnimationOverride = true;
        PerformanceGuard.Override = false;
        AnimatedNumber.ForceReducedMotion = false;
        AnimatedNumber.ResetMotionForTests();
    }

    public void Dispose()
    {
        AnimatedNumber.ResetMotionForTests();
        AnimatedNumber.ForceReducedMotion = _reduced;
        PerformanceGuard.Override = _slow;
        ThemeService.AnimationOverride = _animations;
    }

    [Fact]
    public void Formats_latin_digits_with_thousands_and_decimals()
    {
        AnimatedNumber.FormatValue(486940m, "N0", parentheses: false).Should().Be("486,940");
        AnimatedNumber.FormatValue(1234.5m, "N2", parentheses: false).Should().Be("1,234.50");
        AnimatedNumber.FormatValue(0m, "N0", parentheses: false).Should().Be("0");
    }

    [Fact]
    public void Negative_amounts_use_parentheses_only_when_asked()
    {
        AnimatedNumber.FormatValue(-8352.5m, "N2", parentheses: true).Should().Be("(8,352.50)");
        AnimatedNumber.FormatValue(-8352.5m, "N2", parentheses: false).Should().Be("-8,352.50");

        // القيمة اللي بتتقرب لصفر مابتتعرضش كسالب — نفس قاعدة MoneyFormat.
        AnimatedNumber.FormatValue(-0.001m, "N2", parentheses: true).Should().Be("0.00");
    }

    [Fact]
    public void Decimals_are_read_from_the_format_pattern()
    {
        AnimatedNumber.DecimalsOf("N0").Should().Be(0);
        AnimatedNumber.DecimalsOf("N2").Should().Be(2);
        AnimatedNumber.DecimalsOf("#,##0.###").Should().Be(3);
    }

    [Fact]
    public void Non_numeric_text_is_shown_as_is_without_cells()
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber { Text = "3 موظفين", AnimateOnLoad = false });

            number.DigitCellCount.Should().Be(0);
            number.CurrentText.Should().Be("3 موظفين");
            number.IsAnimating.Should().BeFalse();
            number.Children.OfType<TextBlock>().Single().FlowDirection.Should().Be(FlowDirection.RightToLeft);
        });
    }

    [Fact]
    public void Rolls_every_digit_to_its_new_value()
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber { Value = 486320m, Format = "N0", AnimateOnLoad = false });

            number.CurrentText.Should().Be("486,320");
            number.DigitCellCount.Should().Be(6);
            number.DigitPositions.Should().Equal(4d, 8d, 6d, 3d, 2d, 0d);

            number.Value = 486940m;

            number.IsAnimating.Should().BeTrue("الرقم اتغيّر فكل خانة اتحركت");
            number.DigitPositions.Should().Equal(new[] { 4d, 8d, 6d, 3d, 2d, 0d }, "الحركة بتبدأ من القيمة القديمة مش بتقفز");

            AnimatedNumber.StepForTests(40);
            number.DigitPositions.Should().NotEqual(new[] { 4d, 8d, 6d, 9d, 4d, 0d }, "لسه في نص الحركة");

            Settle(number);
            number.DigitPositions.Should().Equal(4d, 8d, 6d, 9d, 4d, 0d);
            number.IsAnimating.Should().BeFalse();
        });
    }

    [Fact]
    public void Zero_value_renders_a_digit_instead_of_nothing()
    {
        UiTestThread.Run(() =>
        {
            // القيمة الافتراضية للـDP هي صفر: WPF مش بينادي الـcallback لو حد كتب 0 صريحة،
            // فالعنصر لازم يبني نفسه من غير أي تغيير قيمة.
            var number = Layout(new AnimatedNumber { AnimateOnLoad = false });

            number.CurrentText.Should().Be("0");
            number.DigitCellCount.Should().Be(1);
            number.DigitPositions.Should().Equal(0d);
        });
    }

    [Fact]
    public void No_animation_when_the_number_does_not_change()
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber { Value = 120m, Format = "N0", AnimateOnLoad = false });

            number.Value = 120m;

            number.IsAnimating.Should().BeFalse("الفرق صفر — مفيش حركة");
            AnimatedNumber.LiveSpringCount.Should().Be(0);
            number.DigitPositions.Should().Equal(1d, 2d, 0d);
        });
    }

    [Fact]
    public void Digit_count_change_rebuilds_and_fades_instead_of_rolling()
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber { Value = 999m, Format = "N0", AnimateOnLoad = false });
            number.DigitCellCount.Should().Be(3);

            number.Value = 1000m;
            number = Layout(number);

            number.CurrentText.Should().Be("1,000");
            number.DigitCellCount.Should().Be(4, "الفواصل والأرقام اتبنوا من جديد");
            number.DigitPositions.Should().Equal(1d, 0d, 0d, 0d);

            Settle(number);
            number.Opacity.Should().BeApproximately(1, 1e-3, "بعد الاستقرار الشفافية كاملة");
            number.IsAnimating.Should().BeFalse();
        });
    }

    [Fact]
    public void Digits_are_laid_out_left_to_right_inside_an_rtl_screen()
    {
        UiTestThread.Run(() =>
        {
            var number = new AnimatedNumber { Value = 486940m, Format = "N0", AnimateOnLoad = false };
            var host = new Border { Child = number, Width = 400, Height = 60, FlowDirection = FlowDirection.RightToLeft };
            host.Measure(new Size(400, 60));
            host.Arrange(new Rect(0, 0, 400, 60));

            number.FlowDirection.Should().Be(FlowDirection.LeftToRight);

            var cells = number.ArrangedCells;
            cells.Should().HaveCount(7, "٦ أرقام + فاصلة");
            cells[0].X.Should().BeLessThan(cells[^1].X, "أول رقم على الشمال زي أي رقم لاتيني");
            cells[^1].Right.Should().BeApproximately(400, 0.6, "الرقم بيتصف على حافة الكارت اليمين");
        });
    }

    [Fact]
    public void Spring_settles_in_about_260ms_and_never_overshoots()
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber { Value = 0m, Format = "N0", AnimateOnLoad = false });
            number.DigitCellCount.Should().Be(1, "الصفر بيتعرض زي أي رقم — مش عدّاد فاضي");

            number.Value = 9m;
            number.DigitCellCount.Should().Be(1);

            var elapsed = 0d;
            var last = 0d;
            while (number.IsAnimating && elapsed < 2000)
            {
                AnimatedNumber.StepForTests(16);
                elapsed += 16;
                var position = number.DigitPositions[0];
                position.Should().BeGreaterThanOrEqualTo(last - 0.001, "سبرينج A مالوش تجاوز");
                position.Should().BeLessThanOrEqualTo(9.0001);
                last = position;
            }

            number.DigitPositions[0].Should().BeApproximately(9d, 0.001);
            elapsed.Should().BeInRange(180, 420, "الورقة: سبرينج A ≈ ٢٦٠ms");
        });
    }

    [Fact]
    public void Reduced_motion_takes_the_v6_duration_instead_of_the_spring()
    {
        UiTestThread.Run(() =>
        {
            AnimatedNumber.ForceReducedMotion = true;
            AnimatedNumber.ResetMotionForTests();

            var number = Layout(new AnimatedNumber { Value = 0m, Format = "N0", AnimateOnLoad = false });
            var legacyBefore = SpringMotion.LegacyStarts;

            number.Value = 9m;

            SpringMotion.LegacyStarts.Should().BeGreaterThan(legacyBefore, "مع تقليل الحركة بنرجع لمدد v6");
            SpringMotion.ActiveAnimations.Should().Be(0, "مفيش سبرينج جديد في وضع تقليل الحركة");
            number.IsAnimating.Should().BeFalse();
        });
    }

    [Fact]
    public void Saturated_motion_budget_is_respected()
    {
        UiTestThread.Run(() =>
        {
            AnimatedNumber.ResetMotionForTests();
            MotionBudget.Reset();

            var holders = new List<Border>();
            for (var i = 0; i < MotionBudget.MaxAnimatedElements; i++)
            {
                var holder = new Border();
                holders.Add(holder);
                SpringMotion.Attach(holder, SpringProperty.Opacity, 0.5);
            }

            MotionBudget.IsSaturated.Should().BeTrue("٤٠ عنصر متحرك = السقف");

            var rejectedBefore = MotionBudget.Rejected;
            var number = Layout(new AnimatedNumber { Value = 111111m, Format = "N0", AnimateOnLoad = false });
            number.Value = 123456m;

            MotionBudget.Rejected.Should().BeGreaterThan(rejectedBefore, "السقف اتحسب على محرك البرنامج المشترك");
            number.IsAnimating.Should().BeFalse("السقف اتعدّى فمفيش سبرينج جديد");

            AnimatedNumber.ResetMotionForTests();
            holders.Clear();
        });
    }

    [Fact]
    public void Theme_styles_for_the_counter_exist()
    {
        UiTestThread.Run(() =>
        {
            var app = WpfThemeResources.Ensure();

            var kpi = app.TryFindResource("AnimatedNumberKpi") as Style;
            kpi.Should().NotBeNull("ستايل الكارت لازم يكون في Theme/Controls.xaml");
            kpi!.TargetType.Should().Be(typeof(AnimatedNumber));
            kpi.Setters.OfType<Setter>().Should().Contain(setter => setter.Property == TextElement.FontSizeProperty);

            app.TryFindResource("AnimatedNumberInCard").Should().BeOfType<Style>("ستايل الإجماليات");
        });
    }

    [Fact]
    public void Kpi_card_shows_its_value_through_the_counter()
    {
        UiTestThread.Run(() =>
        {
            var card = new AllamErp.Wpf.Controls.ProdHr.KpiCard { Label = "مبيعات", Value = "1,234.50" };
            card.Measure(new Size(300, 120));
            card.Arrange(new Rect(0, 0, 300, 120));

            var counter = Descendants(card).OfType<AnimatedNumber>().Single();
            counter.CurrentText.Should().Be("1,234.50");
            counter.DigitCellCount.Should().Be(6);
        });
    }

    // ===== القيمة النهائية بالظبط — العدّاد رقم مالي: أي فرق عن الصح عيب =====

    [Fact]
    public void Final_value_is_exact_on_the_spring_path()
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber { Value = 486320m, Format = "N0", AnimateOnLoad = false });

            number.Value = 486940m;
            Settle(number);

            number.CurrentText.Should().Be("486,940");
            number.DigitPositions.Should().Equal(4d, 8d, 6d, 9d, 4d, 0d);
            number.HasHeldShift.Should().BeFalse();
            number.IsAnimating.Should().BeFalse();
        });
    }

    [Fact]
    public void Reduced_motion_lands_on_the_exact_digits_and_leaves_nothing_holding_the_cell()
    {
        UiTestThread.Run(() =>
        {
            AnimatedNumber.ForceReducedMotion = true;
            AnimatedNumber.ResetMotionForTests();

            var number = Layout(new AnimatedNumber { Value = 486320m, Format = "N0", AnimateOnLoad = false });
            number.Value = 486940m;

            // مسار مدد v6 بيشتغل بـWPF animation وبينادي onCompleted من عندها — بنكمّل
            // نفس المسار هنا بدل ما نستنى مؤقت الرسم.
            number.CompleteForTests();

            number.CurrentText.Should().Be("486,940");
            number.DigitPositions.Should().Equal(new[] { 4d, 8d, 6d, 9d, 4d, 0d },
                "الخانة لازم تقف على الرقم الصح، مش مزحزحة ضعف المسافة");
            number.HasHeldShift.Should().BeFalse(
                "مفيش حركة WPF تفضل ماسكة الترانسفورم بعد ما الحركة تخلص");
        });
    }

    [Fact]
    public void Interrupted_roll_lands_on_the_latest_value()
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber { Value = 486940m, Format = "N0", AnimateOnLoad = false });

            number.Value = 486111m;
            AnimatedNumber.StepForTests(40);
            number.Value = 486222m;

            Settle(number);

            number.CurrentText.Should().Be("486,222");
            number.DigitPositions.Should().Equal(4d, 8d, 6d, 2d, 2d, 2d);
        });
    }

    [Fact]
    public void Millions_decimals_and_negative_parentheses_end_on_the_exact_value()
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber
            {
                Value = 12345678.9m,
                Format = "N2",
                ParenthesesForNegative = true,
                AnimateOnLoad = false
            });

            number.CurrentText.Should().Be("12,345,678.90", "النص الفعلي: {0}", number.CurrentText);
            number.DigitCellCount.Should().Be(10, "النص الفعلي: {0}", number.CurrentText);
        });
    }

    [Fact]
    public void Negative_value_rebuilds_with_parentheses_and_every_digit_lands()
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber
            {
                Value = 12345678.9m,
                Format = "N2",
                ParenthesesForNegative = true,
                AnimateOnLoad = false
            });

            // الأقواس بتغيّر شكل النص → بناء جديد بدل اللف.
            number.Value = -12345678.9m;
            number = Layout(number);

            var positions = string.Join(", ", number.DigitPositions);
            number.CurrentText.Should().Be("(12,345,678.90)", "النص الفعلي: {0}", number.CurrentText);
            number.DigitPositions.Should().Equal(new[] { 1d, 2d, 3d, 4d, 5d, 6d, 7d, 8d, 9d, 0d },
                "الخانات الفعلية: {0} · النص: {1}", positions, number.CurrentText);
        });
    }

    [Fact]
    public void Single_digit_roll_in_a_million_value_lands_on_the_exact_digit()
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber
            {
                Value = -12345678.9m,
                Format = "N2",
                ParenthesesForNegative = true,
                AnimateOnLoad = false
            });

            number.Value = -12345679.9m;
            Settle(number);

            var positions = string.Join(", ", number.DigitPositions);
            number.CurrentText.Should().Be("(12,345,679.90)", "النص الفعلي: {0}", number.CurrentText);
            number.DigitPositions.Should().Equal(new[] { 1d, 2d, 3d, 4d, 5d, 6d, 7d, 9d, 9d, 0d },
                "الخانات الفعلية: {0} · النص: {1} · حركة شغّالة: {2}", positions, number.CurrentText,
                number.IsAnimating);
        });
    }

    [Theory]
    [InlineData("INV-2027-000481")]
    [InlineData("2027-01-01")]
    [InlineData("12-2027")]
    [InlineData("+20")]
    [InlineData("01/01/2027")]
    [InlineData("3 موظفين")]
    [InlineData("—")]
    public void Non_countable_text_never_rolls(string text)
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber { Text = text, AnimateOnLoad = false });

            AnimatedNumber.IsNumericText(text).Should().BeFalse("تاريخ أو مرجع أو علامة زائد مش رقم");
            number.DigitCellCount.Should().Be(0, "رقم فاتورة أو تاريخ أو كود أو شرطة مابيتعدّدش");
            number.CurrentText.Should().Be(text, "النص بيظهر زي ما هو بالظبط");
            number.IsAnimating.Should().BeFalse();
        });
    }

    [Theory]
    [InlineData("1234.56")]
    [InlineData("-500")]
    [InlineData("1,234.56")]
    [InlineData("12,345,678.90")]
    [InlineData("1,234,567")]
    [InlineData("(8,352.50)")]
    [InlineData("42.8%")]
    [InlineData("١٢٣")]
    public void Countable_numbers_are_still_recognised_as_numbers(string text) =>
        AnimatedNumber.IsNumericText(text).Should().BeTrue("شكل رقم عادي لازم يفضل رقمي");

    [Fact]
    public void Arabic_indic_digits_are_numbers_and_are_shown_verbatim_not_as_latin_cells()
    {
        UiTestThread.Run(() =>
        {
            var number = Layout(new AnimatedNumber { Text = "١٢٣", AnimateOnLoad = false });

            AnimatedNumber.IsNumericText("١٢٣").Should().BeTrue("الأرقام العربي-هندي أرقام");
            number.DigitCellCount.Should().Be(0,
                "خانات العدّاد بترسم أرقام لاتينية — العربي بيتعرض بالحرف بقيمته الصح مش محوّل");
            number.CurrentText.Should().Be("١٢٣");
        });
    }

    /// <summary>
    /// مضيف واحد لكل ثريد: كل Border جديد بيملك العنصر ويرفض حد تاني يضمّه، فإعادة
    /// التخطيط لنفس العنصر لازم تبقى على نفس المضيف — وكل اختبار بيفتح ثريد STA جديد،
    /// فالمضيف لازم يكون للثريد (مضيف ساكن كان بيقع بـVerifyAccess بين الاختبارات).
    /// </summary>
    [ThreadStatic] private static Border? _host;

    /// <summary>
    /// بيدوّر ساعة المحرك بإطارات صغيرة لحد ما الحركة تستقر. المحرك بيقص أي خطوة
    /// أكبر من ٢٥٠ms لإطار واحد (وقفة مش إطار)، فخطوة واحدة كبيرة مش بتنهي الحركة.
    /// </summary>
    private static void Settle(AnimatedNumber number, int frames = 60)
    {
        for (var i = 0; i < frames && number.IsAnimating; i++) AnimatedNumber.StepForTests(16);
    }

    private static AnimatedNumber Layout(AnimatedNumber number)
    {
        _host ??= new Border { Width = 400, Height = 60 };
        // نفس العنصر على نفس المضيف: لازم نفكّه ونعيد ضمّه، وإلا WPF بيرجّع قياس
        // مخزّن ومابيشغّلش Build — فإعادة التخطيط بعد تغيير القيمة مش بتوصل.
        if (ReferenceEquals(_host.Child, number)) _host.Child = null;
        _host.Child = number;
        _host.Measure(new Size(400, 60));
        _host.Arrange(new Rect(0, 0, 400, 60));
        return number;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
