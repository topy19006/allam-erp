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

    [Fact]
    public void Addition_vat_rate_must_be_between_zero_and_hundred()
    {
        var act = () => InvoiceCalculator.Calculate(
            new[] { new InvoiceLineInput(1, 1m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 100m, -14m, 14m);

        // قبل كده نسبة إضافة سالبة كانت بتلغي ضريبة البنود وطبع فاتورة ضريبتها صفر.
        act.Should().Throw<DomainException>().WithMessage("*الإضافة*");
    }

    [Fact]
    public void Default_vat_rate_must_be_between_zero_and_hundred()
    {
        var lines = new[] { new InvoiceLineInput(1, 1m, 100m, 0m, null) };

        var negative = () => InvoiceCalculator.Calculate(lines, DiscountKind.None, 0m, 0m, 14m, -14m);
        var tooHigh = () => InvoiceCalculator.Calculate(lines, DiscountKind.None, 0m, 0m, 14m, 200m);

        negative.Should().Throw<DomainException>();
        tooHigh.Should().Throw<DomainException>();
    }

    [Fact]
    public void Discount_percent_cannot_exceed_a_hundred()
    {
        var act = () => InvoiceCalculator.Calculate(
            new[] { new InvoiceLineInput(1, 1m, 100m, 0m, 14m) },
            DiscountKind.Percent, 150m, 0m, 14m, 14m);

        act.Should().Throw<DomainException>().WithMessage("*الخصم*");
    }

    [Fact]
    public void Qty_below_the_finest_unit_is_rejected_instead_of_printing_zero()
    {
        // ٠٫٠٠٠٤ كانت بتتطبع «٠٫٠٠٠» وجنبها مبلغ ٠٫٤٠ على الورق.
        var act = () => InvoiceCalculator.Calculate(
            new[] { new InvoiceLineInput(1, 0.0004m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, 14m, 14m);

        act.Should().Throw<DomainException>().WithMessage("*أصغر من أدق وحدة*");
    }

    [Fact]
    public void Unit_price_rounds_to_four_decimals_so_the_paper_reconciles()
    {
        var result = InvoiceCalculator.Calculate(
            new[] { new InvoiceLineInput(1, 1000m, 0.00004m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, 14m, 14m);

        result.Lines[0].UnitPrice.Should().Be(0m);
        result.Lines[0].Gross.Should().Be(0m);
        result.Total.Should().Be(0m);
    }

    [Fact]
    public void Vat_rate_is_rounded_to_two_decimals()
    {
        var result = InvoiceCalculator.Calculate(
            new[] { new InvoiceLineInput(1, 1m, 100m, 0m, 14.123456m) },
            DiscountKind.None, 0m, 0m, 14m, 14m);

        result.Lines[0].VatRatePct.Should().Be(14.12m);
        result.VatAmount.Should().Be(14.12m);
    }

    [Fact]
    public void Discount_shares_on_a_thousand_lines_stay_exact_and_never_negative()
    {
        var lines = Enumerable.Range(0, 1000)
            .Select(i => new InvoiceLineInput(i + 1, 1m, 0.01m + i % 3 * 0.01m, 0m, 14m))
            .ToArray();

        var result = InvoiceCalculator.Calculate(lines, DiscountKind.Percent, 50m, 0m, 14m, 14m);

        // قبل كده السطر الأخير كان بياخد فرق التقريب كله: خصم سالب −٣٫٣٣ وسطر صافيه أكبر من قيمته.
        result.Lines.Sum(l => l.InvoiceDiscountShare).Should().Be(result.InvoiceDiscountAmount);
        result.Lines.Should().OnlyContain(l => l.InvoiceDiscountShare >= 0m);
        result.Lines.Should().OnlyContain(l => l.Net <= l.NetBeforeInvoiceDiscount);
        result.Lines.Sum(l => l.Total).Should().Be(result.Subtotal + result.Lines.Sum(l => l.Vat));
        result.Subtotal.Should().Be(result.LineNetTotal - result.InvoiceDiscountAmount);
    }

    [Fact]
    public void A_percent_discount_that_would_overflow_is_rejected_not_crashed()
    {
        var act = () => InvoiceCalculator.Calculate(
            new[] { new InvoiceLineInput(1, 1_000_000m, 1_000_000m, 0m, 14m) },
            DiscountKind.Percent, 7.9e28m, 0m, 14m, 14m);

        // قبل كده الطريق ده كان بيرمي OverflowException بدل رسالة.
        act.Should().Throw<DomainException>();
    }
}
