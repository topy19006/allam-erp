using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AllamErp.Wpf.Converters;

/// <summary>
/// بيصغّر خط الرقم الكبير على قد طول الرقم (بند ٤٣): ٣٨ للرقم القصير، ٢٤ للمتوسط، ١٩ للطويل —
/// والمقاسات كلها من توكنز الخط (FontKpi / FontXl / CardNumberSize) مش من الدماغ.
/// </summary>
public sealed class FitFontSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value?.ToString() ?? string.Empty;
        var length = text.Trim().Length;
        if (length <= 4) return Size("FontKpi", 38d);
        return length <= 6 ? Size("FontXl", 24d) : Size("CardNumberSize", 19d);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static double Size(string key, double fallback) =>
        System.Windows.Application.Current?.TryFindResource(key) is double size ? size : fallback;
}
