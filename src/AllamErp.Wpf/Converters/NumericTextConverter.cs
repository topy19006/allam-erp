using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AllamErp.Wpf.Converters;

/// <summary>
/// الجداول اللي بتبني أعمدتها وقت التشغيل (تقارير/DataView) مش ممكن يتحط عليها NumericCell،
/// فبنقرأ نص الخلية نفسه: رقم → LTR ومحاذاة شمال، نص → RTL ومحاذاة يمين.
/// </summary>
public sealed class NumericTextConverter : IValueConverter
{
    /// <summary>true = بيرجّع TextAlignment، false = بيرجّع FlowDirection.</summary>
    public bool ForAlignment { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var numeric = IsNumeric(value as string);

        if (ForAlignment) return numeric ? TextAlignment.Left : TextAlignment.Right;
        return numeric ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    /// <summary>أرقام ممكن تيجي بفواصل آلاف أو علامة ٪ أو مسافات.</summary>
    public static bool IsNumeric(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        var trimmed = text.Trim().TrimEnd('%', '٪').Replace(" ", string.Empty);
        if (trimmed.Length == 0) return false;

        return decimal.TryParse(trimmed, NumberStyles.Number | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out _)
            || decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.CurrentCulture, out _);
    }
}
