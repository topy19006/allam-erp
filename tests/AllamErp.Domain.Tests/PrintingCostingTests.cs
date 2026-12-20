using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

public class PrintingCostingTests
{
    private static PrintingCostInput SampleInput(int qty = 1000, int printed = 1000, int defects = 50) => new(
        qty,
        printed,
        defects,
        new[]
        {
            new InkColorInput(1, "أبيض", 200m, 50m, 0.02m, 400m),
            new InkColorInput(2, "أسود", 150m, 40m, 0.02m, 300m)
        },
        FilmCostPerColor: 50m,
        EmulsionCostPerScreen: 30m,
        ColorsCount: 2,
        ScreensCount: 2,
        PieceWagePerPiece: 1m,
        EnergyPerPiece: 0.1m,
        SolventPerPiece: 0.05m,
        OtherVariablePerPiece: 0.05m,
        WasteMaterialsCost: 100m,
        SalePricePerPiece: 4m);

    [Fact]
    public void Ink_grams_come_from_area_coverage_and_density()
    {
        var result = PrintingCostingService.Calculate(SampleInput());

        result.Colors[0].GramsPerPiece.Should().Be(2m);
        result.Colors[0].CostPerPiece.Should().Be(0.8m);
        result.Colors[1].GramsPerPiece.Should().Be(1.2m);
        result.Colors[1].CostPerPiece.Should().Be(0.36m);
    }

    [Fact]
    public void Direct_consumption_per_thousand_pieces_is_converted_explicitly()
    {
        var input = SampleInput() with
        {
            Colors = new[] { new InkColorInput(1, "أبيض", 200m, 50m, 0.02m, 400m, DirectGramsPer1000Pieces: 2500m) }
        };

        var result = PrintingCostingService.Calculate(input);

        result.Colors[0].GramsPerPiece.Should().Be(2.5m);
        result.Colors[0].CostPerPiece.Should().Be(1m);
    }

    [Fact]
    public void Fixed_setup_is_film_per_colour_plus_emulsion_per_screen()
    {
        var result = PrintingCostingService.Calculate(SampleInput());

        result.FixedSetupCost.Should().Be(160m);
    }

    [Fact]
    public void Variable_cost_includes_ink_wage_energy_solvent_and_overheads()
    {
        var result = PrintingCostingService.Calculate(SampleInput());

        result.VariableCostPerPiece.Should().Be(2.36m);
        result.VariableTotal.Should().Be(2360m);
        result.TotalCost.Should().Be(2620m);
    }

    [Fact]
    public void Cost_per_good_piece_includes_waste_materials()
    {
        var result = PrintingCostingService.Calculate(SampleInput());

        result.GoodQty.Should().Be(950);
        result.CostPerGoodPiece.Should().Be(2.7579m);
    }

    [Fact]
    public void Break_even_quantity_uses_fixed_cost_over_contribution()
    {
        var result = PrintingCostingService.Calculate(SampleInput());

        result.BreakEvenQty.Should().Be(97.561m);
    }

    [Fact]
    public void Amount_due_prefers_printed_quantity()
    {
        PrintingCostingService.AmountDue(3m, 1000, 980).Should().Be(2940m);
        PrintingCostingService.AmountDue(3m, 1000, 0).Should().Be(3000m);
    }

    [Fact]
    public void Coverage_out_of_range_is_rejected()
    {
        var input = SampleInput() with
        {
            Colors = new[] { new InkColorInput(1, "أبيض", 200m, 140m, 0.02m, 400m) }
        };

        var act = () => PrintingCostingService.Calculate(input);
        act.Should().Throw<DomainException>();
    }
}
