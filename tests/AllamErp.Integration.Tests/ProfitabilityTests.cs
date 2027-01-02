using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

[Collection("sqlserver")]
[Trait("db", "sqlserver")]
public class ProfitabilityTests
{
    private readonly SqlServerFixture _fixture;

    public ProfitabilityTests(SqlServerFixture fixture) => _fixture = fixture;

    private static ICurrentUser Manager()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = Modules.All.ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
        return user;
    }

    private static async Task<Customer> NewCustomerAsync(AppDbContext db)
    {
        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..20],
            Name = "عميل ربحية",
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    /// <summary>
    /// FIN-02: a printing job linked to a sewing order must never be counted twice.
    /// Its cost lands once inside the order, and its revenue is represented by the order price only.
    /// </summary>
    [SkippableFact]
    public async Task Linked_printing_job_is_never_counted_twice()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var user = Manager();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var customer = await NewCustomerAsync(db);

        var production = new ProductionService(db, new DocumentSequenceService(db), new SettingsService(db),
            new AuditWriter(db, user, new SystemClock()), user, new SystemClock());
        var printing = new PrintingService(db, new DocumentSequenceService(db), new SettingsService(db),
            new AuditWriter(db, user, new SystemClock()), user, new SystemClock());

        var order = await production.CreateOrderAsync(new ProductionOrderRequest(
            customer.Id, "sewing", "cmt", today, today.AddDays(10), 100, 20m, 25m));
        order.IsSuccess.Should().BeTrue(order.IsFailure ? order.Error.Message : string.Empty);

        // A printing job linked to the sewing order, with a real cost.
        var linkedJob = await printing.CreateJobAsync(new PrintingJobRequest(
            customer.Id, "تصميم مرتبط", 100, "customer", 5m, 2, 2, ProductionOrderId: order.Value.Id),
            "تجاوز إداري للاختبار");
        linkedJob.IsSuccess.Should().BeTrue(linkedJob.IsFailure ? linkedJob.Error.Message : string.Empty);

        db.PrintingCostLines.Add(new PrintingCostLine
        {
            JobId = linkedJob.Value.Id, Category = "حبر", IsFixed = false, Amount = 500m, Basis = "تشغيل"
        });

        // An independent printing job for another customer order.
        var independent = await printing.CreateJobAsync(new PrintingJobRequest(
            customer.Id, "تصميم مستقل", 300, "own", 3m, 1, 1), "تجاوز إداري للاختبار");
        independent.IsSuccess.Should().BeTrue(independent.IsFailure ? independent.Error.Message : string.Empty);

        // الإيراد بيتحقق عند التسليم: سطر تسليم بالكمية الكاملة — من غير التسليم ده إيراد الأمر صفر.
        db.DeliveryNotes.Add(new DeliveryNote
        {
            DeliveryNumber = "DN-PROFIT-1", ProductionOrderId = order.Value.Id, DeliveryDate = today, Qty = 100
        });

        await db.SaveChangesAsync();

        var profitability = new ProfitabilityService(db);
        var summary = await profitability.SummaryAsync(today, today);

        var orderRow = summary.Orders.Single(o => o.OrderId == order.Value.Id);
        orderRow.Revenue.Should().Be(2000m);
        orderRow.LinkedPrintingCost.Should().Be(500m);
        orderRow.TotalCost.Should().Be(500m);

        // Only the independent job contributes printing revenue: the linked one is inside the order.
        summary.PrintingRevenue.Should().Be(900m);
        summary.SewingRevenue.Should().Be(2000m);

        var totalRevenue = summary.SewingRevenue + summary.PrintingRevenue;
        totalRevenue.Should().Be(2900m, "the linked job revenue must not be added a second time");
    }
}
