using System.Globalization;
using System.Windows.Data;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.Converters;

/// <summary>
/// رقم → نص عرض بشكل واحد في كل البرنامج: فاصلة آلاف، نقطة عشرية، والسالب بين قوسين.
///
/// ليه مش <c>StringFormat={}{0:N2}</c> في XAML؟ لأن <c>StringFormat</c> بيتنسّق بثقافة
/// الـbinding (الـ<c>Language</c> بتاعة العنصر) مش بثقافة البرنامج — يعني رقم في XAML ممكن
/// يطلع بشكل مختلف عن نفس الرقم في الـViewModel، وأي حد يغيّر الـLanguage بعد كده بيقلب
/// الشكل في ٢٠ مكان من غير ما يعرف. الـconverter ده بيثبّت الشكل في مكان واحد.
///
/// الاستخدام:
///   &lt;TextBlock Text="{Binding Total, Converter={StaticResource MoneyText}}" /&gt;
///   &lt;TextBlock Text="{Binding Grams, Converter={StaticResource MoneyText0}}" /&gt;   (N0)
/// </summary>
public sealed class NumberTextConverter : IValueConverter
{
    /// <summary>نمط التنسيق القياسي — «N2» افتراضي، «N0» للكميات والعدادات.</summary>
    public string Format { get; set; } = "N2";

    /// <summary>السالب بين قوسين زي MoneyFormat. اقفلها لو الحقل بياخد سالب في محرّر.</summary>
    public bool ParenthesesForNegative { get; set; } = true;

    /// <summary>لاحقة بتتلزق بعد الرقم — زي «×» في نسبة التكبير.</summary>
    public string Suffix { get; set; } = string.Empty;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        // مش صفر: القيمة الغايبة بتتعرض «—» زي باقي البرنامج. تحويلها لـ0.00 بيخلي
        // «مش معروف» يبان «صفر» — وده أسوأ من إن الخانة تفضل فاضية.
        if (value is null) return MoneyFormat.Placeholder;

        if (value is not decimal and not int and not long and not short and not byte
            and not double and not float)
        {
            return value.ToString() ?? string.Empty;
        }

        var number = System.Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        var pattern = string.IsNullOrWhiteSpace(Format) ? "N2" : Format;
        var decimals = AnimatedNumber.DecimalsOf(pattern);

        var rounded = Math.Round(number, decimals, MidpointRounding.AwayFromZero);
        if (rounded == 0m) rounded = 0m;

        var text = ParenthesesForNegative && rounded < 0m
            ? "(" + Math.Abs(rounded).ToString(pattern, CultureInfo.InvariantCulture) + ")"
            : rounded.ToString(pattern, CultureInfo.InvariantCulture);

        return text + Suffix;
    }

    /// <summary>
    /// رجوع الرقم من النص — للأعمدة القابلة للتعديل. بيقبل «1,234.50» و«(1,234.50)»
    /// والفاصل العربي، وأي حاجة مش رقم بيرجّع DoNothing بدل ما يكتب صفر.
    /// </summary>
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = (value as string ?? string.Empty).Trim();
        if (text.Length == 0) return Binding.DoNothing;

        if (Suffix.Length > 0 && text.EndsWith(Suffix, StringComparison.Ordinal))
        {
            text = text[..^Suffix.Length].Trim();
        }

        var negative = text.Length > 1 && text[0] == '(' && text[^1] == ')';
        if (negative) text = text[1..^1];

        text = text.Replace(",", string.Empty)
                   .Replace("\u00A0", string.Empty)
                   .Replace("\u066C", string.Empty)
                   .Replace("\u066B", ".")
                   .Trim();

        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            return Binding.DoNothing;
        }

        return negative ? -parsed : parsed;
    }
}
