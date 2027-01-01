using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// فلتر الرصيد في شاشة الأصناف: الخانة الفاضية = مفيش فلتر.
/// العيب اللي الاختبار ده بيقفله: `TryNumber("")` بيرجّع `true` بقيمة ٠، فالخانتين
/// الفاضيتين كانوا بيحطّوا فلتر «الرصيد ≤ ٠» — يعني كل صنف رصيده موجب كان بيتشال
/// من الشاشة، والعداد فوق يقول صفر والفلتر في الواجهة شكله فاضي.
/// </summary>
public sealed class InventoryFilterTextTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_quantity_box_means_no_filter(string? text) =>
        InventoryViewModel.ParseQtyFilter(text).Should().BeNull();

    [Fact]
    public void Zero_typed_on_purpose_is_still_a_filter() =>
        InventoryViewModel.ParseQtyFilter("0").Should().Be(0m);

    [Fact]
    public void Arabic_digits_are_read_as_numbers() =>
        InventoryViewModel.ParseQtyFilter("١٢٥٠").Should().Be(1250m);

    [Fact]
    public void Latin_digits_with_separators_are_read_as_numbers() =>
        InventoryViewModel.ParseQtyFilter("1,250.50").Should().Be(1250.50m);
}
