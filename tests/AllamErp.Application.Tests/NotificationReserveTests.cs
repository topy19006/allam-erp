using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// مساحة التنبيهات بتتحسب من **مساحة المحتوى** مش من ارتفاع النافذة.
///
/// الرياضة هنا مش رسم: نفس الأرقام اللي بتحصل في الشل (نافذة ٩٠٠px، محتوى ٧٠٠px،
/// ستاك ٣ كروت ٣٩٤px). المرجع القديم (النافذة) بيدي رقم أكبر من اللي بيبان للمستخدم،
/// فالنسبة المكتوبة في الكود مش هي النسبة المرسومة.
/// </summary>
public sealed class NotificationReserveTests
{
    [Fact]
    public void No_notifications_reserves_nothing()
    {
        LayoutBudget.NotificationReserve(0d, 700d).Should().Be(0d);
    }

    [Fact]
    public void The_reserve_is_fixed_so_the_layout_does_not_move()
    {
        // كارت واحد ١٢٠px: الحجز بيفضل ١٦٠ مش ١٢٠. لو اتبع الستاك، المحتوى كان هيقفز
        // لفوق ولتحت مع كل تنبيه بيظهر أو بيتقفل — والمستخدم بيقرا أو بيملا فورم.
        LayoutBudget.NotificationReserve(120d, 700d).Should().Be(160d);
    }

    [Fact]
    public void A_tall_stack_is_capped_by_a_share_of_the_content_not_the_window()
    {
        // ٣ كروت = ٣٩٤px على محتوى ٧٠٠px → ٢٠٪ = ١٤٠ أقل من الحد الأدنى ١٦٠، فبيتحجز ١٦٠.
        // (لو المرجع كان النافذة ٩٠٠ كانت هتطلع ٢٢٥ — واللي بيبان للمستخدم نسبة من المحتوى.)
        LayoutBudget.NotificationReserve(394d, 700d).Should().Be(160d);
    }

    [Fact]
    public void A_large_screen_does_not_make_the_bar_grow()
    {
        // شاشة كبيرة (محتوى ١٤٠٠px) بنفس الـ١٦٠: الشريط وظيفته ينبّه مش يعرض.
        LayoutBudget.NotificationReserve(394d, 1400d).Should().Be(160d);
    }

    [Fact]
    public void The_reserve_is_the_same_for_one_card_and_for_four()
    {
        // ده الشرط اللي بيخلي التخطيط ثابت: نفس الرقم مهما كان عدد التنبيهات.
        var one = LayoutBudget.NotificationReserve(95d, 700d);
        var four = LayoutBudget.NotificationReserve(394d, 700d);

        one.Should().Be(four);
        one.Should().Be(LayoutBudget.NotificationReserveHeight);
    }

    [Fact]
    public void The_cap_never_drops_below_the_minimum()
    {
        // محتوى صغير ٤٠٠px: ٢٥٪ = ١٠٠ أقل من الحد الأدنى ١٦٠، فبيتحجز ١٦٠.
        LayoutBudget.NotificationReserve(394d, 400d).Should().Be(160d);
    }

    [Fact]
    public void Unknown_content_height_reserves_nothing_instead_of_the_whole_window()
    {
        // قبل ما الشاشة تتقاس (ارتفاع صفر) ماينفعش نحجز نسبة من حاجة مش معروفة.
        LayoutBudget.NotificationReserve(394d, 0d).Should().Be(0d);
    }
}
