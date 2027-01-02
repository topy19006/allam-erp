namespace AllamErp.Application.Security;

/// <summary>
/// أسماء العمليات وأسماء الكيانات في سجل التدقيق.
/// <para>
/// السجل بيتخزن بمفاتيح كود (<c>screen.open</c> · <c>journal.draft.delete</c> · <c>export</c>)
/// وأسماء كيانات إنجليزي (<c>Screen</c> · <c>Print</c>). قبل كده كان في جدولين منفصلين:
/// واحد في شاشة سجل التدقيق (بيترجم صح) وواحد في خدمة الرئيسية (بيترجم جزء وبيسيب الباقي)،
/// فالشاشة كانت بتقول «فتح شاشة» والرئيسية تقول <c>screen.open</c> لنفس الحدث.
/// </para>
/// <para>
/// ده المصدر الوحيد للترجمة: أي سطح بيعرض السجل (شاشة · كارت · تقرير) بيستدعيه،
/// فأي مفتاح بيتضاف مرة واحدة. أي مفتاح مش معروف بيرجع زي ما هو — عشان ما يختفيش من غير أثر.
/// </para>
/// </summary>
public static class AuditActionLabels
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

    /// <summary>أسماء الكيانات اللي بتتخزن إنجليزي في <c>AuditLog.EntityName</c>.</summary>
    private static readonly Dictionary<string, string> Entities = new(StringComparer.OrdinalIgnoreCase)
    {
        ["screen"] = "شاشة",
        ["print"] = "طباعة",
        ["export"] = "تصدير",
        ["user"] = "مستخدم",
        ["role"] = "صلاحية",
        ["session"] = "جلسة",
        ["backup"] = "نسخة احتياطية",
        ["item"] = "صنف",
        ["warehouse"] = "مخزن",
        ["invoice"] = "فاتورة",
        ["journal"] = "قيد",
        ["party"] = "طرف",
        ["payment"] = "دفعة",
        ["order"] = "أمر"
    };

    /// <summary>اسم العملية بالعربي — <c>screen.open</c> ← «فتح شاشة».</summary>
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

    /// <summary>
    /// كيان الحدث بالعربي: «شاشة #Dashboard». الاسم العربي اللي جاي من الشاشة نفسها
    /// بيتساب زي ما هو — الترجمة دي للإنجليزي المخزّن بس.
    /// </summary>
    public static string Entity(string? entityName, string? entityId = null, string? title = null)
    {
        var name = entityName?.Trim() ?? string.Empty;
        if (name.Length > 0 && Entities.TryGetValue(name, out var arabic)) name = arabic;

        // سطر «فتح شاشة» بيحمل عنوان الشاشة العربي في السبب (SecurityAuditService.LogScreenAsync)،
        // فبيتعرض العنوان بدل مفتاح التنقل الإنجليزي: «شاشة أوامر الخياطة» مش «شاشة Dashboard».
        var arabicTitle = CleanTitle(title);
        if (name == "شاشة" && arabicTitle.Length > 0) return name + " " + arabicTitle;

        var id = entityId?.Trim() ?? string.Empty;
        if (id.Length == 0) return name;
        if (name.Length == 0) return id;
        return name + " #" + id;
    }

    /// <summary>
    /// عنوان الشاشة زي ما اتسجل في السجل: «أوامر الخياطة (Sewing)» — الجزء اللي بين قوسين
    /// مفتاح وحدة إنجليزي، فبيتشال ويتبقى العنوان العربي بس. أي حاجة فيها عربي بتفضل زي ما هي.
    /// </summary>
    public static string CleanTitle(string? title)
    {
        var value = title?.Trim() ?? string.Empty;
        if (value.Length == 0) return string.Empty;
        if (!value.EndsWith(")", StringComparison.Ordinal)) return value;

        var open = value.LastIndexOf('(');
        if (open <= 0) return value;

        var inner = value[(open + 1)..^1];
        return inner.Length > 0 && !HasArabic(inner) ? value[..open].TrimEnd() : value;
    }

    private static bool HasArabic(string text)
    {
        foreach (var c in text)
        {
            if (c >= '\u0600' && c <= '\u06FF') return true;
        }

        return false;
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
