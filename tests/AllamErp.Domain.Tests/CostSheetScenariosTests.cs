using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// سيناريوهات ورقة التكلفة: زيادة الخام بتحرّك البنود المتغيرة بس، ونزول الكمية بيوزّع
/// التكلفة الثابتة على كمية أقل. الأرقام المتوقعة محسوبة بالإيد من المعادلة، مش من الكود.
/// </summary>
public sealed class CostSheetScenariosTests
{
    [Fact]
    public void Raw_material_increase_moves_only_the_variable_cost()
    {
        // إجمالي ١٠٠٠ على ١٠٠ قطعة، المتغير ٤ للقطعة (٤٠٠ إجمالًا)، البيع ١٥.
        var scenarios = CostSheetScenarios.Build(1000m, 100m, 4m, 15m);
        var raw = scenarios.Single(s => s.Label.Contains("الخام"));

        raw.PerPiece.Should().Be(10.4m);                  // ١٠ + ٠٫٤ (١٠٪ من ٤ بس)
        raw.Difference.Should().Be(0.4m);
        raw.MarginPercent.Should().BeApproximately(30.6667m, 0.001m); // (١٥ − ١٠٫٤) ÷ ١٥
    }

    [Fact]
    public void Quantity_drop_spreads_the_fixed_cost_over_fewer_pieces()
    {
        var scenarios = CostSheetScenarios.Build(1000m, 100m, 4m, 15m);
        var less = scenarios.Single(s => s.Label.Contains("الكمية"));

        // ثابت ٦٠٠ + متغير ٤ × ٨٠ = ٩٢٠ على ٨٠ قطعة
        less.PerPiece.Should().Be(11.5m);
        less.Difference.Should().Be(1.5m);
    }

    [Fact]
    public void Price_drop_keeps_the_cost_and_cuts_the_revenue()
    {
        var scenarios = CostSheetScenarios.Build(1000m, 100m, 4m, 15m);
        var less = scenarios.Single(s => s.Label.Contains("السعر"));

        less.PerPiece.Should().Be(10m);
        less.Difference.Should().Be(0.75m);                              // ٥٪ من ١٥
        less.MarginPercent.Should().BeApproximately(29.8246m, 0.001m);   // (١٤٫٢٥ − ١٠) ÷ ١٤٫٢٥
    }

    [Fact]
    public void Current_scenario_matches_the_plain_division()
    {
        var current = CostSheetScenarios.Build(1000m, 100m, 4m, 15m).First();

        current.PerPiece.Should().Be(10m);
        current.Difference.Should().Be(0m);
        current.MarginPercent.Should().BeApproximately(33.3333m, 0.001m);
    }

    [Theory]
    [InlineData(600, 15, 4, 54.5455)]   // ٦٠٠ ÷ (١٥ − ٤)
    [InlineData(600, 15, 15, 0)]        // مفيش هامش مساهمة
    [InlineData(0, 15, 4, 0)]           // مفيش تكلفة ثابتة
    public void Break_even_is_fixed_cost_over_contribution(decimal fixedCost, decimal price, decimal variable,
        decimal expected) =>
        Math.Round(CostSheetScenarios.BreakEvenPieces(fixedCost, price, variable), 4)
            .Should().Be(expected);

    [Fact]
    public void Zero_quantity_and_zero_price_do_not_explode()
    {
        var scenarios = CostSheetScenarios.Build(500m, 0m, 3m, 0m);

        scenarios.Should().HaveCount(4);
        scenarios.Should().OnlyContain(s => s.MarginPercent == 0m);
    }
}
