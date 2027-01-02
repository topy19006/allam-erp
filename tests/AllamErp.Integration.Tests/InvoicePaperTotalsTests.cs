using AllamErp.Infrastructure.Reporting;
using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// سلّم مجاميع الفاتورة المطبوعة. مع خصم فاتورة، الأساس هو الصافي **بعد** الخصم
/// (نفس اللي InvoiceCalculator بيحسب عليه الضريبة)، والعمود لازم يتقرا من فوق لتحت:
/// صافي بعد الخصم → ضريبة على الصافي بعد الخصم → الإجمالي بعد الخصم.
///
/// تفصيل «قبل الخصم» لازم يتبني من صافي ما قبل الخصم + ضريبته (٦١٦٠٫٠٠ + ٨٦٢٫٤٠)،
/// مش من الإجمالي بعد الخصم + الخصم. الاتنين بيدّوا ٧٠٢٢٫٤٠ بالظبط، فالاختبار بيقيس
/// **التفصيل المطبوع** نفسه، مش الإجمالي — وإلا كان هيمرّ وهو مش قافل حاجة.
/// </summary>
public sealed class InvoicePaperTotalsTests
{
    private static InvoicePaperModel Discounted() => PaperSamples.Invoice(withDiscount: true);

    private static InvoicePaperModel Plain() => PaperSamples.Invoice();

    [Fact]
    public void العمود_بيقرا_من_فوق_لتحت_صافي_بعد_الخصم_ثم_ضريبة_ثم_إجمالي_بعد_الخصم()
    {
        var labels = PaperDocuments.TotalsRows(Discounted()).Select(r => r.Label).Take(3).ToArray();

        labels.Should().Equal(
            "الصافي بعد الخصم",
            "ضريبة 14٪",
            "الإجمالي بعد الخصم");
    }

    [Fact]
    public void من_غير_خصم_اللافتات_تفضل_زي_ما_هي()
    {
        var labels = PaperDocuments.TotalsRows(Plain()).Select(r => r.Label).Take(3).ToArray();

        labels.Should().Equal("قبل الضريبة", "ضريبة 14٪", "الإجمالي");
    }

    [Fact]
    public void تفصيل_قبل_الخصم_بيطبع_صافي_قبل_الخصم_و_ضريبته()
    {
        var caption = PaperDocuments.DiscountCaption(Discounted());

        caption.Should().NotBeNull();
        caption.Should().Contain("6,160.00", "ده صافي ما قبل الخصم (٥٩١٠ + ٢٥٠)");
        caption.Should().Contain("862.40", "ودي ضريبة ما قبل الخصم (٨٢٧٫٤٠ + ٣٥)");
        caption.Should().NotContain("5,910.00", "٥٩١٠ هو صافي بعد الخصم — مكانه في العمود مش في التفصيل");
    }

    [Fact]
    public void من_غير_خصم_مفيش_سطر_تفصيل()
    {
        PaperDocuments.DiscountCaption(Plain()).Should().BeNull();
        PaperDocuments.DiscountRows(Plain()).Should().BeEmpty();
    }

    /// <summary>
    /// الخصم و«قبل الخصم» صفوف مستقلة: تسمية في صفها ورقمها في نفس الصف. قبل كده كانوا
    /// جملة واحدة طويلة، والعربي بيلفّ الأرقام جواها فتطلع التسمية جنب رقم مش بتاعها.
    /// </summary>
    [Fact]
    public void الخصم_وقبل_الخصم_صفين_منفصلين_برقمين_صحيحين()
    {
        var rows = PaperDocuments.DiscountRows(Discounted());

        rows.Should().HaveCount(2);
        rows[0].Label.Should().Be("الخصم شامل الضريبة");
        rows[0].Value.Should().Be("285.00");
        rows[1].Label.Should().Be("الإجمالي قبل الخصم");
        rows[1].Value.Should().Be("7,022.40");
    }

    [Fact]
    public void السلّم_بيقفل_بالقرش_على_الفاتورة_اللي_فيها_خصم()
    {
        var model = Discounted();
        var breakdown = PaperMoney.Breakdown(model);

        breakdown.PreNet.Should().Be(6_160.00m);
        breakdown.PreVat.Should().Be(862.40m);
        (breakdown.PreTotal - model.DiscountWithVat).Should().Be(model.Total,
            "الإجمالي قبل الخصم ناقص الخصم لازم يساوي الإجمالي المطبوع");
        breakdown.SubtotalIsPreDiscount.Should().BeFalse(
            "الصافي المخزّن بعد خصم الفاتورة (InvoiceCalculator + CK_Invoices_Total)");
    }

    /// <summary>
    /// الفاتورة A4 والإيصال الحراري لنفس الفاتورة: كل رقم في «قبل الخصم / الخصم / بعد الخصم»
    /// لازم يتطابق. العيب اللي اتلقط كان رقمين مختلفين لنفس الحاجة على ورقين بيروحوا لنفس العميل.
    /// </summary>
    [Fact]
    public void الفاتورة_والإيصال_الحراري_بيطابقوا_في_قبل_الخصم_والخصم_وبعد_الخصم()
    {
        var model = Discounted();

        var a4 = PaperMoney.Breakdown(model);
        var thermal = PaperMoney.Breakdown(model.Subtotal, model.Vat, model.AdditionAmount, model.Total,
            model.DiscountWithVat, model.VatRate);

        thermal.PreNet.Should().Be(a4.PreNet);
        thermal.PreVat.Should().Be(a4.PreVat);
        thermal.PreTotal.Should().Be(a4.PreTotal);
        (thermal.PreTotal - model.DiscountWithVat).Should().Be(model.Total);
    }

    /// <summary>
    /// سلّم الإيصال الحراري لازم يقفل بالقرش من فوق لتحت: صافي + إضافات + ضريبة = قبل الخصم،
    /// ناقص الخصم = الإجمالي، والإجمالي = المدفوع + المتبقي. الاختبار بيجمع الأرقام المطبوعة
    /// نفسها (نصوص) — مش بيقارنها بـA4، عشان الاتنين يقدروا «يتطابقوا» وترتيبهم غلط.
    /// </summary>
    [Fact]
    public void سلّم_الإيصال_الحراري_بيقفل_سطر_بسطر()
    {
        var model = PaperSamples.Invoice(withDiscount: true);
        var thermal = new ThermalReceiptPrintModel(
            new CompanyHeader("علام تكستايل", "طنطا", null, null),
            model.Number, model.Date, model.CustomerName,
            Array.Empty<InvoicePrintLine>(),
            Subtotal: model.Subtotal, Discount: model.DiscountWithVat, Total: model.Total,
            Paid: model.Paid, Remaining: model.Total - model.Paid, Terms: null,
            VatAmount: model.Vat, VatRatePct: model.VatRate);

        var rows = SalesDocuments.ThermalTotals(thermal);
        decimal Value(string label) => decimal.Parse(
            rows.Single(r => r.Label.StartsWith(label, StringComparison.Ordinal)).Value,
            System.Globalization.CultureInfo.InvariantCulture);

        var net = Value("المجموع قبل الضريبة");
        var vat = Value("ض.ق.م");
        var before = Value("الإجمالي قبل الخصم");
        var discount = Value("الخصم شامل الضريبة");
        var after = Value("الإجمالي بعد الخصم");
        var paid = Value("المدفوع");
        var remaining = Value("المتبقي");

        (net + vat).Should().Be(before, "صافي + ضريبة = الإجمالي قبل الخصم");
        (before - discount).Should().Be(after, "قبل الخصم − الخصم = الإجمالي المطبوع");
        (paid + remaining).Should().Be(after, "المدفوع + المتبقي = الإجمالي");
    }

    /// <summary>بيانات بأساس «قبل الخصم» (زي عيّنة قديمة): بتتحسب صح برضه، وبتتعرف من الأرقام.</summary>
    [Fact]
    public void بيانات_بأساس_قبل_الخصم_بتتحسب_وتتعرف_من_أرقامها()
    {
        // صافي ٨٬٧٠٠٬٠٠٠ قبل الخصم، ضريبة ١٥٪، خصم ٥٬٠٠٠٫٠١، إجمالي بعد الخصم.
        var breakdown = PaperMoney.Breakdown(8_700_000.00m, 1_305_000.00m, 0m, 9_999_999.99m, 5_000.01m, 15m);

        breakdown.SubtotalIsPreDiscount.Should().BeTrue();
        breakdown.PreNet.Should().Be(8_700_000.00m);
        breakdown.PreVat.Should().Be(1_305_000.00m);
        breakdown.PreTotal.Should().Be(10_005_000.00m);
        (breakdown.PreTotal - 5_000.01m).Should().Be(9_999_999.99m);
    }
}
