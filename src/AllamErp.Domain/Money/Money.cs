using AllamErp.Domain.Common;

namespace AllamErp.Domain;

/// <summary>Exact monetary value. DECIMAL(18,4) in SQL Server. Never float/double.</summary>
public readonly record struct Money(decimal Amount) : IComparable<Money>
{
    public static readonly Money Zero = new(0m);

    public static Money Of(decimal amount) => new(RoundingPolicy.Money(amount));

    public static Money operator +(Money a, Money b) => new(a.Amount + b.Amount);
    public static Money operator -(Money a, Money b) => new(a.Amount - b.Amount);
    public static Money operator -(Money a) => new(-a.Amount);
    public static Money operator *(Money a, decimal factor) => new(a.Amount * factor);
    public static Money operator /(Money a, decimal divisor) =>
        divisor == 0 ? throw new DomainException("ما ينفعش نقسم مبلغ على صفر") : new(a.Amount / divisor);

    public static bool operator >(Money a, Money b) => a.Amount > b.Amount;
    public static bool operator <(Money a, Money b) => a.Amount < b.Amount;
    public static bool operator >=(Money a, Money b) => a.Amount >= b.Amount;
    public static bool operator <=(Money a, Money b) => a.Amount <= b.Amount;

    public Money Rounded() => new(RoundingPolicy.Money(Amount));
    public Money Absolute() => new(Math.Abs(Amount));
    public bool IsZero => Amount == 0m;
    public bool IsNegative => Amount < 0m;

    public int CompareTo(Money other) => Amount.CompareTo(other.Amount);
    public override string ToString() => Amount.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture);
}
