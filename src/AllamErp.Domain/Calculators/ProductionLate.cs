namespace AllamErp.Domain.Calculators;

/// <summary>
/// التعريف الوحيد لـ«متأخر» في البرنامج: عدّى ميعاد التسليم، وفيه شغل لسه على المراحل،
/// والأمر لسه مفتوح. أي شاشة بتعرض «متأخر» بتمشي على القاعدة دي — مفيش تعريف تاني.
/// </summary>
public static class ProductionLate
{
    /// <summary>حالات الأمر اللي خلاص خرجت من التشغيل.</summary>
    public static readonly string[] ClosedStatuses = { "delivered", "cancelled", "closed" };

    /// <summary>الأمر لسه في التشغيل؟</summary>
    public static bool IsOpen(string? status) => status is not ("delivered" or "cancelled" or "closed");

    /// <summary>
    /// متأخر = الأمر مفتوح && الميعاد عدّى && المتبقي على آخر مرحلة نشطة أكبر من صفر.
    /// </summary>
    public static bool IsLate(DateOnly dueDate, int orderQty, int completedAtLastActiveStage, string? status,
        DateOnly today) =>
        IsOpen(status) && dueDate < today && orderQty - completedAtLastActiveStage > 0;
}
