using System.Globalization;
using System.Linq;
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

    /// <summary>حروف اتجاه غير مرئية بتيجي من الـformatter ومش جزء من الرقم.</summary>
    private static bool IsDirectionMark(char ch) =>
        ch is '\u200E' or '\u200F' or '\u2066' or '\u2067' or '\u2068' or '\u2069'
        || (ch >= '\u202A' && ch <= '\u202E');

    /// <summary>
    /// أرقام ممكن تيجي بفواصل آلاف أو علامة ٪ أو مسافات، وملفوفة بحروف اتجاه،
    /// أو بين قوسين لما تبقى سالبة («(8,352.50)» زي MoneyFormat).
    /// </summary>
    public static bool IsNumeric(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        // نص الخلية ممكن ييجي ملفوف بحروف اتجاه (U+2066/U+202A…) من الـformatter؛
        // لازم تتشال قبل الفحص وإلا الرقم بيتقرا نص وياخد اتجاه غلط.
        var cleaned = new string(text.Where(ch => !IsDirectionMark(ch)).ToArray());

        var trimmed = cleaned.Trim().Replace(" ", string.Empty).Replace("\u00A0", string.Empty);
        if (trimmed.Length == 0) return false;

        // المبلغ السالب في التقارير بيتكتب بين قوسين زي MoneyFormat.Amount،
        // وdecimal.TryParse مش بيعرفهم — فالخلية كانت بتتصنّف «نص» وترجع لفقرة RTL،
        // والأقواس بتتقلب على الجنب التاني من الرقم. الأقواس جزء من صيغة الرقم مش حواليه.
        if (trimmed.Length > 2 && trimmed[0] == '(' && trimmed[^1] == ')')
        {
            trimmed = trimmed[1..^1];
        }

        // علامة النسبة بتتشال بعد الأقواس كمان، عشان «(67.9%)» تتصنّف رقم زي «67.9%».
        trimmed = trimmed.TrimEnd('%', '٪');
        if (trimmed.Length == 0) return false;

        return decimal.TryParse(trimmed, NumberStyles.Number | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out _)
            || decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.CurrentCulture, out _);
    }
}
