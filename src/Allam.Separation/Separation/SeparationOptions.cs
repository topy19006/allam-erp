using Allam.Separation.Colors;
using Allam.Separation.Halftone;

namespace Allam.Separation.Separation;

public enum SeparationMode { FullColor, Grayscale, Duotone }

public enum ChannelKind { Underbase, Black, Color, White, Special }

public enum HalftoneStyle { Halftone, Solid, Mixed }

public enum BlackLevel { Skeletal, Detailed, Sharper }

public enum FilmSizeKind { A3, A4, A3Plus, Custom }

public enum RotateMode { Auto, None, Rotate90 }

public enum RegistrationMarkStyle { CrossWithCircle, CrossOnly, CircleOnly }

/// <summary>White underbase: smaller than the colour artwork by the amount the operator types.</summary>
public sealed class UnderbaseOptions
{
    public bool Enabled { get; set; } = true;

    private double _amountMm = LegacyDefaultAmountMm;
    private bool _amountMmSet;

    /// <summary>الاسم القديم لتضييق الأرضية. لسه شغال: أي حد بيكتبه صريح بيتحسب هو التضييق،
    /// لكن القيمة الافتراضية بقت من <see cref="SeparationOptions.UnderbaseChokeMm"/>.</summary>
    public double AmountMm
    {
        get => _amountMm;
        set { _amountMm = value; _amountMmSet = true; }
    }

    /// <summary>اتكتب <see cref="AmountMm"/> صريح؟ (بيحدد مين اللي بيكسب في التضييق)</summary>
    public bool AmountMmWasSet => _amountMmSet;

    /// <summary>Optional extra inset applied on top of the underbase choke. 0 by default so
    /// the measured inset equals the chosen choke exactly.</summary>
    public double ExtraChokeMm { get; set; } = 0.0;

    /// <summary>القيمة القديمة للتضييق (٠٫٢ مم) — بتُستخدم بس لو حد كتب AmountMm صريح.</summary>
    public const double LegacyDefaultAmountMm = 0.2;
    public HalftoneStyle Style { get; set; } = HalftoneStyle.Mixed;
    /// <summary>Live: the underbase re-follows the colours when channels are removed.</summary>
    public bool Live { get; set; } = true;
    /// <summary>Dark inks (black, dark brown, navy) sit straight on the garment; the white base
    /// is knocked out from under them instead of printing twice.</summary>
    public bool KnockoutDarkInks { get; set; } = true;
    /// <summary>Inks darker than this (relative luminance) count as "dark" for the knockout.</summary>
    public double DarkInkLuminanceThreshold { get; set; } = 0.18;
    /// <summary>Channels that must not contribute to the underbase.</summary>
    public List<string> ExcludedChannels { get; } = new();
}

public sealed class ChokeOptions
{
    public bool Enabled { get; set; } = true;
    /// <summary>Every other channel is pulled back under black by this much.</summary>
    public double UnderBlackMm { get; set; } = 0.3;
    /// <summary>Vector-only spread (0.07 mm = 0.2 pt). Ignored for screen process work.</summary>
    public double SpreadMm { get; set; } = 0.07;
}

public sealed class RegistrationOptions
{
    public bool Enabled { get; set; } = true;
    public double MarkSizeMm { get; set; } = 6;
    public double DistanceMm { get; set; } = 8;
    public double StrokeMm { get; set; } = 0.25;
    public RegistrationMarkStyle Style { get; set; } = RegistrationMarkStyle.CrossWithCircle;
    public bool ShowLayerLabel { get; set; } = true;
}

public sealed class HalftoneOptions
{
    public DotShape Shape { get; set; } = DotShape.Round;
    public double Lpi { get; set; } = 45;
    /// <summary>Null means "pick the safe angle for this ink".</summary>
    public double? AngleDegrees { get; set; }
    public HalftoneStyle Style { get; set; } = HalftoneStyle.Halftone;
    /// <summary>Coverage below this percentage prints nothing (dots too small to hold).</summary>
    public double MinDotPercent { get; set; } = 0;
    /// <summary>Coverage above this percentage prints solid.</summary>
    public double MaxDotPercent { get; set; } = 100;
}

public sealed class FilmOptions
{
    public FilmSizeKind Size { get; set; } = FilmSizeKind.A3;
    public double CustomWidthMm { get; set; }
    public double CustomHeightMm { get; set; }
    public double Scale { get; set; } = 1.0;
    public RotateMode Rotate { get; set; } = RotateMode.Auto;
    public double MarginMm { get; set; } = 10;
    /// <summary>Split a design bigger than the film into overlapping film pages.</summary>
    public bool Tile { get; set; } = true;
    /// <summary>Overlap between neighbouring tiles so the screens can be lined up.</summary>
    public double TileOverlapMm { get; set; } = 5;
}

public sealed class ChannelMergeRequest
{
    public ChannelMergeRequest(string target, params string[] sources)
    {
        Target = target;
        Sources = sources;
    }

    public string Target { get; }
    public IReadOnlyList<string> Sources { get; }
}

public sealed class GarmentOptions
{
    public Rgb Color { get; set; } = Rgb.White;
    public bool AutoUnderbase { get; set; } = true;
}

public sealed class SeparationOptions
{
    /// <summary>قيم تضييق الأرضية اللي بتتعرض للمستخدم (مم). المستخدم هو اللي بيختار — مش قيمة ثابتة.</summary>
    public static readonly IReadOnlyList<double> UnderbaseChokeChoicesMm = new[] { 0.25, 0.5, 0.75, 1.0 };

    /// <summary>التضييق الافتراضي للأرضية لما المستخدم ما يحددش.</summary>
    public const double DefaultUnderbaseChokeMm = 0.5;

    private double? _underbaseChokeMm;

    /// <summary>
    /// تضييق الأرضية البيضا بالمليمتر — المستخدم بيحدده (٠٫٢٥ / ٠٫٥ / ٠٫٧٥ / ١، وأي رقم حر ٠..٢).
    /// الافتراضي ٠٫٥. لو مش متحدد وحد كتب <see cref="UnderbaseOptions.AmountMm"/> صريح، القديم بيكسب.
    /// </summary>
    public double? UnderbaseChokeMm
    {
        get => _underbaseChokeMm;
        set => _underbaseChokeMm = value;
    }

    /// <summary>التضييق الفعلي اللي المحرك بيشتغل بيه (بعد التصالح مع الاسم القديم).</summary>
    public double ResolveUnderbaseChokeMm()
    {
        double mm = _underbaseChokeMm
                    ?? (Underbase.AmountMmWasSet ? Underbase.AmountMm : DefaultUnderbaseChokeMm);
        return Math.Clamp(mm, 0, 2);
    }

    public SeparationMode Mode { get; set; } = SeparationMode.FullColor;
    /// <summary>Press channel target after merging (1..16, practical 8).</summary>
    public int TargetChannelCount { get; set; } = 7;
    public int MaxChannels { get; set; } = 16;
    /// <summary>Pairs closer than this are reported as merge warnings.</summary>
    public double MergeDeltaEMin { get; set; } = 5;
    public bool GenerateBlack { get; set; }
    public BlackLevel BlackLevel { get; set; } = BlackLevel.Detailed;
    /// <summary>How hard the generated black channel prints, 0..100. 100 = full strength.</summary>
    public double BlackStrengthPercent { get; set; } = 100;
    /// <summary>NXT "Color Crunch": merge the closest channels automatically until the job fits the
    /// press. Off by default — the operator decides.</summary>
    /// <summary>Print the black screen straight after the underbase (the software guide's order).
    /// Off by default: Mohamed's shop prints black LAST, on top of the colours.</summary>
    public bool BlackEarly { get; set; }
    /// <summary>يكشف التدرّج اللوني ويحذّر إن التصميم محتاج سيم بروسيس.</summary>
    public bool DetectGradient { get; set; } = true;
    public bool ColorCrunch { get; set; }
    public bool KnockoutWhite { get; set; }
    public int PressStations { get; set; } = 8;
    /// <summary>Screen mesh in lines per centimetre (43 = 110 mesh). When set, the engine checks
    /// the LPI against the mesh and suggests the highest safe line count.</summary>
    public double? MeshLinesPerCm { get; set; }
    /// <summary>Film resolution. 600 DPI is the shop default; 300 is kept as an option for
    /// fast previews and flat spot work.</summary>
    public double Dpi { get; set; } = 600;
    public UnderbaseOptions Underbase { get; set; } = new();
    public ChokeOptions Choke { get; set; } = new();
    public RegistrationOptions Registration { get; set; } = new();
    public HalftoneOptions Halftone { get; set; } = new();
    public FilmOptions Film { get; set; } = new();
    public GarmentOptions Garment { get; set; } = new();
    /// <summary>Ink weight of one square centimetre at 100% coverage, in grams. Comes from the
    /// workshop cost inputs; the ink estimate and the cost sheet both read it.</summary>
    public double GramsPerCm2AtSolid { get; set; } = 0.012;
    /// <summary>Colours covering less than this share of the design are treated as edge
    /// artefacts and folded into the nearest kept colour (default 0.1%).</summary>
    public double MinChannelPixelShare { get; set; } = 0.001;
    /// <summary>Push any two screen angles at least 30 degrees apart (moire guard). Off keeps the
    /// operator's own angles untouched.</summary>
    public bool SpreadAngles { get; set; } = true;
    /// <summary>Manual merges (NXT "Power Merge"): every source channel is folded into the target
    /// channel and disappears from the press order.</summary>
    public List<ChannelMergeRequest> MergeRequests { get; } = new();
    /// <summary>Per-ink halftone overrides keyed by channel name.</summary>
    public Dictionary<string, HalftoneOptions> ChannelOverrides { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// ميزانية الذاكرة بالميجابايت لجلسة الفصل. 0 = المتاح فعليًا على الجهاز
    /// (<see cref="System.GC.GetGCMemoryInfo"/>). فوق السقف المحرك بيرمي
    /// <see cref="Core.SeparationMemoryBudgetException"/> برسالة واضحة قبل ما يحجز الذاكرة —
    /// مش OutOfMemoryException من النظام. الأرقام المحجوزة بتتقرأ من
    /// <see cref="SeparationResult.Memory"/> بعد الفصل.
    /// </summary>
    public int MemoryBudgetMb { get; set; }
}
