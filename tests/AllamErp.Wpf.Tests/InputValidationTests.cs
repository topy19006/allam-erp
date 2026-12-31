using AllamErp.Application.Services;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة دائمة لعيب «النص مش رقم بيتحوّل صفر بصمت» في مسارات الحفظ:
///  ١) قيد اليومية: سطر فيه نص مش رقم كان بيتشال من القيد بصمت والقيد يترحّل ناقص سطر.
///  ٢) الأرصدة الافتتاحية: خلية فيها نص كانت بتبقى صفر والترحيل يعدي لو الطرفين صفر.
///  ٣) عرض السعر: نص في الكمية/السعر كان يوصل للخدمة كصفر وترد برسالة عامة.
/// الاختبارات دي على منطق التحقق نفسه (مش على قاعدة بيانات) عشان تبقى سريعة وحتمية.
/// </summary>
public sealed class InputValidationTests
{
    private static JournalEntryLine JournalLine(string debit = "", string credit = "", bool withAccount = true)
    {
        var accounts = new[] { new JournalAccountOption(1, "١٠١ — الصندوق") };
        var line = new JournalEntryLine(accounts);
        if (withAccount) line.Account = accounts[0];
        line.DebitText = debit;
        line.CreditText = credit;
        return line;
    }

    [Fact]
    public void Journal_line_with_text_that_is_not_a_number_is_rejected_not_silently_dropped()
    {
        var line = JournalLine(debit: "١٢x");

        // قبل الإصلاح كان Debit = 0 و HasValue = false فالسطر يتشال من القيد من غير رسالة.
        line.HasValue.Should().BeFalse();
        line.Validate().Should().Be("المبلغ في المدين مش رقم");
    }

    [Fact]
    public void Journal_line_accepts_arabic_digits_and_plain_numbers()
    {
        JournalLine(debit: "١٢٥٠").Validate().Should().BeNull();
        JournalLine(debit: "1250.50").Validate().Should().BeNull();
        JournalLine(credit: "300").Validate().Should().BeNull();
    }

    [Fact]
    public void Journal_line_rejects_negative_and_double_sided_amounts()
    {
        JournalLine(debit: "-50").Validate().Should().Be("المدين مايكونش بالسالب");
        JournalLine(debit: "100", credit: "100").Validate().Should().Be("السطر فيه مدين ودائن مع بعض — واحد بس");
    }

    [Fact]
    public void Journal_line_with_amount_but_no_account_is_rejected()
    {
        JournalLine(debit: "500", withAccount: false).Validate().Should().Be("اختار الحساب");
    }

    [Fact]
    public void Journal_line_with_nothing_typed_is_allowed_to_be_skipped()
    {
        JournalLine().Validate().Should().BeNull();
    }

    [Fact]
    public void Quote_line_with_text_price_is_rejected_with_the_line_problem()
    {
        var line = new QuoteLineDraft { Description = "تيشيرت", Qty = "10", UnitPrice = "abc" };

        line.Validate().Should().Be("السعر مش رقم");
    }

    [Fact]
    public void Quote_line_rejects_zero_quantity_and_negative_price_and_bad_vat()
    {
        new QuoteLineDraft { Description = "ب", Qty = "0", UnitPrice = "10" }.Validate()
            .Should().Be("الكمية لازم تكون أكبر من صفر");
        new QuoteLineDraft { Description = "ب", Qty = "1", UnitPrice = "-5" }.Validate()
            .Should().Be("السعر مايكونش بالسالب");
        new QuoteLineDraft { Description = "ب", Qty = "1", UnitPrice = "5", VatPct = "150" }.Validate()
            .Should().Be("نسبة الضريبة بين 0 و100");
    }

    [Fact]
    public void Quote_line_accepts_arabic_digits()
    {
        new QuoteLineDraft { Description = "ب", Qty = "١٠", UnitPrice = "٢٥", VatPct = "١٤" }
            .Validate().Should().BeNull();
    }

    [Fact]
    public void Opening_balance_row_rejects_text_instead_of_turning_it_into_zero()
    {
        var row = new OpeningBalanceRowModel { Kind = "customer", Name = "عميل أ", Debit = "12x", Credit = "0" };

        row.Validate().Should().Be("المدين مش رقم");
        row.DebitValue.Should().Be(0m);
    }

    [Fact]
    public void Opening_balance_row_reads_arabic_digits_like_the_rest_of_the_app()
    {
        var row = new OpeningBalanceRowModel { Kind = "customer", Name = "عميل أ", Debit = "١٢٠٠", Credit = "0" };

        row.Validate().Should().BeNull();
        row.DebitValue.Should().Be(1200m);
    }

    [Fact]
    public void Opening_balance_row_requires_a_name_and_a_side()
    {
        new OpeningBalanceRowModel { Kind = "customer", Name = "", Debit = "100" }.Validate()
            .Should().Be("اكتب اسم الحساب أو العميل");
        new OpeningBalanceRowModel { Kind = "customer", Name = "عميل", Debit = "0", Credit = "0" }.Validate()
            .Should().Be("اكتب مبلغ في المدين أو الدائن");
        new OpeningBalanceRowModel { Kind = "customer", Name = "عميل", Debit = "10", Credit = "10" }.Validate()
            .Should().Be("السطر فيه مدين ودائن مع بعض — واحد بس");
    }

    [Fact]
    public void Opening_balance_stock_row_requires_item_warehouse_and_positive_quantity()
    {
        var row = new OpeningBalanceRowModel { Kind = "stock", Qty = "5", UnitCost = "10" };
        row.Validate().Should().Be("اختار الصنف");

        row.ItemId = 1;
        row.Validate().Should().Be("اختار المخزن");

        row.WarehouseId = 2;
        row.Validate().Should().BeNull();

        row.Qty = "abc";
        row.Validate().Should().Be("الكمية مش رقم");

        row.Qty = "0";
        row.Validate().Should().Be("الكمية لازم تكون أكبر من صفر");
    }

    // ===== استلام المشتريات: السطر اللي فيه نص مش رقم كان بيتشال من الاستلام بصمت =====
    private static ReceiptLineItem ReceiptLine(string received = "0", string rejected = "0", string price = "25")
    {
        var line = new ReceiptLineItem(new OpenPurchaseOrderLine(1, "SKU-1", "قماش قطن", 100m, 0m, 25m, 14m));
        line.Received = received;
        line.Rejected = rejected;
        line.Price = price;
        return line;
    }

    [Fact]
    public void Receipt_line_with_text_that_is_not_a_number_is_rejected_not_silently_dropped()
    {
        var line = ReceiptLine("١٢x");

        line.TryValidate(out var error).Should().BeFalse();
        error.Should().Contain("قماش قطن").And.Contain("الكمية المستلمة");
    }

    [Fact]
    public void Receipt_line_with_a_bad_price_is_rejected_because_a_zero_price_poisons_average_cost()
    {
        ReceiptLine(price: "abc").TryValidate(out var error).Should().BeFalse();
        error.Should().Contain("سعر الوحدة");

        ReceiptLine(price: "").TryValidate(out var error2).Should().BeFalse();
        error2.Should().Contain("سعر الوحدة");
    }

    [Fact]
    public void Receipt_line_rejects_negative_quantities_and_accepts_arabic_digits()
    {
        ReceiptLine(received: "-5").TryValidate(out var error).Should().BeFalse();
        error.Should().Contain("الكمية المستلمة");

        ReceiptLine(rejected: "-1").TryValidate(out var error2).Should().BeFalse();
        error2.Should().Contain("المرفوضة");

        ReceiptLine(received: "١٢", price: "٢٥٫٥").TryValidate(out _).Should().BeTrue();
        ReceiptLine(received: "0").TryValidate(out _).Should().BeTrue();
    }

    // ===== الأرقام العربية في المسارات المالية =====
    [Theory]
    [InlineData("150")]
    [InlineData("١٥٠")]
    [InlineData("150.5")]
    [InlineData("١٥٠٫٥")]
    public void Arabic_and_latin_digits_are_both_read_as_the_same_amount(string text)
    {
        AllamErp.Shared.ArabicInput.TryNumber(text, out var value).Should().BeTrue();
        value.Should().BeGreaterThan(0m);
    }

    [Fact]
    public void Letters_are_not_read_as_a_number()
    {
        AllamErp.Shared.ArabicInput.TryNumber("abc", out _).Should().BeFalse();
        AllamErp.Shared.ArabicInput.TryNumber("١٢x", out _).Should().BeFalse();
    }

    // ===== الفواتير: الكمية والسعر والضريبة بالأرقام العربية =====
    [Fact]
    public void Invoice_line_reads_arabic_digits_for_quantity_price_and_vat()
    {
        var line = new InvoiceLineEdit(1, "قماش", 1m, 0m, 14m)
        {
            Qty = "١٢٠",
            UnitPrice = "٢٥٫٥",
            VatPct = "١٤"
        };

        line.TryRead(out var qty, out var price, out var vat).Should().BeTrue();
        qty.Should().Be(120m);
        price.Should().Be(25.5m);
        vat.Should().Be(14m);
    }

    [Fact]
    public void Invoice_line_rejects_letters_and_empty_quantity()
    {
        var line = new InvoiceLineEdit(1, "قماش", 1m, 0m, 14m) { Qty = "abc" };
        line.TryRead(out _, out _, out _).Should().BeFalse();
        line.Error.Should().Contain("الكمية");

        line.Qty = string.Empty;
        line.TryRead(out _, out _, out _).Should().BeFalse();
    }

    // ===== جرد أمانة العميل: المعدود بالأرقام العربية =====
    [Fact]
    public void Custody_count_line_reads_arabic_metres_and_rejects_letters()
    {
        var line = new CustodyCountLineVm(1, "عميل", "قماش", 100m, 0m) { CountedMetres = "١٢٫٥" };
        line.TryReadCounted(out var counted).Should().BeTrue();
        counted.Should().Be(12.5m);

        line.CountedMetres = "abc";
        line.TryReadCounted(out _).Should().BeFalse();

        line.CountedMetres = string.Empty;
        line.TryReadCounted(out _).Should().BeFalse();
    }

    // ===== سطر فاضي في آخر الفاتورة مايوقفش الإصدار =====
    [Fact]
    public void An_untouched_invoice_line_is_blank_and_gets_dropped_before_issue()
    {
        var blank = new InvoiceLineDraft();

        // سطر اتضاف واتساب فاضي: مفيش وصف، مفيش أمر، وكل أرقامه على الافتراضي.
        blank.IsBlank.Should().BeTrue();

        // أول ما المستخدم يكتب حاجة، السطر بيبقى سطر حقيقي ومش بيتشال.
        blank.Description = "قماش قطن";
        blank.IsBlank.Should().BeFalse();

        var withNumbersOnly = new InvoiceLineDraft { Qty = "5" };
        withNumbersOnly.IsBlank.Should().BeFalse();
    }

    [Fact]
    public void An_untouched_edit_line_is_blank_but_a_written_one_is_not()
    {
        var blank = new InvoiceLineEdit(1, string.Empty, 1m, 0m, 14m);
        blank.IsBlank.Should().BeTrue();

        blank.Description = "بند";
        blank.IsBlank.Should().BeFalse();
    }

    [Fact]
    public void Invoice_with_one_real_line_and_a_trailing_blank_line_keeps_only_the_real_one()
    {
        var real = new InvoiceLineDraft { Description = "قماش", Qty = "2", UnitPrice = "100" };
        var trailing = new InvoiceLineDraft();

        var kept = new[] { real, trailing }.Where(l => !l.IsBlank).ToList();

        kept.Should().ContainSingle().Which.Description.Should().Be("قماش");
    }
}
