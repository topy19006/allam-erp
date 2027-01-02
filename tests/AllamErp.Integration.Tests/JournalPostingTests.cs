using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

[Collection("sqlserver")]
[Trait("db", "sqlserver")]
public class JournalPostingTests
{
    private readonly SqlServerFixture _fixture;

    public JournalPostingTests(SqlServerFixture fixture) => _fixture = fixture;

    private JournalPostingService CreateService(Infrastructure.Persistence.AppDbContext db) =>
        new(db, new DocumentSequenceService(db), new SystemClock());

    [SkippableFact]
    public async Task Seeder_creates_admin_chart_and_fiscal_year()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();

        (await db.Users.CountAsync(u => u.UserName == "admin")).Should().Be(1);
        (await db.Accounts.CountAsync()).Should().BeGreaterThan(20);
        (await db.AccountMappings.CountAsync()).Should().Be(AccountKeys.All.Length);
        // سنة النهاردة تحديدًا: قاعدة الاختبار ممكن يكون فيها سنين تانية (تشغيل عدّى نص الليل)،
        // والعدد الكلي مش معناه حاجة.
        var currentYear = new SystemClock().Today.Year;
        (await db.FiscalYears.CountAsync(y => y.YearCode == currentYear)).Should().Be(1);
        (await db.FiscalPeriods.CountAsync(p => p.FiscalYear!.YearCode == currentYear)).Should().Be(12);
    }

    [SkippableFact]
    public async Task Balanced_entry_posts_and_moves_account_balances()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var cash = await db.Accounts.SingleAsync(a => a.Code == "1110");
        var revenue = await db.Accounts.SingleAsync(a => a.Code == "4110");
        var service = CreateService(db);
        var cashBefore = (await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == cash.Id)).Balance;
        var revenueBefore = (await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == revenue.Id)).Balance;

        var result = await service.PostAsync(new PostJournalRequest(
            new DateOnly(2026, 3, 15),
            new[]
            {
                new JournalLineRequest(cash.Id, 1140m, 0m),
                new JournalLineRequest(revenue.Id, 0m, 1140m)
            },
            "manual",
            "test entry"));

        result.IsSuccess.Should().BeTrue();
        result.Value.EntryNumber.Should().StartWith("JE-2026-");

        var refreshed = await db.Accounts.AsNoTracking().Where(a => a.Id == cash.Id || a.Id == revenue.Id).ToListAsync();
        (refreshed.Single(a => a.Id == cash.Id).Balance - cashBefore).Should().Be(1140m);
        (refreshed.Single(a => a.Id == revenue.Id).Balance - revenueBefore).Should().Be(-1140m);
    }

    [SkippableFact]
    public async Task Unbalanced_entry_is_rejected()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var cash = await db.Accounts.SingleAsync(a => a.Code == "1110");
        var revenue = await db.Accounts.SingleAsync(a => a.Code == "4110");

        var result = await CreateService(db).PostAsync(new PostJournalRequest(
            new DateOnly(2026, 3, 15),
            new[]
            {
                new JournalLineRequest(cash.Id, 100m, 0m),
                new JournalLineRequest(revenue.Id, 0m, 90m)
            }));

        result.IsFailure.Should().BeTrue();
    }

    [SkippableFact]
    public async Task Posting_into_a_closed_period_is_rejected()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        // رقم الفترة مش فريد عبر السنين — لازم يتقيّد بالسنة اللي القيد بيقع فيها.
        var year = await FiscalYearTestSeed.EnsureYearAsync(db, 2026);
        var period = await db.FiscalPeriods.SingleAsync(p => p.FiscalYearId == year.Id && p.PeriodNo == 4);
        period.Status = FiscalStatus.Closed;
        await db.SaveChangesAsync();

        var cash = await db.Accounts.SingleAsync(a => a.Code == "1110");
        var revenue = await db.Accounts.SingleAsync(a => a.Code == "4110");

        var result = await CreateService(db).PostAsync(new PostJournalRequest(
            new DateOnly(2026, 4, 10),
            new[]
            {
                new JournalLineRequest(cash.Id, 100m, 0m),
                new JournalLineRequest(revenue.Id, 0m, 100m)
            }));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("journal.periodClosed");

        period = await db.FiscalPeriods.SingleAsync(p => p.FiscalYearId == year.Id && p.PeriodNo == 4);
        period.Status = FiscalStatus.Open;
        await db.SaveChangesAsync();
    }

    [SkippableFact]
    public async Task An_entry_can_be_reversed_only_once()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var cash = await db.Accounts.SingleAsync(a => a.Code == "1110");
        var revenue = await db.Accounts.SingleAsync(a => a.Code == "4110");
        var service = CreateService(db);

        var posted = await service.PostAsync(new PostJournalRequest(
            new DateOnly(2026, 5, 2),
            new[]
            {
                new JournalLineRequest(cash.Id, 500m, 0m),
                new JournalLineRequest(revenue.Id, 0m, 500m)
            }));

        var first = await service.ReverseAsync(posted.Value.Id, new DateOnly(2026, 5, 3), "خطأ في المبلغ");
        first.IsSuccess.Should().BeTrue();

        var second = await service.ReverseAsync(posted.Value.Id, new DateOnly(2026, 5, 4), "محاولة ثانية");
        second.IsFailure.Should().BeTrue();
        second.Error.Code.Should().Be("journal.reversed");
    }

    [SkippableFact]
    public async Task Document_numbers_never_repeat_under_concurrency()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        var numbers = new List<string>();
        var tasks = Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var db = _fixture.CreateContext();
            var service = new DocumentSequenceService(db);
            return await service.NextAsync(AllamErp.Domain.Common.DocumentNumber.Invoice, 2026);
        });

        numbers.AddRange(await Task.WhenAll(tasks));

        numbers.Distinct().Count().Should().Be(numbers.Count);
    }

    [SkippableFact]
    public async Task RowVersion_rejects_a_stale_update_from_another_device()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var dbA = _fixture.CreateContext();
        await using var dbB = _fixture.CreateContext();

        var item = new Item { Sku = $"SKU-{Guid.NewGuid():N}", Name = "اختبار", CreatedAt = DateTime.UtcNow };
        dbA.Items.Add(item);
        await dbA.SaveChangesAsync();

        var fromA = await dbA.Items.SingleAsync(i => i.Id == item.Id);
        var fromB = await dbB.Items.SingleAsync(i => i.Id == item.Id);

        fromA.Name = "تعديل أول";
        await dbA.SaveChangesAsync();

        fromB.Name = "تعديل متأخر";
        var act = async () => await dbB.SaveChangesAsync();
        // الطبقة بتحوّل تعارض الـRowVersion لاستثناء عربي واضح (بند ٦٠) بدل استثناء EF الخام.
        await act.Should().ThrowAsync<AllamErp.Domain.Common.ConcurrencyConflictException>();

        dbA.Items.Remove(fromA);
        await dbA.SaveChangesAsync();
    }
}
