namespace AllamErp.Domain.Common;

/// <summary>
/// Every rounding in the system passes through here. Final results only:
/// line net, tax, and final totals. MidpointRounding.AwayFromZero as the spec requires.
/// </summary>
public static class RoundingPolicy
{
    public const int MoneyDecimals = 4;
    public const int QuantityDecimals = 3;
    public const int PercentDecimals = 2;

    public static decimal Money(decimal value) => Round(value, MoneyDecimals);
    public static decimal Quantity(decimal value) => Round(value, QuantityDecimals);
    public static decimal Percent(decimal value) => Round(value, PercentDecimals);

    public static decimal Round(decimal value, int decimals) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero);

    /// <summary>Rounds to the smallest currency unit (2 decimals by default) for cash settlement.</summary>
    public static decimal Cash(decimal value, int decimals = 2) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero);
}
