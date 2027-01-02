using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Integrations;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// ربح أمر التشغيل على سطحين (كارت الأمر + تقرير ربح أوامر التشغيل):
/// لازم يطلعوا **نفس الرقم** لنفس الأمر، والإيراد على المسلّم بس، والأساس يبان كلمة.
/// </summary>
public sealed class OrderProfitSurfacesTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-orderprofit-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now);

    public OrderProfitSurfacesTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_databasePath}");
        services.AddAllamErpIntegrations();
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        try { File.Delete(_databasePath); } catch { /* ملف مؤقت */ }
    }

    private static ProductionOrder Order(int customerId, string status, decimal actualCost) => new()
    {
        OrderNumber = "PO-PROFIT-1",
        CustomerId = customerId,
        ProductName = "تيشيرت",
        Qty = 10,
        SalePrice = 100m,
        Status = status,
        ActualCost = actualCost,
        OrderDate = Today.AddDays(-5),
        Department = Departments.Sewing
    };

    private async Task<(AppDbContext Db, int CustomerId)> SeedAsync(string status, decimal actualCost)
    {
        var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = new Customer { Code = "OP-1", Name = "عميل أوامر", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var order = Order(customer.Id, status, actualCost);
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();
        return (db, customer.Id);
    }

    [Fact]
    public async Task A_closed_order_reads_actual_cost_on_both_surfaces()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = new Customer { Code = "OP-C1", Name = "عميل مقفول", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var order = Order(customer.Id, ProductionService.ClosedStatus, 500m);
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var card = await scope.ServiceProvider.GetRequiredService<ProfitabilityService>().OrderProfitAsync(order.Id);
        var builder = new ReportBuilder(db, scope.ServiceProvider.GetRequiredService<IClock>());
        var report = await builder.BuildAsync("profit", Today.AddDays(-10), Today.AddDays(1));
        var row = report[0].Rows.Single();

        // الإيراد على المسلّم (مفيش تسليم = صفر) والتكلفة ActualCost المقفول — في الاتنين.
        card!.Revenue.Should().Be(0m, "أمر ما اتسلّمش إيراده صفر");
        card.TotalCost.Should().Be(500m);
        card.Profit.Should().Be(-500m, "أمر مقفول من غير تسليم: بيظهر بأرقامه");
        card.Undelivered.Should().Be(1000m, "١٠ × ١٠٠ لسه ما اتسلّمش");
        card.BasisLabel.Should().Contain("فعلي");

        row[3].Should().Contain("0.00", "الإيراد في التقرير صفر كمان");
        row[8].Should().Contain("500.00", "نفس ربح الكارت — مش رقم تاني");
        row[11].Should().Be("فعلي", "الأساس كلمة على الشاشة");
        row[12].Should().Contain("1,000.00", "لسه ما اتسلّمش");
    }

    [Fact]
    public async Task An_open_order_is_estimated_and_shows_what_is_not_delivered()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = new Customer { Code = "OP-O1", Name = "عميل مفتوح", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var order = Order(customer.Id, "open", 0m);
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var card = await scope.ServiceProvider.GetRequiredService<ProfitabilityService>().OrderProfitAsync(order.Id);

        card!.Revenue.Should().Be(0m, "شغل لسه في الورشة مش بيع");
        card.CostBasis.Should().Be("unrecorded", "مفيش تكلفة مرحّلة ولا ActualCost");
        card.Undelivered.Should().Be(1000m);
        card.InProgress.Should().BeTrue("أمر مفتوح ما اتسلّمش — «قيد التنفيذ»");
        card.MarginPct.Should().BeNull("الهامش بيتحسب أول تسليم، مش −١٠٠٪");
        card.BasisLabel.Should().Contain("قيد التنفيذ");
    }

    [Fact]
    public async Task An_open_order_reads_the_same_components_on_both_surfaces()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = new Customer { Code = "OP-M1", Name = "عميل مكوّنات", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var order = Order(customer.Id, "open", 0m);
        db.ProductionOrders.Add(order);
        var item = new Item { Sku = "SKU-M", Name = "خامات", AvgCost = 700m, MinQty = 0m };
        db.Items.Add(item);
        await db.SaveChangesAsync();
        var issue = new MaterialIssue
        {
            IssueNumber = "MI-M", ProductionOrderId = order.Id, IssueDate = Today.AddDays(-1), Status = "posted"
        };
        db.MaterialIssues.Add(issue);
        await db.SaveChangesAsync();
        db.MaterialIssueLines.Add(new MaterialIssueLine
        {
            IssueId = issue.Id, ItemId = item.Id, Qty = 1m, UnitCost = 700m, TotalCost = 700m
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var card = await scope.ServiceProvider.GetRequiredService<ProfitabilityService>().OrderProfitAsync(order.Id);
        var builder = new ReportBuilder(db, scope.ServiceProvider.GetRequiredService<IClock>());
        var report = await builder.BuildAsync("profit", Today.AddDays(-10), Today.AddDays(1));
        var row = report[0].Rows.Single();

        // نفس المكوّنات (٧٠٠) على السطحين، وإيراد صفر لأن الأمر ما اتسلّمش.
        card!.TotalCost.Should().Be(700m, "خامات مصروفة ٧٠٠ — نفس مصدر التقرير");
        card.InProgress.Should().BeTrue();
        card.MarginPct.Should().BeNull();
        row[7].Should().Contain("700.00");
        row[8].Should().Be("—", "قيد التنفيذ مش خسارة ٧٠٠");
        row[11].Should().Be("قيد التنفيذ");
    }

    [Fact]
    public async Task Cost_recorded_after_close_shows_as_a_marker_not_a_second_number()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = new Customer { Code = "OP-A1", Name = "عميل بعد الإغلاق", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var order = Order(customer.Id, ProductionService.ClosedStatus, 500m);
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();

        // صرف خامات ٧٠٠ بعد الإغلاق — المكوّنات بقت أكبر من ActualCost المقفول.
        var item = new Item { Sku = "SKU-OP", Name = "خامات", AvgCost = 700m, MinQty = 0m };
        db.Items.Add(item);
        await db.SaveChangesAsync();
        var issue = new MaterialIssue
        {
            IssueNumber = "MI-1",
            ProductionOrderId = order.Id,
            IssueDate = Today.AddDays(-1),
            Status = "posted"
        };
        db.MaterialIssues.Add(issue);
        await db.SaveChangesAsync();
        db.MaterialIssueLines.Add(new MaterialIssueLine
        {
            IssueId = issue.Id, ItemId = item.Id, Qty = 1m, UnitCost = 700m, TotalCost = 700m, Note = "خامات"
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var builder = new ReportBuilder(db, scope.ServiceProvider.GetRequiredService<IClock>());
        var report = await builder.BuildAsync("profit", Today.AddDays(-10), Today.AddDays(1));
        var row = report[0].Rows.Single();

        row[7].Should().Contain("500.00", "التكلفة المحسوبة على الأمر المقفول = ActualCost");
        row[8].Should().Contain("500.00", "والربح رقم واحد — مش رقمين متعارضين");
        report[0].Summary.Should().Contain(line => line.Contains("بعد الإغلاق") && line.Contains("200.00"),
            "الفرق ٧٠٠ − ٥٠٠ لازم يبان كعلامة");
    }
}
