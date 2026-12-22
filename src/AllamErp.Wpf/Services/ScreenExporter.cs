using System.Diagnostics;
using System.Globalization;
using AllamErp.Infrastructure.Reporting;

namespace AllamErp.Wpf.Services;

/// <summary>نتيجة تصدير شاشة: نجح ولا لأ، والرسالة اللي تتعرض للمستخدم، والمسار.</summary>
public sealed record ScreenExportResult(bool Ok, string Message, string? Path);

/// <summary>
/// تصدير موحّد لأي شاشة فيها جدول: نفس الأعمدة اللي على الشاشة بالظبط، بنفس الترتيب،
/// وبترويسة المطبعة. الشاشات كلها بتنادي نفس الدالة عشان الزر يبقى واحد في كل مكان.
/// </summary>
public static class ScreenExporter
{
    public static ScreenExportResult ExportExcel(string title, IReadOnlyList<ExportColumn> columns,
        IReadOnlyList<IReadOnlyList<string>> rows, IReadOnlyList<string>? summary = null)
    {
        if (rows.Count == 0)
        {
            return new ScreenExportResult(false, "مفيش صفوف على الشاشة تتصدّر.", null);
        }

        try
        {
            var subtitle = $"طُبع {DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} — {rows.Count.ToString("N0", CultureInfo.InvariantCulture)} صف";
            var section = new ExportSection(title, columns, rows, summary ?? Array.Empty<string>());
            var path = ReportExporter.Excel(title, subtitle, new[] { section }, ExportHeader.Default);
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
