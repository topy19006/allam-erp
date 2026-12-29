using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// مدخلات حاسبة ربحية السبليميشن: مقاس التصميم والكمية بالقطعة، وسعر البيع، وتكلفة تجهيز الطلب.
/// كل رقم فيها بإدخال من المستخدم — مفيش أي رقم ثابت في الكود.
/// </summary>
public sealed record SublimationProfitabilityInput(
    // عدد القطع المطلوبة.
    int Pieces,
    // عرض التصميم بالسنتيمتر — لازم يدخل في عرض القماش.
    decimal DesignWidthCm,
    // طول التصميم بالسنتيمتر — هو اللي بيستهلك من طول الرول.
    decimal DesignLengthCm,
    // عرض القماش (الرول) بالسنتيمتر.
    decimal RollWidthCm,
    // سعر بيع القطعة.
    decimal SalePricePerPiece,
    // تكلفة تجهيز الطلب الثابتة (ضبط المكبس، تجارب، إعداد) — بإدخال، وصفر لو مفيش.
    decimal SetupCostPerOrder);

/// <summary>ناتج الحاسبة: التكلفة بند بند لكل قطعة وللطلب، والربح والهامش ونقطة التعادل وأقل سعر.</summary>
public sealed record SublimationProfitability(
    int Pieces,
    decimal MetresPerPiece,
    decimal TotalMetres,
    decimal CostPerPiece,
    decimal TotalCost,
    decimal SetupCost,
    decimal Revenue,
    decimal Profit,
    decimal MarginPct,
    bool IsLoss,
    decimal VariableCostPerPiece,
    decimal ContributionPerPiece,
    // كمية التعادل — صفر لما مفيش تجهيز ثابت، وسالبة لما المساهمة مش موجبة (يعني مفيش تعادل).
    decimal BreakEvenPieces,
    bool HasBreakEven,
    // أقل سعر للقطعة يغطي التكلفة كلها (بما فيها التجهيز) من غير خسارة.
    decimal MinimumPricePerPiece);

/// <summary>
/// حاسبة ربحية السبليميشن — بتمشي على نفس محرك <see cref="SublimationCosting"/> ومابتكررش أي حساب تكلفة.
/// المقاس بيحدد المتر لكل قطعة (طول التصميم ÷ ١٠٠)، والكمية بتحدد الأمتار الكلية،
/// والمحرك بيطلع التكلفة، وبعدها بنضيف التجهيز الثابت ونطلع التعادل وأقل سعر.
/// </summary>
public static class SublimationProfitabilityCalculator
{
    public static SublimationProfitability Calculate(SublimationCostInput costInput, SublimationProfitabilityInput input)
    {
        if (input.Pieces <= 0) throw new DomainException("عدد القطع لازم يكون أكبر من صفر");
        if (input.DesignLengthCm <= 0m) throw new DomainException("طول التصميم لازم يكون أكبر من صفر");
        if (input.DesignWidthCm <= 0m) throw new DomainException("عرض التصميم لازم يكون أكبر من صفر");
        if (input.DesignWidthCm > input.RollWidthCm)
            throw new DomainException("عرض التصميم أكبر من عرض القماش — التصميم مش هيدخل في الرول");
        if (input.SetupCostPerOrder < 0m) throw new DomainException("تكلفة التجهيز مالهاش قيمة سالبة");

        var metresPerPiece = RoundingPolicy.Quantity(input.DesignLengthCm / 100m);
        var totalMetres = RoundingPolicy.Quantity(metresPerPiece * input.Pieces);
        if (totalMetres <= 0m) throw new DomainException("الأمتار الكلية لازم تكون أكبر من صفر");

        // نفس المحرك: بنبعت الأمتار الكلية، وبنقرا التكلفة منه.
        var cost = SublimationCosting.Calculate(costInput with { FabricMetres = totalMetres });

        var setup = RoundingPolicy.Money(input.SetupCostPerOrder);
        var totalCost = RoundingPolicy.Money(cost.TotalCost + setup);
        var revenue = RoundingPolicy.Money(input.SalePricePerPiece * input.Pieces);
        var profit = RoundingPolicy.Money(revenue - totalCost);
        var margin = revenue > 0m
            ? RoundingPolicy.Percent(profit / revenue * 100m)
            : totalCost > 0m ? -100m : 0m;

        var variablePerPiece = RoundingPolicy.Money(cost.TotalCost / input.Pieces);
        var costPerPiece = RoundingPolicy.Money(totalCost / input.Pieces);
        var contribution = RoundingPolicy.Money(input.SalePricePerPiece - variablePerPiece);

        decimal breakEven = 0m;
        var hasBreakEven = true;
        if (setup > 0m)
        {
            if (contribution > 0m)
                breakEven = Math.Ceiling(setup / contribution);
            else
            {
                breakEven = -1m;
                hasBreakEven = false;
            }
        }

        return new SublimationProfitability(
            input.Pieces, metresPerPiece, totalMetres, costPerPiece, totalCost, setup, revenue, profit, margin,
            profit < 0m, variablePerPiece, contribution, breakEven, hasBreakEven, costPerPiece);
    }
}
