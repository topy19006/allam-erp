using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>Income statement figures and the period ratios derived from one trial balance.</summary>
public sealed record IncomeStatementFigures(
    decimal Revenue, decimal Discounts, decimal NetRevenue, decimal CostOfSales, decimal GrossProfit,
    decimal OperatingExpenses, decimal NetProfit, decimal GrossMarginPct, decimal NetMarginPct,
    decimal Receivables, decimal Inventory, decimal Cash, decimal Liabilities, decimal CollectionDays,
    decimal InventoryTurns);

/// <summary>
/// Builds the income statement and the period ratios from ledger lines only: the same figures the
/// trial balance shows, never a separate calculation path.
/// </summary>
public static class FinancialStatements
{
    public static IncomeStatementFigures Summarize(IEnumerable<(string Code, decimal Debit, decimal Credit)> lines,
        int periodDays)
    {
        var rows = lines.ToList();
        var days = Math.Max(1, periodDays);

        var revenue = RoundingPolicy.Money(Sum(rows, code => code.StartsWith("41"), creditSide: true));
        var discounts = RoundingPolicy.Money(Sum(rows, code => code.StartsWith("42"), creditSide: false));
        var netRevenue = RoundingPolicy.Money(revenue - discounts);
        var costOfSales = RoundingPolicy.Money(Sum(rows, code => code.StartsWith("51"), creditSide: false));
        var grossProfit = RoundingPolicy.Money(netRevenue - costOfSales);
        var operatingExpenses = RoundingPolicy.Money(Sum(rows, code => code.StartsWith("52"), creditSide: false));
        var netProfit = RoundingPolicy.Money(grossProfit - operatingExpenses);

        var receivables = RoundingPolicy.Money(Sum(rows, code => code == "1210", creditSide: false));
        var inventory = RoundingPolicy.Money(Sum(rows, code => code.StartsWith("13"), creditSide: false));
        var cash = RoundingPolicy.Money(Sum(rows, code => code.StartsWith("11"), creditSide: false));
        var liabilities = RoundingPolicy.Money(Sum(rows, code => code.StartsWith("2"), creditSide: true));

        var grossMargin = netRevenue == 0 ? 0m : RoundingPolicy.Percent(grossProfit / netRevenue * 100m);
        var netMargin = netRevenue == 0 ? 0m : RoundingPolicy.Percent(netProfit / netRevenue * 100m);
        var dailyRevenue = netRevenue / days;
        var collectionDays = dailyRevenue == 0 ? 0m : Math.Round(receivables / dailyRevenue, 1, MidpointRounding.AwayFromZero);
        var turns = inventory == 0 ? 0m : Math.Round(costOfSales / inventory, 1, MidpointRounding.AwayFromZero);

        return new IncomeStatementFigures(revenue, discounts, netRevenue, costOfSales, grossProfit,
            operatingExpenses, netProfit, grossMargin, netMargin, receivables, inventory, cash, liabilities,
            collectionDays, turns);
    }

    private static decimal Sum(List<(string Code, decimal Debit, decimal Credit)> rows, Func<string, bool> match,
        bool creditSide)
    {
        var total = 0m;
        foreach (var row in rows.Where(r => match(r.Code)))
        {
            total += creditSide ? row.Credit - row.Debit : row.Debit - row.Credit;
        }

        return total;
    }
}
