using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

public class InvoiceCalculatorTests
{
    [Fact]
    public void Simple_invoice_adds_vat_to_net()
    {
        var result = InvoiceCalculator.Calculate(
            new[] { new InvoiceLineInput(1, 10m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, 14m, 14m);

        result.Subtotal.Should().Be(1000m);
        result.VatAmount.Should().Be(140m);
        result.Total.Should().Be(1140m);
    }

    [Fact]
    public void Line_discount_cannot_exceed_the_line()
    {
        var act = () => InvoiceCalculator.Calculate(
            new[] { new InvoiceLineInput(1, 1m, 100m, 120m, 14m) },
            DiscountKind.None, 0m, 0m, 14m, 14m);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Invoice_discount_is_distributed_proportionally_and_remainder_goes_to_last_line()
    {
        var lines = new[]
        {
            new InvoiceLineInput(1, 1m, 33.33m, 0m, 14m),
            new InvoiceLineInput(2, 1m, 33.33m, 0m, 14m),
            new InvoiceLineInput(3, 1m, 33.34m, 0m, 14m)
        };

        var result = InvoiceCalculator.Calculate(lines, DiscountKind.Percent, 10m, 0m, 14m, 14m);

        result.InvoiceDiscountAmount.Should().Be(10m);
        result.Lines.Sum(l => l.InvoiceDiscountShare).Should().Be(10m);
        result.Subtotal.Should().Be(90m);
        result.Total.Should().Be(102.60m);
    }

    [Fact]
    public void Addition_is_taxable_and_stays_a_separate_revenue_line()
    {
        var result = InvoiceCalculator.Calculate(
            new[] { new InvoiceLineInput(1, 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 100m, 14m, 14m);

        result.TaxBase.Should().Be(1100m);
        result.VatAmount.Should().Be(154m);
        result.Total.Should().Be(1254m);
    }

    [Fact]
    public void Discount_amount_cannot_exceed_net_total()
    {
        var act = () => InvoiceCalculator.Calculate(
            new[] { new InvoiceLineInput(1, 1m, 100m, 0m, 14m) },
            DiscountKind.Amount, 150m, 0m, 14m, 14m);

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Mixed_vat_rates_are_applied_per_line()
    {
        var lines = new[]
        {
            new InvoiceLineInput(1, 1m, 100m, 0m, 14m),
            new InvoiceLineInput(2, 1m, 100m, 0m, 0m)
        };

        var result = InvoiceCalculator.Calculate(lines, DiscountKind.None, 0m, 0m, 14m, 14m);

        result.Lines[0].Vat.Should().Be(14m);
        result.Lines[1].Vat.Should().Be(0m);
        result.Total.Should().Be(214m);
    }

    [Fact]
    public void Total_equals_subtotal_plus_addition_plus_vat()
    {
        var lines = new[]
        {
            new InvoiceLineInput(1, 3m, 75.55m, 5m, 14m),
            new InvoiceLineInput(2, 2m, 120.10m, 0m, 14m)
        };

        var result = InvoiceCalculator.Calculate(lines, DiscountKind.Percent, 5m, 50m, 14m, 14m);

        result.Total.Should().Be(result.Subtotal + result.AdditionAmount + result.VatAmount);
    }

    [Fact]
    public void A_line_without_a_rate_takes_the_invoice_default()
    {
        var lines = new[]
        {
            new InvoiceLineInput(1, 1m, 100m, 0m, null),
            new InvoiceLineInput(2, 1m, 100m, 0m, 0m)
        };

        var result = InvoiceCalculator.Calculate(lines, DiscountKind.None, 0m, 0m, 14m, 14m);

        // البند اللي مش محدد نسبة بياخد الافتراضي، والبند المعفى صريح بيفضل صفر.
        result.Lines[0].Vat.Should().Be(14m);
        result.Lines[1].Vat.Should().Be(0m);
        result.Total.Should().Be(214m);
    }

    [Fact]
    public void Changing_the_default_rate_changes_lines_that_left_it_open()
    {
        var lines = new[] { new InvoiceLineInput(1, 1m, 100m, 0m, null) };

        var at14 = InvoiceCalculator.Calculate(lines, DiscountKind.None, 0m, 0m, 14m, 14m);
        var at5 = InvoiceCalculator.Calculate(lines, DiscountKind.None, 0m, 0m, 5m, 5m);

        at14.VatAmount.Should().Be(14m);
        at5.VatAmount.Should().Be(5m);
    }
}
