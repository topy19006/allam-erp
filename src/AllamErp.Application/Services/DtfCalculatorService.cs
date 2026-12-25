using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Shared;

namespace AllamErp.Application.Services;

/// <summary>
/// مدخلات حاسبة ربحية DTF: مدخلات التكلفة بس (مقاس · كمية · تغطية أبيض · فيلم · ماكنة · هالك · قماش).
/// مفيش سعر بيع إجباري — السعر هو اللي الحاسبة بتطلّعه.
/// </summary>
public sealed record DtfCalculatorInput(
    decimal DesignWidthCm,
    decimal DesignHeightCm,
    int Quantity,
    decimal WhiteCoveragePct,
    string QualityMode,
    bool WhiteInkMode,
    int? FilmConsumableId,
    bool MachineOwned,
    decimal WastePercent,
    bool BlanksAreOurs,
    decimal BlankUnitCost,
    /// <summary>سعر بيع للمتر لو المستخدم عايز يشوف الهامش الفعلي (اختياري).</summary>
    decimal? SellingPricePerMetre = null);

/// <summary>
/// نتيجة الحاسبة: تكلفة المتر والقطعة، الأمتار المستهلكة من التعشيش، جدول الهامش ١٠٪→١٠٠٪،
/// والهامش الفعلي لو المستخدم كتب سعر بيع.
/// </summary>
public sealed record DtfCalculatorResult(
    DtfCostPreview Preview,
    decimal Metres,
    decimal CostPerMetre,
    decimal CostPerPiece,
    decimal TotalCost,
    int Quantity,
    IReadOnlyList<MarginLadderRow> Ladder,
    decimal? ActualMarginPct,
    decimal? SellingPricePerMetre);

/// <summary>
/// حاسبة ربحية DTF — قراءة بس: بتستعمل نفس <see cref="DtfCostService"/> ونفس
/// <see cref="DtfCosting"/> ونفس <see cref="DtfNesting"/>، فالحاسبة والأمر بيطلعوا نفس الرقم.
/// التسعير الأساسي **بالمتر** (طول التعشيش على عرض الفيلم)، وتكلفة القطعة بتتعرض كرقم إضافي.
/// </summary>
public sealed class DtfCalculatorService
{
    private readonly DtfCostService _cost;

    public DtfCalculatorService(DtfCostService cost) => _cost = cost;

    public async Task<Result<DtfCalculatorResult>> CalculateAsync(DtfCalculatorInput input,
        CancellationToken cancellationToken = default)
    {
        if (input.DesignWidthCm <= 0m || input.DesignHeightCm <= 0m)
            return Result.Failure<DtfCalculatorResult>(
                new Error("dtf.calc.size", "مقاس التصميم لازم يكون أكبر من صفر."));
        if (input.Quantity <= 0)
            return Result.Failure<DtfCalculatorResult>(
                new Error("dtf.calc.qty", "الكمية لازم تكون أكبر من صفر."));
        if (input.WastePercent < 0m)
            return Result.Failure<DtfCalculatorResult>(
                new Error("dtf.calc.waste", "نسبة الهالك لا تكون سالبة."));
        if (input.BlanksAreOurs && input.BlankUnitCost < 0m)
            return Result.Failure<DtfCalculatorResult>(
                new Error("dtf.calc.blank", "تكلفة القطعة لا تكون سالبة."));
        if (input.SellingPricePerMetre is < 0m)
            return Result.Failure<DtfCalculatorResult>(
                new Error("dtf.calc.price", "السعر لا يكون سالب."));

        var designs = new[]
        {
            new DtfDesignRequest("تصميم الحاسبة", input.DesignWidthCm, input.DesignHeightCm, input.Quantity,
                true, true)
        };

        DtfCostPreview preview;
        try
        {
            // سعر البيع مش مدخل إجباري: بنبعت صفر ونعرض التكلفة وجدول الهامش.
            preview = await _cost.PreviewAsync(new DtfCostRequest(designs, null, null, input.QualityMode,
                input.WhiteInkMode, input.WhiteCoveragePct, true, input.MachineOwned, input.WastePercent,
                0m, input.BlanksAreOurs, input.BlankUnitCost, input.FilmConsumableId), "CALC", cancellationToken);
        }
        catch (DomainException ex)
        {
            return Result.Failure<DtfCalculatorResult>(new Error("dtf.calc.input", ex.Message));
        }

        var cost = preview.Cost;
        var metres = cost.GrossFilmLengthM;
        if (metres <= 0m)
            return Result.Failure<DtfCalculatorResult>(
                new Error("dtf.calc.metres", "التعشيش طلع صفر متر — راجع مقاس التصميم."));

        var costPerMetre = RoundingPolicy.Cash(cost.TotalCost / metres);
        var ladder = MarginLadderCalculator.Build(costPerMetre, metres, PricingUnits.Metre);

        decimal? actualMargin = input.SellingPricePerMetre is > 0m
            ? (input.SellingPricePerMetre.Value - costPerMetre) / input.SellingPricePerMetre.Value * 100m
            : null;

        return Result.Success(new DtfCalculatorResult(preview, metres, costPerMetre, cost.CostPerTransfer,
            cost.TotalCost, input.Quantity, ladder.Rows, actualMargin, input.SellingPricePerMetre));
    }
}
