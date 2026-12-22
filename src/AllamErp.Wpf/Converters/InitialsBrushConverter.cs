using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace AllamErp.Wpf.Converters;

/// <summary>
/// اسم الطرف → لون دايرة الأحرف الأولى. الألوان من توكنز أقسام البرنامج
/// (SectionAccent0..10) فبتفضل مقروءة في اللايت والدارك، والاختيار ثابت لنفس الاسم.
/// </summary>
public sealed class InitialsBrushConverter : IValueConverter
{
    private static readonly string[] Keys = Enumerable.Range(0, 11).Select(i => $"SectionAccent{i}Brush").ToArray();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value?.ToString() ?? string.Empty;
        var hash = 0;
        foreach (var ch in text) hash = unchecked(hash * 31 + ch);
        var index = Math.Abs(hash) % Keys.Length;

        var brush = global::System.Windows.Application.Current?.TryFindResource(Keys[index]) as Brush
                    ?? global::System.Windows.Application.Current?.TryFindResource("PrimaryBrush") as Brush;
        return brush ?? Brushes.SeaGreen;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>عكس قيمة منطقية — للتعطيل وقت الشغل (زر النسخة الاحتياطية).</summary>
public sealed class NotBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not bool flag || !flag;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not bool flag || !flag;
}
