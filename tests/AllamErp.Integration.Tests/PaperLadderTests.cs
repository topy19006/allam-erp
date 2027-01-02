using System.Globalization;
using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// «السلّم بيقفل» — لكل مستند بيطبع مجاميع: الأرقام المطبوعة نفسها (نصوص) بتتجمع وتتقارن،
/// مش بنقارن بمستند تاني ومش بنعيد حساب الموديل. مستندان يقدروا يطابقوا في القيم وترتيب
/// سطورهم يبقى غلط — الجمع من الورق هو اللي بيمسك ده.
/// </summary>
public sealed class PaperLadderTests
{
    private static decimal Number(string printed) =>
        decimal.Parse(printed, NumberStyles.Number, CultureInfo.InvariantCulture);

    private static decimal Value(IReadOnlyList<(string Label, string Value, bool Bold)> rows, string label) =>
        Number(rows.Single(r => r.Label.StartsWith(label, StringComparison.Ordinal)).Value);

    private static decimal Value(IReadOnlyList<(string Label, string Value)> rows, string label) =>
        Number(rows.Single(r => r.Label.StartsWith(label, StringComparison.Ordinal)).Value);

    private static PaperCompany Company => new("علام تكستايل", "ALLAM", "512345678900003", "12345",
        "طنطا", new[] { "0403331234" }, null, Array.Empty<PaperBankAccount>());

    private static CreditNotePaperModel CreditNote(decimal invoiceTotal) => new(
        Company, "CN-2026-0007", new DateOnly(2026, 12, 30), "شركة النور للملابس", "C1139",
        "INV-2026-0842", new DateOnly(2026, 12, 24), invoiceTotal, 1_140.00m, "مرتجع مقاسات",
        Array.Empty<CreditNoteLinePaper>(), 1_000.00m, 140.00m, 14m, 1_140.00m,
        Tafqeet.Amount(1_140.00m), Array.Empty<PaperSignature>(), "ملاحظة");

    [Fact]
    public void سلّم_الإشعار_الدائن_بيقفل_من_الأرقام_المطبوعة()
    {
        var rows = CreditNoteTotals.Rows(CreditNote(6_737.40m));

        (Value(rows, "الصافي") + Value(rows, "ضريبة")).Should().Be(Value(rows, "إجمالي الإشعار"),
            "الصافي + الضريبة = إجمالي الإشعار");
        (Value(rows, "الفاتورة الأصلية") - 1_140.00m).Should().Be(Value(rows, "بعد الإشعار"),
            "الفاتورة الأصلية ناقص الإشعار = بعد الإشعار");
    }

    [Fact]
    public void سلّم_أمر_الشراء_بيقفل_من_الأرقام_المطبوعة()
    {
        var model = new PurchaseOrderPaperModel(
            Company, "PO-3010", new DateOnly(2026, 12, 30), new DateOnly(2027, 1, 6),
            "مؤسسة الشرق للخيوط", "12345", "512345678900003", "المحلة", "0403331234",
            new PaperTable(Array.Empty<PaperColumn>(), Array.Empty<string[]>()),
            72_350.00m, 10_852.50m, 83_202.50m,
            "ملاحظة", Array.Empty<PaperSignature>(), "توقيع المورد");

        var rows = PurchaseTotals.Rows(model);

        (Value(rows, "قبل الضريبة") + Value(rows, "الضريبة")).Should().Be(Value(rows, "الإجمالي"),
            "قبل الضريبة + الضريبة = الإجمالي");
    }
}

/// <summary>
/// «٥٪» في نص عربي بتترسم «٪٥»، وعلى ورق بيتسلّم للمخزن «٪٥» بتتقري «٢٥».
/// الرقم بيتعزل مع علامته قبل الرسم.
/// </summary>
public sealed class PercentTextTests
{
    [Theory]
    [InlineData("زيادة 5٪ للهالك", "\u20665٪\u2069")]
    [InlineData("ضريبة 15٪ على الصافي", "\u206615٪\u2069")]
    [InlineData("زيادة ٥٪ للهالك", "\u2066٥٪\u2069")]
    public void النسبة_بتتعزل_مع_علامتها(string input, string expectedRun)
    {
        AllamPaperV2.IsolatePercent(input).Should().Contain(expectedRun);
    }

    [Fact]
    public void نص_من_غير_نسبة_مايتغيّرش()
    {
        AllamPaperV2.IsolatePercent("قماش قطن 180").Should().Be("قماش قطن 180");
        AllamPaperV2.IsolatePercent("").Should().Be("");
    }
}

/// <summary>
/// عمود «الصافي قبل الضريبة» في جدول البنود لازم يساوي الصافي المطبوع في السلّم بالقرش —
/// وإلا العميل بيجمع العمود ويلاقي رقم غير اللي تحته، ويقول الحساب غلط.
/// </summary>
public sealed class InvoiceLineColumnTests
{
    private static decimal Printed(string text) =>
        decimal.Parse(text, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void مجموع_عمود_الصافي_يساوي_الصافي_في_السلّم(bool withDiscount)
    {
        var model = PaperSamples.Invoice(withDiscount);
        var columnTotal = model.Lines.Sum(l => l.Net ?? l.Total);

        columnTotal.Should().Be(model.Subtotal, "مجموع صافي السطور = الصافي المطبوع");
        model.Lines.Sum(l => (l.Net ?? l.Total) + l.Vat).Should().Be(model.Total,
            "صافي + ضريبة = الإجمالي المطبوع");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void كل_سطر_بيفسّر_نفسه_الكمية_في_السعر_ناقص_الخصم_يساوي_الصافي(bool withDiscount)
    {
        foreach (var line in PaperSamples.Invoice(withDiscount).Lines)
        {
            var printed = PaperDocuments.LineDiscount(line);
            (line.Qty * line.UnitPrice - printed).Should().Be(line.Net,
                $"السطر «{line.Description}»: الكمية × السعر − الخصم = الصافي");
        }
    }

    [Fact]
    public void مجموع_عمود_الخصم_يساوي_سطور_الخصم_في_السلّم()
    {
        var model = PaperSamples.Invoice(withDiscount: true);
        var column = model.Lines.Sum(PaperDocuments.LineDiscount);

        var rows = PaperDocuments.TotalsRows(model);
        // السطر مش موجود لو مفيش خصم من نوعه — يعني صفر.
        decimal Row(string label) => rows.Where(r => r.Label == label).Select(r => decimal.Parse(
                r.Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture))
            .DefaultIfEmpty(0m).First();

        (Row("خصم الأصناف") + Row("خصم الفاتورة")).Should().Be(column,
            "مجموع عمود الخصم = خصم الأصناف + خصم الفاتورة، بالقرش");
    }

    [Fact]
    public void كل_سطر_فيه_صافي_وضريبة_وإجمالي_مطابق()
    {
        foreach (var line in PaperSamples.Invoice(withDiscount: true).Lines)
        {
            line.Net.Should().NotBeNull("الورق بيعرض صافي السطر، لازم يبقى معروف");
            (line.Net!.Value + line.Vat).Should().Be(line.Total);
        }
    }
}

/// <summary>
/// أساس «قبل الخصم / بعد الخصم» بيتعرف من الأرقام — فلازم يتأكد إن الأرقام متسقة الأول.
/// مستند غير متسق كان بيطلع «صافي قبل الخصم» مخترع (فاتورة صافيها ١٠٠٠ طلعت ٨٥٠)،
/// وده رقم على مستند ضريبي محدش حسبه. دلوقتي بيرفض يطبع.
/// </summary>
public sealed class PaperMoneyBasisTests
{
    [Theory]
    // غير متسق: ١٠٠٠ + ١٥٠ ≠ ٩٠٠ (بخصم ومن غير خصم)
    [InlineData(1000, 150, 0, 900, 0)]
    [InlineData(1000, 150, 0, 900, 100)]
    // غير متسق بفرق كبير مع إضافة
    [InlineData(500, 75, 200, 900, 0)]
    public void مستند_أرقامه_مش_مطابقة_بيرفض_الطباعة(int subtotal, int vat, int addition, int total, int discount) =>
        FluentActions.Invoking(() => PaperMoney.Breakdown(subtotal, vat, addition, total, discount, 15m))
            .Should().Throw<AllamErp.Domain.Common.DomainException>()
            .WithMessage("*مش مطابقة*");

    [Theory]
    // صافي = إجمالي بالصدفة (ضريبة صفر)
    [InlineData(1000, 0, 0, 1000, 0)]
    // خصم صفر ومتسق
    [InlineData(1000, 150, 0, 1150, 0)]
    // متسق بخصم على قاعدة البيانات
    [InlineData(1000, 150, 0, 1150, 115)]
    public void المستند_المتسق_بيتصنّف_صح(int subtotal, int vat, int addition, int total, int discount)
    {
        var b = PaperMoney.Breakdown(subtotal, vat, addition, total, discount, 15m);

        b.PreTotal.Should().BeGreaterThanOrEqualTo(total, "الإجمالي قبل الخصم مابيقلّش عن الإجمالي");
        (b.PreTotal - discount).Should().Be(total, "والسلّم لازم يقفل على الإجمالي");
        b.PreNet.Should().BeGreaterThanOrEqualTo(subtotal, "الصافي قبل الخصم مابيقلّش عن الصافي المخزّن");
    }
}
