using System.Diagnostics;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Services;

/// <summary>نتيجة تصدير شاشة: نجح ولا لأ، والرسالة اللي تتعرض للمستخدم، والمسار.</summary>
public sealed record ScreenExportResult(bool Ok, string Message, string? Path);

/// <summary>
/// تصدير موحّد لأي شاشة فيها جدول: نفس الأعمدة اللي على الشاشة بالظبط، بنفس الترتيب،
/// وبترويسة المطبعة. الشاشات كلها بتنادي نفس الدالة عشان الزر يبقى واحد في كل مكان.
/// </summary>
public static class ScreenExporter
{
    /// <summary>
    /// بند ٣: التصدير صلاحية مستقلة. اللي شايف الشاشة مش بالضرورة مسموح له يطلّع منها ملف،
    /// والفحص بيحصل على قسم الشاشة المفتوحة.
    /// </summary>
    /// <summary>
    /// بند العزل: الشاشة بتعرض الأرقام ملفوفة في LTR isolate عشان الاتجاه، لكن الملفات
    /// (Excel/PDF/Word) لازم تاخد النص من غير العوازل — الخلية في Excel تفضل رقم، والـPDF
    /// مايعكسش الاتجاه مرتين.
    /// </summary>
    private static IReadOnlyList<IReadOnlyList<string>> CleanRows(IReadOnlyList<IReadOnlyList<string>> rows) =>
        rows.Select(r => (IReadOnlyList<string>)r.Select(c => ArFormat.Strip(c)).ToList()).ToList();

    private static IReadOnlyList<string>? CleanSummary(IReadOnlyList<string>? summary) =>
        summary?.Select(ArFormat.Strip).ToList();

    /// <summary>مصدر صلاحية «يشوف التكلفة». الاختبارات بتستبدله، والتشغيل بيقرأ من الـhost.</summary>
    public static Func<bool> CostResolver { get; set; } = CostFromHost;

    public static bool CanSeeCost() => CostResolver();

    private static bool CostFromHost()
    {
        try
        {
            var user = App.Services.GetService(typeof(ICurrentUser)) as ICurrentUser;
            return user is null || user.CanViewCost;
        }
        catch
        {
            return true; // مفيش host (تصميم/اختبار)
        }
    }

    /// <summary>
    /// بيشيل أعمدة التكلفة من ملف التصدير لمستخدم مش عنده صلاحية يشوفها،
    /// مع الحفاظ على ترتيب باقي الأعمدة وصفوفها.
    /// </summary>
    public static (List<ExportColumn> Columns, List<IReadOnlyList<string>> Rows) WithoutCostColumns(
        IReadOnlyList<ExportColumn> columns, IReadOnlyList<IReadOnlyList<string>> rows, params string[] costTitles)
    {
        var drop = new HashSet<string>(costTitles, StringComparer.Ordinal);
        var keep = Enumerable.Range(0, columns.Count).Where(index => !drop.Contains(columns[index].Title)).ToList();

        var keptColumns = keep.Select(index => columns[index]).ToList();
        var keptRows = rows
            .Select(row => (IReadOnlyList<string>)keep.Select(index => index < row.Count ? row[index] : string.Empty).ToList())
            .ToList();

        return (keptColumns, keptRows);
    }

    public static string? DenialReason()
    {
        try
        {
            var user = App.Services.GetService(typeof(ICurrentUser)) as ICurrentUser;
            if (user is null || user.UserId is null) return null;

            var module = NavigationService.CurrentModuleKey;
            if (module is null) return null;
            if (user.HasPermission(module, PermissionAction.Export)) return null;

            return "مش مسموح بالتصدير من «" + PermissionGuard.ModuleTitle(module) +
                   "». محتاج صلاحية «تصدير» من مدير النظام.";
        }
        catch
        {
            return null;
        }
    }

    /// <summary>بند ١٣: التصدير بيتسجل في سجل النشاط باسم صاحبه.</summary>
    private static void LogExport(string target)
    {
        try
        {
            using var scope = App.Services.GetRequiredService<IServiceScopeFactory>().CreateScope();
            if (scope.ServiceProvider.GetService(typeof(SecurityAuditService)) is not SecurityAuditService audit)
                return;
            _ = audit.LogExportAsync(NavigationService.CurrentModuleKey ?? "Screen", target)
                .ContinueWith(task => _ = task.Exception, TaskScheduler.Default);
        }
        catch
        {
            // التسجيل مش حرج
        }
    }

    public static ScreenExportResult ExportExcel(string title, IReadOnlyList<ExportColumn> columns,
        IReadOnlyList<IReadOnlyList<string>> rows, IReadOnlyList<string>? summary = null)
    {
        // الإكسل بيتقرا آليًا: العزل جوه الخلية بيخليها نص مش رقم. هنا بس بننزع.
        rows = CleanRows(rows);
        summary = CleanSummary(summary);

        var denial = DenialReason();
        if (denial is not null) return new ScreenExportResult(false, denial, null);

        if (rows.Count == 0)
        {
            return new ScreenExportResult(false, "مفيش صفوف على الشاشة تتصدّر.", null);
        }

        try
        {
            var subtitle = $"طُبع {DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} — {rows.Count.ToString("N0", CultureInfo.InvariantCulture)} صف";
            var section = new ExportSection(title, columns, rows, summary ?? Array.Empty<string>());
            var path = ReportExporter.Excel(title, subtitle, new[] { section }, ExportHeader.Default);
            LogExport(title);
            return new ScreenExportResult(true, $"اتحفظ ملف Excel: {path}", path);
        }
        catch (Exception ex)
        {
            return new ScreenExportResult(false, "التصدير فشل: " + AllamErp.Application.Services.FriendlyErrors.Message(ex), null);
        }
    }

    /// <summary>
    /// نفس الشاشة بنفس الأعمدة، بس PDF — بقالب المصدّر المشترك (أسود على أبيض، توفير حبر).
    /// أي شاشة عايزة تصدير PDF بتنادي الدالة دي، مش بتكتب قالبها لوحدها.
    /// </summary>
    public static ScreenExportResult ExportPdf(string title, IReadOnlyList<ExportColumn> columns,
        IReadOnlyList<IReadOnlyList<string>> rows, IReadOnlyList<string>? summary = null)
        => ExportShared(title, columns, rows, summary, "PDF",
            (t, sub, section) => ReportExporter.Pdf(t, sub, new[] { section }, ExportHeader.Default));

    /// <summary>نفس الشاشة بنفس الأعمدة، بس Word — بنفس القالب المشترك.</summary>
    public static ScreenExportResult ExportWord(string title, IReadOnlyList<ExportColumn> columns,
        IReadOnlyList<IReadOnlyList<string>> rows, IReadOnlyList<string>? summary = null)
        => ExportShared(title, columns, rows, summary, "Word",
            (t, sub, section) => ReportExporter.Word(t, sub, new[] { section }, ExportHeader.Default));

    /// <summary>التصدير بالثلاث صيغ مرة واحدة — عشان أي شاشة تطلع الـ٣ من نفس البيانات بالظبط.</summary>
    public static IReadOnlyList<ScreenExportResult> ExportAll(string title, IReadOnlyList<ExportColumn> columns,
        IReadOnlyList<IReadOnlyList<string>> rows, IReadOnlyList<string>? summary = null)
        => new[]
        {
            ExportExcel(title, columns, rows, summary),
            ExportPdf(title, columns, rows, summary),
            ExportWord(title, columns, rows, summary)
        };

    private static ScreenExportResult ExportShared(string title, IReadOnlyList<ExportColumn> columns,
        IReadOnlyList<IReadOnlyList<string>> rows, IReadOnlyList<string>? summary, string label,
        Func<string, string, ExportSection, string> write)
    {
        // PDF وWord بيتقروا بالعين، فبياخدوا النص زي ما هو من الشاشة — بالعزل بتاعه.
        // نزع العزل هنا بيرجّع «%55.8-» و«05:25 28/12/2026» في المطبوع.
        var denial = DenialReason();
        if (denial is not null) return new ScreenExportResult(false, denial, null);

        if (rows.Count == 0)
        {
            return new ScreenExportResult(false, "مفيش صفوف على الشاشة تتصدّر.", null);
        }

        try
        {
            var subtitle = $"طُبع {DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} — {rows.Count.ToString("N0", CultureInfo.InvariantCulture)} صف";
            var section = new ExportSection(title, columns, rows, summary ?? Array.Empty<string>());
            var path = write(title, subtitle, section);
            LogExport(title);
            return new ScreenExportResult(true, $"اتحفظ ملف {label}: {path}", path);
        }
        catch (Exception ex)
        {
            return new ScreenExportResult(false, "التصدير فشل: " + AllamErp.Application.Services.FriendlyErrors.Message(ex), null);
        }
    }

    /// <summary>يفتح الملف اللي اتصدّر في البرنامج الافتراضي — لو المستخدم عايز.</summary>
    public static void Open(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // الملف اتحفظ خلاص والمسار معروض على الشاشة.
        }
    }
}
