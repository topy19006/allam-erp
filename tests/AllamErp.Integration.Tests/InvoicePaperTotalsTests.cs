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
            "ضريبة 14٪ على الصافي بعد الخصم",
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
        caption.Should().Contain("7,022.40", "وده الإجمالي قبل الخصم");
        caption.Should().Contain("285.00", "والخصم شامل الضريبة");
        caption.Should().NotContain("5,910.00", "٥٩١٠ هو صافي بعد الخصم — مكانه في العمود مش في التفصيل");
    }

    [Fact]
    public void من_غير_خصم_مفيش_سطر_تفصيل()
    {
        PaperDocuments.DiscountCaption(Plain()).Should().BeNull();
    }

    [Fact]
    public void إجمالي_قبل_الخصم_يساوي_صافي_قبل_الخصم_زائد_ضريبته_وناقص_الخصم_يساوي_الإجمالي()
    {
        var model = Discounted();
        var vatOnDiscount = decimal.Round(model.DiscountWithVat * model.VatRate / (100m + model.VatRate), 2,
            MidpointRounding.AwayFromZero);
        var preNet = model.Subtotal + (model.DiscountWithVat - vatOnDiscount);
        var preVat = model.Vat + vatOnDiscount;

        (preNet + preVat).Should().Be(model.Subtotal + model.Vat + model.DiscountWithVat,
            "إجمالي ما قبل الخصم = صافي ما قبل الخصم + ضريبته");
        (preNet + preVat - model.DiscountWithVat).Should().Be(model.Total,
            "وناقص الخصم لازم يوصل للإجمالي المطبوع بالظبط");
    }
}
