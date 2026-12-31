namespace AllamErp.Wpf.Formatting;

/// <summary>
/// أسماء العمليات في سجل التدقيق بتتخزن مفاتيح كود (screen.open / export / journal.draft.delete…)
/// وكانت بتظهر للمستخدم إنجليزي في عمود «العملية». هنا بتتحول لعربي مقروء.
/// أي مفتاح مش معروف بيرجع زي ما هو بدل ما يختفي أو يطلع نص مخلوط.
/// </summary>
public static class ActionLabels
{
    private static readonly Dictionary<string, string> Exact = new(StringComparer.OrdinalIgnoreCase)
    {
        ["screen.open"] = "فتح شاشة",
        ["export"] = "تصدير",
        ["print"] = "طباعة",
        ["auth.login"] = "دخول",
        ["auth.logout"] = "خروج",
        ["permission.denied"] = "محاولة مرفوضة"
    };

    private static readonly Dictionary<string, string> Verbs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["update"] = "تعديل",
        ["edit"] = "تعديل",
        ["modify"] = "تعديل",
        ["create"] = "إضافة",
        ["add"] = "إضافة",
        ["insert"] = "إضافة",
        ["new"] = "إضافة",
        ["delete"] = "حذف",
        ["remove"] = "حذف",
        ["purge"] = "تنظيف",
        ["merge"] = "دمج",
        ["transfer"] = "تحويل",
        ["post"] = "ترحيل",
        ["export"] = "تصدير",
        ["import"] = "استيراد",
        ["print"] = "طباعة",
        ["backup"] = "نسخ احتياطي",
        ["restore"] = "استرجاع",
        ["login"] = "دخول",
        ["logout"] = "خروج",
        ["signin"] = "دخول",
        ["signout"] = "خروج",
        ["backfill"] = "تعبئة",
        ["override"] = "تجاوز",
        ["reopen"] = "إعادة فتح",
        ["open"] = "فتح",
        ["close"] = "إقفال",
        ["approve"] = "اعتماد",
        ["reject"] = "رفض",
        ["cancel"] = "إلغاء",
        ["apply"] = "تطبيق",
        ["sync"] = "مزامنة",
        ["send"] = "إرسال",
        ["upload"] = "رفع",
        ["download"] = "تنزيل",
        ["denied"] = "محاولة مرفوضة"
    };

    private static readonly Dictionary<string, string> Nouns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["screen"] = "شاشة",
        ["price"] = "سعر",
        ["journal"] = "قيد",
        ["draft"] = "مسودة",
        ["stock"] = "مخزون",
        ["unit"] = "وحدة",
        ["cashbox"] = "خزنة",
        ["party"] = "طرف",
        ["retention"] = "احتفاظ",
        ["silk"] = "سلك سكرين",
        ["minimum"] = "حد أدنى",
        ["costcenter"] = "مركز تكلفة",
        ["department"] = "قسم",
        ["item"] = "صنف",
        ["customer"] = "عميل",
        ["supplier"] = "مورد",
        ["invoice"] = "فاتورة",
        ["purchase"] = "مشتريات",
        ["sales"] = "مبيعات",
        ["quote"] = "عرض سعر",
        ["payment"] = "دفعة",
        ["user"] = "مستخدم",
        ["role"] = "صلاحية",
        ["permission"] = "صلاحية",
        ["setting"] = "إعداد",
        ["production"] = "إنتاج",
        ["warehouse"] = "مخزن",
        ["order"] = "أمر",
        ["return"] = "مرتجع",
        ["tax"] = "ضريبة",
        ["discount"] = "خصم",
        ["session"] = "جلسة",
        ["audit"] = "تدقيق",
        ["auth"] = "دخول",
        ["backup"] = "نسخة احتياطية",
        ["data"] = "بيانات"
    };

    public static string Of(string? action)
    {
        if (string.IsNullOrWhiteSpace(action)) return string.Empty;

        var key = action.Trim();
        if (Exact.TryGetValue(key, out var exact)) return exact;

        var segments = key.Split('.', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (segments.Count == 0) return key;

        var verb = string.Empty;
        var last = segments[^1];
        if (Verbs.TryGetValue(last, out var directVerb))
        {
            verb = directVerb;
            segments.RemoveAt(segments.Count - 1);
        }
        else
        {
            // minimumOverride / costCenterBackfill — الفعل ملزوق في آخر الجزء
            var camel = SplitCamel(last);
            if (camel.Count > 1 && Verbs.TryGetValue(camel[^1], out var camelVerb))
            {
                verb = camelVerb;
                segments.RemoveAt(segments.Count - 1);
                var head = string.Concat(camel.Take(camel.Count - 1));
                if (head.Length > 0) segments.Add(head);
            }
        }

        if (verb.Length == 0) return key;

        // العربي بيتقرا من الاسم لفعل الوصف: «حذف وحدة مخزون» مش «حذف مخزون وحدة»
        var nouns = new List<string>();
        for (var i = segments.Count - 1; i >= 0; i--)
        {
            if (!Nouns.TryGetValue(segments[i], out var noun)) return key;
            nouns.Add(noun);
        }

        return nouns.Count == 0 ? verb : verb + " " + string.Join(" ", nouns);
    }

    private static List<string> SplitCamel(string value)
    {
        var parts = new List<string>();
        var start = 0;
        for (var i = 1; i < value.Length; i++)
        {
            if (!char.IsUpper(value[i])) continue;
            parts.Add(value[start..i]);
            start = i;
        }

        parts.Add(value[start..]);
        return parts;
    }
}
