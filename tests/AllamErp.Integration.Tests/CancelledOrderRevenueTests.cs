using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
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
/// الأمر الملغي ملوش إيراد — بس تكلفته الحقيقية (الخامات والأجور اللي اتصرفت) بتفضل ظاهرة.
/// قبل كده كان بيتحسب بإيراد كامل في ربحية الأوامر، وأرباح الأقسام بتستبعده — تقريرين لنفس الفترة
/// برقمين مختلفين، والفرق هو الأوامر الملغية.
/// </summary>
public sealed class CancelledOrderRevenueTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-cancel-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly IClock _clock;

    public CancelledOrderRevenueTests()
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
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });

        _clock = _scope.ServiceProvider.GetRequiredService<IClock>();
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
            // pooled handle may outlive the context briefly
        }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private bool _ready;

    private async Task ReadyAsync()
    {
        if (_ready) return;
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        _ready = true;
    }

    private async Task<int> NewCustomerAsync()
    {
        await ReadyAsync();
        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..20], Name = "عميل إيراد", CreatedAt = _clock.UtcNow
        };
        Db().Customers.Add(customer);
        await Db().SaveChangesAsync();
        return customer.Id;
    }

    private async Task<int> NewOrderAsync(int customerId, string number, string status, DateOnly date,
        decimal salePrice = 65m, int qty = 100, decimal wage = 300m)
    {
        var order = new ProductionOrder
        {
            OrderNumber = number, CustomerId = customerId, Department = Departments.Sewing,
            Qty = qty, SalePrice = salePrice, OrderDate = date, DueDate = date.AddDays(7),
            Status = status, CreatedAt = _clock.UtcNow
        };
        Db().ProductionOrders.Add(order);
        await Db().SaveChangesAsync();

        if (wage > 0m)
        {
            Db().ProductionLogs.Add(new ProductionLog
            {
                ProductionOrderId = order.Id, WorkDate = date, QtyGood = qty, Wage = wage,
                MinutesWorked = 60, CreatedAt = _clock.UtcNow
            });
            await Db().SaveChangesAsync();
        }

        return order.Id;
    }

    private ReportsAnalyticsService Analytics() => new(Db(), _clock);

    [Fact]
    public async Task Cancelled_order_has_no_revenue_but_its_cost_stays_visible()
    {
        var customerId = await NewCustomerAsync();
        await NewOrderAsync(customerId, "SO-CANCEL-1", "cancelled", _clock.Today);

        var report = await Analytics().ProfitabilityAsync(_clock.Today, _clock.Today);

        var row = report.Rows.Should().ContainSingle(r => r.OrderNumber == "SO-CANCEL-1").Subject;
        row.Revenue.Should().Be(0m, "الأمر الملغي ملوش إيراد");
        row.Labor.Should().Be(300m, "الأجر اللي اتصرف فعلًا لازم يفضل ظاهر");
        row.Cost.Should().Be(300m);
        row.Profit.Should().Be(-300m, "خسارة حقيقية مش ربح مضخّم");
        row.IsCancelled.Should().BeTrue();
        row.StatusLabel.Should().Be("ملغي");
    }

    [Fact]
    public async Task Cancelled_order_outside_the_period_is_not_in_the_report_at_all()
    {
        var customerId = await NewCustomerAsync();
        await NewOrderAsync(customerId, "SO-OLD-CANCEL", "cancelled", _clock.Today.AddDays(-40));

        var report = await Analytics().ProfitabilityAsync(_clock.Today.AddDays(-1), _clock.Today);

        report.Rows.Should().NotContain(r => r.OrderNumber == "SO-OLD-CANCEL");
    }

    [Fact]
    public async Task Profitability_and_department_profit_agree_once_cancelled_orders_earn_nothing()
    {
        var customerId = await NewCustomerAsync();
        await NewOrderAsync(customerId, "SO-LIVE", "completed", _clock.Today);
        await NewOrderAsync(customerId, "SO-CANCELLED", "cancelled", _clock.Today);

        var profitability = await Analytics().ProfitabilityAsync(_clock.Today, _clock.Today);
        var sections = await _scope.ServiceProvider.GetRequiredService<DepartmentProfitService>()
            .BuildAsync(_clock.Today, _clock.Today);

        var sewing = sections.Rows.Single(r => r.Department == Departments.Sewing);
        var orderRevenue = profitability.Rows
            .Where(r => r.OrderNumber.StartsWith("SO-", StringComparison.Ordinal))
            .Sum(r => r.Revenue);

        // أرباح الأقسام بتستبعد الملغي، وربحية الأوامر بتحسبه بصفر — الاتنين لازم يطلعوا نفس الرقم.
        sewing.Revenue.Should().Be(6500m, "أمر واحد سليم ١٠٠ × ٦٥");
        orderRevenue.Should().Be(sewing.Revenue, "الملغي مابيزوّدش إيراد في أي تقرير");
    }
}
