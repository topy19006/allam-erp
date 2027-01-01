using System.Collections.Generic;
using System.Linq;
using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// سلّم المجاميع المطبوع على الفاتورة A4 لازم **يقفل بالعين**: كل سطر ينزل من اللي فوقه.
///
/// الحالة اللي كشفت العيب: فاتورة صافي ٨٬٧٠٠٬٠٠٠ وضريبة ١٥٪ وخصم ٥٬٠٠٠٫٠١ وإجمالي
/// ٩٬٩٩٩٬٩٩٩٫٩٩. القالب القديم كان بيطبع «الصافي بعد الخصم» و«ضريبة على الصافي بعد الخصم»
/// وبعدها الإجمالي — من غير سطر الخصم، فمجموع أول رقمين ١٠٬٠٠٥٬٠٠٠ ومش بيوصل للإجمالي.
/// </summary>
public sealed class InvoicePrintTotalsTests
{
    private const decimal Subtotal = 8_700_000.00m;
    private const decimal Vat = 1_305_000.00m;
    private const decimal Discount = 5_000.01m;
    private const decimal Total = 9_999_999.99m;

    [Fact]
    public void The_printed_ladder_closes_from_the_top_row_to_the_total()
    {
        var rows = PaperDocuments.TotalsLadder(Subtotal, Vat, Discount, Total, paid: 0m, credited: 0m, vatRate: 15m);

        rows.Select(r => r.Label).Should().ContainInOrder(
            "المجموع قبل الضريبة", "ض.ق.م 15٪", "الإجمالي قبل الخصم", "الخصم شامل الضريبة", "الإجمالي بعد الخصم");

        var subtotal = Amount(rows, "المجموع قبل الضريبة");
        var vat = Amount(rows, "ض.ق.م 15٪");
        var beforeDiscount = Amount(rows, "الإجمالي قبل الخصم");
        var discount = Amount(rows, "الخصم شامل الضريبة");
        var total = Amount(rows, "الإجمالي بعد الخصم");

        subtotal.Should().Be(Subtotal);
        vat.Should().Be(Vat);
        beforeDiscount.Should().Be(subtotal + vat, "الإجمالي قبل الخصم = الصافي + الضريبة");
        (beforeDiscount - discount).Should().Be(total, "الإجمالي = الإجمالي قبل الخصم − الخصم");
        total.Should().Be(Total);
    }

    [Fact]
    public void The_net_and_vat_rows_are_not_labelled_after_discount()
    {
        var rows = PaperDocuments.TotalsLadder(Subtotal, Vat, Discount, Total, 0m, 0m, 15m);

        // القيم دي **قبل** الخصم — الخصم بيتخصم من (الصافي + الضريبة) في السطر اللي بعده.
        rows.First(r => r.Label == "المجموع قبل الضريبة").Amount.Should().Be(Subtotal);
        rows.Should().NotContain(r => r.Label.Contains("الصافي بعد الخصم"));
        rows.Should().NotContain(r => r.Label.Contains("على الصافي بعد الخصم"));
    }

    [Fact]
    public void Without_a_discount_the_ladder_is_three_rows_and_still_closes()
    {
        var rows = PaperDocuments.TotalsLadder(1_000m, 150m, 0m, 1_150m, 400m, 0m, 15m);

        rows.Select(r => r.Label).Should().NotContain("الإجمالي قبل الخصم");
        rows.Select(r => r.Label).Should().NotContain("الخصم شامل الضريبة");
        Amount(rows, "المجموع قبل الضريبة").Should().Be(1_000m);
        Amount(rows, "ض.ق.م 15٪").Should().Be(150m);
        Amount(rows, "الإجمالي").Should().Be(1_150m);
        Amount(rows, "المتبقي").Should().Be(750m);
    }

    private static decimal Amount(
        IReadOnlyList<(string Label, decimal Amount, bool Bold)> rows, string label) =>
        rows.First(r => r.Label == label).Amount;
}
