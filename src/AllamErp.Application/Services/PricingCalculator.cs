using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Shared;

namespace AllamErp.Application.Services;

/// <summary>
/// تنفيذ حاسبة الهامش — بيفوّض كل الحساب لـ<see cref="MarginLadderCalculator"/> في الـDomain.
/// </summary>
public sealed class PricingCalculator : IPricingCalculator
{
    public Result<MarginLadder> Build(MarginLadderRequest request)
    {
        if (request.CostPerUnit < 0m)
            return Result.Failure<MarginLadder>(new Error("pricing.cost", "التكلفة مش ممكن تكون بالسالب"));

        if (request.Quantity <= 0m)
            return Result.Failure<MarginLadder>(new Error("pricing.qty", "الكمية لازم تكون أكبر من صفر"));

        var ladder = MarginLadderCalculator.Build(request.CostPerUnit, request.Quantity, request.Unit,
            request.StepPct, request.MaxMarginPct, request.ExtraMarginsPct);

        return Result.Success(ladder);
    }

    public decimal PriceFor(decimal costPerUnit, decimal marginPct) =>
        MarginLadderCalculator.PriceFor(costPerUnit, marginPct);
}
