using System.Diagnostics;
using AllamErp.Application.Services;

namespace AllamErp.Wpf.Services;

/// <summary>
/// إرسال المستند للطابعة المحددة في الإعدادات. الترتيب: طابعة الجهاز/المستخدم ← طابعة البرنامج
/// ← الطابعة الافتراضية. لو الطباعة المباشرة مش متاحة (مفيش ربط/مش ويندوز) بيفتح الملف زي الأول.
/// </summary>
public static class PrinterGateway
{
    private static Func<PrintKind, string?>? _resolve;

    /// <summary>بيتظبط مرة واحدة عند بداية التطبيق من الـDI.</summary>
    public static void Configure(Func<PrintKind, string?> resolve) => _resolve = resolve;

    public static string? Send(string path, PrintKind kind)
    {
        string? printer = null;
        try
        {
            printer = _resolve?.Invoke(kind);
        }
        catch (Exception)
        {
            // فشل قراءة الإعدادات مايمنعش الطباعة على الافتراضية.
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(printer))
            {
                Process.Start(new ProcessStartInfo(path)
                {
                    Verb = "printto",
                    Arguments = $"\"{printer}\"",
                    UseShellExecute = true,
                    CreateNoWindow = true
                });
                return null;
            }

            Process.Start(new ProcessStartInfo(path) { Verb = "print", UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            // مفيش ربط طباعة للصيغة دي: بنفتح الملف بدل ما نبلع الخطأ.
            return PrintService.Open(path) ?? $"اتجهز بس مقدرش يطبع: {ex.Message}";
        }
    }
}
