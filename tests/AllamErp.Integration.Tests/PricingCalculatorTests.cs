using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>حاسبة الهامش المشتركة من DI: التكلفة داخلة، والسعر المطلوب خارج.</summary>
public sealed class PricingCalculatorTests
{
    private readonly ServiceProvider _provider;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-pricing-{Guid.NewGuid():N}.db");

    public PricingCalculatorTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
    }

    [Fact]
    public void The_calculator_resolves_and_builds_the_ladder()
    {
        var calculator = _provider.GetRequiredService<IPricingCalculator>();

        var result = calculator.Build(new MarginLadderRequest(106.42m, 160m, PricingUnits.Metre));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var ladder = result.Value;
        ladder.Unit.Should().Be("متر");
        ladder.PriceHeading.Should().Be("سعر المتر المطلوب");
        ladder.Rows.Single(r => r.MarginPct == 30m).PricePerUnit.Should().Be(152.0286m);
        ladder.Rows.Single(r => r.MarginPct == 30m).TotalRevenue.Should().Be(24324.576m);
        ladder.Rows[^1].IsTheoreticalLimit.Should().BeTrue();
    }

    [Fact]
    public void Bad_input_is_refused_with_a_clear_error()
    {
        var calculator = _provider.GetRequiredService<IPricingCalculator>();

        calculator.Build(new MarginLadderRequest(-5m, 1m)).IsFailure.Should().BeTrue();
        calculator.Build(new MarginLadderRequest(10m, 0m)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Department_units_are_piece_for_silk_and_sewing_and_metre_for_dtf_and_sublimation()
    {
        var calculator = _provider.GetRequiredService<IPricingCalculator>();

        calculator.Build(new MarginLadderRequest(10m, 1m, PricingUnits.ForDepartment(Departments.Silk)))
            .Value.Unit.Should().Be("قطعة");
        calculator.Build(new MarginLadderRequest(10m, 1m, PricingUnits.ForDepartment(Departments.Sewing)))
            .Value.Unit.Should().Be("قطعة");
        calculator.Build(new MarginLadderRequest(10m, 1m, PricingUnits.ForDepartment(Departments.Dtf)))
            .Value.Unit.Should().Be("متر");
        calculator.Build(new MarginLadderRequest(10m, 1m, PricingUnits.ForDepartment(Departments.Sub)))
            .Value.Unit.Should().Be("متر");
    }
}
