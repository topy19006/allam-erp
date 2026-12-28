using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// تكلفة أمر السبليميشن: الوحدة متر + عرض رول، القماش بتاع العميل مستبعد، والمقارنة لو القماش كان بتاعنا.
/// </summary>
public sealed class SublimationCostingTests
{
    private static SublimationCostInput Input(
        decimal metres = 100m,
        decimal widthCm = 160m,
        decimal wastePercent = 0m,
        bool customerOwned = false,
        decimal fabricPrice = 50m,
        bool machineOwned = true) => new(
        FabricMetres: metres,
        RollWidthCm: widthCm,
        WastePercent: wastePercent,
        FabricIsCustomerOwned: customerOwned,
        FabricPricePerMetre: fabricPrice,
        PaperPricePerSqm: 20m,
        PaperWidthCm: 160m,
        InkMlPerSqm: 10m,
        InkPricePerLitre: 400m,
        ProtectivePaperPricePerSqm: 2m,
        ElectricityCostPerMetre: 1m,
        LabourCostPerMetre: 5m,
        CuttingPrepCostPerMetre: 2m,
        MaintenanceCostPerMetre: 1m,
        RentCostPerMetre: 2m,
        MachineOwned: machineOwned,
        DepreciationCostPerMetre: 3m,
        OutsourceCostPerMetre: 8m,
        SalePricePerMetre: 90m);

    [Fact]
    public void Per_metre_lines_follow_roll_width_and_consumed_metres()
    {
        var result = SublimationCosting.Calculate(Input());

        var paper = result.Lines.Single(l => l.Key == SublimationCosting.PaperKey);
        Assert.Equal(160m / 100m * 20m, paper.PerMetre);          // 1.6 م² ورق للمتر
        Assert.Equal(paper.PerMetre * 100m, paper.Total);

        var ink = result.Lines.Single(l => l.Key == SublimationCosting.InkKey);
        Assert.Equal(1.6m * 10m / 1000m * 400m, ink.PerMetre);    // 0.64 ج/متر
        Assert.Equal(640m, ink.Total);
    }

    [Fact]
    public void Customer_fabric_line_is_zero_and_excluded_from_cost_and_revenue()
    {
        var ours = SublimationCosting.Calculate(Input(customerOwned: false));
        var theirs = SublimationCosting.Calculate(Input(customerOwned: true));

        var fabricLine = theirs.Lines.Single(l => l.Key == SublimationCosting.FabricKey);
        Assert.True(fabricLine.IsExcluded);
        Assert.Equal(0m, fabricLine.Total);
        Assert.Equal(0m, theirs.FabricCost);

        // الفرق بين التكلفتين هو سطر القماش بالظبط.
        Assert.Equal(100m * 50m, ours.TotalCost - theirs.TotalCost);
        Assert.Equal(ours.Revenue, theirs.Revenue);
    }

    [Fact]
    public void Comparison_shows_what_cost_would_be_if_fabric_were_ours()
    {
        var result = SublimationCosting.Calculate(Input(customerOwned: true));

        Assert.Equal(result.TotalCost + 100m * 50m, result.CostIfFabricOwned);
        Assert.Equal(100m * 50m, result.FabricOwnedDelta);
    }

    [Fact]
    public void Waste_percent_costs_consumed_materials_only()
    {
        var result = SublimationCosting.Calculate(Input(wastePercent: 10m));

        Assert.Equal(110m, result.ConsumedMetres);
        Assert.Equal(10m, result.WasteMetres);

        var wasteLine = result.Lines.Single(l => l.Key == SublimationCosting.WasteKey);
        var consumables = result.Lines
            .Where(l => l.Key is SublimationCosting.PaperKey or SublimationCosting.InkKey
                or SublimationCosting.ProtectiveKey or SublimationCosting.FabricKey)
            .Sum(l => l.PerMetre);
        Assert.Equal(consumables * 10m, wasteLine.Total);
    }

    [Fact]
    public void Machine_not_owned_swaps_depreciation_for_outsourcing()
    {
        var owned = SublimationCosting.Calculate(Input(machineOwned: true));
        var outsourced = SublimationCosting.Calculate(Input(machineOwned: false));

        Assert.Contains(owned.Lines, l => l.Key == SublimationCosting.DepreciationKey);
        Assert.DoesNotContain(owned.Lines, l => l.Key == SublimationCosting.OutsourceKey);
        Assert.Contains(outsourced.Lines, l => l.Key == SublimationCosting.OutsourceKey);
        Assert.DoesNotContain(outsourced.Lines, l => l.Key == SublimationCosting.DepreciationKey);
        Assert.Equal(owned.TotalCost + 100m * (8m - 3m), outsourced.TotalCost);
    }

    [Fact]
    public void Paper_cost_follows_the_paper_area_used_per_fabric_metre()
    {
        var sameWidth = SublimationCosting.Calculate(Input());
        var narrower = SublimationCosting.Calculate(Input() with { PaperWidthCm = 80m });
        var wider = SublimationCosting.Calculate(Input() with { PaperWidthCm = 320m });

        // الورق بسعر المتر المربع: الرول الأضيق اللي بيتكرر مرتين بيكلف نفس مساحة القماش للمتر،
        // والرول الأعرض من القماش بيكلف ضعف المساحة.
        Assert.Equal(sameWidth.Lines.Single(l => l.Key == SublimationCosting.PaperKey).PerMetre,
            narrower.Lines.Single(l => l.Key == SublimationCosting.PaperKey).PerMetre);
        Assert.Equal(sameWidth.Lines.Single(l => l.Key == SublimationCosting.PaperKey).PerMetre * 2m,
            wider.Lines.Single(l => l.Key == SublimationCosting.PaperKey).PerMetre);
    }

    [Theory]
    [InlineData(0, 160, 0)]
    [InlineData(100, 0, 0)]
    [InlineData(100, 160, 150)]
    public void Invalid_inputs_are_rejected(decimal metres, decimal width, decimal waste)
    {
        Assert.Throws<DomainException>(() =>
            SublimationCosting.Calculate(Input(metres: metres, widthCm: width, wastePercent: waste)));
    }
}
