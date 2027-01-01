using System.Collections;
using System.Reflection;

namespace AllamErp.Wpf.Shell;

/// <summary>
/// شاشة إدخال فيها تعديلات لسه ماتحفظتش. الشل بيسأل قبل ما يخرج منها بـEsc.
///
/// من غيرها: المستخدم يكتب نص ساعة في قيد أو أمر، يدوس Esc (اللي مربوط بـ«رجوع» على
/// مستوى النافذة) ويخرج، والشغل يضيع من غير ما حد يقوله.
/// </summary>
public interface IUnsavedWork
{
    /// <summary>
    /// «فيه تعديلات؟» — بتتحسب بمقارنة الحالة الحالية ببصمة وقت التحميل، مش بعلم بيتحط
    /// على أول تغيير. الرجوع لقيمة الأصل = الشاشة نضيفة، فالسؤال مايتكررش على الفاضي
    /// (ولو اتكرر على الفاضي، المستخدم هيدوس «تجاهل» من غير ما يقرا).
    /// </summary>
    bool HasUnsavedChanges { get; }

    /// <summary>
    /// اسم أمر الحفظ بتاع الشاشة (`SaveCommand` · `CreateCommand` · `SaveOrderCommand`…).
    /// الشل بينفّذه لما المستخدم يختار «احفظ» — الأسماء مختلفة بين الشاشات، والقايمة
    /// الثابتة في الشل هتفشل في نصها بصمت.
    /// </summary>
    string SaveCommandName { get; }

    /// <summary>
    /// بيسجّل الحالة الحالية كأصل. بينده الشل بعد ما تحميل الشاشة يخلص
    /// (ScreenLoadGate) — مش كل شاشة بتناديها بنفسها، عشان محدش ينسى.
    /// </summary>
    void MarkClean();
}

/// <summary>بصمة حالة الشاشة: كل قيمة قابلة للتحرير، بدون الحقول اللي بتتغير لوحدها.</summary>
public static class UnsavedWork
{
    // الحقول دي بتتغير نتيجة الحفظ أو التحميل أو الوقت — مش تعديل من المستخدم.
    private static readonly string[] Ignored =
    [
        "Message", "Status", "Error", "Saving", "Loading", "Busy", "Progress", "Completed", "Label"
    ];

    public static string Signature(object source)
    {
        var parts = new List<string>();
        foreach (var property in source.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length != 0) continue;
            if (Ignored.Any(word => property.Name.Contains(word, StringComparison.OrdinalIgnoreCase))) continue;

            var value = property.GetValue(source);
            if (value is IEnumerable items and not string)
            {
                // السطور والأصناف: العدد + قيم كل عنصر — إضافة سطر أو تغيير مبلغ لازم تبان.
                var index = 0;
                foreach (var item in items)
                    parts.Add($"{property.Name}[{index++}]={ItemSignature(item)}");
                parts.Add($"{property.Name}.Count={index}");
                continue;
            }

            if (IsScalar(property.PropertyType))
                parts.Add($"{property.Name}={value}");
        }

        return string.Join("|", parts);
    }

    private static string ItemSignature(object? item)
    {
        if (item is null) return string.Empty;
        if (IsScalar(item.GetType())) return item.ToString() ?? string.Empty;

        var parts = new List<string>();
        foreach (var property in item.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length != 0) continue;
            if (Ignored.Any(word => property.Name.Contains(word, StringComparison.OrdinalIgnoreCase))) continue;
            if (!IsScalar(property.PropertyType)) continue;
            parts.Add($"{property.Name}={property.GetValue(item)}");
        }

        return string.Join(",", parts);
    }

    private static bool IsScalar(Type type) =>
        type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal)
        || type == typeof(DateTime) || type == typeof(DateOnly) || type == typeof(TimeOnly)
        || type == typeof(Guid) || type == typeof(decimal?);
}
