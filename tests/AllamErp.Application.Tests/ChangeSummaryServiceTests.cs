using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// ذاكرة كارت «اللي اتغير من آخر مرة»: بتتحفظ في جدول الإعدادات لكل مستخدم وكل رقم،
/// وبتقارن بالزيارة اللي قبلها أو بفترة سابقة، وبتقلم التاريخ القديم.
/// </summary>
public sealed class ChangeSummaryServiceTests
{
    private sealed class FixedClock : IClock
    {
        public FixedClock(DateOnly today) => Today = today;

        public DateTime UtcNow => DateTime.UtcNow;

        public DateOnly Today { get; }
    }

    private static (AppDbContext Db, ChangeSummaryService Service) Store(DateOnly today, string name)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);
        return (db, new ChangeSummaryService(db, new FixedClock(today)));
    }

    private static ChangeMetric Sales(decimal value) =>
        new("sales.month", "المبيعات المحققة", value, ChangeUnit.Money, ChangeDirection.HigherIsBetter);

    private static ChangeMetric Late(decimal value) =>
        new("orders.late", "أوامر متأخرة", value, ChangeUnit.Count, ChangeDirection.LowerIsBetter);

    [Fact]
    public async Task The_first_visit_has_nothing_to_compare_with()
    {
        var today = new DateOnly(2026, 12, 31);
        var (_, service) = Store(today, nameof(The_first_visit_has_nothing_to_compare_with));

        var summary = await service.CompareAsync(new[] { Sales(5000m) }, userId: 1);

        summary.IsFirstVisit.Should().BeTrue();
        summary.Rows.Should().ContainSingle();
        summary.Rows[0].IsNew.Should().BeTrue();
    }

    [Fact]
    public async Task The_second_visit_compares_with_the_first_one()
    {
        var today = new DateOnly(2026, 12, 31);
        var (_, service) = Store(today, nameof(The_second_visit_compares_with_the_first_one));

        await service.RecordAsync(new[] { Sales(5000m) }, userId: 1);
        var summary = await service.CompareAsync(new[] { Sales(6000m) }, userId: 1);

        summary.IsFirstVisit.Should().BeFalse();
        summary.Rows[0].Delta.Should().Be(1000m);
        summary.Rows[0].DeltaPct.Should().Be(20m);
        summary.Rows[0].IsBetter.Should().BeTrue();
    }

    [Fact]
    public async Task Every_user_has_their_own_numbers()
    {
        var today = new DateOnly(2026, 12, 31);
        var (_, service) = Store(today, nameof(Every_user_has_their_own_numbers));

        await service.RecordAsync(new[] { Sales(5000m) }, userId: 1);
        var other = await service.CompareAsync(new[] { Sales(6000m) }, userId: 2);

        other.IsFirstVisit.Should().BeTrue("مستخدم تاني مالوش أرقام محفوظة");
    }

    [Fact]
    public async Task Two_records_in_one_day_keep_one_history_point()
    {
        var today = new DateOnly(2026, 12, 31);
        var (db, service) = Store(today, nameof(Two_records_in_one_day_keep_one_history_point));

        await service.RecordAsync(new[] { Sales(100m) }, userId: 1);
        await service.RecordAsync(new[] { Sales(250m) }, userId: 1);

        var rows = await db.AppSettings.Where(setting => setting.Key.StartsWith("change-summary.1.")).ToListAsync();
        rows.Should().ContainSingle();
        rows[0].Value.Should().Contain("250");
    }

    [Fact]
    public async Task Another_period_uses_the_closest_day_at_or_before_the_target()
    {
        var today = new DateOnly(2026, 12, 31);
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(nameof(Another_period_uses_the_closest_day_at_or_before_the_target)).Options);

        // نفس الجدول، وثلاث ساعات مختلفة: زيارة من ١٠ أيام، وزيارة من ٦ أيام، والنهاردة.
        await new ChangeSummaryService(db, new FixedClock(today.AddDays(-10)))
            .RecordAsync(new[] { Sales(700m) }, userId: 1);
        await new ChangeSummaryService(db, new FixedClock(today.AddDays(-6)))
            .RecordAsync(new[] { Sales(800m) }, userId: 1);

        var service = new ChangeSummaryService(db, new FixedClock(today));
        var summary = await service.CompareAsync(new[] { Sales(900m) }, userId: 1, periodDays: 7);

        // المطلوب ٢٤/١٢ — أقرب يوم محفوظ قبله أو عليه هو ٢١/١٢ (٧٠٠).
        summary.PeriodDays.Should().Be(7);
        summary.Rows[0].Previous.Should().Be(700m);
        summary.Rows[0].Delta.Should().Be(200m);
    }

    [Fact]
    public async Task Old_history_is_pruned()
    {
        var today = new DateOnly(2026, 12, 31);
        var (db, service) = Store(today, nameof(Old_history_is_pruned));

        // صف قديم جدًا محفوظ من ٩٠ يوم — لازم يتقلم لما نسجّل النهاردة.
        db.AppSettings.Add(new AllamErp.Domain.Entities.AppSetting
        {
            Key = ChangeSummaryService.KeyFor(1, "sales.month"),
            DataType = "json",
            Value = "{\"Value\":10,\"At\":\"2026-01-01T00:00:00+00:00\",\"History\":[{\"Day\":\"2026-01-01\",\"At\":\"2026-01-01T00:00:00+00:00\",\"Value\":10}]}"
        });
        await db.SaveChangesAsync();

        await service.RecordAsync(new[] { Sales(50m) }, userId: 1);

        var row = await db.AppSettings.SingleAsync(setting => setting.Key == ChangeSummaryService.KeyFor(1, "sales.month"));
        row.Value.Should().NotContain("2026-01-01");
    }

    [Fact]
    public async Task A_lower_number_can_be_the_better_one()
    {
        var today = new DateOnly(2026, 12, 31);
        var (_, service) = Store(today, nameof(A_lower_number_can_be_the_better_one));

        await service.RecordAsync(new[] { Late(5m) }, userId: 1);
        var summary = await service.CompareAsync(new[] { Late(2m) }, userId: 1);

        summary.Rows[0].IsBetter.Should().BeTrue("الأوامر المتأخرة أقل = أحسن");
        summary.Rows[0].Delta.Should().Be(-3m);
    }
}
