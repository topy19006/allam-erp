using System.Text.Json;
using System.Text.Json.Serialization;

namespace Allam.Separation.Separation;

/// <summary>
/// إعدادات القسم كما هي في المواصفة (§8): نفس المفاتيح، نفس الافتراضيات، نفس المدى.
/// ملف واحد محفوظ، والقيم بتتقصّ لحدودها عند التحميل — ملف قديم أو مُعدّل بالإيد مش بيكسر الشاشة.
/// </summary>
public sealed class SeparationSettings
{
    public int CyanAngle { get; set; } = 15;
    public int MagentaAngle { get; set; } = 30;
    public int YellowAngle { get; set; } = 0;
    public int BlackAngle { get; set; } = 75;

    /// <summary>تردد الشبكة للشغل الجديد (LPI). المدى ٢٠..١٠٠.</summary>
    public int LinePerInch { get; set; } = 45;

    /// <summary>المقاس الافتراضي للشغل الجديد (a4 زي ما محمد قرر).</summary>
    public string PrintSize { get; set; } = "a4";

    /// <summary>آخر مقاس استخدمه الفني في الشاشة — الشاشة بتفتح عليه (فاضي = PrintSize).</summary>
    public string LastPaper { get; set; } = "";
    public double CustomWidthMm { get; set; } = 329;
    public double CustomHeightMm { get; set; } = 483;

    /// <summary>mm / cm / inch — وحدة العرض للمقاسات والعلامات.</summary>
    public string PaperUnit { get; set; } = "mm";

    /// <summary>marker-1..marker-6، أو none.</summary>
    public string SelectedMarkerId { get; set; } = "marker-1";
    /// <summary>مقاس العلامة بالبوصة زي المواصفة (٠٫٢٥ = ٦٫٣٥ مم).</summary>
    public double MarkerSizeInch { get; set; } = 0.25;
    /// <summary>بعد العلامة عن حد الورقة بالبوصة.</summary>
    public double MarkerOffsetInch { get; set; } = 0.25;
    public bool ShowLayerName { get; set; } = true;

    /// <summary>دقة الفيلم. المواصفة ٧٢٠ في كل مكان بتتبعت فيه صريح.</summary>
    public double Dpi { get; set; } = 720;
    public double PrintWidthMm { get; set; } = 280;

    /// <summary>آخر التصميمات اللي اتفتحت — قائمة «ملفات أخيرة» في قائمة ملف.</summary>
    public List<string> RecentFiles { get; set; } = new();

    /// <summary>
    /// رابط فحص التحديث. الافتراضي آخر إصدار منشور على GitHub بتاع المشروع.
    /// لو الفني مسحه، الشاشة بتقول «مفيش رابط تحديث متظبط» بدل ما تعرض رابط وهمي.
    /// </summary>
    public string UpdateManifestUrl { get; set; } = Update.SeparationUpdate.DefaultManifestUrl;

    /// <summary>آخر تصميم اتفتح — بيرجع لوحده بعد الاسترداد.</summary>
    public string LastDesignPath { get; set; } = "";

    /// <summary>حجم واجهة القسم: صغير / عادي / كبير.</summary>
    public string UiScale { get; set; } = "عادي";

    /// <summary>خصوصية: نحفظ الملفات الأخيرة ولا لأ.</summary>
    public bool KeepRecentFiles { get; set; } = true;

    public static readonly string[] Scales = { "صغير", "عادي", "كبير" };

    [JsonIgnore]
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AllamErp", "separation-settings.json");

    public static readonly string[] Sizes = { "a4", "a3", "a3plus", "custom" };
    public static readonly string[] Units = { "mm", "cm", "inch" };
    public static readonly string[] Markers = { "marker-1", "marker-2", "marker-3", "marker-4", "marker-5", "marker-6", "none" };

    public SeparationSettings Clamped()
    {
        CyanAngle = ClampInt(CyanAngle, 0, 360, 15);
        MagentaAngle = ClampInt(MagentaAngle, 0, 360, 30);
        YellowAngle = ClampInt(YellowAngle, 0, 360, 0);
        BlackAngle = ClampInt(BlackAngle, 0, 360, 75);
        // المدى من المحرك نفسه: أقل من ٢٥ النقط بتبان، وأكتر من ٦٥ الشبلونة بتتسدّ.
        LinePerInch = Math.Clamp(LinePerInch, SeparationOptions.HalftoneOptions.MinLpi, SeparationOptions.HalftoneOptions.MaxLpi);
        PrintSize = Sizes.Contains(PrintSize) ? PrintSize : "a4";
        LastPaper = Sizes.Contains(LastPaper) ? LastPaper : "";
        CustomWidthMm = ClampDouble(CustomWidthMm, 50, 2000, 329);
        CustomHeightMm = ClampDouble(CustomHeightMm, 50, 2000, 483);
        PaperUnit = Units.Contains(PaperUnit) ? PaperUnit : "mm";
        SelectedMarkerId = Markers.Contains(SelectedMarkerId) ? SelectedMarkerId : "marker-1";
        MarkerSizeInch = ClampDouble(MarkerSizeInch, 0.1, 1.0, 0.25);
        MarkerOffsetInch = ClampDouble(MarkerOffsetInch, 0.15, 1.0, 0.25);
        Dpi = ClampDouble(Dpi, 72, 1200, 720);
        PrintWidthMm = ClampDouble(PrintWidthMm, 50, 2000, 280);
        return this;
    }

    public static SeparationSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return new SeparationSettings();
            var json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<SeparationSettings>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return (loaded ?? new SeparationSettings()).Clamped();
        }
        catch
        {
            // ملف تالف مايوقفش الشاشة — بنرجع للافتراضي.
            return new SeparationSettings();
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this,
            new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>بيقيس الإعدادات على خيارات المحرك — مكان واحد، مفيش رقم مدفون في الشاشة.</summary>
    public SeparationOptions ApplyTo(SeparationOptions options)
    {
        options.Dpi = Dpi;
        options.PrintWidthMm = PrintWidthMm;
        options.Halftone.Lpi = LinePerInch;
        options.Halftone.CmykAngles = new double[] { CyanAngle, MagentaAngle, YellowAngle, BlackAngle };
        options.Film.Size = PrintSize switch
        {
            "a4" => FilmSize.A4,
            "a3" => FilmSize.A3,
            "a3plus" => FilmSize.A3Plus,
            _ => FilmSize.Custom,
        };
        options.Film.CustomWidthMm = CustomWidthMm;
        options.Film.CustomHeightMm = CustomHeightMm;
        options.Registration.MarkSizeMm = MarkerSizeInch * 25.4;
        options.Registration.EdgeOffsetMm = MarkerOffsetInch * 25.4;
        options.Registration.ShowLayerName = ShowLayerName;
        options.Registration.Enabled = SelectedMarkerId != "none";
        options.Registration.MarkerId = SelectedMarkerId == "none" ? "marker-1" : SelectedMarkerId;
        return options;
    }

    private static int ClampInt(int value, int min, int max, int fallback)
        => value < min || value > max ? fallback : value;

    private static double ClampDouble(double value, double min, double max, double fallback)
        => double.IsNaN(value) || value < min || value > max ? fallback : value;
}
