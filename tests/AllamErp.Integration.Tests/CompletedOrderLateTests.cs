using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// أمر خلصت مراحله (completed) مش «متأخر»، بس لسه مفتوح: بيتسلّم ويتقفل عادي.
/// الشاشتين اللي كانوا بيقولوا العكس: عدّادات الرئيسية/التنبيهات (كانت بتعدّه متأخر للأبد)
/// وقايمة «الأوامر الجاهزة للتسليم» (كانت بتستثنيه لو completed اتعدّ مقفول).
/// </summary>
public sealed class CompletedOrderLateTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-completed-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public CompletedOrderLateTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "محمد علام",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // a pooled handle can outlive the context briefly
        }
    }

    private async Task<AppDbContext> SeedAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        return db;
    }

    private IClock Clock => _scope.ServiceProvider.GetRequiredService<IClock>();

    private ProductionService Production(AppDbContext db)
    {
        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        var clock = Clock;
        return new ProductionService(db, new DocumentSequenceService(db), new SettingsService(db),
            new AuditWriter(db, user, clock), user, clock);
    }

    private HomeInsightsService Home(AppDbContext db) =>
        new(db, Clock, _scope.ServiceProvider.GetRequiredService<ICurrentUser>());

    /// <summary>أمر مبيعات خياطة ميعاده عدّى، وكل مراحله النشطة خلصت، وحالته completed.</summary>
    private async Task<ProductionOrder> CompletedLateOrderAsync(AppDbContext db, int qty = 100)
    {
        var today = Clock.Today;
        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..12], Name = "عميل أمر مكتمل", CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var created = await Production(db).CreateOrderAsync(new ProductionOrderRequest(
            customer.Id, Departments.Sewing, "cmt", today.AddDays(-10), today.AddDays(-3), qty, 15m, 20m));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var order = created.Value;
        // نفس اللي بيحصل في LogBatchAsync لما كل المراحل توصل الكمية: كل سطر completed والحالة completed.
        foreach (var progress in order.StageProgress)
        {
            progress.QtyCompleted = qty;
            progress.Status = "completed";
            progress.StartDate = today.AddDays(-8);
            progress.EndDate = today.AddDays(-4);
        }

        order.Status = "completed";
        await db.SaveChangesAsync();
        return order;
    }

    [Fact]
    public async Task Completed_order_is_not_late_but_is_still_an_open_order()
    {
        var db = await SeedAsync();
        var home = Home(db);
        var before = await home.LoadOverviewAsync();

        var order = await CompletedLateOrderAsync(db);

        var after = await home.LoadOverviewAsync();
        after.Kpis.LateOrders.Should().Be(before.Kpis.LateOrders, "الإنتاج خلص — مفيش تأخير جديد");
        after.Kpis.OpenOrders.Should().Be(before.Kpis.OpenOrders + 1, "الأمر لسه مفتوح: مستني تسليم وفلوس");

        var alerts = await home.LoadAlertsAsync();
        alerts.Should().NotContain(a => a.Key == $"late-order:{order.Id}");

        // شاشة الرئيسية: العدّاد وكلمة الحالة على الأمر نفسه.
        var dashboard = await new DashboardService(db, Clock).LoadAsync();
        dashboard.Kpis.LateOrders.Should().Be(before.Kpis.LateOrders);
        var row = dashboard.Orders.FirstOrDefault(r => r.Document == order.OrderNumber);
        row.Should().NotBeNull("الأمر المكتمل لسه من الأوامر الشغالة على الرئيسية");
        row!.Status.Should().Be("خلص — مستني تسليم");
        row.Tone.Should().NotBe("danger");
    }

    [Fact]
    public async Task Completed_order_is_delivered_then_closed()
    {
        var db = await SeedAsync();
        var production = Production(db);
        var order = await CompletedLateOrderAsync(db);

        var delivered = await production.DeliverAsync(order.Id, order.Qty, Clock.Today);
        delivered.IsSuccess.Should().BeTrue(delivered.IsFailure ? delivered.Error.Message : string.Empty);
        (await db.ProductionOrders.AsNoTracking().FirstAsync(o => o.Id == order.Id)).Status
            .Should().Be("delivered");

        var closed = await production.CloseOrderAsync(order.Id);
        closed.IsSuccess.Should().BeTrue(closed.IsFailure ? closed.Error.Message : string.Empty);
        (await db.ProductionOrders.AsNoTracking().FirstAsync(o => o.Id == order.Id)).Status
            .Should().Be(ProductionService.ClosedStatus);
    }
}
