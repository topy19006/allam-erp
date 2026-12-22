using System.Globalization;

namespace AllamErp.Wpf.Formatting;

/// <summary>
/// بند ١٤٣: شكل واحد لكل المبالغ في الشاشات اللي بتستعملها —
/// فاصل آلاف، منزلتين عشريتين، والسالب بين قوسين (واللون بيتحدد في XAML).
/// </summary>
public static class MoneyFormat
{
    public static string Amount(decimal value) =>
        value < 0m
            ? "(" + Math.Abs(value).ToString("N2", CultureInfo.InvariantCulture) + ")"
            : value.ToString("N2", CultureInfo.InvariantCulture);

    public static string OrDash(decimal value) => value == 0m ? "—" : Amount(value);

    public static bool IsNegative(decimal value) => value < 0m;
}
