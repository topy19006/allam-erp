using AllamErp.Domain.Common;

namespace AllamErp.Domain;

/// <summary>Exact quantity. DECIMAL(18,3) in SQL Server.</summary>
public readonly record struct Quantity(decimal Value) : IComparable<Quantity>
{
    public static readonly Quantity Zero = new(0m);

    public static Quantity Of(decimal value) => new(RoundingPolicy.Quantity(value));

    public static Quantity operator +(Quantity a, Quantity b) => new(a.Value + b.Value);
    public static Quantity operator -(Quantity a, Quantity b) => new(a.Value - b.Value);
    public static Quantity operator -(Quantity a) => new(-a.Value);
    public static Quantity operator *(Quantity a, decimal factor) => new(a.Value * factor);

    public static bool operator >(Quantity a, Quantity b) => a.Value > b.Value;
    public static bool operator <(Quantity a, Quantity b) => a.Value < b.Value;
    public static bool operator >=(Quantity a, Quantity b) => a.Value >= b.Value;
    public static bool operator <=(Quantity a, Quantity b) => a.Value <= b.Value;

    public Money Times(Money price) => Money.Of(Value * price.Amount);
    public Quantity Rounded() => new(RoundingPolicy.Quantity(Value));
    public bool IsZero => Value == 0m;
    public bool IsNegative => Value < 0m;

    public int CompareTo(Quantity other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
}
