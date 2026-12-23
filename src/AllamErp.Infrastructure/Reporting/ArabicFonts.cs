using QuestPDF.Drawing;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>
/// خط عربي واحد لكل المطبوعات: على ويندوز بيستخدم خطوط النظام (Arial)،
/// ولو الخط مش موجود (سيرفر/اختبارات على لينكس) بيرجع لخط عربي مثبت فعلاً بدل ما الملف يفشل.
/// </summary>
public static class ArabicFonts
{
    private static readonly object Gate = new();
    private static bool _prepared;
    private static string _family = "Arial";

    /// <summary>عائلة الخط اللي هتتطبع بيها النصوص العربية.</summary>
    public static string Family
    {
        get
        {
            EnsurePrepared();
            return _family;
        }
    }

    private static void EnsurePrepared()
    {
        if (_prepared) return;
        lock (Gate)
        {
            if (_prepared) return;
            QuestPDF.Settings.License = LicenseType.Community;
            QuestPDF.Settings.UseEnvironmentFonts = true;
            _family = Register() ?? "Arial";
            _prepared = true;
        }
    }

    /// <summary>
    /// بيجرّب خطوط ويندوز الأول، وبعدها خطوط لينكس الشائعة، وأول خط بيتسجل هو اللي بيتطبع بيه.
    /// </summary>
    private static string? Register()
    {
        var candidates = new List<(string Family, string[] Folders, string File)>
        {
            ("Arial", new[] { Environment.GetFolderPath(Environment.SpecialFolder.Fonts) }, "arial.ttf"),
            ("Tahoma", new[] { Environment.GetFolderPath(Environment.SpecialFolder.Fonts) }, "tahoma.ttf"),
            ("Segoe UI", new[] { Environment.GetFolderPath(Environment.SpecialFolder.Fonts) }, "segoeui.ttf"),
            ("Calibri", new[] { Environment.GetFolderPath(Environment.SpecialFolder.Fonts) }, "calibri.ttf"),
            ("Noto Naskh Arabic", new[]
            {
                "/usr/share/fonts/truetype/noto", "/usr/share/fonts/opentype/noto",
                "/usr/share/fonts/noto", "/usr/local/share/fonts"
            }, "NotoNaskhArabic-Regular.ttf"),
            ("Noto Sans Arabic", new[]
            {
                "/usr/share/fonts/truetype/noto", "/usr/share/fonts/opentype/noto", "/usr/share/fonts/noto"
            }, "NotoSansArabic-Regular.ttf"),
            ("DejaVu Sans", new[]
            {
                "/usr/share/fonts/truetype/dejavu", "/usr/share/fonts/dejavu", "/usr/share/fonts/TTF"
            }, "DejaVuSans.ttf")
        };

        foreach (var (family, folders, file) in candidates)
        {
            foreach (var folder in folders.Where(f => !string.IsNullOrWhiteSpace(f)))
            {
                try
                {
                    var path = Path.Combine(folder, file);
                    if (!File.Exists(path)) continue;
                    using var stream = File.OpenRead(path);
                    FontManager.RegisterFont(stream);
                    return family;
                }
                catch
                {
                    // الخط التالي
                }
            }
        }

        return null;
    }
}
