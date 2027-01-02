using System.Globalization;
using AllamErp.Domain.Common;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// بند ١٣٤: المبلغ بالحروف بالعربي للجنيه المصري — بيتعرض تحت خانة المبلغ في الشاشة
/// زي ما هو مطبوع في السند.
/// </summary>
/// <remarks>
/// قواعد القراءة المطبَّقة (زي ما بتتكتب في السندات والشيكات):
/// العدد المركّب ١-٩٩٩ = مئات + عطف، واسم المعدود (ألف/مليون/…) بيتبع آخر عنصر في التركيب:
/// ١ → المفرد (ألف)، ٢ → المثنى (ألفان)، ٣-١٠ → الجمع (آلاف)، ١١-٩٩ → المفرد المنصوب (ألفاً)،
/// ١٠٠ → مئة ألف، ٢٠٠ → مئتا ألف، ١٠٢ → مئة وألفان، ١٠٣ → مئة وثلاثة آلاف.
/// ولما الاسم المعدود ييجي بعده اسم تانٍ (جنيه/قرش) بيرجع للصيغة الإضافية: ألفا جنيه، مئتا ألف جنيه.
/// </remarks>
public static class Tafqeet
{
    private static readonly string[] Ones = { "", "واحد", "اثنان", "ثلاثة", "أربعة", "خمسة", "ستة", "سبعة", "ثمانية", "تسعة" };
    private static readonly string[] Teens = { "عشرة", "أحد عشر", "اثنا عشر", "ثلاثة عشر", "أربعة عشر", "خمسة عشر", "ستة عشر", "سبعة عشر", "ثمانية عشر", "تسعة عشر" };
    private static readonly string[] Tens = { "", "عشرة", "عشرون", "ثلاثون", "أربعون", "خمسون", "ستون", "سبعون", "ثمانون", "تسعون" };
    private static readonly string[] Hundreds = { "", "مئة", "مئتان", "ثلاثمئة", "أربعمئة", "خمسمئة", "ستمئة", "سبعمئة", "ثمانمئة", "تسعمئة" };
    private static readonly string[] HundredsConstruct = { "", "مئة", "مئتا", "ثلاثمئة", "أربعمئة", "خمسمئة", "ستمئة", "سبعمئة", "ثمانمئة", "تسعمئة" };

    /// <summary>المقاييس من الأكبر للأصغر: القاسم، المفرد، المثنى، الجمع، المنصوب، والمثنى الإضافي.</summary>
    private static readonly (long Div, string One, string Two, string Few, string Many, string TwoConstruct)[] Measures =
    {
        (1_000_000_000_000_000_000L, "كوينتليون", "كوينتليونان", "كوينتليونات", "كوينتليوناً", "كوينتليونا"),
        (1_000_000_000_000_000L, "كوادريليون", "كوادريليونان", "كوادريليونات", "كوادريليوناً", "كوادريليونا"),
        (1_000_000_000_000L, "تريليون", "تريليونان", "تريليونات", "تريليوناً", "تريليونا"),
        (1_000_000_000L, "مليار", "ملياران", "مليارات", "ملياراً", "مليارا"),
        (1_000_000L, "مليون", "مليونان", "ملايين", "مليوناً", "مليونا"),
        (1_000L, "ألف", "ألفان", "آلاف", "ألفاً", "ألفا"),
    };

    /// <summary>أكبر مبلغ يدعمه التفقيط — أكبر من أي رقم حقيقي في النظام بمراحل.</summary>
    public const decimal MaxSupportedAmount = 999_999_999_999_999_999m;

    /// <summary>موضع اسم المعدود: آخر الكلام، ولا يتبعه اسم تانٍ فيتحوّل للصيغة الإضافية.</summary>
    private enum Position { Standalone, BeforeNoun }

    /// <summary>«فقط ألف ومئتان وخمسة وثلاثون جنيهاً مصرياً وخمسة وسبعون قرشاً لا غير».</summary>
    public static string Amount(decimal value)
    {
        if (value < 0m) return Typographic("فقط سالب " + AmountBody(Math.Abs(value)) + " لا غير");
        return Typographic("فقط " + AmountBody(value) + " لا غير");
    }

    /// <summary>
    /// التنوين المطبوعي: «جنيهاً» (ألف بعدها تنوين) بتتكتب في السندات «جنيهًا» (التنوين قبل الألف).
    /// محمد بيبص على الحروف قبل الأرقام، والفرق باين على الورق.
    /// </summary>
    private static string Typographic(string text) => text.Replace("\u0627\u064B", "\u064B\u0627");

    private static string AmountBody(decimal value)
    {
        var rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        if (rounded > MaxSupportedAmount)
            throw new DomainException("المبلغ أكبر من الحد اللي التفقيط بيدعمه (999 تريليون جنيه)");

        var pounds = (long)decimal.Floor(rounded);
        var piastres = (int)Math.Round((rounded - pounds) * 100m, 0, MidpointRounding.AwayFromZero);
        if (piastres == 100) { pounds++; piastres = 0; }

        // مبلغ أقل من جنيه: القروش لوحدها. «صفر جنيه وخمسة قروش» بتتقري كأنها خطأ
        // حسابي على الورق — الرقم اللي على السطر بيقول ٠٫٠٥ والكلام بيقول صفر.
        if (pounds == 0 && piastres > 0) return Typographic(WithUnit(piastres, false));

        var parts = new List<string>(2) { WithUnit(pounds, true) };
        if (piastres > 0) parts.Add(WithUnit(piastres, false));
        return Typographic(string.Join(" و", parts));
    }

    /// <summary>
    /// الرقم + وحدة النقد بالوزن الصح: مفرد/مثنى/جمع حسب آخر رقم،
    /// وألف/مليون/مئة بترجع للصيغة الإضافية (ألفا/مليونا/مئتا) قبل اسم النقد.
    /// </summary>
    private static string WithUnit(long value, bool pounds)
    {
        if (pounds)
        {
            if (value == 0) return "صفر جنيه";
            if (value == 1) return "جنيه واحد";
            if (value == 2) return "جنيهان";
        }
        else
        {
            if (value == 1) return "قرش واحد";
            if (value == 2) return "قرشان";
        }

        var lastTwo = (int)(value % 100);
        var number = Render(value, Position.BeforeNoun);
        if (pounds)
            return number + " " + (lastTwo is >= 3 and <= 10 ? "جنيهات" : lastTwo is >= 11 ? "جنيهاً" : "جنيه");
        return number + " " + (lastTwo is >= 3 and <= 10 ? "قروش" : lastTwo is >= 11 ? "قرشاً" : "قرش");
    }

    /// <summary>قراءة رقم صحيح بالعربي مع المقاييس (ألف/مليون/مليار/تريليون/كوادريليون).</summary>
    public static string Number(long value)
    {
        if (value == long.MinValue)
            throw new DomainException("الرقم أصغر من الحد اللي التفقيط بيدعمه");
        if (value < 0) return "سالب " + Render(-value, Position.Standalone);
        return Render(value, Position.Standalone);
    }

    /// <summary>أكبر رقم يدعمه <see cref="Number"/>.</summary>
    public const long MaxSupportedNumber = long.MaxValue;

    private static string Render(long value, Position position)
    {
        if (value == 0) return "صفر";

        var parts = new List<string>(5);
        var rest = value;
        var pending = new List<(int Count, int Index)>(5);
        for (var i = 0; i < Measures.Length; i++)
        {
            var count = (int)(rest / Measures[i].Div);
            rest %= Measures[i].Div;
            if (count > 0) pending.Add((count, i));
        }

        for (var i = 0; i < pending.Count; i++)
        {
            var (count, index) = pending[i];
            var isLast = i == pending.Count - 1 && rest == 0;
            parts.Add(Counted(count, isLast ? position : Position.Standalone, Measures[index]));
        }

        if (rest > 0)
            parts.Add(position == Position.BeforeNoun && rest == 200 ? "مئتا" : Plain((int)rest));

        return string.Join(" و", parts);
    }

    /// <summary>عدد ١-٩٩٩ مع اسم المعدود بصيغته الصح.</summary>
    private static string Counted(int n, Position position,
        (long Div, string One, string Two, string Few, string Many, string TwoConstruct) measure)
    {
        var hundreds = n / 100;
        var rest = n % 100;

        if (hundreds == 0) return Unit(n, position, measure);
        if (rest == 0) return HundredsConstruct[hundreds] + " " + measure.One;
        return Hundreds[hundreds] + " و" + Unit(rest, position, measure);
    }

    private static string Unit(int n, Position position,
        (long Div, string One, string Two, string Few, string Many, string TwoConstruct) measure)
    {
        if (n == 1) return measure.One;
        if (n == 2) return position == Position.BeforeNoun ? measure.TwoConstruct : measure.Two;
        if (n <= 10) return (n == 10 ? "عشرة" : Ones[n]) + " " + measure.Few;
        return Below100(n) + " " + (position == Position.BeforeNoun ? measure.One : measure.Many);
    }

    /// <summary>مئات + عشرات/آحاد بدون اسم معدود (١-٩٩٩).</summary>
    private static string Plain(int n)
    {
        var hundreds = n / 100;
        var rest = n % 100;
        if (hundreds == 0) return Below100(rest);
        if (rest == 0) return Hundreds[hundreds];
        return Hundreds[hundreds] + " و" + Below100(rest);
    }

    private static string Below100(int n)
    {
        if (n < 10) return Ones[n];
        if (n < 20) return Teens[n - 10];
        var ones = n % 10;
        return ones == 0 ? Tens[n / 10] : Ones[ones] + " و" + Tens[n / 10];
    }
}
