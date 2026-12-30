using System.Globalization;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Views;

namespace AllamErp.Wpf.Services;

/// <summary>قرار المستخدم قبل طباعة تقرير كبير.</summary>
public enum PrintSizeChoice
{
    /// <summary>اطبع ملخص: إجماليات كل قسم + أول صفوف منه.</summary>
    Summary,

    /// <summary>بدل الطباعة: صدّر Excel بكل الصفوف.</summary>
    Excel,

    /// <summary>المستخدم لغى العملية.</summary>
    Cancel
}

/// <summary>
/// سؤال واحد لكل شاشات التقارير قبل أي PDF: التقرير كبير — تطبع ملخص ولا تصدّره Excel بكل الصفوف؟
/// السؤال بيظهر بس لما التقرير يعدّي سقف الطباعة، والتقارير الصغيرة بتطبع عادي من غير أي سؤال.
/// </summary>
public static class PrintSizePrompt
{
    public static async Task<PrintSizeChoice> AskAsync(string title, IReadOnlyList<ExportSection> sections)
    {
        var plan = PrintCeiling.Plan(sections);
        if (!plan.IsCapped) return PrintSizeChoice.Summary;

        var culture = CultureInfo.CurrentCulture;
        var total = plan.TotalRows.ToString("N0", culture);
        var pages = plan.EstimatedPages.ToString("N0", culture);
        var kept = plan.KeptRows.ToString("N0", culture);
        var rest = plan.OmittedRows.ToString("N0", culture);

        var body =
            $"«{title}» فيه {total} صف — حوالي {pages} صفحة لو اطبع كامل.\n\n" +
            $"• ملخص: إجماليات كل قسم وأول {kept} صف، والباقي {rest} صف يفضل في Excel.\n" +
            "• Excel: كل الصفوف في ملف واحد تفلتره وتبعت منه اللي تحتاجه.";

        var choice = await ConfirmDialog.AskChoiceAsync(null, "التقرير كبير للطباعة", body,
            "اطبع ملخص", "Excel بكل الصفوف");

        return choice switch
        {
            ConfirmChoice.Alternative => PrintSizeChoice.Excel,
            ConfirmChoice.Confirm => PrintSizeChoice.Summary,
            _ => PrintSizeChoice.Cancel
        };
    }
}
