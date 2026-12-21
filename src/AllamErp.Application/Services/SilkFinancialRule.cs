using AllamErp.Domain.Common;

namespace AllamErp.Application.Services;

/// <summary>
/// قاعدة التقرير المالي (FIN-02) من `reports/financial.rs` في المشروع القديم:
/// أوامر الطباعة المستقلة فقط (بدون أوردر مصنع)، المكتملة أو المسوّاة، وغير الملغاة وغير المحذوفة،
/// هي اللي تدخل التقرير المالي — بإيراد = سعر البيع × الكمية الفعّالة، وتكلفة = تكلفة القطعة × نفس الكمية.
/// الأوامر المرتبطة بأوردر مصنع تتحسب جوّه الأوردر، فمبتتعدش هنا (منع العدّ المزدوج).
/// </summary>
public static class SilkFinancialRule
{
    /// <summary>الكمية الفعّالة = المطبوعة لو أكبر من صفر وإلا المطلوبة.</summary>
    public static int EffectiveQty(int qtyRequired, int qtyPrinted) => qtyPrinted > 0 ? qtyPrinted : qtyRequired;

    /// <summary>هل الأمر يدخل التقرير المالي؟</summary>
    public static bool Counts(bool linkedToOrder, string status, bool isSettled, bool isDeleted) =>
        !linkedToOrder
        && !isDeleted
        && !string.Equals(status, SilkStatus.Cancelled, StringComparison.Ordinal)
        && (string.Equals(status, SilkStatus.Completed, StringComparison.Ordinal) || isSettled);

    public static decimal Revenue(decimal salePricePerPiece, int qtyRequired, int qtyPrinted) =>
        RoundingPolicy.Money(salePricePerPiece * EffectiveQty(qtyRequired, qtyPrinted));

    public static decimal Cost(decimal costPerPiece, int qtyRequired, int qtyPrinted) =>
        RoundingPolicy.Money(costPerPiece * EffectiveQty(qtyRequired, qtyPrinted));
}
