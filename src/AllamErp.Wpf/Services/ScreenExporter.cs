using System.Diagnostics;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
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
            return new ScreenExportResult(false, "التصدير فشل: " + ex.Message, null);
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
