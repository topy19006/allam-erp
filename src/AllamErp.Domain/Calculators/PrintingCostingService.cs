using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>One printing colour on a job: ink consumption and cost for that colour.</summary>
public sealed record InkColorInput(
    int ColorNo,
    string InkName,
    decimal PrintAreaCm2,
    decimal CoveragePct,
    decimal GramsPerCm2,
    decimal InkPricePerKg,
    /// <summary>Optional direct consumption. Unit is grams per 1000 pieces, converted explicitly to grams/piece.</summary>
    decimal? DirectGramsPer1000Pieces = null);

public sealed record InkColorResult(
    int ColorNo,
    string InkName,
    decimal GramsPerPiece,
    decimal CostPerPiece,
    decimal TotalGrams,
    decimal TotalCost);

public sealed record PrintingCostInput(
    int QtyRequired,
    int QtyPrinted,
    int DefectQty,
    IReadOnlyList<InkColorInput> Colors,
    decimal FilmCostPerColor,
    decimal EmulsionCostPerScreen,
    int ColorsCount,
    int ScreensCount,
    decimal PieceWagePerPiece,
    decimal EnergyPerPiece,
    decimal SolventPerPiece,
    decimal OtherVariablePerPiece,
    decimal WasteMaterialsCost,
    decimal SalePricePerPiece);

public sealed record PrintingCostResult(
    IReadOnlyList<InkColorResult> Colors,
    decimal InkCostPerPiece,
    decimal FixedSetupCost,
    decimal VariableCostPerPiece,
    decimal InkTotalCost,
    decimal VariableTotal,
    decimal WasteMaterialsCost,
    decimal TotalCost,
    int GoodQty,
    decimal CostPerGoodPiece,
    decimal CostPerPieceAtRequiredQty,
    decimal BreakEvenQty,
    decimal EstimatedMarginPerPiece,
    decimal EstimatedMarginPct);

/// <summary>
/// The one costing path for silk screen jobs (spec 6.5). No other place may compute print cost.
/// Fixed setup = film x colours + emulsion x screens; variable = ink + piece wage + energy + solvents + overheads.
/// </summary>
public static class PrintingCostingService
{
    public static PrintingCostResult Calculate(PrintingCostInput input)
    {
        if (input.QtyRequired <= 0) throw new DomainException("الكمية المطلوبة لازم تكون أكبر من صفر");
        if (input.QtyPrinted < 0 || input.DefectQty < 0) throw new DomainException("الكميات ما تكونش سالبة");
        if (input.Colors is null || input.Colors.Count == 0) throw new DomainException("أمر الطباعة لازم يكون فيه لون واحد على الأقل");

        var colors = new List<InkColorResult>(input.Colors.Count);
        var inkPerPiece = 0m;
        // الحبر بيتجمع من غير تقريب وسطي: التقريب مرة واحدة على الإجمالي،
        // وإلا فرق الربع قرش في القطعة بيتضرب في الكمية ويطلع فرق جنيهات على الأمر الكبير.
        var inkPerPieceExact = 0m;
        var inkTotal = 0m;

        foreach (var color in input.Colors)
        {
            if (color.PrintAreaCm2 < 0m) throw new DomainException($"colour {color.ColorNo}: print area cannot be negative");
            if (color.CoveragePct < 0m || color.CoveragePct > 100m) throw new DomainException($"colour {color.ColorNo}: coverage must be between 0 and 100");
            if (color.GramsPerCm2 < 0m || color.InkPricePerKg < 0m) throw new DomainException($"colour {color.ColorNo}: ink inputs cannot be negative");

            decimal gramsPerPiece;
            if (color.DirectGramsPer1000Pieces.HasValue)
            {
                if (color.DirectGramsPer1000Pieces.Value < 0m)
                    throw new DomainException($"colour {color.ColorNo}: direct consumption cannot be negative");
                // Explicit unit conversion: grams per 1000 pieces -> grams per piece.
                gramsPerPiece = color.DirectGramsPer1000Pieces.Value / 1000m;
            }
            else
            {
                gramsPerPiece = color.PrintAreaCm2 * (color.CoveragePct / 100m) * color.GramsPerCm2;
            }

            var costPerPiece = RoundingPolicy.Money(gramsPerPiece / 1000m * color.InkPricePerKg);
            var pieces = Math.Max(input.QtyPrinted, input.QtyRequired);
            var totalGrams = RoundingPolicy.Quantity(gramsPerPiece * pieces);
            var colorTotalCost = RoundingPolicy.Money(gramsPerPiece * pieces / 1000m * color.InkPricePerKg);

            inkPerPiece += costPerPiece;
            inkPerPieceExact += gramsPerPiece / 1000m * color.InkPricePerKg;
            inkTotal += colorTotalCost;
            colors.Add(new InkColorResult(color.ColorNo, color.InkName, RoundingPolicy.Quantity(gramsPerPiece), costPerPiece, totalGrams, colorTotalCost));
        }

        var fixedSetup = RoundingPolicy.Money(input.FilmCostPerColor * input.ColorsCount)
                       + RoundingPolicy.Money(input.EmulsionCostPerScreen * input.ScreensCount);

        var variablePerPieceExact = inkPerPieceExact + input.PieceWagePerPiece + input.EnergyPerPiece
                                    + input.SolventPerPiece + input.OtherVariablePerPiece;
        var variablePerPiece = RoundingPolicy.Money(variablePerPieceExact);

        var quantity = Math.Max(input.QtyPrinted, input.QtyRequired);
        var variableTotal = RoundingPolicy.Money(variablePerPieceExact * quantity);
        var waste = RoundingPolicy.Money(input.WasteMaterialsCost);
        var totalCost = RoundingPolicy.Money(fixedSetup + variableTotal + waste);

        var goodQty = input.QtyPrinted > 0 ? Math.Max(0, input.QtyPrinted - input.DefectQty) : Math.Max(0, input.QtyRequired - input.DefectQty);
        var costPerGoodPiece = goodQty > 0 ? RoundingPolicy.Money(totalCost / goodQty) : 0m;
        var costPerPieceAtRequired = RoundingPolicy.Money(totalCost / input.QtyRequired);

        var contribution = RoundingPolicy.Money(input.SalePricePerPiece - variablePerPiece);
        var breakEven = contribution > 0m
            ? RoundingPolicy.Quantity(fixedSetup / contribution)
            : 0m;

        var marginPerPiece = RoundingPolicy.Money(input.SalePricePerPiece - costPerGoodPiece);
        var marginPct = input.SalePricePerPiece > 0m
            ? RoundingPolicy.Percent(marginPerPiece / input.SalePricePerPiece * 100m)
            : totalCost > 0m ? -100m : 0m;

        return new PrintingCostResult(
            colors,
            RoundingPolicy.Money(inkPerPiece),
            fixedSetup,
            variablePerPiece,
            RoundingPolicy.Money(inkTotal),
            variableTotal,
            waste,
            totalCost,
            goodQty,
            costPerGoodPiece,
            costPerPieceAtRequired,
            breakEven,
            marginPerPiece,
            marginPct);
    }

    /// <summary>Amount due from the customer: printed quantity when known, otherwise the required quantity.</summary>
    public static decimal AmountDue(decimal pricePerPiece, int qtyRequired, int qtyPrinted)
    {
        var qty = qtyPrinted > 0 ? qtyPrinted : qtyRequired;
        return RoundingPolicy.Money(pricePerPiece * qty);
    }
}
