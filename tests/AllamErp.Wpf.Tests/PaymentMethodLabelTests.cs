using System.Globalization;
using AllamErp.Shared;
using AllamErp.Wpf.Converters;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

public sealed class PaymentMethodLabelTests
{
    [Theory]
    [InlineData("cash", "كاش")]
    [InlineData("instapay", "إنستاباي")]
    [InlineData("visa", "فيزا")]
    [InlineData("bank", "تحويل بنكي")]
    [InlineData("transfer", "تحويل بنكي")]
    [InlineData("cheque", "شيك")]
    [InlineData("wallet", "محفظة إلكترونية")]
    public void Payment_method_keys_have_one_arabic_display_label(string key, string expected)
    {
        PaymentMethodLabels.ToArabic(key).Should().Be(expected);
    }

    [Theory]
    [InlineData("كاش", "cash")]
    [InlineData("إنستاباي", "instapay")]
    [InlineData("فيزا", "visa")]
    [InlineData("تحويل بنكي", "bank")]
    public void Arabic_labels_convert_back_to_english_storage_keys(string label, string expectedKey)
    {
        PaymentMethodLabels.ToKey(label).Should().Be(expectedKey);
    }

    [Fact]
    public void Converter_changes_only_the_display_value_and_preserves_unknown_keys()
    {
        var storedKey = "instapay";
        var label = new PaymentMethodToArabicConverter().Convert(
            storedKey, typeof(string), null, CultureInfo.InvariantCulture);

        label.Should().Be("إنستاباي");
        storedKey.Should().Be("instapay");
        PaymentMethodLabels.ToArabic("future_method").Should().Be("future_method");
    }
}
