using AllamErp.Domain.Common;

namespace AllamErp.Domain.Money;

/// <summary>VAT rate in percent, stored as DECIMAL(5,2). Default comes from AppSettings.</summary>
public readonly record struct VatRate(decimal Percent)
{
    public const decimal DefaultPercent = 14m;
    public static readonly VatRate Zero = new(0m);
    public static readonly VatRate Default = new(DefaultPercent);

    public static VatRate Of(decimal percent)
    {
        if (percent < 0m || percent > 100m)
            throw new DomainException("vat rate must be between 0 and 100");
        return new VatRate(RoundingPolicy.Percent(percent));
    }

    public Money TaxOn(Money baseAmount) => Money.Of(baseAmount.Amount * Percent / 100m);
    public decimal Fraction => Percent / 100m;
}
