using System.Collections;
using System.Reflection;

namespace AllamErp.Shared;

/// <summary>بصمة حالة الشاشة: كل قيمة قابلة للتحرير، بدون الحقول اللي بتتغير لوحدها.</summary>
/// <remarks>
/// مكانها هنا مش في مشروع Wpf عشان تبقى قابلة للاختبار على أي منصة. الاختبار اللي بيحميها
/// (شاشة بتنادي <see cref="Signature"/> من جوه خاصية عامة) لازم يشتغل فعلًا، مش يتخطّى.
/// </remarks>
public static class UnsavedWork
{
    // الحقول دي بتتغير نتيجة الحفظ أو التحميل أو الوقت — مش تعديل من المستخدم.
    //
    // ⚠️ "UnsavedChanges" جوه القائمة دي مش اختيار جمالي: `Signature` بيلف على كل الخصائص
    // العامة، ومنها `HasUnsavedChanges` اللي بتنادي `Signature` نفسها. من غير السطر ده،
    // أي قراءة لـ`HasUnsavedChanges` بعد `MarkClean` بتعمل عود لا نهائي → StackOverflow →
    // العملية كلها بتموت (0xC0000409). حصل فعلًا في شاشة «مرتجع مشتريات».
    private static readonly string[] Ignored =
    [
        "Message", "Status", "Error", "Saving", "Loading", "Busy", "Progress", "Completed", "Label",
        "UnsavedChanges", "SaveCommandName"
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
                // السطور والأصناف: العدد + قيم كل عنصر — إضافة سطر أو تغيير مبلغ لازم يبان.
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
