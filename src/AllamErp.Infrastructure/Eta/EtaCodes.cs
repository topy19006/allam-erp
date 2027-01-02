namespace AllamErp.Infrastructure.Eta;

/// <summary>
/// جداول الأكواد الرسمية اللي «فاحص الأكواد» (Code Validator) عند ETA بيتحقق منها قبل ما يقبل المستند.
/// الأكواد اتنقلت من صفحات التوثيق الرسمية (آخر قراءة ٢ يناير ٢٠٢٧):
///   أنواع الضرائب وأنواعها الفرعية: https://sdk.invoicing.eta.gov.eg/codes/tax-types/
///   وحدات القياس:                  https://sdk.invoicing.eta.gov.eg/codes/unit-types/
///
/// ليه الفحص هنا: ETA بترفض المستند بعد الرفع لو الكود مش في الجدول، والرفض بيوصل متأخر وبأسماء
/// إنجليزية مش مفهومة. الفحص قبل الإرسال بيقول للمستخدم اسم الحقل والكود الغلط بالعربي.
/// الأكواد نفسها هي اللي ETA بتحدّثها؛ لو أضافت كود جديد لازم يتضاف هنا (المصدر مكتوب فوق).
/// </summary>
public static class EtaCodes
{
    /// <summary>نوع الكود: GS1 للسلع المتعارف عليها عالميًا، EGS للكود المصري المسجل عند ETA.</summary>
    public const string Gs1 = "GS1";
    public const string Egs = "EGS";

    /// <summary>ضريبة القيمة المضافة — النوع الوحيد اللي البرنامج بيستخدمه حاليًا.</summary>
    public const string Vat = "T1";

    /// <summary>سلعة أو خدمة معفاة — النوع الفرعي الصحيح للفاتورة المعفاة.</summary>
    public const string ExemptSubType = "V003";

    /// <summary>سلع عامة — النوع الفرعي للسطر اللي عليه ١٤٪.</summary>
    public const string GeneralSubType = "V009";

    private static readonly string[] ItemTypeList = { Gs1, Egs };

    private static readonly string[] TaxTypeList =
    {
        "T1", "T2", "T3", "T4", "T5", "T6", "T7", "T8", "T9", "T10",
        "T11", "T12", "T13", "T14", "T15", "T16", "T17", "T18", "T19", "T20"
    };

    /// <summary>
    /// النوع الفرعي بيتحقق مع نوعه هو، مش لوحده: ETA بتتحقق من الاتنين في فحص واحد
    /// («both of these codes get validated in a single validation checking that for a provided
    /// subtype type code is also valid code reference to parent code»).
    /// </summary>
    private static readonly (string TaxType, string[] SubTypes)[] SubTypeList =
    {
        ("T1", new[] { "V001", "V002", "V003", "V004", "V005", "V006", "V007", "V008", "V009", "V010" }),
        ("T2", new[] { "Tbl01" }),
        ("T3", new[] { "Tbl02" }),
        ("T4", new[]
        {
            "W001", "W002", "W003", "W004", "W005", "W006", "W007", "W008",
            "W009", "W010", "W011", "W012", "W013", "W014", "W015", "W016"
        }),
        ("T5", new[] { "ST01" }),
        ("T6", new[] { "ST02" }),
        ("T7", new[] { "Ent01", "Ent02" }),
        ("T8", new[] { "RD01", "RD02" }),
        ("T9", new[] { "SC01", "SC02" }),
        ("T10", new[] { "Mn01", "Mn02" }),
        ("T11", new[] { "MI01", "MI02" }),
        ("T12", new[] { "OF01", "OF02" }),
        ("T13", new[] { "ST03" }),
        ("T14", new[] { "ST04" }),
        ("T15", new[] { "Ent03", "Ent04" }),
        ("T16", new[] { "RD03", "RD04" }),
        ("T17", new[] { "SC03", "SC04" }),
        ("T18", new[] { "Mn03", "Mn04" }),
        ("T19", new[] { "MI03", "MI04" }),
        ("T20", new[] { "OF03", "OF04" })
    };

    /// <summary>وحدات القياس المسموحة (جدول ETA) — نفس ترتيب الجدول الرسمي.</summary>
    private static readonly string[] UnitTypeList =
    {
        "2Z", "4K", "4O", "A87", "A93", "A94", "AMP", "ANN", "B22", "B49", "B75", "B78", "B84", "BAR",
        "BBL", "BG", "BO", "BOX", "C10", "C39", "C41", "C45", "C62", "CA", "CMK", "CMQ", "CMT", "CS",
        "CT", "CTL", "D10", "D33", "D41", "DAY", "DMT", "DRM", "EA", "FAR", "FOT", "FTK", "FTQ", "G42",
        "GL", "GLL", "GM", "GPT", "GRM", "H63", "HHP", "HLT", "HTZ", "HUR", "IE", "INH", "INK", "JOB",
        "KGM", "KHZ", "KMH", "KMK", "KMQ", "KMT", "KSM", "KVT", "KWT", "LB", "LTR", "LVL", "M", "MAN",
        "MAW", "MGM", "MHZ", "MIN", "MMK", "MMQ", "MMT", "MON", "MTK", "MTQ", "OHM", "ONZ", "PAL", "PF",
        "PK", "SK", "SMI", "ST", "TNE", "TON", "VLT", "WEE", "WTT", "X03", "YDQ", "YRD", "NMP", "5I",
        "AE", "B4", "BB", "BD", "BE", "BK", "BL", "CH", "CR", "DAA", "DTN", "DZN", "FP", "HMT", "INQ",
        "KG", "KTM", "LO", "MLT", "MT", "NA", "NAR", "NC", "NE", "NPL", "NV", "PA", "PG", "PL", "PR",
        "PT", "RL", "RO", "SET", "STK", "T3", "TC", "TK", "TN", "TTS", "UC", "VI", "VQ", "YDK", "Z3"
    };

    private static readonly Dictionary<string, string> ItemTypes = Canonical(ItemTypeList);
    private static readonly Dictionary<string, string> TaxTypes = Canonical(TaxTypeList);
    private static readonly Dictionary<string, string> UnitTypes = Canonical(UnitTypeList);

    private static readonly Dictionary<string, Dictionary<string, string>> SubTypes = SubTypeList
        .ToDictionary(pair => pair.TaxType, pair => Canonical(pair.SubTypes), StringComparer.OrdinalIgnoreCase);

    /// <summary>الأنواع المسموحة لكود الصنف: GS1 أو EGS.</summary>
    public static IReadOnlyList<string> ItemTypeCodes => ItemTypeList;

    /// <summary>كل وحدات القياس المسموحة — بتعرض في رسالة الخطأ عشان المستخدم يختار من الجدول.</summary>
    public static IReadOnlyList<string> UnitTypeCodes => UnitTypeList;

    /// <summary>نوع كود الصنف بالشكل الرسمي (GS1 / EGS)، أو false لو مش من الأنواع المسموحة.</summary>
    public static bool TryItemType(string? value, out string canonical) =>
        TryLookup(ItemTypes, value, out canonical);

    /// <summary>وحدة القياس بالشكل الرسمي من جدول ETA.</summary>
    public static bool TryUnitType(string? value, out string canonical) =>
        TryLookup(UnitTypes, value, out canonical);

    /// <summary>نوع الضريبة بالشكل الرسمي (T1 … T20).</summary>
    public static bool TryTaxType(string? value, out string canonical) =>
        TryLookup(TaxTypes, value, out canonical);

    /// <summary>النوع الفرعي بالشكل الرسمي، بشرط إنه تابع لنوع الضريبة اللي معاه.</summary>
    public static bool TryTaxSubType(string? taxType, string? subType, out string canonical)
    {
        canonical = string.Empty;
        if (!TryTaxType(taxType, out var type)) return false;
        return SubTypes.TryGetValue(type, out var map) && TryLookup(map, subType, out canonical);
    }

    private static bool TryLookup(Dictionary<string, string> map, string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (!map.TryGetValue(value.Trim(), out var found)) return false;
        canonical = found;
        return true;
    }

    /// <summary>قاموس بمقارنة مش حساسة لحالة الحروف، وبيرجّع الشكل الرسمي للكود.</summary>
    private static Dictionary<string, string> Canonical(IEnumerable<string> codes)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in codes) map[code] = code;
        return map;
    }
}
