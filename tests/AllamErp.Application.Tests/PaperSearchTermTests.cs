using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// بحث مركز الطباعة: اللي بيكتب المبلغ زي ما هو معروض على الورق («1,234.57») أو بالأرقام
/// العربية («١٬٢٣٤٫٥٧») لازم يوصل لنفس السجل. قبل كده البحث كان بيقول «مفيش سجل» والمستند موجود.
/// </summary>
public sealed class PaperSearchTermTests
{
    [Theory]
    [InlineData("1,234.57", "1234.57")]
    [InlineData("١٬٢٣٤٫٥٧", "1234.57")]
    [InlineData("١٢٣٤", "1234")]
    [InlineData("1234", "1234")]
    [InlineData("1 234", "1234")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Number_search_term_matches_the_stored_amount(string? typed, string expected) =>
        ArabicInput.NormalizeNumberSearch(typed).Should().Be(expected);

    /// <summary>المبلغ المخزّن بيتطبع في البحث بصيغة decimal.ToString()، فلازم النص المطبَّع يطابقها.</summary>
    [Fact]
    public void Normalized_term_matches_the_decimal_text_used_by_the_query()
    {
        const decimal amount = 1234.57m;
        var typed = amount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture); // «1,234.57»
        typed.Should().Be("1,234.57");
        ArabicInput.NormalizeNumberSearch(typed).Should().Be(amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>الرقم العربي في رقم المستند كمان بيوصل: «١٢٣٤» تلاقي فاتورة «1234».</summary>
    [Fact]
    public void Arabic_digits_find_the_document_number() =>
        ArabicInput.Normalize("١٢٣٤").Should().Be("1234");
}
