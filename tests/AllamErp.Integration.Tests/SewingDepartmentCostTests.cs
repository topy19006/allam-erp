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
/// تكلفة أمر الإنتاج في مصدر الأوامر الموحّد: الفعلي لما فيه حركة مسجّلة، والتقديري معلّم
/// لما مفيش أي حركة، و«مش مسجّلة» لما مفيش لا ده ولا ده.
/// <para>
/// نفس الحالة اللي اتصلحت في أوامر الطباعة: <c>hasActivity</c> كان بيشوف الخامات والأجور
/// والهالك وبس، فأمر استهلاك ماكينته مسجّل ومفيش صرف خامات لسه كان تكلفته الحقيقية تتبدل
/// بتقدير من بنود الأمر — رقم مسجّل يختفي.
/// </para>
/// </summary>
public sealed class SewingDepartmentCostTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-sewing-cost-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly IClock _clock;

    public SewingDepartmentCostTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        _clock = _scope.ServiceProvider.GetRequiredService<IClock>();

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
            // ملف القاعدة المؤقت بيتقفل مع الخروج؛ فشل الحذف مش فشل اختبار.
        }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private IDepartmentOrderSource Sewing() => _scope.ServiceProvider.GetServices<IDepartmentOrderSource>()
        .Single(s => s.DepartmentKey == Departments.Sewing);

    private async Task<int> SeedCustomerAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var customer = new Customer { Code = "CUS-SEW", Name = "عميل خياطة" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    private async Task AddOrderAsync(int customerId, decimal salePrice, decimal estimatedCost,
        decimal machinePerUnit, bool machineOwned, int qty = 100)
    {
        var db = Db();
        db.ProductionOrders.Add(new ProductionOrder
        {
            OrderNumber = $"SEW-{Guid.NewGuid():N}"[..14],
            CustomerId = customerId,
            Department = Departments.Sewing,
            OrderDate = _clock.Today,
            DueDate = _clock.Today.AddDays(10),
            Qty = qty,
            SalePrice = salePrice,
            EstimatedCost = estimatedCost,
            MachineOwned = machineOwned,
            MachineDepreciationPerUnit = machineOwned ? machinePerUnit : 0m,
            MachineOutsourcePerUnit = machineOwned ? 0m : machinePerUnit,
            Status = "new",
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_order_with_no_activity_shows_the_estimated_cost_and_says_so()
    {
        var customerId = await SeedCustomerAsync();
        await AddOrderAsync(customerId, salePrice: 10m, estimatedCost: 600m, machinePerUnit: 0m, machineOwned: true);

        var row = (await Sewing().ReadAsync(_clock.Today.AddDays(-1), _clock.Today.AddDays(1)))
            .Should().ContainSingle().Subject;

        row.Revenue.Should().Be(1000m);
        row.Cost.Should().Be(600m, "التقديري من بنود الأمر");
        row.CostBasis.Should().Be("estimated");
        row.Profit.Should().Be(400m);
    }

    [Fact]
    public async Task An_order_whose_only_recorded_cost_is_the_machine_stays_actual()
    {
        var customerId = await SeedCustomerAsync();

        // ماكينة مملوكة استهلاكها ٢ للقطعة على ١٠٠ = ٢٠٠ تكلفة **مسجّلة**، ومفيش صرف خامات لسه.
        await AddOrderAsync(customerId, salePrice: 10m, estimatedCost: 600m, machinePerUnit: 2m, machineOwned: true);

        var row = (await Sewing().ReadAsync(_clock.Today.AddDays(-1), _clock.Today.AddDays(1)))
            .Should().ContainSingle().Subject;

        row.CostBasis.Should().Be("actual", "الماكينة حركة مسجّلة — التقديري مش بديل عنها");
        row.Cost.Should().Be(200m, "التكلفة الحقيقية المسجّلة، مش ٦٠٠ تقديري");
    }

    [Fact]
    public async Task An_order_with_no_cost_at_all_is_marked_unrecorded_instead_of_full_profit()
    {
        var customerId = await SeedCustomerAsync();
        await AddOrderAsync(customerId, salePrice: 10m, estimatedCost: 0m, machinePerUnit: 0m, machineOwned: true);

        var row = (await Sewing().ReadAsync(_clock.Today.AddDays(-1), _clock.Today.AddDays(1)))
            .Should().ContainSingle().Subject;

        row.CostBasis.Should().Be("unrecorded");
        row.CostMissing.Should().BeTrue();
        row.Profit.Should().Be(0m, "مفيش تكلفة معروفة — مفيش ربح ١٠٠٪");
    }
}
