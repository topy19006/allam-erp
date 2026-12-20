using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// Weighted average cost for the MVP (FIFO is deferred, CostLayers stay unused).
/// newAverage = (oldQty * oldAvg + acceptedQty * landedUnitCost) / (oldQty + acceptedQty)
/// </summary>
public static class WacCalculator
{
    public static decimal NewAverage(decimal oldQty, decimal oldAverage, decimal incomingQty, decimal incomingUnitCost)
    {
        if (incomingQty < 0m) throw new DomainException("incoming quantity cannot be negative");
        if (incomingUnitCost < 0m) throw new DomainException("unit cost cannot be negative");

        var totalQty = oldQty + incomingQty;
        if (totalQty <= 0m) return 0m;

        var oldValue = oldQty * oldAverage;
        var incomingValue = incomingQty * incomingUnitCost;
        return RoundingPolicy.Money((oldValue + incomingValue) / totalQty);
    }

    /// <summary>Value of stock at weighted average, used to reconcile stock with the ledger.</summary>
    public static decimal StockValue(decimal qty, decimal average) => RoundingPolicy.Money(qty * average);
}
