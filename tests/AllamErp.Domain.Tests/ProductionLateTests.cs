using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// «متأخر» تعريف واحد في البرنامج: الإنتاج لسه شغال && الميعاد عدّى && المتبقي على آخر مرحلة نشطة أكبر من صفر.
/// و«الإنتاج خلص» مش «الأمر مقفول»: المكتمل مش متأخر، بس لسه بيتسلّم وبيتقفل.
/// أربع شاشات كانت بتعرّفه بأربع طرق؛ الاختبارات دي بتقفل الحالات الحدّية اللي كانت بتفرّق بينهم.
/// </summary>
public class ProductionLateTests
{
    private static readonly DateOnly Today = new(2026, 12, 31);

    [Fact]
    public void Late_when_due_date_passed_and_work_remains() =>
        ProductionLate.IsLate(new DateOnly(2026, 12, 30), 100, 40, "in_progress", Today).Should().BeTrue();

    [Fact]
    public void Not_late_on_the_due_date_itself() =>
        ProductionLate.IsLate(Today, 100, 40, "in_progress", Today).Should().BeFalse();

    [Fact]
    public void Not_late_when_nothing_remains_at_the_last_active_stage() =>
        ProductionLate.IsLate(new DateOnly(2026, 12, 1), 100, 100, "in_progress", Today).Should().BeFalse();

    [Theory]
    [InlineData("completed")]
    [InlineData("delivered")]
    [InlineData("cancelled")]
    [InlineData("closed")]
    public void Not_late_when_the_order_left_production(string status) =>
        ProductionLate.IsLate(new DateOnly(2026, 12, 1), 100, 0, status, Today).Should().BeFalse();

    [Fact]
    public void Remaining_is_measured_on_the_last_active_stage_not_the_best_stage() =>
        // مرحلة قبل الأخيرة خلّصت ١٠٠، وآخر مرحلة نشطة خلّصت ٢٠ — الأمر لسه متأخر.
        // الحساب القديم بـMax على كل المراحل كان بيقول مش متأخر.
        ProductionLate.IsLate(new DateOnly(2026, 12, 1), 100, 20, "in_progress", Today).Should().BeTrue();

    [Fact]
    public void Completed_is_not_late_even_when_the_progress_rows_are_missing() =>
        // أمر اتعلّم completed ولسه فيه متبقي على آخر مرحلة (سطر تقدم ناقص) — الإنتاج خلص، مش متأخر.
        ProductionLate.IsLate(new DateOnly(2026, 12, 1), 100, 0, "completed", Today).Should().BeFalse();

    [Fact]
    public void Completed_is_production_done_but_the_order_is_still_open()
    {
        ProductionLate.IsProductionDone("completed").Should().BeTrue();
        // لسه مفتوح: بيتسلّم، وبيتصرف عليه خامات، وبيتقفل بعد التسليم.
        ProductionLate.IsOpen("completed").Should().BeTrue();
    }

    [Fact]
    public void Production_done_is_false_for_null_and_running_statuses()
    {
        ProductionLate.IsProductionDone(null).Should().BeFalse();
        ProductionLate.IsProductionDone("new").Should().BeFalse();
        ProductionLate.IsProductionDone("in_progress").Should().BeFalse();
        ProductionLate.IsProductionDone("paused").Should().BeFalse();
    }

    [Fact]
    public void Delivery_candidates_keep_completed_orders()
    {
        // «الأوامر الجاهزة للتسليم» بتستثني ClosedStatuses بس — فأمر completed لازم يفضل فيها.
        // لو completed اتضاف هنا: الأمر يختفي من التسليم ⇒ مستحيل يتسلّم ⇒ مستحيل يتقفل.
        ProductionLate.ClosedStatuses.Should().NotContain("completed");
        ProductionLate.ClosedStatuses.Should().BeEquivalentTo("delivered", "cancelled", "closed");
        ProductionLate.ProductionDoneStatuses.Should().Contain("completed");
    }

    [Fact]
    public void IsOpen_matches_the_closed_statuses()
    {
        ProductionLate.IsOpen("in_progress").Should().BeTrue();
        ProductionLate.IsOpen("pending").Should().BeTrue();
        ProductionLate.IsOpen(null).Should().BeTrue();

        foreach (var status in ProductionLate.ClosedStatuses)
        {
            ProductionLate.IsOpen(status).Should().BeFalse();
        }
    }
}
