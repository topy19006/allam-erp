using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// حدود خانات الأعمار: ١ يوم · ٣٠ يوم بالظبط · ٣١ يوم · ٩٠ · ٩١.
/// الحدود هي اللي بتغلط عادةً (شرط مقلوب أو `&lt;` بدل `&lt;=`)، مش المنتصف — و٣٠ بالظبط
/// هو اللي بيكشف الشرط المقلوب. الخانة الغلط معناها فلوس في كشف المورد في مكان مش مكانها.
/// </summary>
public sealed class PartyAgingBoundaryTests
{
    private static readonly DateOnly Today = new(2026, 6, 30);

    private static AgingBuckets BucketFor(int overdueDays) =>
        PartyAging.Bucket(new[] { ((DateOnly?)Today.AddDays(-overdueDays), 2000m) }, Today);

    [Theory]
    [InlineData(0, 2000)]    // مستحق النهاردة: لسه مش متأخر
    [InlineData(1, 2000)]    // أول يوم تأخير
    [InlineData(30, 2000)]   // حد الخانة الأولى بالظبط
    [InlineData(31, 0)]      // أول يوم في التانية
    public void The_first_bucket_ends_at_thirty_days_inclusive(int overdueDays, decimal expected)
    {
        BucketFor(overdueDays).Days1To30.Should().Be(expected,
            $"{overdueDays} يوم تأخير لازم تقع في الخانة الصح — الحدود هي اللي بتغلط");
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(30, 0)]
    [InlineData(31, 2000)]
    [InlineData(60, 2000)]
    [InlineData(61, 0)]
    [InlineData(90, 0)]
    [InlineData(91, 0)]
    public void Every_boundary_puts_the_amount_in_exactly_one_bucket(int overdueDays, decimal expectedInSecond)
    {
        var buckets = BucketFor(overdueDays);
        buckets.Days31To60.Should().Be(expectedInSecond);
        // المجموع لازم يفضل ٢٠٠٠ مهما كان اليوم — مفيش مبلغ بيضيع بين الخانات.
        buckets.Total.Should().Be(2000m, "المبلغ لازم يقع في خانة واحدة بالظبط");
    }

    [Fact]
    public void An_invoice_that_is_not_due_yet_is_current_not_overdue()
    {
        var buckets = PartyAging.Bucket(new[] { ((DateOnly?)Today.AddDays(5), 750m) }, Today);
        buckets.Current.Should().Be(750m);
        buckets.Days1To30.Should().Be(0m);
    }

    [Fact]
    public void A_document_without_a_due_date_is_current()
    {
        var buckets = PartyAging.Bucket(new[] { ((DateOnly?)null, 300m) }, Today);
        buckets.Current.Should().Be(300m);
        buckets.Total.Should().Be(300m);
    }

    [Fact]
    public void A_settled_document_does_not_land_in_any_bucket()
    {
        var buckets = PartyAging.Bucket(new[] { ((DateOnly?)Today.AddDays(-10), 0m) }, Today);
        buckets.Total.Should().Be(0m, "فاتورة اتسددت مالها رصيد، فمالهاش خانة");
    }
}
