using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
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
/// قسم الخياطة على SQLite: الأمر بيتعمل من جوه القسم، والحساب بيتخزّن في بنوده،
/// وبيترجع زي ما هو لما الشاشة تفتحه تاني. القماش مستبعد في CMT وداخل في «لحسابي».
/// </summary>
public sealed class SewingServiceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-sewing-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public SewingServiceTests()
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
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private async Task<(SewingService Service, int CustomerId, AppDbContext Db, List<ProductionStage> Stages)> SetupAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var customer = new Customer { Code = "SEW-1", Name = "مصنع الشروق للملابس" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var stages = await db.ProductionStages.OrderBy(s => s.SortOrder).Take(3).ToListAsync();
        return (_scope.ServiceProvider.GetRequiredService<SewingService>(), customer.Id, db, stages);
    }

    private static SewingOrderRequest Request(int customerId, List<ProductionStage> stages,
        OperationMode mode = OperationMode.CmtForOthers, int qty = 100) => new(
        CustomerId: customerId,
        ProductName: "تيشيرت قطن — أبيض",
        Mode: mode,
        MachineOwned: true,
        WastePercent: 3m,
        Qty: qty,
        SalePricePerPiece: mode == OperationMode.OwnAccount ? 60m : 0m,
        TargetMarginPct: 20m,
        MachineRatePerHour: 45m,
        MachineMinutes: 240m,
        FabricCost: mode == OperationMode.OwnAccount ? 1000m : 0m,
        OtherCost: 0m,
        OrderDate: new DateOnly(2026, 12, 20),
        DueDate: new DateOnly(2026, 12, 27),
        PaymentTermsNote: "٥٠٪ مقدم والباقي عند التسليم",
        Stages: new List<SewingStageEntry>
        {
            new(stages[0].Id, qty, 5m, 3.5m, 1.2m),
            new(stages[1].Id, qty, 12m, 8m, 6.5m),
            new(stages[2].Id, qty, 7m, 5m, 3m)
        });

    [Fact]
    public async Task A_cmt_order_is_created_inside_the_sewing_department_with_its_cost_lines()
    {
        var (service, customerId, db, stages) = await SetupAsync();

        var result = await service.SaveAsync(null, Request(customerId, stages));
        result.IsSuccess.Should().BeTrue(result.Error?.Message);

        var order = await db.ProductionOrders.Include(o => o.CostLines)
            .FirstAsync(o => o.Id == result.Value);

        order.Department.Should().Be(Departments.Sewing);
        order.Mode.Should().Be(OperationMode.CmtForOthers);
        order.WastePercent.Should().Be(3m);
        order.SalePrice.Should().Be(24m); // (5 + 12 + 7) مصنعية القطعة
        order.EstimatedCost.Should().Be(1884.9m); // أجور 1650 + مكن 180 + هالك 54.9

        order.CostLines.Should().Contain(l => l.Category == SewingCostCategories.Fabric && l.Estimated == 0m);
        order.CostLines.Count(l => l.Category == SewingCostCategories.Stage).Should().Be(3);
        order.CostLines.Should().ContainSingle(l => l.Category == SewingCostCategories.Machine);
        order.CostLines.Should().ContainSingle(l => l.Category == SewingCostCategories.Waste);
    }

    [Fact]
    public async Task Opening_the_order_again_returns_the_same_cost_and_profit()
    {
        var (service, customerId, db, stages) = await SetupAsync();
        var created = await service.SaveAsync(null, Request(customerId, stages));

        var detail = await service.GetAsync(created.Value);

        detail.Should().NotBeNull();
        detail!.Costing.FabricInCost.Should().BeFalse();
        detail.Costing.Revenue.Should().Be(2400m);
        detail.Costing.Labour.Should().Be(1650m);
        detail.Costing.Machine.Should().Be(180m);
        detail.Costing.Profit.Should().Be(2400m - 1884.9m);
        detail.Costing.UnitRevenue.Should().Be(24m);
        detail.Stages.Should().HaveCount(3);
        detail.Stages[1].FeePerPiece.Should().Be(12m);
        detail.Stages[1].WagePerPiece.Should().Be(8m);
        detail.Stages[1].MinutesPerPiece.Should().Be(6.5m);

        // بنود المصنعية والوقت محفوظة في مكونات الأمر، مش في بنود التكلفة.
        var components = await db.OrderComponents.Where(c => c.ProductionOrderId == created.Value).ToListAsync();
        components.Count(c => c.Kind == "sewing_fee").Should().Be(3);
        components.Count(c => c.Kind == "sewing_time").Should().Be(3);
    }

    [Fact]
    public async Task Own_account_puts_the_fabric_in_the_cost_and_uses_the_sale_price()
    {
        var (service, customerId, _, stages) = await SetupAsync();

        var created = await service.SaveAsync(null, Request(customerId, stages, OperationMode.OwnAccount));
        var detail = await service.GetAsync(created.Value);

        detail!.Costing.FabricInCost.Should().BeTrue();
        detail.Costing.Fabric.Should().Be(1000m);
        detail.Costing.Revenue.Should().Be(6000m); // 60 × 100 سعر البيع، مش مصنعية المراحل
    }

    [Fact]
    public async Task Editing_an_order_replaces_its_lines_instead_of_duplicating_them()
    {
        var (service, customerId, db, stages) = await SetupAsync();
        var created = await service.SaveAsync(null, Request(customerId, stages));

        var edited = Request(customerId, stages, qty: 200);
        var updated = await service.SaveAsync(created.Value, edited);

        updated.Value.Should().Be(created.Value);
        var lines = await db.OrderCostLines.Where(l => l.ProductionOrderId == created.Value).ToListAsync();
        lines.Count(l => l.Category == SewingCostCategories.Stage).Should().Be(3);
        var order = await db.ProductionOrders.FirstAsync(o => o.Id == created.Value);
        order.Qty.Should().Be(200);
        order.SalePrice.Should().Be(24m);
    }

    [Fact]
    public async Task The_department_list_shows_profit_and_the_operation_type()
    {
        var (service, customerId, _, stages) = await SetupAsync();
        await service.SaveAsync(null, Request(customerId, stages));

        var rows = await service.ListAsync();

        rows.Should().HaveCount(1);
        rows[0].ModeLabel.Should().Be("تصنيع للغير");
        rows[0].Revenue.Should().Be(2400m);
        rows[0].Profit.Should().Be(515.1m);
        rows[0].CustomerName.Should().Be("مصنع الشروق للملابس");
    }

    [Fact]
    public async Task The_default_operation_type_for_sewing_is_cmt()
    {
        OperationModes.DefaultFor(Departments.Sewing).Should().Be(OperationMode.CmtForOthers);
        OperationModes.DefaultFor(Departments.Silk).Should().Be(OperationMode.PrintForOthers);
    }

    [Fact]
    public async Task The_form_path_saves_the_operation_type_machine_and_waste_on_the_order()
    {
        var (service, customerId, db, stages) = await SetupAsync();

        // ده نفس المسار اللي الفورم بيمشيه: SewingService.SaveAsync عبر IDepartmentOrderForm.
        var created = await service.SaveAsync(null, Request(customerId, stages));
        var order = await db.ProductionOrders.FirstAsync(o => o.Id == created.Value);

        order.Mode.Should().Be(OperationMode.CmtForOthers);
        order.MachineOwned.Should().BeTrue();
        order.WastePercent.Should().Be(3m);
        order.Department.Should().Be(Departments.Sewing);
        // مفتاح المكن للوحدة = 180 ÷ 100، وبضاعة العميل صفر في CMT.
        order.MachineDepreciationPerUnit.Should().Be(1.8m);
        order.MachineOutsourcePerUnit.Should().Be(0m);
        order.CustomerGoodsPerUnit.Should().Be(0m);
    }

    [Fact]
    public async Task The_unified_screen_creates_a_sewing_order_that_keeps_its_operation_type()
    {
        var (_, customerId, db, _) = await SetupAsync();
        var source = _scope.ServiceProvider
            .GetRequiredService<IEnumerable<IDepartmentOrderSource>>()
            .First(s => s.DepartmentKey == Departments.Sewing);

        var draft = new DepartmentOrderDraft(customerId, "تيشيرت قطن — أبيض", 250, 30m,
            new DateOnly(2026, 12, 30), OperationMode.CmtForOthers, MachineOwned: false, WastePercent: 4m,
            MachineDepreciationPerUnit: 0m, MachineOutsourcePerUnit: 2.5m, CustomerGoodsPerUnit: 0m);

        var result = await source.CreateAsync(draft);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);

        var order = await db.ProductionOrders.OrderByDescending(o => o.Id).FirstAsync();
        order.Department.Should().Be(Departments.Sewing);
        order.Mode.Should().Be(OperationMode.CmtForOthers);
        order.MachineOwned.Should().BeFalse();
        order.WastePercent.Should().Be(4m);
        order.MachineOutsourcePerUnit.Should().Be(2.5m);
        order.Qty.Should().Be(250);
    }
}
