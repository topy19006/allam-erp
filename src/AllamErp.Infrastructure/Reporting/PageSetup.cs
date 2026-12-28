using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>
/// مقاس الورق والهامش للمستندات المبنية على A4: الفواتير، التقارير، الكشوف، أوراق الإنتاج.
/// بيتظبط من إعدادات الطباعة (مقاس + هامش) بدل ما كل مستند يكتب رقمه بنفسه.
/// الإيصالات والليبلات وفيلم السلك ليها مقاساتها المحفوظة جوّه كل مستند ومابتتأثرش بالده،
/// لأن مقاسها هو هوية المستند نفسه (٨٠مم إيصال، A6 ليبل).
/// </summary>
public static class PageSetup
{
    /// <summary>المقاس المختار في الإعدادات: A4 أو A5 أو Letter.</summary>
    public static string PaperSize { get; private set; } = "A4";

    /// <summary>الهامش بالمليمتر. صفر معناه «استخدم هامش المستند الأصلي».</summary>
    public static int MarginMm { get; private set; }

    public static void Configure(string? paperSize, int marginMm)
    {
        PaperSize = string.IsNullOrWhiteSpace(paperSize) ? "A4" : paperSize.Trim();
        MarginMm = marginMm is >= 0 and <= 40 ? marginMm : 0;
    }

    /// <summary>
    /// بيحط المقاس والهامش. <paramref name="fallbackMargin"/> هو الهامش الأصلي للمستند
    /// وبيتستخدم لو الإعدادات مش محددة (الهامش صفر أو المستخدم لسه ماظبطش حاجة).
    /// </summary>
    public static void ApplyA4(PageDescriptor page, float fallbackMargin)
    {
        page.Size(PaperSize switch
        {
            "A5" => PageSizes.A5,
            "Letter" => PageSizes.Letter,
            _ => PageSizes.A4
        });
        page.Margin(MarginMm > 0 ? MarginMm : fallbackMargin);
    }
}
