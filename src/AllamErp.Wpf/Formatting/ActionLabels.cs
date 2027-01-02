using AllamErp.Application.Security;

namespace AllamErp.Wpf.Formatting;

/// <summary>
/// أسماء العمليات في سجل التدقيق بتتخزن مفاتيح كود (screen.open / export / journal.draft.delete…)
/// وكانت بتظهر للمستخدم إنجليزي في عمود «العملية». هنا بتتحول لعربي مقروء.
/// <para>
/// الترجمة نفسها بقت في <see cref="AuditActionLabels"/> (طبقة Application) عشان الرئيسية
/// وشاشة السجل يستعملوا جدول واحد: قبل كده كان في جدولين، والرئيسية كانت بتترجم جزء
/// وتسيب <c>screen.open</c> إنجليزي على الكارت. الكلاس ده بقى وش واجهة بس.
/// </para>
/// </summary>
public static class ActionLabels
{
    /// <summary>اسم العملية بالعربي — أي مفتاح مش معروف بيرجع زي ما هو.</summary>
    public static string Of(string? action) => AuditActionLabels.Of(action);
}
