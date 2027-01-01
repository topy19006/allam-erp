using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// مراجعة ٢٧ ديسمبر — قرارين من محمد:
/// (١) الخصم اللي بيصفّر الفاتورة بيتحذّر منه المستخدم ويتأكد، ومش بيتمنع.
/// (٢) فترة التقرير المقلوبة بتتقلب لوحدها بتنيه صغير، والفاضية بترجع الشهر الحالي.
/// </summary>
public sealed class ReviewDiscountAndPeriodTests
{
    // ===== (١) تحذير الخصم اللي بيصفّر الفاتورة =====

    [Fact]
    public void D1_خصم_مية_في_المية_بيطلع_تحذير_واضح()
    {
        var message = InvoiceDiscountWarning.Describe(DiscountKind.Percent, 100m, 5000m);

        message.Should().Be("الخصم 100٪ هيخلّي قيمة الفاتورة صفر. متأكد؟");
    }

    [Fact]
    public void D2_خصم_أقل_من_مية_في_المية_مفيش_تحذير()
    {
        InvoiceDiscountWarning.Describe(DiscountKind.Percent, 99m, 5000m).Should().BeNull();
        InvoiceDiscountWarning.Describe(DiscountKind.Percent, 0m, 5000m).Should().BeNull();
        InvoiceDiscountWarning.Describe(DiscountKind.None, 0m, 5000m).Should().BeNull();
    }

    [Fact]
    public void D3_خصم_بمبلغ_مساوي_لإجمالي_البنود_بيطلع_تحذير()
    {
        var message = InvoiceDiscountWarning.Describe(DiscountKind.Amount, 5000m, 5000m);

        message.Should().NotBeNull();
        message.Should().Contain("قيمة الفاتورة صفر");
    }

    [Fact]
    public void D4_خصم_بمبلغ_أقل_من_إجمالي_البنود_مفيش_تحذير()
    {
        InvoiceDiscountWarning.Describe(DiscountKind.Amount, 4999.99m, 5000m).Should().BeNull();
        InvoiceDiscountWarning.Describe(DiscountKind.Amount, 0m, 5000m).Should().BeNull();
    }

    [Fact]
    public void D5_فاتورة_من_غير_بنود_مفيش_تحذير_من_الخصم()
    {
        InvoiceDiscountWarning.Describe(DiscountKind.Percent, 100m, 0m).Should().BeNull();
    }

    // ===== (٢) تطبيع فترة التقرير =====

    private static readonly DateOnly Today = new(2026, 12, 27);

    [Fact]
    public void P1_فترة_مقلوبة_بتتقلب_لوحدها_مع_تنبيه()
    {
        var range = ReportPeriod.Normalize(new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 1), Today);

        range.From.Should().Be(new DateOnly(2026, 12, 1));
        range.To.Should().Be(new DateOnly(2026, 12, 20));
        range.WasReversed.Should().BeTrue();
        range.Notice.Should().Contain("التواريخ اتقلبت");
    }

    [Fact]
    public void P2_فترة_سليمة_مابتتغيرش_ومفيش_تنبيه()
    {
        var range = ReportPeriod.Normalize(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 27), Today);

        range.From.Should().Be(new DateOnly(2026, 12, 1));
        range.To.Should().Be(new DateOnly(2026, 12, 27));
        range.WasReversed.Should().BeFalse();
        range.Notice.Should().BeNull();
    }

    [Fact]
    public void P3_فترة_فاضية_بترجع_الشهر_الحالي()
    {
        var range = ReportPeriod.Normalize(null, null, Today);

        range.From.Should().Be(new DateOnly(2026, 12, 1), "البداية بترجع أول الشهر الحالي");
        range.To.Should().Be(Today);
        range.WasEmpty.Should().BeTrue();
        range.Notice.Should().BeNull("الفترة الفاضية مش خطأ — مفيش داعي لتنبيه");
    }

    [Fact]
    public void P4_تاريخ_بداية_فاضي_لوحده_بياخد_أول_الشهر()
    {
        var range = ReportPeriod.Normalize(null, new DateOnly(2026, 12, 15), Today);

        range.From.Should().Be(new DateOnly(2026, 12, 1));
        range.To.Should().Be(new DateOnly(2026, 12, 15));
        range.WasEmpty.Should().BeTrue();
    }

    [Fact]
    public void P5_تاريخ_نهاية_فاضي_لوحده_بياخد_النهارده()
    {
        var range = ReportPeriod.Normalize(new DateOnly(2026, 12, 5), null, Today);

        range.From.Should().Be(new DateOnly(2026, 12, 5));
        range.To.Should().Be(Today);
    }
}
