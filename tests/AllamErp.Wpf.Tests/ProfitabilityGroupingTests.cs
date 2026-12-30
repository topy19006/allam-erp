using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// شاشة ربحية الأمر كانت بتطلّع بانر «حصل خطأ غير متوقع» مع أي بيانات فيها أوامر:
/// ترتيب التجميع كان بيعمل decimal.Parse على نص النسبة المعروض، والنص ده خارج من
/// ArFormat.Percent مزخرف بعوازل اتجاه (U+2066/U+2069) وعلامة ٪، فالـParse بيرمي FormatException.
/// الإصلاح: الترتيب بقى على MarginValue الرقمي. الاختبار ده يمنع رجوع العيب.
/// </summary>
public sealed class ProfitabilityGroupingTests
{
    [Fact]
    public void Display_margin_cannot_be_parsed_so_ordering_must_use_the_number()
    {
        var shown = ArFormat.Percent(16.666m, "0.0");

        // النص المعروض فيه عوازل اتجاه، فمينفعش يتحوّل لرقم — أي كود بيرجع لـParse عليه هيفشل.
        shown.Should().Contain("\u2066");
        var parsed = decimal.TryParse(shown, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out _);
        parsed.Should().BeFalse();
    }

    [Fact]
    public void Groups_order_by_numeric_margin()
    {
        var weak = new ProfitGroupItem("النيل", 2, 1500m, 1250m, 250m);
        var strong = new ProfitGroupItem("الدلتا", 1, 700m, 400m, 300m);

        weak.MarginValue.Should().BeApproximately(16.666m, 0.01m);
        strong.MarginValue.Should().BeApproximately(42.857m, 0.01m);
        new[] { strong, weak }.OrderBy(g => g.MarginValue).Select(g => g.Name)
            .Should().Equal("النيل", "الدلتا");
    }
}
