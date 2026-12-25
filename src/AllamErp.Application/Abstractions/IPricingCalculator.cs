using AllamErp.Domain.Calculators;
using AllamErp.Shared;

namespace AllamErp.Application.Abstractions;

/// <summary>
/// مدخلات حاسبة الهامش: التكلفة للوحدة والكمية والوحدة.
/// المستخدم بيدخل التكلفة بس — السعر المطلوب هو اللي بيتحسب.
/// </summary>
public sealed record MarginLadderRequest(
    decimal CostPerUnit,
    decimal Quantity = 1m,
    string? Unit = null,
    decimal StepPct = MarginLadderCalculator.DefaultStepPct,
    decimal MaxMarginPct = MarginLadderCalculator.MaxSafeMarginPct,
    IReadOnlyList<decimal>? ExtraMarginsPct = null);

/// <summary>
/// عقد حاسبة الهامش اللي أي قسم بيستخدمه: التكلفة والوحدة داخلة، وجدول الأسعار المطلوبة خارج.
/// مفيش قسم بيحسب السعر بنفسه — كل الحساب في <see cref="MarginLadderCalculator"/>.
/// </summary>
public interface IPricingCalculator
{
    Result<MarginLadder> Build(MarginLadderRequest request);

    /// <summary>السعر المطلوب لنسبة هامش واحدة — للسلايدر والحساب اللحظي.</summary>
    decimal PriceFor(decimal costPerUnit, decimal marginPct);
}
