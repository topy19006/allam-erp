using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// شروط الدفع المرحلي: التقسيم بالتقريب مرة واحدة لكل مرحلة، والمرحلة الأخيرة تاخد الباقي،
/// ونوع الفاتورة (ضريبية/عادية) اللي بيحدد هل تتبعت للفاتورة الإلكترونية ولا لأ.
/// </summary>
public sealed class PaymentStagesTests
{
    [Fact]
    public void Thirty_forty_thirty_splits_the_total_without_losing_a_piastre()
    {
        var amounts = PaymentStages.Split(1000m, PaymentStages.ThirtyFortyThirty);

        amounts.Should().Equal(300m, 400m, 300m);
        amounts.Sum().Should().Be(1000m);
    }

    [Fact]
    public void Last_stage_takes_the_rounding_difference()
    {
        // ٩٩٩.٩٩ على ٣٣.٣٣ / ٣٣.٣٣ / ٣٣.٣٤: كل مرحلة تتقرّب مرة واحدة، والأخيرة تكمّل للإجمالي.
        var stages = new[]
        {
            new PaymentStage(33.33m, 0),
            new PaymentStage(33.33m, 30),
            new PaymentStage(33.34m, 60)
        };

        var amounts = PaymentStages.Split(999.99m, stages);

        amounts.Sum().Should().Be(999.99m);
        amounts.Should().HaveCount(3);
        amounts[0].Should().Be(333.30m);
        amounts[1].Should().Be(333.30m);
        amounts[2].Should().Be(333.39m);
    }

    [Fact]
    public void Percentages_that_do_not_add_up_to_one_hundred_are_refused()
    {
        var stages = new[] { new PaymentStage(30m, 0), new PaymentStage(40m, 30), new PaymentStage(20m, 60) };

        var problems = PaymentStages.Validate(stages);

        problems.Should().ContainSingle(p => p.Contains("١٠٠"));
        var act = () => PaymentStages.Split(1000m, stages);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Single_stage_and_negative_days_are_refused()
    {
        PaymentStages.Validate(new[] { new PaymentStage(100m, 0) })
            .Should().ContainSingle(p => p.Contains("مرحلتين"));

        PaymentStages.Validate(new[] { new PaymentStage(50m, 30), new PaymentStage(50m, 0) })
            .Should().Contain(p => p.Contains("مستحقة قبل"));
    }

    [Fact]
    public void Due_dates_are_counted_from_the_invoice_date()
    {
        var dates = PaymentStages.DueDates(new DateOnly(2026, 12, 25), PaymentStages.ThirtyFortyThirty);

        dates.Should().Equal(new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 24), new DateOnly(2027, 2, 23));
    }


    [Fact]
    public void Three_invoice_kinds_have_their_own_titles()
    {
        InvoiceKinds.TitleAr(InvoiceKinds.Tax).Should().Be("فاتورة ضريبية");
        InvoiceKinds.TitleAr(InvoiceKinds.Normal).Should().Be("فاتورة عادية");
        InvoiceKinds.TitleAr(InvoiceKinds.Exempt).Should().Be("فاتورة ضريبية معفاة");

        InvoiceKinds.TitleEn(InvoiceKinds.Tax).Should().Be("TAX INVOICE");
        InvoiceKinds.TitleEn(InvoiceKinds.Normal).Should().Be("INVOICE");
        InvoiceKinds.TitleEn(InvoiceKinds.Exempt).Should().Be("EXEMPT TAX INVOICE");
    }

    [Fact]
    public void Invoice_line_description_follows_the_operation_mode_and_department()
    {
        OperationModes.InvoiceLineAr(OperationMode.OwnAccount, Departments.TitleAr(Departments.Sewing))
            .Should().StartWith("بيع");
        OperationModes.InvoiceLineAr(OperationMode.PrintForOthers, Departments.TitleAr(Departments.Silk))
            .Should().StartWith("أجرة طباعة");
        OperationModes.InvoiceLineAr(OperationMode.CmtForOthers, Departments.TitleAr(Departments.Sewing))
            .Should().StartWith("أجرة تصنيع");
    }

    [Fact]
    public void Invoice_with_vat_is_a_tax_invoice_and_goes_to_eta()
    {
        var invoice = new Invoice { VatAmount = 140m, Total = 1140m };

        InvoiceKinds.Of(invoice).Should().Be(InvoiceKinds.Tax);
        InvoiceKinds.EtaEligible(invoice).Should().BeTrue();
        InvoiceKinds.TitleAr(InvoiceKinds.Tax).Should().Be("فاتورة ضريبية");
    }

    [Fact]
    public void Normal_invoice_is_not_sent_to_eta_and_prints_its_own_title()
    {
        var invoice = new Invoice { Kind = InvoiceKinds.Normal, VatAmount = 0m, Total = 1000m };
        var lines = new[] { new InvoiceLine { VatRatePct = 0m, Vat = 0m } };

        InvoiceKinds.Of(invoice, lines).Should().Be(InvoiceKinds.Normal);
        InvoiceKinds.EtaEligible(invoice, lines).Should().BeFalse();
        InvoiceKinds.TitleAr(InvoiceKinds.Normal).Should().Be("فاتورة عادية");
        InvoiceKinds.TitleEn(InvoiceKinds.Normal).Should().Be("INVOICE");
    }

    [Fact]
    public void Exempt_invoice_still_goes_to_eta_with_the_exempt_title()
    {
        var invoice = new Invoice { Kind = InvoiceKinds.Exempt, VatAmount = 0m, Total = 1000m };

        InvoiceKinds.EtaEligible(invoice).Should().BeTrue();
        InvoiceKinds.TitleAr(InvoiceKinds.Exempt).Should().Be("فاتورة ضريبية معفاة");
    }

    [Fact]
    public void Old_invoice_without_a_stored_kind_falls_back_to_its_vat()
    {
        var taxed = new Invoice { Kind = string.Empty, VatAmount = 140m };
        var plain = new Invoice { Kind = string.Empty, VatAmount = 0m };

        InvoiceKinds.Of(taxed).Should().Be(InvoiceKinds.Tax);
        InvoiceKinds.Of(plain).Should().Be(InvoiceKinds.Normal);
    }
}
