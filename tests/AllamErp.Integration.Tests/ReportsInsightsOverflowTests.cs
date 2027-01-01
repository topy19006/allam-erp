using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// تقرير «الخطط مقابل التنفيذ» كان بيرمي OverflowException ويوقّع التقرير كله على قاعدة
/// الـ١٠٠× (مجموع كميات ١٥٠ ألف أمر بيعدّي حد الـint)، وتقرير الجودة كان بياخد ١٨ ثانية
/// بسبب EXISTS مترابطة على جدول أوامر الطباعة كله. الاختبارات دي بتمسك الاتنين.
/// </summary>
public sealed class ReportsInsightsOverflowTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-insights-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReportsInsightsOverflowTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    [Fact]
    public async Task خطة_بكميات_أكبر_من_حد_الـint_مابتوقعش_التقرير()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();

        db.ProductionStages.Add(new ProductionStage { Name = "قص", SortOrder = 1, IsActive = true });
        // الأمر بيكتب CustomerId = 1 — لازم العميل يبقى موجود.
        db.Customers.Add(new Customer { Id = 1, Code = "C-1", Name = "عميل اختبار", CreatedAt = clock.UtcNow });
        await db.SaveChangesAsync();

        // ٣ أوامر × ١٫٢ مليار = ٣٫٦ مليار قطعة — أكتر من int.MaxValue بكتير.
        for (var i = 0; i < 3; i++)
        {
            db.ProductionOrders.Add(new ProductionOrder
            {
                OrderNumber = $"BIG-{i}",
                CustomerId = 1,
                OrderDate = new DateOnly(2026, 1, 5),
                DueDate = new DateOnly(2026, 2, 5),
                Status = "in_production",
                Department = "sewing",
                ProductName = "تيشيرت",
                Qty = 1_200_000_000,
                SalePrice = 1m,
                EstimatedCost = 1m,
                CreatedAt = clock.UtcNow
            });
        }

        await db.SaveChangesAsync();

        var insights = _scope.ServiceProvider.GetRequiredService<ReportsInsightsService>();
        var report = await insights.PlanVsActualAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 1));

        report.Rows.Should().NotBeEmpty("التقرير لازم يطلع صفوف مش يرمي استثناء");
        report.Rows.Sum(r => r.PlannedQty).Should().Be(3_600_000_000L,
            "المجموع بيتحسب بـlong — int كان بيرمي OverflowException هنا");
    }

    [Fact]
    public async Task تقرير_الجودة_بيربط_كل_مشكلة_بأمرها_وعميلها()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();

        var first = new Customer { Code = "Q-1", Name = "عميل أول", CreatedAt = clock.UtcNow };
        var second = new Customer { Code = "Q-2", Name = "عميل تاني", CreatedAt = clock.UtcNow };
        db.Customers.AddRange(first, second);
        await db.SaveChangesAsync();

        var firstJob = new PrintingJob
        {
            JobNumber = "JOB-1", CustomerId = first.Id, DesignName = "تصميم أول",
            Status = "done", CreatedAt = clock.UtcNow
        };
        var secondJob = new PrintingJob
        {
            JobNumber = "JOB-2", CustomerId = second.Id, DesignName = "تصميم تاني",
            Status = "done", CreatedAt = clock.UtcNow
        };
        db.PrintingJobs.AddRange(firstJob, secondJob);
        await db.SaveChangesAsync();

        db.PrintingQualityIssues.AddRange(
            new PrintingQualityIssue
            {
                JobId = firstJob.Id, IssueDate = new DateOnly(2026, 5, 10), IssueType = "print",
                Qty = 5, Cost = 50m, Reason = "شحبرة"
            },
            new PrintingQualityIssue
            {
                JobId = secondJob.Id, IssueDate = new DateOnly(2026, 5, 11), IssueType = "color",
                Qty = 7, Cost = 70m, Reason = "لون"
            });
        await db.SaveChangesAsync();

        var service = new ReportsAnalyticsService(db, new SystemClock());
        var report = await service.QualityAsync(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31));

        report.TotalIssues.Should().Be(2);
        report.TotalQty.Should().Be(12);
        report.Issues.Should().Contain(i => i.Customer == "عميل أول" && i.Design == "تصميم أول");
        report.Issues.Should().Contain(i => i.Customer == "عميل تاني" && i.Design == "تصميم تاني");
        report.Customers.Should().HaveCount(2);
    }
}
