using AllamErp.Domain.Entities;

namespace AllamErp.Application.Services;

/// <summary>
/// قاعدة واحدة للفاتورة «النشطة»: مش محذوفة ناعم ومش ملغية.
/// قبل كده كل استعلام كان بيكتب الشرط بنفسه (بالنص "cancelled" مرة وبالثابت InvoiceStatus.Cancelled مرة)،
/// وفيه استعلامات نسيت الشرط خالص — ففاتورة ملغية كانت بتدخل في القوائم المالية وإقفال الفترة.
/// أي قراءة للفواتير لازم تعدّي من هنا، واختبار InvoiceActiveRuleTests بيفشل لو حد قراها من غيرها.
/// </summary>
public static class InvoiceQueryExtensions
{
    /// <summary>الفواتير النشطة بس: مش محذوفة ومش ملغية.</summary>
    public static IQueryable<Invoice> ActiveInvoices(this IQueryable<Invoice> source) =>
        source.Where(invoice => !invoice.IsDeleted && invoice.Status != InvoiceStatus.Cancelled);

    /// <summary>الفاتورة دي نشطة؟ للاستخدام على كيان متحمّل بالفعل.</summary>
    public static bool IsActive(this Invoice invoice) =>
        !invoice.IsDeleted && invoice.Status != InvoiceStatus.Cancelled;
}
