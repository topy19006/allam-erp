using AllamErp.Wpf.Converters;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// تصنيف نص الخلية: الرقم بيتعرض في فقرة LTR (عبر NumericCellFlow)، وأي نص تاني بيفضل RTL.
///
/// المبلغ السالب في التقارير بيتكتب بين قوسين («(8,352.50)» زي MoneyFormat.Amount)،
/// وdecimal.TryParse مش بيعرف الأقواس — فكانت الخلية بتتصنّف «نص»، ترجع لفقرة عربية،
/// والأقواس تتقلب لجنب الرقم التاني. الاختبار ده بيمنع رجوع العيب.
/// </summary>
public sealed class NumericTextConverterTests
{
    [Theory]
    [InlineData("1,500.00", true)]
    [InlineData("-1,500.00", true)]
    [InlineData("(8,352.50)", true)]
    [InlineData("(1,500.00)", true)]
    [InlineData("98.6%", true)]
    [InlineData("-67.9%", true)]
    [InlineData("(67.9%)", true)]
    [InlineData("+20 101 237 9950", true)]
    [InlineData("01012379950", true)]
    [InlineData("\u202A(8,352.50)\u202C", true)]
    [InlineData("—", false)]
    [InlineData("خصم", false)]
    [InlineData("خصم 10%", false)]
    [InlineData("(خصم)", false)]
    [InlineData("(1,500", false)]
    [InlineData("INV-2026-0015", false)]
    [InlineData("", false)]
    public void Classifies_cell_text_by_whether_it_is_a_number(string text, bool numeric)
    {
        NumericTextConverter.IsNumeric(text).Should().Be(numeric);
    }
}
