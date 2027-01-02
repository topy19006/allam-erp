using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// مساحة التنبيهات المحجوزة تحت المحتوى: **رقم ثابت** مش تابع لارتفاع الستاك.
///
/// كان الحجز بيتبع ارتفاع الستاك (أقل من ارتفاعه، بسقف نسبة من مساحة المحتوى)، والستاك
/// بيزيد وينقص مع كل تنبيه — فالمحتوى كان بيقفز لفوق ولتحت تحت إيد المستخدم. التستات هنا
/// بتقفل القاعدة الجديدة: نفس الرقم لكارت واحد ولأربعة، وصفر لما مفيش تنبيهات.
/// </summary>
public sealed class NotificationReserveTests
{
    [Fact]
    public void No_notifications_reserves_nothing()
    {
        LayoutBudget.NotificationReserve(0d, 700d).Should().Be(0d);
    }

    [Fact]
    public void The_reserve_is_a_fixed_height_regardless_of_stack_size()
    {
        // كارت واحد ١٢٠px: الحجز بيفضل ١٦٠ مش ١٢٠. لو اتبع الستاك، المحتوى كان هيقفز
        // لفوق ولتحت مع كل تنبيه بيظهر أو بيتقفل — والمستخدم بيقرا أو بيملا فورم.
        LayoutBudget.NotificationReserve(120d, 700d).Should().Be(160d);
    }

    [Fact]
    public void A_tall_stack_reserves_the_same_fixed_height_as_a_short_one()
    {
        // ٣ كروت = ٣٩٤px على محتوى ٧٠٠px → ١٦٠ برضه، زي الكارت الواحد بالظبط.
        // الرقم مش تابع للستاك خلاص، فاللي بيفضل زيادة بيتقفل والعدّاد بيعدّه.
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
    public void A_small_content_area_still_reserves_the_fixed_height()
    {
        // محتوى صغير ٤٠٠px: لسه ١٦٠ — الحجز مابيتصغّرش مع المحتوى.
        LayoutBudget.NotificationReserve(394d, 400d).Should().Be(160d);
    }

    [Fact]
    public void Unknown_content_height_reserves_nothing_instead_of_the_whole_window()
    {
        // قبل ما الشاشة تتقاس (ارتفاع صفر) ماينفعش نحجز نسبة من حاجة مش معروفة.
        LayoutBudget.NotificationReserve(394d, 0d).Should().Be(0d);
    }
}
