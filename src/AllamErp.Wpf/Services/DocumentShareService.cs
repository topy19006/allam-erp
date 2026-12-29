using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;

namespace AllamErp.Wpf.Services;

/// <summary>
/// تصدير ورقة PDF من الشاشة وإرسالها للورشة أو للعميل: نفس ترويسة الشركة من الإعدادات،
/// وزر واتساب بيجهّز الملف ويحط مساره في الحافظة ويفتح واتساب برسالة جاهزة.
/// </summary>
public sealed class DocumentShareService
{
    private readonly SettingsService _settings;

    public DocumentShareService(SettingsService settings) => _settings = settings;

    /// <summary>بيطلع PDF بالمقاس المطلوب ويرجّع مساره.</summary>
    public async Task<string> ExportPdfAsync(string title, string subtitle,
        IReadOnlyList<ExportSection> sections, bool landscape = false, string? filePath = null)
    {
        var header = new ExportHeader(
            await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyName) ?? "علام تكستايل",
            await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyAddress) ?? string.Empty,
            await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyTaxNo),
            await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyPhone));

        return ReportExporter.Pdf(title, subtitle, sections, header, filePath, landscape);
    }

    /// <summary>ملف PDF بسياق محدّد جوه مجلد الطباعة — الاسم بيتكرر عليه التاريخ.</summary>
    public static string PrintPathFor(string name)
    {
        var safe = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray()).Trim();
        if (safe.Length > 60) safe = safe[..60];
        return Path.Combine(PrintService.PrintFolder,
            $"{safe}-{DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.pdf");
    }

    /// <summary>
    /// يجهّز الرسالة: مسار الملف في الحافظة + فتح واتساب برسالة جاهزة.
    /// واتساب على ويندوز مش بياخد مرفقات من لينك، فالمسار في الحافظة وبيتلزق في المحادثة.
    /// </summary>
    public static string ShareToWhatsApp(string filePath, string message)
    {
        try
        {
            Clipboard.SetText(filePath);
        }
        catch
        {
            // الحافظة ممكن تكون مقفولة من برنامج تاني — مش سبب نفشّل الإرسال.
        }

        try
        {
            var text = Uri.EscapeDataString(message);
            Process.Start(new ProcessStartInfo($"whatsapp://send?text={text}") { UseShellExecute = true });
            return "الملف جاهز واسمه في الحافظة — الصقه في واتساب";
        }
        catch (Exception ex)
        {
            return $"الملف اتحفظ: {filePath} — واتساب مش مفتوح ({AllamErp.Application.Services.FriendlyErrors.Message(ex)})";
        }
    }

    /// <summary>فتح الملف المطبوع بالقارئ الافتراضي.</summary>
    public static string? Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            return AllamErp.Application.Services.FriendlyErrors.Message(ex);
        }
    }
}
