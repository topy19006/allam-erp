using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// مدخلات تكلفة الأمر بنوع تشغيل واحد — كلها من الشاشة، مفيش أي نسبة أو سعر ثابت في الكود.
/// الوحدة هي وحدة الأمر (قطعة أو متر) زي ما القسم بيشتغل.
/// </summary>
public sealed record OperationModeCostInput(
    OperationMode Mode,
    decimal Qty,
    decimal PricePerUnit,
    decimal CustomerGoodsPerUnit,
    decimal MaterialsPerUnit,
    decimal LabourPerUnit,
    decimal DirectExpensesPerUnit,
    bool MachineOwned,
    decimal MachineDepreciationPerUnit,
    decimal MachineOutsourcePerUnit,
    decimal WastePercent);

/// <summary>
/// تكلفة الأمر بنوع تشغيل واحد، بكل بند على حدة عشان الشاشة تعرض البنود مش رقم واحد.
/// </summary>
public sealed record OperationModeCostResult(
    OperationMode Mode,
    decimal Qty,
    decimal CustomerGoodsPerUnit,
    decimal MaterialsPerUnit,
    decimal MachinePerUnit,
    decimal WastePerUnit,
    decimal LabourPerUnit,
    decimal DirectExpensesPerUnit,
    decimal CostPerUnit,
    decimal TotalCost,
    decimal Revenue,
    decimal Profit,
    decimal MarginPct,
    decimal ExcludedCustomerGoodsPerUnit,
    decimal ExcludedValue,
    decimal MachineDifferencePerUnit,
    decimal MachineOutsourceCostPerUnit);

/// <summary>مفتاح المكن: نفس الأمر بإهلاك ملك وبسعر تطبيع عند الغير، والفرق بينهم صريح.</summary>
public sealed record MachineKey(decimal OwnedPerUnit, decimal OutsourcePerUnit, decimal DifferencePerUnit,
    bool UsesOwned);

/// <summary>مقارنة نفس الأمر بالأنواع التلاتة — اللي بتتعرض في شاشة «نوع التشغيل».</summary>
public sealed record OperationModeComparison(
    IReadOnlyList<OperationModeCostResult> Modes,
    MachineKey Machine);

/// <summary>
/// محرك تكلفة الأمر حسب نوع التشغيل.
/// القاعدة الوحيدة اللي بتفرّق: بضاعة العميل (القماش) بتدخل التكلفة في «لحسابي» بس،
/// وموادنا إحنا (حبر / شبلونة / فيلم / خيط) بتدخل التكلفة في التلاتة.
/// الهالك نسبة من المواد اللي دخلت التكلفة فعلاً، ونسبة الهالك مدخلة من الشاشة.
/// </summary>
public static class OperationModeCosting
{
    public static OperationModeCostResult Calculate(OperationModeCostInput input)
    {
        // أي مدخل سالب غلطة إدخال، وبيترفض برسالة واضحة — مش يتحول لصفر بهدوء
        // فيبقى العميل شايف تكلفة ناقصة وهو مش واخد باله.
        if (input.Qty < 0m) throw new DomainException("الكمية مالهاش قيمة سالبة.");
        if (input.PricePerUnit < 0m) throw new DomainException("سعر الوحدة مالهوش قيمة سالبة.");
        if (input.CustomerGoodsPerUnit < 0m) throw new DomainException("بضاعة العميل مالهاش قيمة سالبة.");
        if (input.MaterialsPerUnit < 0m || input.LabourPerUnit < 0m || input.DirectExpensesPerUnit < 0m)
            throw new DomainException("بنود التكلفة (مواد/عمالة/مصاريف) مالهاش قيمة سالبة.");
        if (input.MachineDepreciationPerUnit < 0m || input.MachineOutsourcePerUnit < 0m)
            throw new DomainException("تكلفة المكن مالهاش قيمة سالبة.");
        if (input.WastePercent < 0m) throw new DomainException("نسبة الهالك مالهاش قيمة سالبة.");

        var qty = input.Qty;
        var mode = input.Mode;
        var countsCustomerGoods = OperationModes.MaterialsInCost(mode);

        var customerGoods = countsCustomerGoods ? input.CustomerGoodsPerUnit : 0m;
        var excludedGoods = countsCustomerGoods ? 0m : input.CustomerGoodsPerUnit;
        var materials = input.MaterialsPerUnit;
        var wastePercent = input.WastePercent;
        // الهالك والتكلفة بيتحسبوا على القيمة الكاملة، والتقريب مرة واحدة:
        // تقريب تكلفة القطعة الأول ثم ضربها في الكمية بيضخّم فرق الربع قرش على الأمر الكبير.
        var wasteExact = (customerGoods + materials) * wastePercent / 100m;
        var waste = RoundingPolicy.Money(wasteExact);
        var machine = input.MachineOwned
            ? input.MachineDepreciationPerUnit
            : input.MachineOutsourcePerUnit;
        var labour = input.LabourPerUnit;
        var expenses = input.DirectExpensesPerUnit;

        var costPerUnitExact = customerGoods + materials + wasteExact + machine + labour + expenses;
        var costPerUnit = RoundingPolicy.Money(costPerUnitExact);
        var totalCost = RoundingPolicy.Money(costPerUnitExact * qty);
        var revenue = RoundingPolicy.Money(qty * input.PricePerUnit);
        var profit = RoundingPolicy.Money(revenue - totalCost);
        // أمر ليه تكلفة ومفيش إيراد = خسارة كاملة، مش «هامش ٠٪».
        var margin = revenue > 0m
            ? RoundingPolicy.Percent(profit / revenue * 100m)
            : totalCost > 0m ? -100m : 0m;

        return new OperationModeCostResult(
            mode,
            qty,
            customerGoods,
            materials,
            machine,
            waste,
            labour,
            expenses,
            costPerUnit,
            totalCost,
            revenue,
            profit,
            margin,
            excludedGoods,
            RoundingPolicy.Money(excludedGoods * qty),
            RoundingPolicy.Money(input.MachineOutsourcePerUnit - input.MachineDepreciationPerUnit),
            input.MachineOutsourcePerUnit);
    }

    /// <summary>
    /// نفس المدخلات بالتلات أنواع — عشان يبان الفرق بينهم على نفس الأمر قبل ما يختار.
    /// نوع التشغيل في المدخلات بيتجاهله هنا.
    /// </summary>
    public static OperationModeComparison Compare(OperationModeCostInput input)
    {
        var results = OperationModes.All
            .Select(mode => Calculate(input with { Mode = mode }))
            .ToList();

        var machine = MachineKeyOf(input);
        return new OperationModeComparison(results, machine);
    }

    public static MachineKey MachineKeyOf(OperationModeCostInput input) => new(
        input.MachineDepreciationPerUnit,
        input.MachineOutsourcePerUnit,
        RoundingPolicy.Money(input.MachineOutsourcePerUnit - input.MachineDepreciationPerUnit),
        input.MachineOwned);

    /// <summary>
    /// التكلفة اللي بتتحمّل على القسم: نفس حساب الأمر لكن بضاعة العميل مستبعدة دايماً،
    /// لأن القسم استهلك موادنا وعمالتنا بس — قماش العميل مش تكلفة علينا.
    /// </summary>
    public static decimal DepartmentCostPerUnit(OperationModeCostInput input) =>
        Calculate(input with { CustomerGoodsPerUnit = 0m }).CostPerUnit;

}
