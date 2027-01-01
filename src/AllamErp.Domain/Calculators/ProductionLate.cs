namespace AllamErp.Domain.Calculators;

/// <summary>
/// التعريف الوحيد لـ«متأخر» في البرنامج: عدّى ميعاد التسليم، وفيه شغل لسه على المراحل،
/// والإنتاج لسه ما خلصش. أي شاشة بتعرض «متأخر» بتمشي على القاعدة دي — مفيش تعريف تاني.
/// </summary>
public static class ProductionLate
{
    /// <summary>حالات الأمر اللي خلاص خرجت من التشغيل (اتسلّم أو اتلغى أو اتقفل).</summary>
    public static readonly string[] ClosedStatuses = { "delivered", "cancelled", "closed" };

    /// <summary>
    /// حالات الأمر اللي الإنتاج خلص فيها ⇒ مش «متأخر» حتى لو الميعاد عدّى.
    /// ⚠️ دي مش معناها «مقفول»: المكتمل لسه مفتوح — بيتسلّم وبيتصرف عليه خامات وبيتقفل بعد كده.
    /// تعريف «مقفول» هو <see cref="ClosedStatuses"/>.
    /// </summary>
    public static readonly string[] ProductionDoneStatuses = { "completed", "delivered", "cancelled", "closed" };

    /// <summary>الأمر لسه في التشغيل (ما اتقفلش)؟</summary>
    public static bool IsOpen(string? status) => status is not ("delivered" or "cancelled" or "closed");

    /// <summary>الإنتاج خلص؟ (المراحل خلصت، أو الأمر خرج من التشغيل)</summary>
    public static bool IsProductionDone(string? status) =>
        status is not null && ProductionDoneStatuses.Contains(status);

    /// <summary>
    /// متأخر = الإنتاج لسه شغال && الميعاد عدّى && المتبقي على آخر مرحلة نشطة أكبر من صفر.
    /// </summary>
    public static bool IsLate(DateOnly dueDate, int orderQty, int completedAtLastActiveStage, string? status,
        DateOnly today) =>
        !IsProductionDone(status) && dueDate < today && orderQty - completedAtLastActiveStage > 0;
}
