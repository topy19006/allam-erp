using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

public class CreditNoteMathTests
{
    [Fact]
    public void Refundable_subtracts_earlier_credit_notes()
    {
        // فاتورة ١٠٠٠ مش مدفوعة، اترد منها ٦٠٠: المتبقي ٤٠٠ مش ١٠٠٠.
        CreditNoteMath.Refundable(1000m, 0m, 600m).Should().Be(400m);
    }

    [Fact]
    public void Full_return_of_an_unpaid_invoice_is_allowed_and_then_closed()
    {
        CreditNoteMath.Refundable(1140m, 0m, 0m).Should().Be(1140m);
        CreditNoteMath.Refundable(1140m, 0m, 1140m).Should().Be(0m);
    }

    [Fact]
    public void Refundable_never_goes_negative()
    {
        CreditNoteMath.Refundable(1000m, 400m, 900m).Should().Be(0m);
        CreditNoteMath.Refundable(1000m, 1000m, 0m).Should().Be(0m);
    }

    [Fact]
    public void Split_keeps_net_plus_vat_equal_to_the_amount()
    {
        var share = CreditNoteMath.Split(57m, 1140m, 140m);

        share.Vat.Should().Be(7m);
        share.Net.Should().Be(50m);
        (share.Net + share.Vat).Should().Be(share.Total);
    }

    [Fact]
    public void Split_of_a_non_taxed_invoice_carries_no_vat()
    {
        var share = CreditNoteMath.Split(100m, 100m, 0m);

        share.Vat.Should().Be(0m);
        share.Net.Should().Be(100m);
    }

    [Fact]
    public void Split_rejects_a_non_positive_amount()
    {
        var act = () => CreditNoteMath.Split(0m, 100m, 14m);

        act.Should().Throw<DomainException>();
    }
}
