using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

public class OperationModeCostingTests
{
    private static OperationModeCostInput Input(OperationMode mode) => new(
        Mode: mode,
        Qty: 160m,
        PricePerUnit: mode switch
        {
            OperationMode.OwnAccount => 140m,
            OperationMode.PrintForOthers => 45m,
            _ => 65m
        },
        CustomerGoodsPerUnit: 85m,
        MaterialsPerUnit: 21.42m,
        LabourPerUnit: mode == OperationMode.CmtForOthers ? 18m : 0m,
        DirectExpensesPerUnit: 0m,
        MachineOwned: true,
        MachineDepreciationPerUnit: 0.19m,
        MachineOutsourcePerUnit: 9m,
        WastePercent: 3m);

    [Fact]
    public void Own_account_counts_customer_goods_in_cost()
    {
        var result = OperationModeCosting.Calculate(Input(OperationMode.OwnAccount));

        result.CustomerGoodsPerUnit.Should().Be(85m);
        result.ExcludedCustomerGoodsPerUnit.Should().Be(0m);
        var waste = RoundingPolicy.Money((85m + 21.42m) * 3m / 100m);
        result.CostPerUnit.Should().Be(85m + 21.42m + waste + 0.19m);
        result.Revenue.Should().Be(160m * 140m);
        result.Profit.Should().Be(result.Revenue - result.TotalCost);
    }

    [Fact]
    public void Print_for_others_excludes_customer_goods()
    {
        var result = OperationModeCosting.Calculate(Input(OperationMode.PrintForOthers));

        result.CustomerGoodsPerUnit.Should().Be(0m);
        result.ExcludedCustomerGoodsPerUnit.Should().Be(85m);
        result.ExcludedValue.Should().Be(85m * 160m);
        var waste = RoundingPolicy.Money(21.42m * 3m / 100m);
        result.CostPerUnit.Should().Be(21.42m + waste + 0.19m);
        result.Revenue.Should().Be(160m * 45m);
    }

    [Fact]
    public void Cmt_for_others_excludes_fabric_and_keeps_manufacturing_labour()
    {
        var result = OperationModeCosting.Calculate(Input(OperationMode.CmtForOthers));

        result.CustomerGoodsPerUnit.Should().Be(0m);
        result.LabourPerUnit.Should().Be(18m);
        var waste = RoundingPolicy.Money(21.42m * 3m / 100m);
        result.CostPerUnit.Should().Be(21.42m + waste + 0.19m + 18m);
        result.Revenue.Should().Be(160m * 65m);
    }

    [Fact]
    public void Machine_key_switches_between_owned_depreciation_and_outsource_rate()
    {
        var owned = OperationModeCosting.Calculate(Input(OperationMode.PrintForOthers));
        var outsourced = OperationModeCosting.Calculate(Input(OperationMode.PrintForOthers) with { MachineOwned = false });

        owned.MachinePerUnit.Should().Be(0.19m);
        outsourced.MachinePerUnit.Should().Be(9m);
        outsourced.CostPerUnit.Should().Be(owned.CostPerUnit + 8.81m);
    }

    [Fact]
    public void Waste_is_an_input_and_zero_means_no_waste_line()
    {
        var none = OperationModeCosting.Calculate(Input(OperationMode.PrintForOthers) with { WastePercent = 0m });
        var five = OperationModeCosting.Calculate(Input(OperationMode.PrintForOthers) with { WastePercent = 5m });

        none.WastePerUnit.Should().Be(0m);
        five.WastePerUnit.Should().Be(RoundingPolicy.Money(21.42m * 5m / 100m));
    }

    [Fact]
    public void Comparison_returns_the_three_modes_with_the_same_inputs()
    {
        var comparison = OperationModeCosting.Compare(Input(OperationMode.OwnAccount));

        comparison.Modes.Should().HaveCount(3);
        comparison.Modes.Select(m => m.Mode).Should()
            .BeEquivalentTo(new[] { OperationMode.OwnAccount, OperationMode.PrintForOthers, OperationMode.CmtForOthers });
        comparison.Modes.Single(m => m.Mode == OperationMode.OwnAccount).CostPerUnit
            .Should().BeGreaterThan(comparison.Modes.Single(m => m.Mode == OperationMode.PrintForOthers).CostPerUnit);
        comparison.Machine.DifferencePerUnit.Should().Be(8.81m);
    }

    [Fact]
    public void Department_cost_never_includes_customer_goods()
    {
        var input = Input(OperationMode.OwnAccount);

        var waste = RoundingPolicy.Money(input.MaterialsPerUnit * 3m / 100m);
        OperationModeCosting.DepartmentCostPerUnit(input).Should().Be(input.MaterialsPerUnit + waste + 0.19m);
    }

    [Fact]
    public void Defaults_follow_the_department()
    {
        OperationModes.DefaultFor(Departments.Sewing).Should().Be(OperationMode.CmtForOthers);
        OperationModes.DefaultFor("silk").Should().Be(OperationMode.PrintForOthers);
        OperationModes.DefaultFor(Departments.Dtf).Should().Be(OperationMode.PrintForOthers);
        OperationModes.DefaultFor(Departments.Sub).Should().Be(OperationMode.PrintForOthers);
        OperationModes.DefaultFor("printing").Should().Be(OperationMode.PrintForOthers);
    }

    [Fact]
    public void The_three_modes_are_the_contract_ones()
    {
        OperationModes.All.Should().HaveCount(3);
        ((int)OperationMode.OwnAccount).Should().Be(0);
        ((int)OperationMode.PrintForOthers).Should().Be(1);
        ((int)OperationMode.CmtForOthers).Should().Be(2);
        OperationModes.MaterialsInCost(OperationMode.OwnAccount).Should().BeTrue();
        OperationModes.MaterialsInCost(OperationMode.PrintForOthers).Should().BeFalse();
        OperationModes.MaterialsInCost(OperationMode.CmtForOthers).Should().BeFalse();
        OperationModes.GoodsOwnedByUs(OperationMode.OwnAccount).Should().BeTrue();
        OperationModes.RevenueIsSalePrice(OperationMode.OwnAccount).Should().BeTrue();
        OperationModes.RevenueIsSalePrice(OperationMode.CmtForOthers).Should().BeFalse();
    }

    [Fact]
    public void Invoice_line_description_names_the_mode_and_department()
    {
        OperationModes.InvoiceLineAr(OperationMode.PrintForOthers, "السبليميشن")
            .Should().Be("أجرة طباعة — السبليميشن");
        OperationModes.InvoiceLineAr(OperationMode.CmtForOthers, "الخياطة")
            .Should().Be("أجرة تصنيع — الخياطة");
        OperationModes.InvoiceLineAr(OperationMode.OwnAccount, "DTF")
            .Should().Be("بيع — DTF");
    }

    [Fact]
    public void Department_titles_normalise_old_names()
    {
        Departments.OfWarehouseKind("printing").Should().Be(Departments.Silk);
        Departments.OfWarehouseKind("sub").Should().Be(Departments.Sub);
        Departments.TitleAr(Departments.OfWarehouseKind("printing")).Should().Be("السلك سكرين");
        Departments.Normalize("sewing").Should().Be(Departments.Sewing);
        Departments.Normalize("dtf").Should().Be(Departments.Dtf);
    }

    [Fact]
    public void Negative_inputs_are_rejected_instead_of_silently_becoming_zero()
    {
        // المدخل السالب غلطة إدخال: بيترفض برسالة واضحة، مش يتحول صفر ويخف.
        var act = () => OperationModeCosting.Calculate(Input(OperationMode.PrintForOthers) with
        {
            MaterialsPerUnit = -5m
        });
        act.Should().Throw<DomainException>().WithMessage("*سالب*");

        var waste = () => OperationModeCosting.Calculate(Input(OperationMode.PrintForOthers) with { WastePercent = -3m });
        waste.Should().Throw<DomainException>();

        var qty = () => OperationModeCosting.Calculate(Input(OperationMode.PrintForOthers) with { Qty = -10m });
        qty.Should().Throw<DomainException>();
    }
}
