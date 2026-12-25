using System.Globalization;

namespace AllamErp.Wpf.Formatting;

/// <summary>
/// بند ١٤٣: شكل واحد لكل المبالغ في الشاشات اللي بتستعملها —
/// فاصل آلاف، منزلتين عشريتين، والسالب بين قوسين (واللون بيتحدد في XAML).
/// التقريب لمنزلتين بيحصل قبل فحص الإشارة، فالقيمة السالبة الصغيرة اللي
/// بتتقرب لصفر (زي -0.001) بتتعرض «0.00» مش «(0.00)» ولا «-0.00».
/// </summary>
public static class MoneyFormat
{
    private static decimal Rounded(decimal value)
    {
        var rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        return rounded == 0m ? 0m : rounded;
    }

    public static string Amount(decimal value)
    {
        var rounded = Rounded(value);
        return rounded < 0m
            ? "(" + Math.Abs(rounded).ToString("N2", CultureInfo.InvariantCulture) + ")"
            : rounded.ToString("N2", CultureInfo.InvariantCulture);
    }

    public static string OrDash(decimal value) => Rounded(value) == 0m ? "—" : Amount(value);

    public static bool IsNegative(decimal value) => Rounded(value) < 0m;
}
