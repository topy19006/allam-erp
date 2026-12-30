namespace AllamErp.Domain.Calculators;

/// <summary>سيناريو واحد على ورقة التكلفة: تكلفة القطعة والهامش والفرق عن الوضع الحالي.</summary>
public sealed record CostScenario(string Label, decimal PerPiece, decimal MarginPercent, decimal Difference);

/// <summary>
/// سيناريوهات ورقة التكلفة. القاعدة: زيادة الخام بتحرّك **التكلفة المتغيرة بس**
/// (البنود اللي ليها كمية)، ونزول الكمية بيوزّع **التكلفة الثابتة على كمية أقل** والتكلفة المتغيرة
/// بتتحرك مع الكمية. قبل كده الاتنين كانوا بيتحسبوا على إجمالي التكلفة كأنها كلها خام أو كلها ثابتة،
/// فالورقة كانت بتورّي هامش متشائم مش حقيقي.
/// </summary>
public static class CostSheetScenarios
{
    /// <param name="totalCost">إجمالي تكلفة الأمر.</param>
    /// <param name="qty">الكمية (لازم أكبر من صفر).</param>
    /// <param name="variablePerPiece">تكلفة القطعة من البنود المتغيرة (اللي ليها كمية).</param>
    /// <param name="salePrice">سعر بيع القطعة.</param>
    public static IReadOnlyList<CostScenario> Build(decimal totalCost, decimal qty, decimal variablePerPiece,
        decimal salePrice)
    {
        if (qty <= 0m) qty = 1m;
        if (variablePerPiece < 0m) variablePerPiece = 0m;

        var perPiece = totalCost / qty;
        var fixedCost = totalCost - (variablePerPiece * qty);
        if (fixedCost < 0m) fixedCost = 0m;

        // الخام +١٠٪: البنود المتغيرة بس هي اللي بتزيد.
        var rawIncrease = variablePerPiece * 0.10m;
        var rawPerPiece = perPiece + rawIncrease;

        // الكمية -٢٠٪: الثابتة زي ما هي، والمتغيرة بتتحرك مع الكمية.
        var lessQty = qty * 0.80m;
        var lessQtyPerPiece = (fixedCost + (variablePerPiece * lessQty)) / lessQty;

        // السعر -٥٪: التكلفة زي ما هي، الإيراد بس اللي بيقل.
        var lessPrice = salePrice * 0.95m;

        return new[]
        {
            new CostScenario("الوضع الحالي", perPiece, Margin(salePrice, perPiece), 0m),
            new CostScenario("لو الخام زاد ١٠٪", rawPerPiece, Margin(salePrice, rawPerPiece), rawIncrease),
            new CostScenario("لو الكمية نزلت ٢٠٪", lessQtyPerPiece, Margin(salePrice, lessQtyPerPiece),
                lessQtyPerPiece - perPiece),
            new CostScenario("لو السعر نزل ٥٪", perPiece, Margin(lessPrice, perPiece), salePrice - lessPrice)
        };
    }

    /// <summary>الهامش الحقيقي على سعر البيع (مش زيادة على التكلفة).</summary>
    public static decimal Margin(decimal salePrice, decimal perPiece) =>
        salePrice <= 0m ? 0m : (salePrice - perPiece) / salePrice * 100m;

    /// <summary>نقطة التعادل بالقطع: التكلفة الثابتة ÷ هامش المساهمة للقطعة.</summary>
    public static decimal BreakEvenPieces(decimal fixedCost, decimal salePrice, decimal variablePerPiece)
    {
        var contribution = salePrice - variablePerPiece;
        return contribution <= 0m ? 0m : fixedCost / contribution;
    }
}
