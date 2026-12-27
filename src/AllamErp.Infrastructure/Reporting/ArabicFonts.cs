using System.Reflection;
using QuestPDF.Drawing;
using QuestPDF.Infrastructure;

namespace AllamErp.Infrastructure.Reporting;

/// <summary>
/// خط المطبوعات: **Noto Naskh Arabic** مضموم جوه البرنامج (وزنين) ومسجّل صريح في QuestPDF،
/// فالورق بيطلع بنفس الشكل على أي جهاز — مفيش اعتماد على خطوط ويندوز ولا على Arial.
/// (Noto Naskh Arabic المسجّل هنا وزنين: Regular ٤٠٠ وBold ٧٠٠، وQuestPDF بيختار أقرب وزن مسجّل
/// لما الكود يطلب ٥٠٠ أو ٦٠٠. اتغيّر من Tajawal في ٢٧ ديسمبر لأن Tajawal كان بيكسر لام-ألف
/// جوه الـPDF: «علام» كانت بتطلع «عالم» و«الإجمالي» كانت بتطلع «اإلجمالي».)
/// </summary>
public static class ArabicFonts
{
    private const string FamilyName = "Noto Naskh Arabic";

    private static readonly object Gate = new();
    private static bool _prepared;

    /// <summary>عائلة الخط اللي هتتطبع بيها النصوص العربية.</summary>
    public static string Family
    {
        get
        {
            Prepare();
            return FamilyName;
        }
    }

    /// <summary>تسجيل خطوط Noto Naskh Arabic المضمومة — مرة واحدة قبل أول مستند.</summary>
    public static void Prepare()
    {
        if (_prepared) return;
        lock (Gate)
        {
            if (_prepared) return;
            QuestPDF.Settings.License = LicenseType.Community;

            // خطوط النظام تفضل متاحة كاحتياطي للرموز اللي مش في الخط (أقواس، رموز عملة…).
            QuestPDF.Settings.UseEnvironmentFonts = true;
            RegisterEmbedded();
            _prepared = true;
        }
    }

    /// <summary>
    /// الخطوط المضمومة كموارد جوه المكتبة (Reporting/Fonts/*.ttf). لو الموارد مش موجودة
    /// (بناء ناقص) بنرجع لخطوط النظام بدل ما الطبع يقع.
    /// </summary>
    private static void RegisterEmbedded()
    {
        var assembly = typeof(ArabicFonts).Assembly;
        var registered = 0;

        foreach (var name in assembly.GetManifestResourceNames()
                     .Where(n => n.Contains("Fonts.NotoNaskhArabic-", StringComparison.Ordinal)
                                 && n.EndsWith(".ttf", StringComparison.Ordinal))
                     .OrderBy(n => n, StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null) continue;
            FontManager.RegisterFont(stream);
            registered++;
        }

        if (registered == 0) RegisterFromSystem();
    }

    /// <summary>احتياطي: أول خط عربي موجود على الجهاز — عشان الاختبارات على لينكس ما تفشلش.</summary>
    private static void RegisterFromSystem()
    {
        var candidates = new List<(string[] Folders, string File)>
        {
            (new[] { Environment.GetFolderPath(Environment.SpecialFolder.Fonts) }, "arial.ttf"),
            (new[]
            {
                "/usr/share/fonts/truetype/noto", "/usr/share/fonts/opentype/noto",
                "/usr/share/fonts/noto", "/usr/local/share/fonts"
            }, "NotoNaskhArabic-Regular.ttf"),
            (new[]
            {
                "/usr/share/fonts/truetype/dejavu", "/usr/share/fonts/dejavu", "/usr/share/fonts/TTF"
            }, "DejaVuSans.ttf")
        };

        foreach (var (folders, file) in candidates)
        {
            foreach (var folder in folders.Where(f => !string.IsNullOrWhiteSpace(f)))
            {
                try
                {
                    var path = Path.Combine(folder, file);
                    if (!File.Exists(path)) continue;
                    using var stream = File.OpenRead(path);
                    FontManager.RegisterFont(stream);
                    return;
                }
                catch
                {
                    // الخط التالي
                }
            }
        }
    }
}
