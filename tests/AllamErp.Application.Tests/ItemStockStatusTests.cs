using AllamErp.Application.Services;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// حالة الصنف: تعريف واحد بتقرأ منه كل الشاشات. الرصيد صفر مش «متاح»، والحد الأدنى
/// صفر حالة تالتة («مفيش حد أدنى محدد»)، والاسم واحد في كل شاشة.
/// </summary>
public sealed class ItemStockStatusTests
{
    [Theory]
    [InlineData(0, 0, "نافد")]
    [InlineData(0, 10, "نافد")]
    [InlineData(-3, 10, "نافد")]
    [InlineData(5, 0, "مفيش حد أدنى محدد")]
    [InlineData(3, 5, "منخفض")]
    [InlineData(5, 5, "منخفض")]
    [InlineData(6, 5, "متاح")]
    [InlineData(20, 5, "متاح")]
    public void One_rule_answers_for_every_screen(decimal qty, decimal minQty, string expected)
    {
        ItemStockStatus.Label(qty, minQty).Should().Be(expected);
    }

    [Fact]
    public void Zero_stock_is_never_available_and_a_missing_minimum_is_its_own_state()
    {
        ItemStockStatus.Of(0m, 0m).Should().Be(ItemStockState.OutOfStock);
        ItemStockStatus.Label(0m, 0m).Should().NotBe(ItemStockStatus.AvailableLabel);
        ItemStockStatus.Of(10m, 0m).Should().Be(ItemStockState.NoMinimum);

        ItemStockStatus.NeedsAttention(ItemStockState.OutOfStock).Should().BeTrue();
        ItemStockStatus.NeedsAttention(ItemStockState.Low).Should().BeTrue();
        // «مفيش حد أدنى» مش نقص في الرصيد — اللي ناقص هو الحد نفسه.
        ItemStockStatus.NeedsAttention(ItemStockState.NoMinimum).Should().BeFalse();
        ItemStockStatus.NeedsAttention(ItemStockState.Available).Should().BeFalse();
    }

    [Fact]
    public void The_same_four_labels_are_the_only_ones_shown_anywhere()
    {
        ItemStockStatus.AllLabels.Should().OnlyHaveUniqueItems().And.HaveCount(4);
        ItemStockStatus.AllLabels.Should().Contain(new[]
        {
            ItemStockStatus.AvailableLabel, ItemStockStatus.LowLabel,
            ItemStockStatus.OutOfStockLabel, ItemStockStatus.NoMinimumLabel
        });
    }
}
