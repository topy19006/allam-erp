using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// أرقام حاسبة السلك سكرين — مطابقة للمثال الافتراضي في المشروع القديم:
/// ٥٠٠ قطعة · ٢ لون · ٢ شبلونة · حبر ٣٥٠/كجم · ٨ جم للقطعة · فيلم ٥٠ · حساس ٧٠ ·
/// أجر ٣٫٥ · كهرباء ٠٫٥ · مذيبات ١٥٠ · سعر بيع ٢٢.
/// </summary>
public class SilkScreenCostingTests
{
    private static SilkScreenProfitability Default() => SilkScreenCosting.Calculate(new SilkScreenCostingParams());

    [Fact]
    public void Default_example_matches_the_old_system_screen()
    {
        var r = Default();

        r.InkCostPerPiece.Should().Be(5.60m);        // 8÷1000 × 350 × 2
        r.ScreensPrepCostPerPiece.Should().Be(0.48m); // (50×2 + 70×2) ÷ 500
        r.LaborCostPerPiece.Should().Be(3.50m);
        r.OverheadCostPerPiece.Should().Be(0.80m);    // 0.5 + 150÷500
        r.TotalUnitCost.Should().Be(10.38m);
        r.TotalJobCost.Should().Be(5190.00m);
        r.TotalRevenue.Should().Be(11000.00m);
        r.NetProfit.Should().Be(5810.00m);
        r.ProfitPerPiece.Should().Be(11.62m);
        r.ProfitMarginPercent.Should().Be(52.82m);
        r.BreakEvenPrice.Should().Be(10.38m);
        r.RecommendedPrice20.Should().Be(12.98m); // 10.38 ÷ 0.80
        r.RecommendedPrice30.Should().Be(14.83m); // 10.38 ÷ 0.70
        r.RecommendedPrice40.Should().Be(17.30m); // 10.38 ÷ 0.60
        r.RecommendedPrice50.Should().Be(20.76m); // 10.38 ÷ 0.50
        r.IsLoss.Should().BeFalse();
        r.IsLowMargin.Should().BeFalse();
    }

    [Fact]
    public void Zero_or_negative_quantity_returns_all_zeros()
    {
        var r = SilkScreenCosting.Calculate(new SilkScreenCostingParams(Quantity: 0));

        r.TotalUnitCost.Should().Be(0m);
        r.TotalJobCost.Should().Be(0m);
        r.TotalRevenue.Should().Be(0m);
        r.NetProfit.Should().Be(0m);
        r.IsLoss.Should().BeFalse();
        r.IsLowMargin.Should().BeFalse();
    }

    [Fact]
    public void Selling_below_cost_is_a_loss_and_margin_is_negative()
    {
        var r = SilkScreenCosting.Calculate(new SilkScreenCostingParams(SellingPricePerPiece: 8m));

        r.IsLoss.Should().BeTrue();
        r.NetProfit.Should().BeLessThan(0m);
        r.ProfitMarginPercent.Should().BeLessThan(0m);
        r.IsLowMargin.Should().BeFalse(); // الخسارة مش «هامش ضعيف»
    }

    [Fact]
    public void Margin_under_twenty_percent_is_low_margin()
    {
        // تكلفة القطعة 10.38 · سعر 12 → هامش ≈ 13.5%
        var r = SilkScreenCosting.Calculate(new SilkScreenCostingParams(SellingPricePerPiece: 12m));

        r.IsLoss.Should().BeFalse();
        r.IsLowMargin.Should().BeTrue();
        r.ProfitMarginPercent.Should().Be(13.50m);
    }

    [Fact]
    public void Fixed_screens_cost_is_not_multiplied_by_quantity()
    {
        var small = SilkScreenCosting.Calculate(new SilkScreenCostingParams(Quantity: 100));
        var large = SilkScreenCosting.Calculate(new SilkScreenCostingParams(Quantity: 1000));

        // التجهيز الثابت = 240 في الحالتين، والموزّع بيقل مع الكمية
        small.ScreensPrepCostPerPiece.Should().Be(2.40m);
        large.ScreensPrepCostPerPiece.Should().Be(0.24m);

        // إجمالي الأمر = (حبر + عمالة + إضافية) × الكمية + 240
        small.TotalJobCost.Should().Be(1350.00m); // (5.60 + 3.50 + 2.00) × 100 + 240
        large.TotalJobCost.Should().Be(9990.00m); // (5.60 + 3.50 + 0.65) × 1000 + 240
    }

    [Fact]
    public void Solvents_are_spread_over_the_quantity_only_when_present()
    {
        var withSolvents = SilkScreenCosting.Calculate(new SilkScreenCostingParams(CleaningSolventsCostTotal: 500m, Quantity: 100));
        var without = SilkScreenCosting.Calculate(new SilkScreenCostingParams(CleaningSolventsCostTotal: 0m, Quantity: 100));

        withSolvents.OverheadCostPerPiece.Should().Be(5.50m); // 0.5 + 500÷100
        without.OverheadCostPerPiece.Should().Be(0.50m);
    }

    [Fact]
    public void Colors_and_screens_have_a_floor_of_one()
    {
        var r = SilkScreenCosting.Calculate(new SilkScreenCostingParams(ColorsCount: 0, ScreensCount: 0, Quantity: 100));

        r.InkCostPerPiece.Should().Be(2.80m);   // لون واحد
        r.ScreensPrepCostPerPiece.Should().Be(1.20m); // (50 + 70) ÷ 100
    }

    // ── حسابات الأمر المحفوظ والتحصيل ──

    [Fact]
    public void Printed_quantity_drives_the_due_once_production_starts()
    {
        var f = PrintingJobAccounting.Summarize(500, 200, 10.38m, 22m, 0m);

        f.EffectiveQty.Should().Be(200);
        f.TotalDue.Should().Be(4400.00m);
        f.TotalCost.Should().Be(2076.00m);
        f.GrossProfit.Should().Be(2324.00m);
        f.PaymentStatus.Should().Be(PrintingJobAccounting.Unpaid);
    }

    [Fact]
    public void Before_any_printing_the_required_quantity_is_used()
    {
        var f = PrintingJobAccounting.Summarize(500, 0, 10.38m, 22m, 0m);

        f.EffectiveQty.Should().Be(500);
        f.TotalDue.Should().Be(11000.00m);
    }

    [Fact]
    public void Partial_and_full_payment_set_the_remaining_and_the_status()
    {
        var partial = PrintingJobAccounting.Summarize(500, 0, 10.38m, 22m, 4000m);
        partial.PaymentStatus.Should().Be(PrintingJobAccounting.PartiallyPaid);
        partial.RemainingBalance.Should().Be(7000.00m);
        partial.IsSettled.Should().BeFalse();

        var full = PrintingJobAccounting.Summarize(500, 0, 10.38m, 22m, 11000m);
        full.PaymentStatus.Should().Be(PrintingJobAccounting.FullyPaid);
        full.RemainingBalance.Should().Be(0m);
        full.IsSettled.Should().BeTrue();
    }

    [Fact]
    public void Overpayment_leaves_a_customer_credit_balance()
    {
        var f = PrintingJobAccounting.Summarize(500, 0, 10.38m, 22m, 11500m);

        f.CreditBalance.Should().Be(500.00m);
        f.RemainingBalance.Should().Be(0m);
        f.IsSettled.Should().BeTrue();
        f.PaymentStatus.Should().Contain("زيادة");
    }
}
