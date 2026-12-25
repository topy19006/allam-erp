using AllamErp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// العقد المشترك بين أقسام النظام: نوع التشغيل · قسم المخزن · أمانة قماش العملاء.
/// أي كسر في الأسماء أو الافتراضات دي بيكسر شاشات الأقسام كلها.
/// </summary>
public class OperationsContractTests
{
    [Theory]
    [InlineData("garment", Departments.Sewing)]
    [InlineData("sewing", Departments.Sewing)]
    [InlineData("fabric", Departments.Sewing)]
    [InlineData("printing", Departments.Silk)]
    [InlineData("silk", Departments.Silk)]
    [InlineData("ink", Departments.Silk)]
    [InlineData("dtf", Departments.Dtf)]
    [InlineData("sub", Departments.Sub)]
    [InlineData("DTF", Departments.Dtf)]
    [InlineData("finished", Departments.General)]
    [InlineData("scrap", Departments.General)]
    [InlineData(null, Departments.General)]
    public void Warehouse_kind_maps_to_one_department(string? kind, string expected)
    {
        Departments.OfWarehouseKind(kind).Should().Be(expected);
    }

    [Fact]
    public void Sewing_orders_default_to_cmt_and_printing_jobs_to_print_for_others()
    {
        new ProductionOrder().Mode.Should().Be(OperationMode.CmtForOthers);
        new PrintingJob().Mode.Should().Be(OperationMode.PrintForOthers);
    }

    [Fact]
    public void Every_order_carries_the_department_it_was_created_in()
    {
        new ProductionOrder().Department.Should().Be(Departments.Sewing);
        new PrintingJob().Department.Should().Be(Departments.Silk);
        typeof(OrderBase).GetProperty(nameof(OrderBase.Department))!.PropertyType.Should().Be<string>();
    }

    [Fact]
    public void Department_default_mode_follows_the_department()
    {
        OperationModes.DefaultFor(Departments.Sewing).Should().Be(OperationMode.CmtForOthers);
        OperationModes.DefaultFor(Departments.Silk).Should().Be(OperationMode.PrintForOthers);
        OperationModes.DefaultFor(Departments.Dtf).Should().Be(OperationMode.PrintForOthers);
        OperationModes.DefaultFor(Departments.Sub).Should().Be(OperationMode.PrintForOthers);
    }

    [Fact]
    public void Materials_are_in_cost_only_for_own_account()
    {
        OperationModes.MaterialsInCost(OperationMode.OwnAccount).Should().BeTrue();
        OperationModes.MaterialsInCost(OperationMode.PrintForOthers).Should().BeFalse();
        OperationModes.MaterialsInCost(OperationMode.CmtForOthers).Should().BeFalse();
    }

    [Fact]
    public void New_orders_are_machine_owned_and_carry_no_waste_until_entered()
    {
        var order = new PrintingJob();
        order.MachineOwned.Should().BeTrue();
        order.WastePercent.Should().Be(0m);
    }

    [Fact]
    public void Customer_custody_balance_is_received_minus_issued()
    {
        var custody = new CustomerCustody { MetresIn = 300m, MetresOut = 12m };
        custody.Balance.Should().Be(288m);
    }

    [Fact]
    public void Customer_custody_starts_empty_and_tracks_fabric_details()
    {
        var custody = new CustomerCustody();
        custody.Balance.Should().Be(0m);
        custody.FabricDesc.Should().BeEmpty();
        custody.RollWidthCm.Should().Be(0m);
    }

    [Fact]
    public void Department_profit_centers_are_the_four_departments()
    {
        Departments.ProfitCenters.Should().BeEquivalentTo(new[]
        {
            Departments.Sewing, Departments.Silk, Departments.Dtf, Departments.Sub
        });
    }

    [Fact]
    public void Warehouse_department_kinds_cover_the_four_department_warehouses()
    {
        WarehouseKinds.IsDepartmentKind(WarehouseKinds.Dtf).Should().BeTrue();
        WarehouseKinds.IsDepartmentKind(WarehouseKinds.Sub).Should().BeTrue();
        WarehouseKinds.IsDepartmentKind(WarehouseKinds.Finished).Should().BeFalse();
    }
}
