using System;
using System.Globalization;

namespace AllamErp.Wpf;

/// <summary>
/// تنسيق التواريخ اللي بتظهر للمستخدم: يوم/شهر/سنة دايماً — في الشاشات وفي التقارير
/// المطبوعة (المطبوع بياخد القيم من نفس الـViewModels اللي بتنسّق بالـhelper ده).
/// اللي بيفضل ISO (yyyy-MM-dd) هو التخزين في قاعدة البيانات وواجهات الـAPI بس.
/// القراءة بتقبل الصيغتين عشان الفلاتر اللي المستخدم كتبها قبل التغيير ماتبوظش.
/// </summary>
public static class AppDate
{
    /// <summary>صيغة العرض في الشاشة: 28/12/2026.</summary>
    public const string DisplayFormat = "dd/MM/yyyy";

    /// <summary>صيغة العرض مع الوقت: 28/12/2026 14:30.</summary>
    public const string DisplayFormatWithTime = "dd/MM/yyyy HH:mm";

    /// <summary>
    /// الصيغ المقبولة عند القراءة من الشاشة: الجديدة الأول، وبعدها ISO عشان
    /// النصوص القديمة (والاختبارات) تفضل شغالة.
    /// </summary>
    public static readonly string[] AcceptedFormats =
    {
        "dd/MM/yyyy",
        "d/M/yyyy",
        "dd/MM/yyyy HH:mm",
        "yyyy-MM-dd",
        "yyyy-MM-dd HH:mm",
        "dd-MM-yyyy",
        "d-M-yyyy"
    };

    public static string Short(DateOnly value) =>
        value.ToString(DisplayFormat, CultureInfo.InvariantCulture);

    public static string Short(DateTime value) =>
        value.ToString(DisplayFormat, CultureInfo.InvariantCulture);

    public static string Short(DateOnly? value) =>
        value is null ? "—" : Short(value.Value);

    public static string Short(DateTime? value) =>
        value is null ? "—" : Short(value.Value);

    public static string ShortTime(DateTime value) =>
        value.ToString(DisplayFormatWithTime, CultureInfo.InvariantCulture);

    public static string ShortTime(DateTime? value) =>
        value is null ? "—" : ShortTime(value.Value);

    /// <summary>قراءة تاريخ مكتوب في الشاشة — بيقبل dd/MM/yyyy وISO.</summary>
    public static bool TryParse(string? text, out DateOnly value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        return DateOnly.TryParseExact(text.Trim(), AcceptedFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out value);
    }

    /// <summary>قراءة تاريخ ووقت مكتوب في الشاشة — بيقبل الصيغتين.</summary>
    public static bool TryParse(string? text, out DateTime value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        return DateTime.TryParseExact(text.Trim(), AcceptedFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out value);
    }

    /// <summary>زي TryParse بس بترجع null بدل false.</summary>
    public static DateOnly? ParseOrNull(string? text) =>
        TryParse(text, out DateOnly value) ? value : null;
}
