using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>بيانات الشركة اللي بتظهر في رأس كل مستند — كلها من الإعدادات.</summary>
public sealed record PaperCompany(
    string Name,
    string? NameEn,
    string? TaxId,
    string? Cr,
    string? Address,
    IReadOnlyList<string> Phones,
    byte[]? Logo,
    IReadOnlyList<PaperBankAccount> Bank);

public sealed record PaperBankAccount(string Bank, string Account, string? Iban);

/// <summary>خانة توقيع في آخر المستند.</summary>
public sealed record PaperSignature(string Title, bool WithStamp = false);

/// <summary>
/// سطر في جدول بنود الفاتورة. <paramref name="Total"/> = صافي السطر + ضريبته (زي ما هو مخزّن
/// في <c>InvoiceLine.Total</c>)، و<paramref name="Net"/> = الصافي قبل الضريبة اللي بيتطبع في
/// عمود «الصافي قبل الضريبة». <paramref name="Discount"/> = خصم السطر لوحده — مش نصيبه من
/// خصم الفاتورة (ده ظاهر في السلّم كسطر مستقل).
/// </summary>
public sealed record PaperLine(string Description, decimal Qty, decimal UnitPrice, decimal Total,
    string? Color = null, string? Sizes = null,
    decimal Discount = 0m, decimal? Net = null, decimal Vat = 0m);

/// <summary>سطر في سجل حركات الفاتورة: دفعة أو تسوية، والرصيد بعدها.</summary>
public sealed record InvoicePaymentRow(DateOnly Date, string Statement, string? Reference,
    decimal Debit, decimal Credit, decimal Balance);

/// <summary>عمود في جدول الورق: عنوانه وعرضه بالنقط، وهل أرقامه LTR.</summary>
public sealed record PaperColumn(string Title, float Width, bool Numeric = false);

/// <summary>جدول جاهز: أعمدة + صفوف نصية، والرأس بخط أسود رفيع.</summary>
public sealed record PaperTable(IReadOnlyList<PaperColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>شريط أرقام تحت الرأس: كمية، تاريخ، مرحلة…</summary>
public sealed record PaperStrip(IReadOnlyList<(string Label, string Value)> Items);

/// <summary>فاتورة ضريبية A4 — أسود فقط، والمبالغ كلها جاهزة محسوبة من الخدمة.</summary>
public sealed record InvoicePaperModel(
    PaperCompany Company,
    string Number,
    DateOnly Date,
    DateOnly? DueDate,
    string CustomerName,
    string? CustomerTaxId,
    string? CustomerPhone,
    string? CustomerAddress,
    string? OrderNo,
    IReadOnlyList<PaperLine> Lines,
    decimal Subtotal,
    decimal VatRate,
    decimal Vat,
    decimal Total,
    decimal Paid,
    string AmountInWords,
    string? Terms,
    IReadOnlyList<PaperSignature> Signatures,
    string FooterNote,
    string? CustomerCode = null,
    int QtyTotal = 0,
    string? Note = null,
    string? DeliveryPlace = null,
    DateOnly? DeliveryDate = null,
    int? Cartons = null,
    string? DeliveryRep = null,
    IReadOnlyList<InvoicePaymentRow>? Payments = null,
    string? IssuedBy = null,
    string? Kind = null,
    // خصم الفاتورة شامل الضريبة (الإجمالي قبل الخصم − الإجمالي). صفر = مفيش خصم.
    decimal DiscountWithVat = 0m,
    // الإشعارات الدائنة غير الملغاة: المتبقي المطبوع بيقلّ بقيمتها زي الشاشة بالظبط.
    decimal Credited = 0m,
    // الإضافات على الفاتورة (نولون/خدمة/أي إضافة). قاعدة النظام: Total = Subtotal + AdditionAmount + VatAmount،
    // فالورق لازم يطبعها، وإلا العميل بيجمع الصافي على الضريبة ويلاقي فرق مالوش تفسير.
    decimal AdditionAmount = 0m);

/// <summary>
/// قواعد الورق المطبوع: A4، هوامش آمنة ١١/١١/٧ مم، أسود فقط، أرقام بعرض ثابت،
/// والأرقام اللي لازم تفضل LTR (هواتف، رقم ضريبي، IBAN) بتتحاط في <see cref="Ltr"/>.
/// </summary>
public static class AllamPaper
{
    // هوامش المواصفة المعتمدة: 13 من الجانبين، 13 من فوق، 10 من تحت — عرض محتوى 184مم.
    public const float SideMm = 13f;
    public const float TopMm = 13f;
    public const float BottomMm = 10f;

    /// <summary>حد الحبر لكل صفحة — أي إضافة محتوى لازم تتقاس تاني.</summary>
    public const double MaxInkPercent = 2.0;

    public static void Setup(PageDescriptor page)
    {
        page.Size(PageSizes.A4);
        page.MarginHorizontal(SideMm, Unit.Millimetre);
        page.MarginTop(TopMm, Unit.Millimetre);
        page.MarginBottom(BottomMm, Unit.Millimetre);
        // RTL على مستوى الصفحة: كل الجداول والأقسام تبدأ من اليمين.
        page.ContentFromRightToLeft();
        page.DefaultTextStyle(style => style.FontFamily(ArabicFonts.Family).FontSize(9).FontColor(Colors.Black));
    }

    /// <summary>نص عربي من اليمين لليسار — أسود دايمًا.</summary>
    public static void Rtl(IContainer container, string text, float size = 9f, bool bold = false)
    {
        var span = container.Text(text).FontFamily(ArabicFonts.Family).FontSize(size)
            .FontColor(Colors.Black).DirectionFromRightToLeft();
        if (bold) span.SemiBold();
    }

    /// <summary>نص من الشمال لليمين (أرقام، أكواد، تواريخ).</summary>
    public static void LtrText(IContainer container, string text, float size = 9f, bool bold = false)
    {
        var span = container.Text(text).FontFamily(ArabicFonts.Family).FontSize(size).FontColor(Colors.Black);
        if (bold) span.SemiBold();
    }

    /// <summary>سطر عنوان بسيط في رأس المستند.</summary>
    public static void Strong(IContainer container, string text, float size, bool rightAligned)
    {
        var target = rightAligned ? container.AlignRight() : container.AlignLeft();
        target.Text(text).FontFamily(ArabicFonts.Family).FontSize(size).SemiBold().FontColor(Colors.Black);
    }

    /// <summary>أرقام وهواتف وأرقام ضريبية: من الشمال لليمين عشان ما تنقلبش.</summary>
    public static string Ltr(string value) => $"\u202A{value}\u202C";

    /// <summary>خط فاصل رفيع بدل خلفيات رمادية — أسود فقط.</summary>
    public static void Rule(IContainer container, float thickness = 0.6f) =>
        container.PaddingTop(2).PaddingBottom(2).LineHorizontal(thickness).LineColor(Colors.Black);

    /// <summary>رأس المستند: اسم الشركة والبيانات الثابتة على اليمين، واسم المستند ورقمه على الشمال.</summary>
    public static void Header(IContainer container, PaperCompany company, string docTitle, string docNumber,
        DateOnly date)
    {
        container.Column(outer =>
        {
        outer.Item().Row(row =>
        {
            row.RelativeItem().Column(col =>
            {
                col.Item().Element(c => Strong(c, company.Name, 14f, rightAligned: true));
                if (!string.IsNullOrWhiteSpace(company.NameEn))
                    col.Item().Element(c => Rtl(c, company.NameEn!, 8f));
                if (!string.IsNullOrWhiteSpace(company.Address))
                    col.Item().Element(c => Rtl(c, company.Address!, 8f));
                var facts = new List<string>();
                if (!string.IsNullOrWhiteSpace(company.TaxId)) facts.Add($"رقم ضريبي {Ltr(company.TaxId!)}");
                if (!string.IsNullOrWhiteSpace(company.Cr)) facts.Add($"سجل {Ltr(company.Cr!)}");
                if (company.Phones.Count > 0) facts.Add(string.Join(" · ", company.Phones.Select(Ltr)));
                if (facts.Count > 0) col.Item().Element(c => Rtl(c, string.Join("  ·  ", facts), 8f));
            });

            row.ConstantItem(180).Column(col =>
            {
                col.Item().Element(c => Strong(c, docTitle, 13f, rightAligned: false));
                col.Item().Element(c => LtrText(c, docNumber, 10f));
                col.Item().Element(c => LtrText(c, date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), 9f));
            });
        });
        Rule(outer.Item());
        });
    }

    /// <summary>جدول موحّد لكل المستندات — أسود فقط، رأس بخط سفلي، وأرقام LTR.</summary>
    public static void Table(IContainer container, PaperTable table)
    {
        if (table.Columns.Count == 0) return;

        // عرض صفحة A4 ٥٩٥ نقطة، والهوامش ١١مم من كل ناحية ≈ ٦٢ نقطة، فالمتاح ~٥٣٣.
        // لو مجموع الأعمدة أكبر من المتاح بنضغطها بنسبة واحدة بدل ما QuestPDF يرفض المستند.
        const float usable = 520f;
        var total = table.Columns.Sum(c => c.Width);
        var scale = total > usable ? usable / total : 1f;

        container.Table(t =>
        {
            t.ColumnsDefinition(cols =>
            {
                foreach (var column in table.Columns) cols.ConstantColumn(column.Width * scale);
            });

            t.Header(header =>
            {
                foreach (var column in table.Columns)
                {
                    header.Cell()
                        .BorderBottom(0.6f).BorderColor(Colors.Black)
                        .PaddingBottom(3).PaddingTop(2)
                        .Element(c => Rtl(c, column.Title, 8f, bold: true));
                }
            });

            foreach (var row in table.Rows)
            {
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    var value = i < row.Count ? row[i] : string.Empty;
                    var numeric = table.Columns[i].Numeric;
                    t.Cell().PaddingTop(2.5f).Element(c =>
                    {
                        if (numeric) LtrText(c, value, 8.5f);
                        else Rtl(c, value, 8.5f);
                    });
                }
            }
        });
    }

    /// <summary>شريط أرقام: ٣–٥ خانات بعنوان صغير وقيمة كبيرة.</summary>
    public static void NumberStrip(IContainer container, PaperStrip strip)
    {
        if (strip.Items.Count == 0) return;

        container.Column(outer =>
        {
        outer.Item().PaddingTop(6).PaddingBottom(6).Row(row =>
        {
            foreach (var (label, value) in strip.Items)
            {
                row.RelativeItem().Column(col =>
                {
                    col.Item().Element(c => Rtl(c, label, 7.5f));
                    col.Item().Element(c => Rtl(c, value, 11f, bold: true));
                });
            }
        });
        Rule(outer.Item());
        });
    }

    /// <summary>عنوان قسم جوه المستند.</summary>
    public static void Section(IContainer container, string title)
    {
        container.PaddingTop(8).PaddingBottom(3).Element(c => Strong(c, title, 9.5f, rightAligned: true));
    }

    /// <summary>خانات التوقيع والختم في آخر المستند.</summary>
    public static void Signatures(IContainer container, IReadOnlyList<PaperSignature> signatures)
    {
        if (signatures.Count == 0) return;

        container.PaddingTop(14).Row(row =>
        {
            foreach (var signature in signatures)
            {
                row.RelativeItem().Column(col =>
                {
                    col.Item().Element(c => Rtl(c, signature.Title, 8.5f));
                    col.Item().PaddingTop(22).LineHorizontal(0.5f).LineColor(Colors.Black);
                    if (signature.WithStamp)
                        col.Item().PaddingTop(4).Element(c => Rtl(c, "الختم", 7.5f));
                });
            }
        });
    }

    /// <summary>تذييل ثابت: وقت الطباعة ورقم الصفحة.</summary>
    public static void Footer(PageDescriptor page, string note, string printedAt)
    {
        page.Footer().Column(col =>
        {
            Rule(col.Item());
            col.Item().Row(row =>
            {
                row.RelativeItem().Element(c => Rtl(c, note, 7.5f));
                row.ConstantItem(180).Element(c => LtrText(c, printedAt, 7.5f));
            });
        });
    }
}
