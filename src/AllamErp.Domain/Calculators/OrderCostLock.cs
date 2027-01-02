namespace AllamErp.Domain.Calculators;

/// <summary>
/// مصدر واحد لتكلفة أمر الإنتاج في كل تقرير وشاشة.
///
/// الأمر المقفول اللي ليه تكلفة فعلية مخزّنة ⇒ التكلفة المثبتة وقت الإغلاق هي الرقم المعتمد
/// (الإغلاق معناه «التكلفة اتثبتت» — العقد متغطّي بتست OrderLifecycleBaselineTests). أي أمر تاني ⇒
/// التكلفة بتتحسب لايف من الحركات: صرف + أجور + هالك + طباعة مربوطة.
///
/// قبل كده كان فيه تلات إجابات لنفس الأمر المقفول: <c>ProfitabilityService</c> بياخد المخزّن،
/// تقرير الربحية بيعيد الحساب لايف، وتقرير أداء الأقسام بياخد المخزّن وبيضيف عليه تكلفة شغلانة
/// الطباعة المربوطة تاني. الرقم الواحد لازم يطلع من هنا.
/// </summary>
public static class OrderCostLock
{
    /// <summary>حالة الأمر بعد الإغلاق.</summary>
    public const string ClosedStatus = "closed";

    /// <summary>
    /// التكلفة المثبتة هي المصدر؟ (الأمر مقفول وعنده تكلفة فعلية مخزّنة أكبر من صفر).
    /// </summary>
    public static bool IsLocked(string? status, decimal storedActualCost) =>
        storedActualCost > 0m && string.Equals(status, ClosedStatus, StringComparison.OrdinalIgnoreCase);
}
