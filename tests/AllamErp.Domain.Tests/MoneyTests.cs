using AllamErp.Domain.Common;
using AllamErp.Domain.Money;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

public class MoneyTests
{
    [Fact]
    public void Arithmetic_is_exact_for_decimals()
    {
        var price = Money.Of(19.99m);
        var total = price * 3;

        total.Amount.Should().Be(59.97m);
    }

    [Fact]
    public void Quantity_times_price_rounds_to_money_scale()
    {
        var qty = Quantity.Of(3.333m);
        var price = Money.Of(10.1234m);

        qty.Times(price).Amount.Should().Be(33.7413m);
    }

    [Fact]
    public void Dividing_by_zero_is_rejected()
    {
        var money = Money.Of(10m);
        var act = () => money / 0m;
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Vat_rate_is_bounded()
    {
        var act = () => VatRate.Of(120m);
        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void Vat_tax_uses_away_from_zero_rounding()
    {
        VatRate.Of(14m).TaxOn(Money.Of(0.036m)).Amount.Should().Be(0.0050m);
    }
}
