using Allam.Separation.Colors;
using Allam.Separation.Halftone;

namespace Allam.Separation.Separation;

public enum SeparationMode { FullColor, Grayscale, Duotone }

public enum ChannelKind { Underbase, Black, Color, White, Special }

/// <summary>
/// هل نطلّع فيلم الأرضية البيضا؟ زرار بثلاث حالات في الواجهة بدل ما الشرط الذكي
/// يمنعها من غير ما حد يعرف.
/// </summary>
public enum UnderbaseMode
{
    /// <summary>تلقائي (الافتراضي): تطلع لو القماش غامق، أو لو لون القماش مش محدد
    /// (الافتراضي الآمن — بنطلّعها ونحذّر بدل ما التصميم يطلع من غير أرضية).</summary>
    Auto,
    /// <summary>دايمًا: تطلع مهما كان لون القماش (المستخدم فرضها).</summary>
    Always,
    /// <summary>أبدًا: المستخدم قفلها.</summary>
    Never
}

public enum HalftoneStyle { Halftone, Solid, Mixed }

public enum BlackLevel { Skeletal, Detailed, Sharper }

public enum FilmSizeKind { A3, A4, A3Plus, A2, Custom }

public enum RotateMode { Auto, None, Rotate90 }

public enum RegistrationMarkStyle { CrossWithCircle, CrossOnly, CircleOnly }

/// <summary>White underbase: smaller than the colour artwork by the amount the operator types.</summary>
public sealed class UnderbaseOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// زرار الأرضية: تلقائي / دايمًا / أبدًا. الافتراضي تلقائي — تطلع لو القماش غامق،
    /// أو لو لون القماش مش محدد (بنطلّعها احتياطيًا مع تحذير).
    /// </summary>
    public UnderbaseMode Mode { get; set; } = UnderbaseMode.Auto;

    /// <summary>How much smaller the underbase is than the colours, in mm (0..2). Free value;
    /// 0.5 mm is the shop default, 1 mm is the heavy setting for coarse fabric.</summary>
    public double AmountMm { get; set; } = 0.5;

    /// <summary>
    /// تضييق الأرضية (choke) بالمليمتر — ده الاسم اللي بيستخدمه المستخدم في الإعدادات.
    /// نفس <see cref="AmountMm"/> بالظبط (اسم واحد للقيمة)، ومحدود بين ٠ و٢ مم.
    /// القيم المقترحة في الواجهة: ٠٫٢٥ / ٠٫٥ / ٠٫٧٥ / ١ مم.
    /// </summary>
    public double UnderbaseChokeMm
    {
        get => AmountMm;
        set => AmountMm = Math.Clamp(value, 0, 2);
    }

    /// <summary>القيم المقترحة لتضييق الأرضية في الواجهة (مم).</summary>
    public static readonly double[] ChokePresetsMm = { 0.25, 0.5, 0.75, 1.0 };
    /// <summary>Optional extra inset applied on top of <see cref="AmountMm"/>. 0 by default so
    /// the measured inset equals AmountMm exactly.</summary>
    public double ExtraChokeMm { get; set; } = 0.0;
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
    /// <summary>Pick solid / halftone / mixed from the channel's own coverage instead of forcing
    /// one style on every screen. On by default: a screen that is solid everywhere prints solid,
    /// and a screen that carries a shade prints as dots.</summary>
    public bool AutoStyle { get; set; } = true;
    /// <summary>Null means "pick the safe angle for this ink".</summary>
    public double? AngleDegrees { get; set; }
    public HalftoneStyle Style { get; set; } = HalftoneStyle.Halftone;
    /// <summary>تحت النسبة دي النقطة مش هتحمل على الشبلونة، فالبكسل بيتشال (الافتراضي ٢٪).</summary>
    public double MinDotPercent { get; set; } = HalftoneSettings.DefaultMinDotPercent;
    /// <summary>فوق النسبة دي النقطة بتتقفل وبتتطبع مساحة سادة (الافتراضي ٩٥٪).</summary>
    public double MaxDotPercent { get; set; } = HalftoneSettings.DefaultMaxDotPercent;
    /// <summary>تضخيم النقطة على القماش (٪) اللي منحنى الدرجات بيعوّضه. ٢٠ = ٥٠٪ فيلم بتطبع ٧٠٪.</summary>
    public double DotGainPercent { get; set; } = HalftoneSettings.DefaultDotGainPercent;
    /// <summary>قوة النقطة (٥٠–٢٠٠٪): ١٠٠ = تعويض المنحنى بالظبط، فوقها نقط أكبر وحبر أتقل،
    /// وتحتها نقط أنعم وتفاصيل أدق.</summary>
    public double DotStrengthPercent { get; set; } = HalftoneSettings.DefaultDotStrengthPercent;
    /// <summary>منحنى جاهز: <c>linear</c> / <c>fabric-15</c> / <c>fabric-20</c> / <c>fabric-25</c>.
    /// فاضي = المنحنى من <see cref="DotGainPercent"/>.</summary>
    public string? ToneCurvePreset { get; set; }
    /// <summary>قياسات من طبوعة تجريبية (فيلم٪ ← مطبوع٪). لو موجودة بتغلب المنحنى الجاهز.</summary>
    public List<TonePoint>? ToneCurvePoints { get; set; }
    /// <summary>ينزّل عدد الخطوط تلقائيًا لو الطلب أعلى من قدرة الشبلونة.</summary>
    public bool AutoLpiFromMesh { get; set; } = true;
    /// <summary>أقل نسبة خيوط شبلونة لكل خط هافتون (٣٫٥ هي قاعدة الورش).</summary>
    public double MinMeshToLpiRatio { get; set; } = MeshScreen.MinMeshToLpiRatio;

    /// <summary>المنحنى النهائي: القياسات لو موجودة، وإلا المنحنى الجاهز، وإلا تضخيم النقطة.</summary>
    public ToneCurve ResolveCurve()
    {
        if (ToneCurvePoints is { Count: >= 2 })
            return ToneCurve.FromPoints(ToneCurvePoints.Select(p => (p.FilmPercent, p.PrintedPercent)));

        return ToneCurvePreset?.Trim().ToLowerInvariant() switch
        {
            "linear" or "none" or "off" => ToneCurve.Linear,
            "fabric-15" or "15" => ToneCurve.FromGain(15),
            "fabric-25" or "25" => ToneCurve.FromGain(25),
            _ => ToneCurve.FromGain(DotGainPercent),
        };
    }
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
    /// <summary>
    /// تضخيم النقطة (٪) — المكان الرسمي بقى <see cref="HalftoneOptions.DotGainPercent"/>.
    /// القيمة دي لسه بتتحسب لو اتحطت (للتوافق مع النداءات القديمة)، وإلا بتتجاهل.
    /// </summary>
    public double DotGainPercent { get; set; }

    /// <summary>
    /// الفيلم بيتطبع معكوس (mirror) عشان يتحط على الشبلونة والحبر لتحت، والشبلونة تتعرّض
    /// من الناحية التانية. ده اللي بيحصل في الشغل الحقيقي: أفلام محمد نفسها معكوسة.
    /// </summary>
    public bool MirrorForExposure { get; set; } = true;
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
    private Rgb _color = Rgb.White;

    /// <summary>
    /// لون القماش. القيمة الافتراضية أبيض للعرض، لكن <see cref="IsColorSpecified"/> بيفضل
    /// false لحد ما حد يحطّها صريح (من أمر الشغل أو من الواجهة).
    /// </summary>
    public Rgb Color
    {
        get => _color;
        set
        {
            _color = value;
            IsColorSpecified = true;
        }
    }

    /// <summary>true لما لون القماش يتحطّ صريح (من أمر الشغل <c>GarmentColor</c> أو من الواجهة).</summary>
    public bool IsColorSpecified { get; private set; }

    /// <summary>
    /// لون القماش كبارامتر صريح في أمر الشغل: <c>null</c> معناها «مش محدد»،
    /// وساعتها الأرضية تطلع تلقائي مع تحذير.
    /// </summary>
    public Rgb? GarmentColor
    {
        get => IsColorSpecified ? _color : null;
        set
        {
            if (value is null)
            {
                IsColorSpecified = false;
                _color = Rgb.White;
            }
            else
            {
                Color = value.Value;
            }
        }
    }

    /// <summary>Legacy على/أوف للشرط الذكي. مسيطر عليه بـ<see cref="UnderbaseOptions.Mode"/>؛
    /// لو اتحطّ false وMode = Auto بيتعامل معاه كـNever.</summary>
    public bool AutoUnderbase { get; set; } = true;
}

public sealed partial class SeparationOptions
{
    public SeparationMode Mode { get; set; } = SeparationMode.FullColor;
    /// <summary>
    /// التقييم الذاتي وإعادة المحاولة: المحرك بيقيس نتيجته بنفسه ويعيد المحاولة لو الدرجة
    /// وطيت. الإعدادات في <see cref="QualityOptions"/>.
    /// </summary>
    public QualityOptions Quality { get; set; } = new();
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

    /// <summary>يقفل الفتحات والفواصل الرفيعة في كل قناة بـclosing بالـreconstruction.
    /// مفتوح افتراضيًا — الحلقة الرفيعة ما تتقطعش في الفيلم.</summary>
    public bool CloseGapsByReconstruction { get; set; } = true;

    /// <summary>أقصى عرض فتحة تتقفل (مم). ٠٫١٥ مم ≈ نص بكسل عند ٣٠٠ DPI.</summary>
    public double CloseGapMm { get; set; } = 0.15;

    /// <summary>حد أدنى لسُمك الخط (مم) للقنوات الملوّنة والأسود، بـ<b>opening</b> مش closing:
    /// التفاصيل الأرفع بترجع متخنّة للحد الأدنى، والباقي ما بيتغيّرش. الأبيض مستثنى.</summary>
    public double MinStrokeMm { get; set; } = 0.15;

    /// <summary>القيم المقترحة لحد أدنى سُمك الخط في الشاشة (مم).</summary>
    public static readonly double[] MinStrokePresetsMm = { 0, 0.1, 0.15, 0.2, 0.3 };

    /// <summary>عمق تمريرة الحافة (بكسل): البكسل الأبيض المحصور بين حبرين بيرجع للحبر.</summary>
    public int FringeDepthPx { get; set; } = 1;

    /// <summary>Trapping تحت الحروف: القناة اللي بتطبع الأول بتاخد شريط حوالين شكلها
    /// اللي فوقه حبر لاحق. مفتوح افتراضيًا بطلب محمد.</summary>
    public bool TrapUnder { get; set; } = true;

    /// <summary>عرض شريط الـtrap (مم).</summary>
    public double TrapMm { get; set; } = 0.1;

    /// <summary>despeckle: شيل الأجزاء المتصلة الأصغر من <see cref="DespeckleMinAreaMm2"/>
    /// من كل قناة (نويز المسح والـanti-aliasing). مفتوح افتراضيًا.</summary>
    public bool Despeckle { get; set; } = true;

    /// <summary>أقل مساحة جزء يتحسب حبر (مم²).</summary>
    public double DespeckleMinAreaMm2 { get; set; } = 0.5;

    /// <summary>القناة البيضا بتتنضف بطريقة أهدى: بيتشال بس الجزء اللي مالهوش جار في نفس
    /// القناة في النطاق ده (مم) — يعني النقط المعزولة، مش أجزاء من حرف.</summary>
    public double DespeckleIsolationMm { get; set; } = 2.0;

    /// <summary>حد أمان: لو الديسبيكل هيشيل أكتر من النسبة دي من مساحة القناة، بيتخطّاها
    /// ويتحط تحذير <c>DESPECKLE_SKIPPED_STIPPLE</c>. النسبة دي هي اللي بتفرّق بين
    /// نويز JPEG (بيتشال) وقناة مبنية من نقط صغيرة زي الستيبل أو الهافتون (بتتساب).</summary>
    public double DespeckleMinRemainingPercent { get; set; } = 20.0;

    /// <summary>قناة شقيقة (زي «Red 2») أقل من النسبة دي من التصميم بتندمج في القناة الأم.
    /// ٢٪: شبلونة زيادة لـ٠٫٦٪ من المساحة مش هتتشاف على القماش.</summary>
    public double MergeSiblingMaxSharePercent { get; set; } = 2.0;

    /// <summary>القناة البيضا مبتتنضفش تلقائيًا أبدًا: شظاياها على التصاميم قليلة الدقة هي
    /// الحروف نفسها. لو عددها فوق الرقم ده بيطلع تحذير للمشغّل يقرر.</summary>
    public int WhiteDetailWarningComponents { get; set; } = 200;

    /// <summary>قناة فيها أكتر من العدد ده من الأجزاء و<see cref="DustAreaSharePercent"/>+
    /// من مساحتها في أجزاء أصغر من <see cref="DespeckleMinAreaMm2"/> = غبار، مش شبلونة.</summary>
    public int DustMinComponents { get; set; } = 300;

    /// <summary>نسبة المساحة في الأجزاء الصغيرة اللي تخلّي القناة «غبار».</summary>
    public double DustAreaSharePercent { get; set; } = 50;
}
