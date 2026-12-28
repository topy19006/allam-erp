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
    private static Func<int>? _copies;

    /// <summary>بيتظبط من إعدادات الطباعة: طابعة كل نوع مستند + عدد النسخ.</summary>
    public static void Configure(Func<PrintKind, string?> resolve, Func<int>? copies = null)
    {
        _resolve = resolve;
        _copies = copies;
    }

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

        // عدد النسخ من الإعدادات: كل نسخة بتتبعت للطابعة كطلب مستقل، لأن أوامر الشل
        // (print / printto) مابتدعمش عدد نسخ، والبديل الوحيد كان نافذة طباعة يدوية.
        var copies = 1;
        try
        {
            copies = Math.Clamp(_copies?.Invoke() ?? 1, 1, 50);
        }
        catch (Exception)
        {
            copies = 1;
        }

        try
        {
            for (var copy = 0; copy < copies; copy++)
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
                    continue;
                }

                Process.Start(new ProcessStartInfo(path) { Verb = "print", UseShellExecute = true });
            }

            return null;
        }
        catch (Exception ex)
        {
            // مفيش ربط طباعة للصيغة دي: بنفتح الملف بدل ما نبلع الخطأ.
            return PrintService.Open(path) ?? $"اتجهز بس مقدرش يطبع: {ex.Message}";
        }
    }
}
