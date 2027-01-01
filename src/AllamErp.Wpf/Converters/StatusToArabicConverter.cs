using System.Globalization;
using System.Windows.Data;

namespace AllamErp.Wpf.Converters;

/// <summary>Maps stored document states to the Arabic words the user sees. No English leaks into the UI.</summary>
public sealed class StatusToArabicConverter : IValueConverter
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["draft"] = "مسودة",
        ["issued"] = "مُصدرة",
        ["partially_paid"] = "مدفوعة جزئيًا",
        ["paid"] = "مدفوعة",
        ["cancelled"] = "ملغية",
        ["invoiced"] = "محوّلة لفاتورة",
        ["active"] = "نشط",
        ["inactive"] = "موقوف",
        ["new"] = "جديد",
        ["in_progress"] = "تحت التنفيذ",
        ["completed"] = "مكتمل",
        ["delivered"] = "مُسلَّم",
        ["prep"] = "تجهيز الشبلونات",
        ["screens_prep"] = "تجهيز الشبلونات",
        ["printing"] = "قيد الطباعة",
        ["dryer"] = "الفرن",
        ["quality"] = "فحص الجودة",
        ["posted"] = "مُرحَّل",
        ["approved"] = "معتمد",
        ["computed"] = "محسوب",
        ["locked"] = "مقفل",
        ["open"] = "مفتوح",
        ["closed"] = "مغلق",
        ["pending"] = "قيد الانتظار",
        ["present"] = "حاضر",
        ["absent"] = "غائب",
        ["receipt"] = "قبض",
        ["payment"] = "صرف",
        ["cash"] = "نقدي",
        ["bank"] = "بنك",
        ["cheque"] = "شيك",
        ["sewing"] = "خياطة",
        ["cmt"] = "تشغيل للغير",
        ["full"] = "تصنيع كامل",
        ["customer"] = "من العميل",
        ["own"] = "من المصنع",
        ["bonus"] = "مكافأة",
        ["penalty"] = "جزاء",
        ["hired"] = "تعيين",
        ["promoted"] = "ترقية",
        ["transferred"] = "نقل",
        ["terminated"] = "إنهاء خدمة",
        ["items"] = "أصناف",
        ["customers"] = "عملاء",
        ["suppliers"] = "موردين",
        ["opening"] = "أرصدة افتتاحية",
        ["any"] = "أي حاجة",
        ["item"] = "صنف",
        ["order"] = "أمر",
        ["invoice"] = "فاتورة",
        ["employee"] = "موظف",
        ["job"] = "شغل",
        ["read"] = "قراءة",
        ["write"] = "كتابة",
        ["running"] = "شغال",
        ["maintenance"] = "صيانة",
        ["breakdown"] = "عطل",
        ["idle"] = "متوقف",
        ["owner"] = "المالك",
        ["supplieraging"] = "أعمار الموردين",
        ["ontime"] = "الالتزام بالمواعيد",
        ["departments"] = "الأقسام",
        ["topitems"] = "أفضل الأصناف",
        ["dailyops"] = "تشغيل اليوم",
        ["daily"] = "يومي",
        ["weekly"] = "أسبوعي",
        ["monthly"] = "شهري",
        ["email"] = "إيميل",
        ["whatsapp"] = "واتساب",
        ["folder"] = "مجلد",
        ["shelf"] = "رف",
        ["carton"] = "كرتونة",
        ["screen"] = "شبلونة",
        // أنواع مستندات ملف الموظف — كانت بتظهر contract / id_card / certificate / other
        ["contract"] = "عقد",
        ["id_card"] = "صورة بطاقة",
        ["certificate"] = "شهادة",
        ["other"] = "أخرى"
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Translate(value?.ToString());

    /// <summary>
    /// مفتاح داخلي → نص عرض. المفتاح اللي مالوش ترجمة بيرجع زي ما هو (مش بينكسر)،
    /// ودي نفس الترجمة اللي الشاشات بتستخدمها في الجداول بدل ما كل شاشة تكتب خريطتها.
    /// </summary>
    public static string Translate(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return string.Empty;
        return Map.TryGetValue(key, out var arabic) ? arabic : key;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
