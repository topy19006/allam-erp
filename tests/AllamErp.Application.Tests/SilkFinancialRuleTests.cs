using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// قاعدة التقرير المالي FIN-02 — نفس مثال المشروع القديم: ٥٠٠ قطعة، لونان، شبلونتان،
/// سعر ٢٢ وتكلفة ١٠.٣٨ للقطعة.
/// </summary>
public class SilkFinancialRuleTests
{
    private static AppDbContext CreateContext(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);

    [Fact]
    public void Completed_standalone_job_uses_the_old_amounts()
    {
        SilkFinancialRule.Counts(false, SilkStatus.Completed, false, false).Should().BeTrue();
        SilkFinancialRule.Revenue(22m, 500, 500).Should().Be(11000.00m);
        SilkFinancialRule.Cost(10.38m, 500, 500).Should().Be(5190.00m);
    }

    [Fact]
    public void Printed_quantity_wins_over_required_quantity()
    {
        SilkFinancialRule.EffectiveQty(500, 480).Should().Be(480);
        SilkFinancialRule.EffectiveQty(500, 0).Should().Be(500);
        SilkFinancialRule.Revenue(22m, 500, 480).Should().Be(10560.00m);
    }

    [Theory]
    [InlineData(true, SilkStatus.Completed, true, false, false)]   // مرتبط بأوردر → بيتحسب في الأوردر
    [InlineData(false, SilkStatus.Completed, false, true, false)]  // محذوف
    [InlineData(false, SilkStatus.Cancelled, true, false, false)]  // ملغي حتى لو مسوّى
    [InlineData(false, SilkStatus.Printing, false, false, false)]  // لسه ما اكتملش وما اتصرفش
    [InlineData(false, SilkStatus.Printing, true, false, true)]    // مسوّى → يدخل
    [InlineData(false, SilkStatus.Completed, false, false, true)]  // مكتمل → يدخل
    public void Counting_rule_matches_financial_rs(bool linked, string status, bool settled, bool deleted, bool expected)
    {
        SilkFinancialRule.Counts(linked, status, settled, deleted).Should().Be(expected);
    }

    [Fact]
    public async Task Standalone_financial_totals_skip_linked_cancelled_and_deleted_jobs()
    {
        await using var db = CreateContext(nameof(Standalone_financial_totals_skip_linked_cancelled_and_deleted_jobs));
        var day = new DateTime(2026, 12, 20, 10, 0, 0);

        db.PrintingJobs.AddRange(
            new PrintingJob
            {
                JobNumber = "PRINT-1", CustomerId = 1, QtyRequired = 500, QtyPrinted = 500,
                SalePricePerPiece = 22m, CostPerPiece = 10.38m, Status = SilkStatus.Completed, CreatedAt = day
            },
            new PrintingJob
            {
                JobNumber = "PRINT-2", CustomerId = 1, ProductionOrderId = 7, QtyRequired = 500, QtyPrinted = 500,
                SalePricePerPiece = 22m, CostPerPiece = 10.38m, Status = SilkStatus.Completed, CreatedAt = day
            },
            new PrintingJob
            {
                JobNumber = "PRINT-3", CustomerId = 1, QtyRequired = 500, QtyPrinted = 500,
                SalePricePerPiece = 22m, CostPerPiece = 10.38m, Status = SilkStatus.Cancelled, CreatedAt = day
            },
            new PrintingJob
            {
                JobNumber = "PRINT-4", CustomerId = 1, QtyRequired = 500, QtyPrinted = 500,
                SalePricePerPiece = 22m, CostPerPiece = 10.38m, Status = SilkStatus.Completed, IsDeleted = true,
                CreatedAt = day
            });
        await db.SaveChangesAsync();

        var service = new ProfitabilityService(db);
        var result = await service.StandaloneFinancialAsync(
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));

        result.Revenue.Should().Be(11000.00m);
        result.Cost.Should().Be(5190.00m);
        result.JobCount.Should().Be(1);
    }
}
