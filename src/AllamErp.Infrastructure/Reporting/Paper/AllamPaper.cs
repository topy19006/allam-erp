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

public sealed record PaperLine(string Description, decimal Qty, decimal UnitPrice, decimal Total);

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
    string FooterNote);

/// <summary>
/// قواعد الورق المطبوع: A4، هوامش آمنة ١١/١١/٧ مم، أسود فقط، أرقام بعرض ثابت،
/// والأرقام اللي لازم تفضل LTR (هواتف، رقم ضريبي، IBAN) بتتحاط في <see cref="Ltr"/>.
/// </summary>
public static class AllamPaper
{
    public const float SideMm = 11f;
    public const float TopMm = 11f;
    public const float BottomMm = 7f;

    /// <summary>حد الحبر لكل صفحة — أي إضافة محتوى لازم تتقاس تاني.</summary>
    public const double MaxInkPercent = 7.0;

    public static void Setup(PageDescriptor page)
    {
        page.Size(PageSizes.A4);
        page.MarginHorizontal(SideMm, Unit.Millimetre);
        page.MarginTop(TopMm, Unit.Millimetre);
        page.MarginBottom(BottomMm, Unit.Millimetre);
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
        container.Row(row =>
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
                col.Item().Element(c => LtrText(c, date.ToString("yyyy-MM-dd"), 9f));
            });
        });
        Rule(container);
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
