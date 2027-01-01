using System.Globalization;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Data;

namespace AllamErp.Wpf.Converters;

/// <summary>
/// نص العنصر في الكومبو: بيحترم DisplayMemberPath لو موجود، وإلا بياخد Label/Name/Title/Number،
/// وإلا ToString. القيمة ممكن تكون الـComboBox نفسه (الصندوق المقفول) أو الـComboBoxItem (سطر في القايمة).
/// </summary>
public sealed class ItemLabelConverter : IValueConverter, IMultiValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var path = string.Empty;
        var item = value;

        switch (value)
        {
            case ComboBox combo:
                path = combo.DisplayMemberPath;
                item = combo.SelectedItem;
                break;
            case ComboBoxItem container:
                if (ItemsControl.ItemsControlFromItemContainer(container) is ComboBox owner)
                {
                    path = owner.DisplayMemberPath;
                }
                item = container.Content;
                break;
        }

        return Resolve(item, path);
    }

    public object Convert(object?[] values, Type targetType, object? parameter, CultureInfo culture) =>
        Resolve(values.Length > 0 ? values[0] : null, values.Length > 1 ? values[1] as string : null);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    public object[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    internal static string Resolve(object? item, string? path)
    {
        if (item is null) return string.Empty;
        if (item is string text) return text;

        // عناصر الـComboBox اللي متعرّفة inline بتكون ComboBoxItem، والـToString بتاعها
        // بيرجّع اسم النوع (System.Windows.Controls.ComboBoxItem) بدل النص اللي على الشاشة.
        if (item is ComboBoxItem comboItem) return Resolve(comboItem.Content, path);
        if (item is ContentControl { Content: not null } content) return Resolve(content.Content, path);

        foreach (var name in Candidates(path))
        {
            var property = item.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property is null || property.PropertyType != typeof(string)) continue;
            if (property.GetValue(item) is string resolved && !string.IsNullOrWhiteSpace(resolved)) return resolved;
        }

        return item.ToString() ?? string.Empty;
    }

    private static IEnumerable<string> Candidates(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) yield return path;
        yield return "Label";
        yield return "Name";
        yield return "Title";
        yield return "Number";
        yield return "Text";
    }
}
