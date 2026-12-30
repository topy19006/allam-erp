using System.Globalization;
using AllamErp.Domain.Common;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>Header data shared by every printed document.</summary>
public sealed record CompanyHeader(string Name, string Address, string? TaxNumber, string? Phone)
{
    public static CompanyHeader Default => new("علام تكستايل", "بلبيس - الشرقية", null, null);
}

public sealed record InvoicePrintLine(int LineNo, string Description, decimal Qty, decimal UnitPrice,
    decimal Discount, decimal Net, decimal Vat);





















/// <summary>
/// أدوات مشتركة للطبع: الخط العربي، وعزل الأرقام اللاتينية جوه سطر عربي (LRI…PDI).
/// القوالب نفسها في Reporting/Paper وSalesDocuments وProductionPrints وAdminPdfDocuments —
/// القوالب القديمة اللي مكانت بتتنادى من أي شاشة اتشالت (ديسمبر ٢٠٢٦).
/// </summary>
public static class PdfDocuments
{
    /// <summary>عائلة الخط العربي المتاحة على الجهاز (Arial على ويندوز، وأقرب خط عربي لو مش موجود).</summary>
    public static string ArabicFont => ArabicFonts.Family;

    static PdfDocuments()
    {
        // الخط بيتسجل مرة واحدة من ArabicFonts (ويندوز أو بديل عربي)، والمتغير ArabicFont بياخده من هناك.
        _ = ArabicFonts.Family;
    }

    /// <summary>
    /// قيمة لاتينية/رقمية جوه سطر عربي بتتعزل LTR كوحدة واحدة (LRI…PDI).
    /// من غير العزل «512-345-678» بتطلع «678-345-512» و«0100-123-4567» بتطلع «4567-123-0100»:
    /// الشرطة محايدة اتجاهيًا فالمقاطع الرقمية بتترتب معكوسة. رقم ضريبي مقلوب على مستند رسمي = مستند غلط.
    /// </summary>
    internal static string Isolate(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        // نص فيه حروف عربية بيتساب زي ما هو — عزل LTR ليه بيلخبط ترتيبه.
        if (value.Any(c => c >= '\u0600' && c <= '\u06FF')) return value;
        return "\u2066" + value + "\u2069";
    }
}
