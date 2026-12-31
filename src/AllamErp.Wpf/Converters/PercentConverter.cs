using System.Globalization;
using System.Windows.Data;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.Converters;

/// <summary>
/// نسبة مئوية جاهزة للعرض من رقم: علامة السالب قبل الأرقام وعلامة النسبة بعدهم،
/// ملفوفة في تضمين LTR. الـConverterParameter هي صيغة الرقم (افتراضي «0.##»).
///
/// السبب: `StringFormat={}{0:0}%` في XAML بيحط علامة النسبة جوه نص عربي من غير عزل،
/// وفي RTL بتظهر قبل الرقم («%100») وعلامة السالب بعده («%67.9-»).
/// </summary>
public sealed class PercentConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        decimal number;
        switch (value)
        {
            case null:
                return string.Empty;
            case decimal d:
                number = d;
                break;
            case double db:
                number = (decimal)db;
                break;
            case float f:
                number = (decimal)f;
                break;
            case int i:
                number = i;
                break;
            case long l:
                number = l;
                break;
            case string text when decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed):
                number = parsed;
                break;
            default:
                return string.Empty;
        }

        var format = parameter as string;
        return ArFormat.Percent(number, string.IsNullOrWhiteSpace(format) ? "0.##" : format);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
