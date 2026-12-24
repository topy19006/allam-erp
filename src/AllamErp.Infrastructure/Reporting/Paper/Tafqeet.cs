using System.Globalization;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// بند ١٣٤: المبلغ بالحروف بالعربي للجنيه المصري — بيتعرض تحت خانة المبلغ في الشاشة
/// زي ما هو مطبوع في السند.
/// </summary>
public static class Tafqeet
{
    private static readonly string[] Ones = { "", "واحد", "اثنان", "ثلاثة", "أربعة", "خمسة", "ستة", "سبعة", "ثمانية", "تسعة" };
    private static readonly string[] Teens = { "عشرة", "أحد عشر", "اثنا عشر", "ثلاثة عشر", "أربعة عشر", "خمسة عشر", "ستة عشر", "سبعة عشر", "ثمانية عشر", "تسعة عشر" };
    private static readonly string[] Tens = { "", "عشرة", "عشرون", "ثلاثون", "أربعون", "خمسون", "ستون", "سبعون", "ثمانون", "تسعون" };
    private static readonly string[] Hundreds = { "", "مئة", "مئتان", "ثلاثمئة", "أربعمئة", "خمسمئة", "ستمئة", "سبعمئة", "ثمانمئة", "تسعمئة" };

    /// <summary>«فقط ألف ومئتان وخمسة وثلاثون جنيهاً مصرياً وخمسة وسبعون قرشاً لا غير».</summary>
    public static string Amount(decimal value)
    {
        if (value < 0m) return "سالب " + Amount(Math.Abs(value));

        var rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        var pounds = (long)Math.Floor(rounded);
        var piastres = (int)Math.Round((rounded - pounds) * 100m, 0, MidpointRounding.AwayFromZero);
        if (piastres == 100) { pounds++; piastres = 0; }

        var text = "فقط " + WithUnit(pounds, true);
        if (piastres > 0) text += " و" + WithUnit(piastres, false);
        return text + " لا غير";
    }

    /// <summary>
    /// الرقم + وحدة النقد بالوزن الصح: مفرد/مثنى/جمع حسب آخر رقم،
    /// وألف/مليون/مئة بترجع للصيغة الإضافية (ألفا/مليونا/مئتا) لما تكون هي آخر كلمة.
    /// </summary>
    private static string WithUnit(long value, bool pounds)
    {
        var lastTwo = (int)(value % 100);
        var number = Number(value);
        if (lastTwo == 0) number = Construct(number);

        if (pounds)
        {
            if (value == 1) return "جنيه واحد";
            if (value == 2) return "جنيهان";
            if (value == 0) return "صفر جنيه";
            return number + " " + (lastTwo is >= 3 and <= 10 ? "جنيهات" : lastTwo is >= 11 ? "جنيهاً" : "جنيه");
        }

        if (value == 1) return "قرش واحد";
        if (value == 2) return "قرشان";
        return number + " " + (lastTwo is >= 3 and <= 10 ? "قروش" : lastTwo is >= 11 ? "قرشاً" : "قرش");
    }

    /// <summary>الصيغة الإضافية للمقاييس: مئتان → مئتا، ألفان → ألفا، أحد عشر ألفاً → أحد عشر ألف.</summary>
    private static string Construct(string number)
    {
        var map = new (string From, string To)[]
        {
            ("مئتان", "مئتا"), ("ألفان", "ألفا"), ("مليونان", "مليونا"), ("ملياران", "مليارا"),
            ("ألفاً", "ألف"), ("مليوناً", "مليون"), ("ملياراً", "مليار")
        };

        foreach (var (from, to) in map)
        {
            if (number.EndsWith(from, StringComparison.Ordinal))
                return number[..^from.Length] + to;
        }

        return number;
    }

    /// <summary>قراءة رقم صحيح بالعربي مع المقاييس (ألف/مليون/مليار).</summary>
    public static string Number(long value)
    {
        if (value == 0) return "صفر";

        var parts = new List<string>();
        var billions = value / 1_000_000_000L;
        var millions = value % 1_000_000_000L / 1_000_000L;
        var thousands = value % 1_000_000L / 1000L;
        var rest = value % 1000L;

        if (billions > 0) parts.Add(Group(billions, "مليار", "ملياران", "مليارات", "ملياراً"));
        if (millions > 0) parts.Add(Group(millions, "مليون", "مليونان", "ملايين", "مليوناً"));
        if (thousands > 0) parts.Add(Group(thousands, "ألف", "ألفان", "آلاف", "ألفاً"));
        if (rest > 0) parts.Add(Under1000(rest));

        return string.Join(" و", parts);
    }

    private static string Group(long n, string one, string two, string few, string many)
    {
        if (n == 1) return one;
        if (n == 2) return two;
        if (n <= 10) return Under1000(n) + " " + few;
        return Under1000(n) + " " + many;
    }

    private static string Under1000(long n)
    {
        var parts = new List<string>();
        var hundreds = n / 100;
        var rest = n % 100;

        if (hundreds > 0) parts.Add(Hundreds[hundreds]);
        if (rest > 0)
        {
            if (rest < 10) parts.Add(Ones[rest]);
            else if (rest < 20) parts.Add(Teens[rest - 10]);
            else
            {
                var ones = rest % 10;
                var tens = rest / 10;
                parts.Add(ones == 0 ? Tens[tens] : Ones[ones] + " و" + Tens[tens]);
            }
        }

        return string.Join(" و", parts);
    }
}
