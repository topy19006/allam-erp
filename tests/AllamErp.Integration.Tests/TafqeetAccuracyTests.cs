using AllamErp.Domain.Common;
using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// دقة التفقيط (المبلغ بالحروف) — اللي بيتطبع على الفواتير والسندات وكشوف المرتبات.
/// المرجع هنا مكتوب من قواعد العربية لوحده (مش من كود التفقيط): العدد المركّب ١-٩٩٩ = مئات + عطف،
/// واسم المعدود بيتبع آخر عنصر في التركيب، وبيتحوّل للصيغة الإضافية قبل اسم النقد.
/// </summary>
public sealed class TafqeetAccuracyTests
{
    [Theory]
    [InlineData(0, "صفر")]
    [InlineData(1, "واحد")]
    [InlineData(2, "اثنان")]
    [InlineData(11, "أحد عشر")]
    [InlineData(21, "واحد وعشرون")]
    [InlineData(100, "مئة")]
    [InlineData(200, "مئتان")]
    [InlineData(201, "مئتان وواحد")]
    [InlineData(1000, "ألف")]
    [InlineData(1001, "ألف وواحد")]
    [InlineData(2000, "ألفان")]
    [InlineData(3000, "ثلاثة آلاف")]
    [InlineData(11000, "أحد عشر ألفاً")]
    [InlineData(11052, "أحد عشر ألفاً واثنان وخمسون")]
    [InlineData(100000, "مئة ألف")]
    [InlineData(100001, "مئة ألف وواحد")]
    [InlineData(101000, "مئة وألف")]
    [InlineData(102000, "مئة وألفان")]
    [InlineData(103000, "مئة وثلاثة آلاف")]
    [InlineData(121000, "مئة وواحد وعشرون ألفاً")]
    [InlineData(200000, "مئتا ألف")]
    [InlineData(201000, "مئتان وألف")]
    [InlineData(300000, "ثلاثمئة ألف")]
    [InlineData(1000000, "مليون")]
    [InlineData(2000000, "مليونان")]
    [InlineData(3000000, "ثلاثة ملايين")]
    [InlineData(11000000, "أحد عشر مليوناً")]
    [InlineData(200000000, "مئتا مليون")]
    [InlineData(1000000000, "مليار")]
    [InlineData(1000000000000, "تريليون")]
    public void Number_is_read_correctly(long value, string expected) =>
        Tafqeet.Number(value).Should().Be(expected);

    [Theory]
    [InlineData("0", "فقط صفر جنيه لا غير")]
    [InlineData("1", "فقط جنيه واحد لا غير")]
    [InlineData("2", "فقط جنيهان لا غير")]
    [InlineData("0.05", "فقط خمسة قروش لا غير")]
    [InlineData("0.99", "فقط تسعة وتسعون قرشاً لا غير")]
    [InlineData("1.99", "فقط جنيه واحد وتسعة وتسعون قرشاً لا غير")]
    [InlineData("200", "فقط مئتا جنيه لا غير")]
    [InlineData("1234.57", "فقط ألف ومئتان وأربعة وثلاثون جنيهاً وسبعة وخمسون قرشاً لا غير")]
    [InlineData("2000", "فقط ألفا جنيه لا غير")]
    [InlineData("11000", "فقط أحد عشر ألف جنيه لا غير")]
    [InlineData("102000", "فقط مئة وألفا جنيه لا غير")]
    [InlineData("200000", "فقط مئتا ألف جنيه لا غير")]
    [InlineData("2000000", "فقط مليونا جنيه لا غير")]
    [InlineData("-15.5", "فقط سالب خمسة عشر جنيهاً وخمسون قرشاً لا غير")]
    public void Amount_is_read_correctly(string value, string expected) =>
        Tafqeet.Amount(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)).Should().Be(expected);

    /// <summary>كل الأرقام ٠-٢٠٠٠ مقابل المرجع — مش عيّنة.</summary>
    [Fact]
    public void Numbers_0_to_2000_match_the_reference()
    {
        var wrong = new List<string>();
        for (var i = 0; i <= 2000; i++)
        {
            var expected = Reference.Number(i);
            var actual = Tafqeet.Number(i);
            if (actual != expected) wrong.Add($"{i}: «{actual}» بدل «{expected}»");
        }

        wrong.Should().BeEmpty();
    }

    /// <summary>أرقام كبيرة: ٠ عمليات بتفشل، والنتيجة مطابقة للمرجع.</summary>
    [Theory]
    [InlineData(999999)]
    [InlineData(1000001)]
    [InlineData(123456789)]
    [InlineData(999999999999L)]
    [InlineData(999999999999999999L)]
    [InlineData(long.MaxValue)]
    public void Large_numbers_are_read_without_failing(long value) =>
        Tafqeet.Number(value).Should().Be(Reference.Number(value));

    [Fact]
    public void Large_amounts_are_read_without_failing()
    {
        Tafqeet.Amount(999_999_999_999_999_999m).Should()
            .StartWith("فقط تسعمئة وتسعة وتسعون كوادريليوناً");
        Tafqeet.Amount(123456789.5m).Should().Contain("جنيهاً");
    }

    /// <summary>حدود التفقيط: بره المدى بيرمي خطأ مفهوم، مش OverflowException أو IndexOutOfRange.</summary>
    [Fact]
    public void Amount_above_the_supported_ceiling_throws_a_domain_error() =>
        FluentActions.Invoking(() => Tafqeet.Amount(decimal.MaxValue))
            .Should().Throw<DomainException>();

    [Fact]
    public void Number_below_the_supported_floor_throws_a_domain_error() =>
        FluentActions.Invoking(() => Tafqeet.Number(long.MinValue))
            .Should().Throw<DomainException>();

    /// <summary>المرجع: قراءة عربية مستقلة، مكتوبة بالقواعد مش بالكود اللي بنختبره.</summary>
    private static class Reference
    {
        private static readonly string[] Ones = { "", "واحد", "اثنان", "ثلاثة", "أربعة", "خمسة", "ستة", "سبعة", "ثمانية", "تسعة" };
        private static readonly string[] Teens = { "عشرة", "أحد عشر", "اثنا عشر", "ثلاثة عشر", "أربعة عشر", "خمسة عشر", "ستة عشر", "سبعة عشر", "ثمانية عشر", "تسعة عشر" };
        private static readonly string[] Tens = { "", "عشرة", "عشرون", "ثلاثون", "أربعون", "خمسون", "ستون", "سبعون", "ثمانون", "تسعون" };
        private static readonly string[] Hundreds = { "", "مئة", "مئتان", "ثلاثمئة", "أربعمئة", "خمسمئة", "ستمئة", "سبعمئة", "ثمانمئة", "تسعمئة" };

        private static readonly (long Div, string One, string Two, string Few, string Many)[] Measures =
        {
            (1_000_000_000_000_000_000L, "كوينتليون", "كوينتليونان", "كوينتليونات", "كوينتليوناً"),
            (1_000_000_000_000_000L, "كوادريليون", "كوادريليونان", "كوادريليونات", "كوادريليوناً"),
            (1_000_000_000_000L, "تريليون", "تريليونان", "تريليونات", "تريليوناً"),
            (1_000_000_000L, "مليار", "ملياران", "مليارات", "ملياراً"),
            (1_000_000L, "مليون", "مليونان", "ملايين", "مليوناً"),
            (1_000L, "ألف", "ألفان", "آلاف", "ألفاً"),
        };

        public static string Number(long value)
        {
            if (value == 0) return "صفر";
            var parts = new List<string>();
            var rest = value;
            var found = new List<(int Count, int Index)>();
            for (var i = 0; i < Measures.Length; i++)
            {
                var count = (int)(rest / Measures[i].Div);
                rest %= Measures[i].Div;
                if (count > 0) found.Add((count, i));
            }

            for (var i = 0; i < found.Count; i++)
            {
                var (count, index) = found[i];
                var last = i == found.Count - 1 && rest == 0;
                parts.Add(Counted(count, Measures[index], last));
            }

            if (rest > 0) parts.Add(Plain((int)rest));
            return string.Join(" و", parts);
        }

        private static string Counted(int n, (long Div, string One, string Two, string Few, string Many) m, bool last)
        {
            var hundreds = n / 100;
            var rest = n % 100;
            if (hundreds == 0) return Unit(n, m, last);
            if (rest == 0) return (hundreds == 2 ? "مئتا" : Hundreds[hundreds]) + " " + m.One;
            return Hundreds[hundreds] + " و" + Unit(rest, m, last);
        }

        private static string Unit(int n, (long Div, string One, string Two, string Few, string Many) m, bool last)
        {
            if (n == 1) return m.One;
            if (n == 2) return m.Two;
            if (n <= 10) return (n == 10 ? "عشرة" : Ones[n]) + " " + m.Few;
            return Below100(n) + " " + m.Many;
        }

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
}
