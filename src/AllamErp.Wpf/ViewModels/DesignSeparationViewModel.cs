using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Halftone;
using Allam.Separation.Import;
using Allam.Separation.Output;
using Allam.Separation.Quality;
using Allam.Separation.Separation;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Infrastructure.Services;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>قناة في نتايج الفصل — صف العرض اللي بيتعرض قبل الحفظ.</summary>
public sealed record SeparationChannelRow(
    int PressOrder,
    string OrderLabel,
    string Name,
    string KindLabel,
    string InkHex,
    Brush InkBrush,
    string TechLine,
    string ToneLine,
    bool IsHalftone,
    ImageSource? Preview,
    string? PreviewPath,
    ImageSource? Before = null,
    ImageSource? After = null,
    bool Tonal = false)
{
    /// <summary>اسم مختصر لاختيار القناة في قائمة «قبل/بعد».</summary>
    public string PickLabel => $"{OrderLabel} · {Name}";
}

/// <summary>اختيار الشبلونة في الواجهة: «مش محددة» بترجع <see cref="LinesPerCm"/> = null.</summary>
public sealed record MeshChoice(string Label, double? LinesPerCm);

/// <summary>شكل النقطة — الاسم العربي من المحرك نفسه عشان مفيش نص بيتكتب مرتين.</summary>
public sealed record ShapeChoice(DotShape Shape, string Label);

/// <summary>منحنى الدرجات: مفاتيح المحرك زي ما هي، و«قياسات»/«حسب الرقم» بيتحلّوا في الشاشة.</summary>
public sealed record ToneCurveChoice(string Key, string Label);

/// <summary>
/// صف زاوية شبلونة في «متقدم». الزاوية اللي المستخدم بيكتبها بتتخزن كـoverride على القناة
/// وبتتطبق في الفصل الجاي — النتيجة الحالية مش بتتغيّر، عشان الفيلم اللي اتولد يفضل هو هو.
/// </summary>
public sealed partial class ChannelAngleRow : ObservableObject
{
    private readonly Action<ChannelAngleRow> _edited;
    private bool _quiet;

    public ChannelAngleRow(string name, string label, double autoAngle, bool tonal, Action<ChannelAngleRow> edited)
    {
        Name = name;
        Label = label;
        AutoAngle = autoAngle;
        AutoTonal = tonal;
        _edited = edited;
        _quiet = true;
        AngleText = Format(autoAngle);
        Tonal = tonal;
        _quiet = false;
    }

    public string Name { get; }
    public string Label { get; }

    /// <summary>القناة طلعت تونال (تدرّج) ولا صلبة في آخر فصل — نقطة بداية المفتاح.</summary>
    public bool AutoTonal { get; }
    /// <summary>
    /// القناة تونال ولا صلبة. الافتراضي إن السبوت صلب، واللي محتاج تنزيل لون على قناة
    /// معيّنة بيفتحها من هنا بالاسم — القرار بيتطبق في الفصل الجاي زي الزاوية بالظبط.
    /// </summary>
    [ObservableProperty] private bool tonal;

    partial void OnTonalChanged(bool value)
    {
        if (_quiet) return;
        _edited(this);
    }

    /// <summary>يرجّع المفتاح لحالة المحرك من غير ما يسجّل اختيار.</summary>
    public void ResetTonal()
    {
        _quiet = true;
        Tonal = AutoTonal;
        _quiet = false;
    }

    /// <summary>الزاوية اللي المحرك طلعها في آخر فصل — مرجع «إرجاع الزوايا للتلقائي».</summary>
    public double AutoAngle { get; }

    [ObservableProperty] private string angleText = string.Empty;

    partial void OnAngleTextChanged(string value)
    {
        if (_quiet) return;
        _edited(this);
    }

    /// <summary>يرجّع الخانة لزاوية المحرك من غير ما يسجّل override.</summary>
    public void ResetToAuto()
    {
        _quiet = true;
        AngleText = Format(AutoAngle);
        _quiet = false;
    }

    private static string Format(double angle) => angle.ToString("0.#", CultureInfo.InvariantCulture);
}

public sealed record SeparationDesignOption(int Id, string Label, string FilePath);
public sealed record SeparationJobOption(int Id, string Label);
public sealed record SavedSeparationItem(string Title, string Details);

/// <summary>
/// فصل تصميمات السلك سكرين: رفع التصميم، اختيار عدد الألوان، معاينة كل قناة قبل الحفظ،
/// ترتيب البرس (الأسود آخر لون افتراضيًا)، تحذير التدرّج، وحفظ الفصل مربوطًا بالرسمة وأمر التشغيل.
/// المحرك في <c>Allam.Separation</c> — الشاشة بتستدعيه زي ما هو.
/// </summary>
public sealed partial class DesignSeparationViewModel : ObservableObject
{
    private static readonly string[] SupportedExtensions = { ".png", ".jpg", ".jpeg", ".svg", ".pdf" };
    private static readonly string[] UnsupportedVectorExtensions = { ".ai", ".eps", ".cdr", ".tif", ".tiff" };

    private readonly DesignLibraryService _library;
    private readonly DesignSeparationService _separations;
    private readonly AppDbContext _db;

    private SeparationResult? _result;
    private string? _workFolder;
    private string? _compositePath;
    private string? _sourcePath;
    private string? _proofPath;
    private GradientReport? _gradient;
    /// <summary>زوايا المستخدم لكل قناة (اسم القناة ← زاوية). بتتحط كـoverride على المحرك.</summary>
    private readonly Dictionary<string, double> _angleOverrides = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>تونال/صلب لكل قناة بالاسم — القرار اللي المشغّل خده من صف الشبلونة.</summary>
    private readonly Dictionary<string, bool> _tonalOverrides = new(StringComparer.OrdinalIgnoreCase);
    private bool _syncingCurve;

    private const string MeasuredCurveKey = "measured";
    private const string CustomCurveKey = "custom";

    /// <summary>أكواد تحذيرات المحرك اللي تخص الهافتون — بتتعرض في بلوك التقرير مش في قائمة التحذيرات العامة.</summary>
    private static readonly HashSet<string> HalftoneWarningCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "DOT_LOSS", "DOT_CLIP", "TONE_CURVE", "LPI_FROM_MESH", "CHANNEL_NEAR_DUPLICATE",
    };

    public DesignSeparationViewModel(DesignLibraryService library, DesignSeparationService separations,
        AppDbContext db)
    {
        _library = library;
        _separations = separations;
        _db = db;

        // الافتراضي: نفس منحنى الورشة (٢٠٪ انتشار) وشكل النقطة الدائري و«مش محددة» للشبلونة.
        SelectedToneCurve = ToneCurveOptions.FirstOrDefault(option => option.Key == "fabric-20")
                            ?? ToneCurveOptions.FirstOrDefault();
        SelectedShape = ShapeOptions.FirstOrDefault(option => option.Shape == DotShape.Round)
                        ?? ShapeOptions.FirstOrDefault();
        SelectedMesh = MeshOptions.FirstOrDefault();
        RefreshHalftoneHints();
    }

    public ObservableCollection<SeparationDesignOption> Designs { get; } = new();
    public ObservableCollection<SeparationJobOption> Jobs { get; } = new();
    public ObservableCollection<SeparationChannelRow> Channels { get; } = new();
    public ObservableCollection<string> Warnings { get; } = new();
    /// <summary>مشاكل الجودة اللي المحرك لقاها في نتيجته — كل واحدة في سطر.</summary>
    public ObservableCollection<string> QualityFindings { get; } = new();
    public ObservableCollection<SavedSeparationItem> Saved { get; } = new();

    [ObservableProperty] private SeparationDesignOption? selectedDesign;
    [ObservableProperty] private SeparationJobOption? selectedJob;
    // ٠ = تلقائي: الفصل هو اللي يحدد عدد الألوان من التصميم، مش العكس.
    [ObservableProperty] private string colorsCount = "0";
    [ObservableProperty] private string selectedDpi = "600";
    [ObservableProperty] private string garmentColorHex = "#FFFFFF";
    [ObservableProperty] private string underbaseMm = "0.5";
    /// <summary>تضخيم النقطة في السكرين (٪). الافتراضي ٠ — القيمة الحقيقية بتتقاس على
    /// الشبلونة والقماش، فبتتظبط من هنا مش من الكود.</summary>
    [ObservableProperty] private string dotGainPercent = "20";
    /// <summary>قيم تضييق الأرضية المسموحة (مم) — ٠.٥ هي الافتراضي المعتمد.</summary>
    public IReadOnlyList<string> UnderbaseOptions { get; } = new[] { "0.25", "0.5", "0.75", "1" };

    [ObservableProperty] private bool blackLast = true;
    /// <summary>«جودة أعلى»: المحرك يعيد المحاولة لو الدرجة وطيت — أبطأ، فمطفية افتراضيًا.</summary>
    [ObservableProperty] private bool highQuality;

    // ==================== حالة الفصل: معاينة لحد ما تتعمل تجربة طباعة ====================

    /// <summary>الفصل المحفوظ اللي الشاشة شغالة عليه — التجربة بتتسجل عليه.</summary>
    private int? _savedSeparationId;

    /// <summary>معاينة = الفصل اتحفظ بس مااتطبعش على قماش. جاهز للطباعة = فيه تجربة طباعة ناجحة.</summary>
    [ObservableProperty] private bool isPrintReady;
    [ObservableProperty] private bool hasSavedSeparation;
    [ObservableProperty] private string statusBadge = "معاينة";
    [ObservableProperty] private string trialFabric = "قطن";
    [ObservableProperty] private string trialGarmentColor = "#FFFFFF";
    [ObservableProperty] private string trialResult = "طاب تمام";
    [ObservableProperty] private string trialNotes = string.Empty;
    [ObservableProperty] private string trialSummary = string.Empty;
    [ObservableProperty] private bool hasTrialSummary;

    public string[] TrialResultOptions { get; } = { "طاب تمام", "محتاج تعديل" };

    // ==================== تكلفة التجهيز اللي الفصل بيضيفها لقسم السلك سكرين ====================

    /// <summary>سعر الفيلم للشبلونة وسعر الإيمولشن للشبلونة — إدخال المشغّل، بيتحفظ في الإعدادات.</summary>
    [ObservableProperty] private string filmCostPerScreen = string.Empty;
    [ObservableProperty] private string emulsionCostPerScreen = string.Empty;

    /// <summary>وزن الحبر للسم² عند ١٠٠٪ — بيتحفظ في `Printing.InkGramsPerCm2` ويقراه السلك سكرين.</summary>
    [ObservableProperty] private string inkGramsPerCm2 = string.Empty;
    [ObservableProperty] private string prepCostLine = string.Empty;
    [ObservableProperty] private bool hasPrepCost;

    private const string FilmCostKey = "Separation.FilmCostPerScreen";
    private const string EmulsionCostKey = "Separation.EmulsionCostPerScreen";

    /// <summary>
    /// وزن الحبر للسم الواحد عند تغطية ١٠٠٪ — مفتاح مشترك مع قسم السلك سكرين، فالرقم اللي
    /// الفصل بيحسب بيه هو نفسه اللي القسم بيحسب بيه تكلفة الحبر. لو المفتاح فاضي بنستخدم
    /// قيمة بداية (٠٫٠١٢ جم/سم²) لحد ما المشغّل يقيس ويعدّل.
    /// </summary>
    private const string InkGramsKey = "Printing.InkGramsPerCm2";
    private const double InkGramsFallback = 0.012;

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string statusText = "اختار تصميم وابدأ الفصل.";
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private bool hasResult;
    [ObservableProperty] private bool hasGradientWarning;
    [ObservableProperty] private string gradientWarning = string.Empty;
    [ObservableProperty] private string sourceLabel = "مفيش تصميم مختار";
    [ObservableProperty] private ImageSource? compositePreview;
    [ObservableProperty] private string resultSummary = string.Empty;
    [ObservableProperty] private bool hasQuality;
    [ObservableProperty] private string qualityScore = string.Empty;
    [ObservableProperty] private string qualitySummary = string.Empty;
    [ObservableProperty] private bool hasDiagnostics;
    /// <summary>قراية التصميم قبل الفصل: الدقة الحقيقية ونوع التصميم.</summary>
    [ObservableProperty] private string diagnosticsText = string.Empty;

    // ===== الهافتون: الأساسي (٤ حقول بس) =====
    /// <summary>الشبلونات المعروفة + «مش محددة» — القيم من محرك الفصل نفسه.</summary>
    public IReadOnlyList<MeshChoice> MeshOptions { get; } = BuildMeshChoices();

    /// <summary>عدد الخطوط: «تلقائي» = ٤٥ الورشة والمحرك ينزّلها لو الشبلونة أضعف، أو رقم صريح.</summary>
    public IReadOnlyList<string> LpiOptions { get; } = new[] { "تلقائي", "35", "45", "55", "65" };

    /// <summary>أشكال النقط بأسمائها العربية من <see cref="HalftoneSettings.Shapes"/>.</summary>
    public IReadOnlyList<ShapeChoice> ShapeOptions { get; } = HalftoneSettings.Shapes
        .Select(shape => new ShapeChoice(shape, HalftoneSettings.ShapeName(shape))).ToList();

    /// <summary>منحنيات الدرجات: الجاهزة من المحرك + قياسات الطبوعة + «حسب رقم الانتشار».</summary>
    public IReadOnlyList<ToneCurveChoice> ToneCurveOptions { get; } = BuildToneCurveChoices();

    [ObservableProperty] private MeshChoice? selectedMesh;
    [ObservableProperty] private string selectedLpi = "تلقائي";
    [ObservableProperty] private ShapeChoice? selectedShape;
    /// <summary>قوة النقطة (٥٠–٢٠٠٪): ١٠٠ = زي التصميم، فوقها نقط أكبر وحبر أتقل.</summary>
    [ObservableProperty] private double dotStrengthPercent = HalftoneSettings.DefaultDotStrengthPercent;
    [ObservableProperty] private bool hasMeshSafeLpi;
    [ObservableProperty] private string meshSafeLpiText = string.Empty;
    [ObservableProperty] private bool hasLpiWarning;
    [ObservableProperty] private string lpiWarning = string.Empty;

    // ===== متقدم =====
    [ObservableProperty] private string minDotPercent = "2";
    [ObservableProperty] private string maxDotPercent = "95";
    [ObservableProperty] private ToneCurveChoice? selectedToneCurve;
    [ObservableProperty] private string tonePoint10 = "16";
    [ObservableProperty] private string tonePoint25 = "39";
    [ObservableProperty] private string tonePoint50 = "70";
    [ObservableProperty] private string tonePoint75 = "89";
    [ObservableProperty] private bool isMeasuredCurve;

    /// <summary>أقل نسبة خيوط شبلونة لكل خط هافتون — القاعدة اللي المحرك بيمشي عليها.</summary>
    public string MinRatioCaption => $"أقل نسبة خيوط/خطوط: {MeshScreen.MinMeshToLpiRatio:0.#}";

    /// <summary>زوايا الشبلونات في «متقدم» — بتتبني من نتيجة الفصل الأخير.</summary>
    public ObservableCollection<ChannelAngleRow> ChannelAngles { get; } = new();
    [ObservableProperty] private bool hasChannelAngles;

    /// <summary>القناة المختارة لمعاينة «قبل/بعد» — بتختار من قائمة القنوات بعد الفصل.</summary>
    [ObservableProperty] private SeparationChannelRow? selectedChannel;
    [ObservableProperty] private bool hasChannelComparison;
    [ObservableProperty] private string channelComparisonTitle = string.Empty;

    /// <summary>مكان سقوط الطبعة من بطاقة الرسمة — بيتطبع على ورقة المحضر.</summary>
    [ObservableProperty] private string placementLabel = "مكان السقوط مش محدد";

    // ===== تقرير الهافتون وورقة البروفة =====
    /// <summary>سطر لكل شبلونة من <see cref="HalftoneQuality.Describe"/>.</summary>
    public ObservableCollection<string> HalftoneReport { get; } = new();
    /// <summary>تحذيرات النقط والمنحنى والشبلونة اللي تخص الهافتون.</summary>
    public ObservableCollection<string> HalftoneNotes { get; } = new();
    [ObservableProperty] private bool hasHalftoneReport;
    [ObservableProperty] private ImageSource? proofThumbnail;
    [ObservableProperty] private bool hasProof;
    [ObservableProperty] private string proofText = string.Empty;

    // ===== مقاس الفيلم =====
    /// <summary>عرض الطباعة الحقيقي على القماش بالمليمتر — هو اللي بيحدد مقاس الفيلم، مش دقة الملف.</summary>
    [ObservableProperty] private string printWidthMm = "280";
    /// <summary>ورق الفيلم: «تلقائي» = أصغر ورق يدخل العرض، أو مقاس صريح.</summary>
    [ObservableProperty] private string selectedFilmSheet = "تلقائي";

    /// <summary>الفيلم بيتطبع معكوس للتعريض — ده اللي بيحصل على الشبلونة فعلًا.</summary>
    [ObservableProperty] private bool mirrorFilms = true;
    public string[] FilmSheetOptions { get; } = { "تلقائي", "A3", "A3+", "A2" };

    // ===== تحبير تحت الحروف (underlap) =====
    /// <summary>القناة اللي بتطبع الأول بتتوسّع شوية تحت اللي بعدها — لو الريجستري زحلق
    /// مايبانش خط أبيض بين اللونين. مفتوح افتراضيًا بطلب محمد.</summary>
    [ObservableProperty] private bool underlap = true;
    /// <summary>مقدار التوسيع بالمليمتر (٠–١).</summary>
    [ObservableProperty] private string underlapMm = "0.1";
    [ObservableProperty] private bool hasTrapSummary;
    /// <summary>سطر التقرير: التحبير مفعّل ولا مقفول وبكام.</summary>
    [ObservableProperty] private string trapSummary = string.Empty;

    public string[] DpiOptions { get; } = { "300", "600" };

    public bool NotBusy => !IsBusy;

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(NotBusy));

    partial void OnSelectedMeshChanged(MeshChoice? value)
    {
        RefreshHalftoneHints();
        QueueHalftoneSave();
    }

    partial void OnSelectedLpiChanged(string value)
    {
        RefreshHalftoneHints();
        QueueHalftoneSave();
    }

    partial void OnSelectedToneCurveChanged(ToneCurveChoice? value)
    {
        IsMeasuredCurve = value?.Key == MeasuredCurveKey;
        if (_syncingCurve || value is null) return;

        // المنحنيات الجاهزة بتسحب رقم الانتشار معاها عشان الرقم والمنحنى ما يتناقضوش.
        switch (value.Key)
        {
            case "fabric-15": SetDotGain("15"); break;
            case "fabric-20": SetDotGain("20"); break;
            case "fabric-25": SetDotGain("25"); break;
        }

        QueueHalftoneSave();
    }

    partial void OnDotGainPercentChanged(string value)
    {
        if (_syncingCurve) return;

        // المستخدم كتب رقم بإيده: المنحنى بقى «حسب الرقم» مش الجاهز، وإلا الرقم مش هيأثر في حاجة.
        if (SelectedToneCurve is { } current && current.Key.StartsWith("fabric", StringComparison.Ordinal))
            SelectToneCurve(CustomCurveKey);

        QueueHalftoneSave();
    }

    // أي تعديل في إعدادات الهافتون بيتحفظ على الديسك — مش بس بعد فصل ناجح.
    partial void OnSelectedShapeChanged(ShapeChoice? value) => QueueHalftoneSave();
    partial void OnDotStrengthPercentChanged(double value) => QueueHalftoneSave();
    partial void OnMinDotPercentChanged(string value) => QueueHalftoneSave();
    partial void OnMaxDotPercentChanged(string value) => QueueHalftoneSave();
    partial void OnTonePoint10Changed(string value) => QueueHalftoneSave();
    partial void OnTonePoint25Changed(string value) => QueueHalftoneSave();
    partial void OnTonePoint50Changed(string value) => QueueHalftoneSave();
    partial void OnTonePoint75Changed(string value) => QueueHalftoneSave();
    partial void OnUnderlapChanged(bool value) => QueueHalftoneSave();
    partial void OnUnderlapMmChanged(string value) => QueueHalftoneSave();

    partial void OnSelectedDesignChanged(SeparationDesignOption? value)
    {
        if (value is null) return;
        _sourcePath = value.FilePath;
        SourceLabel = $"{value.Label} — {Path.GetFileName(value.FilePath)}";
        _ = LoadDesignDetailsAsync(value);
    }

    /// <summary>
    /// تفاصيل الرسمة بتتحمّل واحدة ورا التانية. زمان كانت تلات مهام بتشتغل في نفس اللحظة على نفس
    /// الـDbContext، فساعات واحدة تلاقي التانية لسه شغالة وترمي
    /// «A second operation was started on this context instance» — وأول ما حد يفتح الشاشة
    /// كان بيطلع بانر خطأ أحمر بدل ما الشاشة تشتغل. الترتيب ده بيشيل السباق من غير ما نغيّر أي بيانات.
    /// </summary>
    private async Task LoadDesignDetailsAsync(SeparationDesignOption option)
    {
        try
        {
            await LoadDiagnosticsAsync(option.FilePath);
            await LoadPlacementAsync(option.Id);
            await LoadSavedAsync();
        }
        catch (Exception ex)
        {
            // البيانات اللي فشلت بتتقال في رسالة على الشاشة، مش ببانر خطأ بيمنع الشغل.
            Message = $"تعذّر تحميل تفاصيل الرسمة: {ex.Message}";
            HasMessage = true;
        }
    }

    /// <summary>مكان السقوط من بطاقة الرسمة — جزء من ورقة المحضر، مش معلومة مخترعة.</summary>
    private async Task LoadPlacementAsync(int designId)
    {
        try
        {
            var placement = await _db.Designs.AsNoTracking()
                .Where(d => d.Id == designId)
                .Select(d => d.Placement)
                .FirstOrDefaultAsync();
            PlacementLabel = string.IsNullOrWhiteSpace(placement) ? "مكان السقوط مش محدد" : placement!;
        }
        catch (Exception)
        {
            PlacementLabel = "مكان السقوط مش محدد";
        }
    }

    partial void OnSelectedChannelChanged(SeparationChannelRow? value)
    {
        HasChannelComparison = value?.Before is not null && value.After is not null;
        ChannelComparisonTitle = value is null
            ? string.Empty
            : $"{value.OrderLabel} · {value.Name} — {value.TechLine}";
    }

    partial void OnFilmCostPerScreenChanged(string value) => RefreshPrepCost();
    partial void OnEmulsionCostPerScreenChanged(string value) => RefreshPrepCost();

    public async Task LoadAsync()
    {
        // إعدادات الهافتون المحفوظة بترجع الأول، عشان اللي بيفتح الشاشة يلاقي آخر شغل مش الافتراضي.
        await LoadHalftoneSettingsAsync();
        await LoadPrepCostAsync();

        Designs.Clear();
        var designs = await _library.SearchAsync(null, null);
        foreach (var design in designs)
            Designs.Add(new SeparationDesignOption(design.Id, $"{design.Name} · {design.Code} · نسخة {design.Version}",
                design.FilePath));

        Jobs.Clear();
        var jobs = await _db.PrintingJobs.AsNoTracking().Where(j => !j.IsDeleted)
            .OrderByDescending(j => j.Id).Take(200)
            .Select(j => new { j.Id, j.JobNumber, j.DesignName, j.QtyRequired })
            .ToListAsync();
        foreach (var job in jobs)
            Jobs.Add(new SeparationJobOption(job.Id,
                $"{job.JobNumber} — {job.DesignName ?? "بلا رسمة"} — {job.QtyRequired} قطعة"));

        SelectedDesign ??= Designs.FirstOrDefault();
        await LoadSavedAsync();
    }

    private async Task LoadSavedAsync()
    {
        Saved.Clear();
        var rows = await _separations.ListAsync(SelectedDesign?.Id);
        foreach (var row in rows)
        {
            var job = row.JobNumber is null ? "بلا أمر" : $"أمر {row.JobNumber}";
            Saved.Add(new SavedSeparationItem(
                $"{row.DesignName} · {row.ChannelCount} قنوات · {row.Dpi:0} DPI",
                $"{(row.PrintReady ? "جاهز للطباعة" : "معاينة")} · {job} · {row.CreatedAt} · حبر {row.InkGrams:0.00} جم" +
                (string.IsNullOrWhiteSpace(row.Warnings) ? string.Empty : " · فيه تحذيرات")));
        }
    }

    [RelayCommand]
    private void PickFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "اختار ملف التصميم",
            Filter = "تصميمات|*.png;*.jpg;*.jpeg;*.svg;*.pdf;*.ai;*.eps;*.tif;*.tiff|كل الملفات|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true) return;

        LoadSource(dialog.FileName);
    }

    /// <summary>تحميل ملف تصميم من مسار مباشرة (سحب وإفلات، أو أداة اللقطات) من غير ديالوج.</summary>
    public void LoadSource(string path)
    {
        _sourcePath = path;
        SelectedDesign = null;
        SourceLabel = Path.GetFileName(path);
        Message = string.Empty;
        HasMessage = false;
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        if (IsBusy) return;

        var path = _sourcePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Fail("اختار رسمة من المكتبة أو ملف تصميم الأول.");
            return;
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (UnsupportedVectorExtensions.Contains(extension))
        {
            Fail($"صيغة {extension} مش بتتقري في المحرك — صدّرها PDF أو PNG الأول وارفعها.");
            return;
        }

        if (!SupportedExtensions.Contains(extension))
        {
            Fail($"صيغة {extension} مش مدعومة في الفصل.");
            return;
        }

        var colors = ParseInt(ColorsCount, 0, 0, 16);
        var dpi = ParseDouble(SelectedDpi, 600, 150, 1200);
        var garment = ParseColor(GarmentColorHex, Rgb.White);
        var underbase = ParseDouble(UnderbaseMm, 0.2, 0, 2);
        var halftone = CurrentHalftone();

        IsBusy = true;
        HasMessage = false;
        HasResult = false;
        HasGradientWarning = false;
        Channels.Clear();
        Warnings.Clear();
        QualityFindings.Clear();
        HalftoneReport.Clear();
        HalftoneNotes.Clear();
        HasHalftoneReport = false;
        HasQuality = false;
        CompositePreview = null;
        ClearProof();
        _result = null;
        _gradient = null;
        StatusText = $"بفصل التصميم على {colors} ألوان بدقة {dpi:0} DPI… (بياخد وقت على التصاميم الكبيرة)";

        try
        {
            var trapMm = ParseDouble(UnderlapMm, 0.1, 0, 1);
            var run = await Task.Run(() => Separate(path, extension, colors, dpi, BlackLast, garment, underbase, halftone, HighQuality,
                ParseDouble(PrintWidthMm, 280, 10, 2000), SelectedFilmSheet, Underlap, trapMm,
                new Dictionary<string, bool>(_tonalOverrides, StringComparer.OrdinalIgnoreCase),
                ParseDouble(InkGramsPerCm2, InkGramsFallback, 0.0001, 1), MirrorFilms));

            _result = run.Result;
            _gradient = run.Gradient;
            _workFolder = run.Folder;
            _compositePath = run.CompositePath;

            // تحذيرات الهافتون بتتعرض في بلوك التقرير مع سطر كل شبلونة، مش مبعترة في القائمة العامة.
            foreach (var warning in run.Result.Warnings)
            {
                if (HalftoneWarningCodes.Contains(warning.Code)) HalftoneNotes.Add(warning.Message);
                else Warnings.Add(warning.Message);
            }

            var designArea = (double)run.Result.DesignWidthPx * run.Result.DesignHeightPx;
            var reports = new Dictionary<string, HalftoneChannelReport>(StringComparer.OrdinalIgnoreCase);
            foreach (var report in run.Result.Halftone) reports[report.Channel] = report;

            var index = 0;
            foreach (var channel in run.Result.Channels.OrderBy(c => c.PressOrder))
            {
                var previewPath = index < run.ChannelPaths.Count ? run.ChannelPaths[index] : null;
                index++;

                reports.TryGetValue(channel.Name, out var report);
                var isHalftone = report?.Halftone ?? channel.Style != HalftoneStyle.Solid;
                var coverage = channel.CoveragePercentOfDesign(designArea);
                run.Details.TryGetValue(channel.PressOrder, out var detail);

                Channels.Add(new SeparationChannelRow(
                    channel.PressOrder,
                    channel.PressOrder.ToString("00", CultureInfo.InvariantCulture),
                    channel.Name,
                    KindLabel(channel.Kind),
                    channel.InkColor.ToHex(),
                    BrushOf(channel.InkColor),
                    isHalftone
                        ? $"زاوية {channel.AngleDegrees:0.#}° · LPI {channel.Lpi:0} · تغطية {coverage:0.0}٪"
                        : $"سادة · تغطية {coverage:0.0}٪",
                    isHalftone && report is not null
                        ? $"نقط {report.CutoffTonePercent:0.#}–{report.SolidTonePercent:0.#}٪ · أصغر نقطة {report.SmallestDotMm:0.00} مم"
                        : string.Empty,
                    isHalftone,
                    LoadImage(previewPath),
                    previewPath,
                    detail.Before is null ? null : LoadImage(detail.Before),
                    detail.After is null ? null : LoadImage(detail.After),
                    isHalftone));
            }

            foreach (var report in run.Result.Halftone)
                HalftoneReport.Add(HalftoneQuality.Describe(report));
            HasHalftoneReport = HalftoneReport.Count > 0;
            BuildAngleRows(run.Result);

            CompositePreview = LoadImage(run.CompositePath);
            HasResult = true;

            // القناة اللي تتعرض في «قبل/بعد»: أول شبلونة هافتون (هي اللي ليها نقط) وإلا الأولى.
            SelectedChannel = Channels.FirstOrDefault(c => c.IsHalftone) ?? Channels.FirstOrDefault();
            RefreshPrepCost();
            // فصل جديد = معاينة جديدة: التجربة القديمة مش بتنفع للفصل ده.
            _savedSeparationId = null;
            HasSavedSeparation = false;
            IsPrintReady = false;
            StatusBadge = "معاينة";
            HasTrialSummary = false;
            TrialSummary = "الفصل الجديد معاينة — احفظه وسجّل تجربة طباعة بعدها.";

            // المحرك قاس شغله: الدرجة والمشاكل بتظهر قبل الطباعة، مش بعدها.
            var quality = run.Result.Quality;
            HasQuality = quality is not null;
            if (quality is not null)
            {
                QualityScore = $"{quality.OverallScore:0}/100 (الهدف {quality.TargetScore:0})";
                QualitySummary = quality.Attempts > 1
                    ? $"{quality.Summary} — المحرك جرّب {quality.Attempts} إعدادات واختار «{quality.AppliedSettings}»."
                    : quality.Summary;
                QualityFindings.Clear();
                foreach (var finding in quality.Findings) QualityFindings.Add(finding);
            }

            if (run.Gradient is { HasGradient: true })
            {
                HasGradientWarning = true;
                GradientWarning = string.IsNullOrWhiteSpace(run.Gradient.Message)
                    ? "التصميم فيه تدرّج لوني — محتاج سيم بروسيس."
                    : run.Gradient.Message;
            }

            var widthCm = run.Result.DesignWidthPx * 25.4 / run.Result.Dpi;
            var heightCm = run.Result.DesignHeightPx * 25.4 / run.Result.Dpi;
            ResultSummary = $"{run.Result.Channels.Count} قناة · {widthCm:0.#}×{heightCm:0.#} سم · " +
                            $"حبر {run.Result.Ink.TotalInkGrams:0.00} جم للقطعة · جاهزية {run.Result.Preflight.Score}/100";
            // التحبير بيتبيّن في التقرير: المشغّل لازم يعرف إن الفيلم اتوسّع تحت الحروف ولا لأ.
            // التحبير بيتبيّن في التقرير بالفعلي مش بالمطلوب: لو الطلب أقل من بكسل على الدقة دي،
            // المحرك طبّق بكسل واحد والسطر بيقول كده بدل ما يدّعي إن اللي طلبه هو اللي اتعمل.
            HasTrapSummary = true;
            var trapOutcome = run.Result.Trap;
            TrapSummary = !trapOutcome.Requested
                ? "تحبير تحت الحروف: مقفول — القنوات على مقاسها بالظبط."
                : trapOutcome.AppliedMm <= 0
                    ? $"تحبير تحت الحروف: مفعّل — طلبت {trapOutcome.RequestedMm:0.##} مم، بس مفيش قناة اتوسّعت (مفيش لون بيطبع بعدها في ترتيب البرس)."
                    : trapOutcome.BelowOnePixel
                        ? $"تحبير تحت الحروف: مفعّل — طلبت {trapOutcome.RequestedMm:0.##} مم وده أقل من بكسل واحد على {run.Result.Dpi:0.#} DPI، فاتطبّق {trapOutcome.AppliedMm:0.##} مم (بكسل واحد) تحت اللي بعده."
                        : $"تحبير تحت الحروف: مفعّل — {trapOutcome.AppliedMm:0.##} مم تحت اللي بعده في ترتيب البرس.";
            StatusText = "الفصل خلص — راجع القنوات وبعدها احفظ.";

            // إعدادات الهافتون بتتحفظ على الديسك مع إعدادات البرنامج وترجع تاني لما الشاشة تفتح.
            await SaveHalftoneSettingsAsync();
        }
        catch (Exception ex)
        {
            Fail($"الفصل ما كملش: {ex.Message}");
            StatusText = "الفصل ما كملش.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        if (_result is null || _workFolder is null)
        {
            Fail("شغّل الفصل الأول قبل الحفظ.");
            return;
        }

        IsBusy = true;
        HasMessage = false;
        StatusText = "بصدّر أفلام الفصل وبحفظ السجل…";

        try
        {
            var folder = Path.Combine(SeparationFolders.Root,
                $"{DateTime.Now:yyyyMMdd-HHmmss}-{_result.Channels.Count}ch");
            Directory.CreateDirectory(folder);

            var sourceCopy = Path.Combine(folder, Path.GetFileName(_sourcePath!));
            if (!File.Exists(sourceCopy)) File.Copy(_sourcePath!, sourceCopy, overwrite: true);

            var channelPreviews = new Dictionary<int, string>();
            foreach (var row in Channels)
            {
                if (row.PreviewPath is null || !File.Exists(row.PreviewPath)) continue;
                var target = Path.Combine(folder, Path.GetFileName(row.PreviewPath));
                File.Copy(row.PreviewPath, target, overwrite: true);
                channelPreviews[row.PressOrder] = target;
            }

            var previewPath = Path.Combine(folder, "preview.png");
            if (_compositePath is not null && File.Exists(_compositePath))
                File.Copy(_compositePath, previewPath, overwrite: true);

            // ورقة البروفة بتتحفظ جنب الأفلام بنفس الاسم اللي اتولدت بيه.
            if (!string.IsNullOrWhiteSpace(_proofPath) && File.Exists(_proofPath))
                File.Copy(_proofPath, Path.Combine(folder, Path.GetFileName(_proofPath)), overwrite: true);

            var filmsPath = Path.Combine(folder, "films.pdf");
            var result = _result;
            await Task.Run(() => File.WriteAllBytes(filmsPath, PdfExporter.BuildFilmsPdf(result)));

            var optionsJson = JsonSerializer.Serialize(new
            {
                colors = result.Options.TargetChannelCount,
                dpi = result.Options.Dpi,
                blackLast = !result.Options.BlackEarly,
                garment = result.Options.Garment.Color.ToHex(),
                underbaseMm = result.Options.Underbase.AmountMm,
                trapUnder = result.Options.TrapUnder,
                trapMm = result.Options.TrapMm,
                printWidthMm = result.Options.Film.Scale > 0
                    ? Math.Round(result.DesignWidthPx * 25.4 / result.Dpi, 1)
                    : 0
            });

            var designArea = (double)result.DesignWidthPx * result.DesignHeightPx;
            var channelInputs = result.Channels.OrderBy(c => c.PressOrder)
                .Select(c => new SeparationChannelInput(
                    c.PressOrder, c.Name, c.Kind.ToString().ToLowerInvariant(), c.InkColor.ToHex(),
                    c.AngleDegrees, c.Lpi, c.CoveragePercentOfDesign(designArea),
                    channelPreviews.TryGetValue(c.PressOrder, out var preview) ? preview : null))
                .ToList();

            var request = new SaveSeparationRequest(
                DesignId: SelectedDesign?.Id,
                PrintingJobId: SelectedJob?.Id,
                DesignName: SelectedDesign is null ? Path.GetFileNameWithoutExtension(_sourcePath!) : DesignName(),
                SourceFileName: Path.GetFileName(_sourcePath!),
                SourcePath: sourceCopy,
                ChannelCount: result.Channels.Count,
                Dpi: result.Dpi,
                DesignWidthCm: result.DesignWidthPx * 25.4 / result.Dpi,
                DesignHeightCm: result.DesignHeightPx * 25.4 / result.Dpi,
                InkGrams: result.Ink.TotalInkGrams,
                PreflightScore: result.Preflight.Score,
                OptionsJson: Fit(optionsJson),
                Warnings: Warnings.Count == 0 ? null : Fit(string.Join(Environment.NewLine, Warnings)),
                OutputFolder: Fit(folder),
                FilmsPdfPath: Fit(filmsPath),
                PreviewPath: File.Exists(previewPath) ? Fit(previewPath) : null,
                Channels: channelInputs);

            var saved = await _separations.SaveAsync(request);
            if (saved.IsFailure)
            {
                Fail(saved.Error.Message);
                return;
            }

            // الفصل اتحفظ = «معاينة». مفيش «جاهز للطباعة» غير لما تتعمل تجربة على قماش.
            _savedSeparationId = saved.Value.Id;
            HasSavedSeparation = true;
            ApplyStatus(null);

            Message = SelectedJob is null
                ? "الفصل اتحفظ واتربط بالرسمة — الحالة: معاينة لحد ما تسجّل تجربة طباعة."
                : $"الفصل اتحفظ واتربط بأمر {JobNumber(SelectedJob)} — الحالة: معاينة. " +
                  "عدد الألوان والشبلونات اتحط على الأمر، والأفلام تتعلّم جاهزة بعد تجربة طباعة ناجحة.";
            HasMessage = true;
            StatusText = $"اتحفظ في {folder}";
            await SavePrepCostAsync();
            await LoadSavedAsync();
        }
        catch (Exception ex)
        {
            Fail($"الحفظ ما كملش: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private string? ChannelPreviewPath(int pressOrder)
    {
        var row = Channels.FirstOrDefault(c => c.PressOrder == pressOrder);
        return row?.PreviewPath;
    }

    private string DesignName() => SelectedDesign?.Label.Split('·')[0].Trim() ?? "تصميم";

    private string JobNumber(SeparationJobOption job) => job.Label.Split('—')[0].Trim();

    // ==================== الهافتون ====================

    private static IReadOnlyList<MeshChoice> BuildMeshChoices()
    {
        var list = new List<MeshChoice> { new("مش محددة", null) };
        list.AddRange(MeshScreen.Presets.Select(preset => new MeshChoice(preset.Name, preset.LinesPerCm)));
        return list;
    }

    private static IReadOnlyList<ToneCurveChoice> BuildToneCurveChoices()
    {
        var list = new List<ToneCurveChoice>();
        foreach (var (key, label) in HalftoneSettings.ToneCurvePresets)
            list.Add(new ToneCurveChoice(key, label));
        list.Add(new ToneCurveChoice(MeasuredCurveKey, "قياسات طبوعة تجريبية"));
        list.Add(new ToneCurveChoice(CustomCurveKey, "حسب رقم الانتشار اليدوي"));
        return list;
    }

    /// <summary>عدد الخطوط اللي هيطلبها المستخدم: «تلقائي» = ٤٥ الورشة، والمحرك بينزلها لو الشبلونة أضعف.</summary>
    private static double LpiFrom(string? choice) =>
        double.TryParse(choice, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? HalftoneSettings.ClampLpi(value)
            : HalftoneSettings.DefaultLpi;

    private void RefreshHalftoneHints()
    {
        var lpi = LpiFrom(SelectedLpi);
        if (SelectedMesh?.LinesPerCm is not double lines || lines <= 0)
        {
            HasMeshSafeLpi = false;
            MeshSafeLpiText = string.Empty;
            HasLpiWarning = false;
            LpiWarning = string.Empty;
            return;
        }

        var safe = MeshScreen.SafeLpi(lines);
        MeshSafeLpiText = $"{SelectedMesh.Label}: أقصى آمن {safe:0} LPI";
        HasMeshSafeLpi = true;

        // مفيش منع: المحرك بينزّل الرقم لوحده ويقول في التحذير — الشاشة بس بتطمن المشغّل قبلها.
        if (lpi > safe + 0.01)
        {
            LpiWarning = $"{lpi:0} LPI أعلى من أقصى آمن على {SelectedMesh.Label} ({safe:0}) — المحرك هينزّلها لـ{safe:0} لوحده والفيلم هيطلع {safe:0}.";
            HasLpiWarning = true;
        }
        else
        {
            LpiWarning = string.Empty;
            HasLpiWarning = false;
        }
    }

    private void SetDotGain(string value)
    {
        if (DotGainPercent == value) return;
        _syncingCurve = true;
        DotGainPercent = value;
        _syncingCurve = false;
    }

    private void SelectToneCurve(string key)
    {
        _syncingCurve = true;
        SelectedToneCurve = ToneCurveOptions.FirstOrDefault(option => option.Key == key);
        _syncingCurve = false;
    }

    /// <summary>قياسات الطبوعة التجريبية: الدرجة اللي طلعت مطبوعة عند ١٠/٢٥/٥٠/٧٥٪ على الفيلم.</summary>
    private IReadOnlyList<TonePoint>? MeasuredTonePoints()
    {
        if (SelectedToneCurve?.Key != MeasuredCurveKey) return null;

        var films = new[] { 10.0, 25.0, 50.0, 75.0 };
        var texts = new[] { TonePoint10, TonePoint25, TonePoint50, TonePoint75 };
        var points = new List<TonePoint>(films.Length);
        for (var i = 0; i < films.Length; i++)
            points.Add(new TonePoint(films[i], ParseDouble(texts[i], films[i] + 20, 0, 100)));
        return points;
    }

    /// <summary>إعدادات الهافتون اللي المستخدم شايفها في الشاشة، وقت الفصل بالظبط.</summary>
    private sealed record HalftoneInputs(
        double? MeshLinesPerCm,
        double Lpi,
        DotShape Shape,
        double StrengthPercent,
        double MinDotPercent,
        double MaxDotPercent,
        double DotGainPercent,
        string? ToneCurvePreset,
        IReadOnlyList<TonePoint>? ToneCurvePoints,
        IReadOnlyDictionary<string, double> AngleOverrides);

    private HalftoneInputs CurrentHalftone()
    {
        var curve = SelectedToneCurve;
        var preset = curve is null || curve.Key is CustomCurveKey or MeasuredCurveKey ? null : curve.Key;

        return new HalftoneInputs(
            SelectedMesh?.LinesPerCm,
            LpiFrom(SelectedLpi),
            SelectedShape?.Shape ?? DotShape.Round,
            Math.Clamp(DotStrengthPercent, HalftonePlan.MinStrengthPercent, HalftonePlan.MaxStrengthPercent),
            ParseDouble(MinDotPercent, HalftoneSettings.DefaultMinDotPercent, 0, 50),
            ParseDouble(MaxDotPercent, HalftoneSettings.DefaultMaxDotPercent, 50, 100),
            ParseDouble(DotGainPercent, HalftoneSettings.DefaultDotGainPercent,
                HalftoneSettings.MinDotGainPercent, HalftoneSettings.MaxDotGainPercent),
            preset,
            MeasuredTonePoints(),
            new Dictionary<string, double>(_angleOverrides, StringComparer.OrdinalIgnoreCase));
    }

    private static HalftoneOptions BuildHalftoneOptions(HalftoneInputs inputs) => new()
    {
        Shape = inputs.Shape,
        Lpi = inputs.Lpi,
        AutoLpiFromMesh = true,
        MinDotPercent = inputs.MinDotPercent,
        MaxDotPercent = inputs.MaxDotPercent,
        DotGainPercent = inputs.DotGainPercent,
        DotStrengthPercent = inputs.StrengthPercent,
        ToneCurvePreset = inputs.ToneCurvePreset,
        ToneCurvePoints = inputs.ToneCurvePoints?.ToList(),
    };

    /// <summary>نسخة من إعدادات الهافتون بزاوية صريحة — الـoverride لازم يشيل كل الإعدادات معاه.</summary>
    private static HalftoneOptions CloneHalftone(HalftoneOptions source, double? angle) => new()
    {
        Shape = source.Shape,
        Lpi = source.Lpi,
        AutoStyle = source.AutoStyle,
        Style = source.Style,
        AngleDegrees = angle,
        MinDotPercent = source.MinDotPercent,
        MaxDotPercent = source.MaxDotPercent,
        DotGainPercent = source.DotGainPercent,
        DotStrengthPercent = source.DotStrengthPercent,
        ToneCurvePreset = source.ToneCurvePreset,
        ToneCurvePoints = source.ToneCurvePoints?.ToList(),
        AutoLpiFromMesh = source.AutoLpiFromMesh,
        MinMeshToLpiRatio = source.MinMeshToLpiRatio,
    };

    private void BuildAngleRows(SeparationResult result)
    {
        ChannelAngles.Clear();
        foreach (var channel in result.Channels.OrderBy(c => c.PressOrder))
        {
            var report = result.Halftone.FirstOrDefault(r =>
                string.Equals(r.Channel, channel.Name, StringComparison.OrdinalIgnoreCase));
            // الشبلونة السادة مالهاش زاوية سكرين، فمالهاش خانة هنا.
            if (report is { Halftone: false }) continue;
            if (report is null && channel.Style == HalftoneStyle.Solid) continue;

            var row = new ChannelAngleRow(channel.Name, $"{channel.PressOrder:00} {channel.Name}",
                channel.AngleDegrees, channel.Style != HalftoneStyle.Solid, OnAngleEdited);
            if (_angleOverrides.TryGetValue(channel.Name, out var manual))
                row.AngleText = manual.ToString("0.#", CultureInfo.InvariantCulture);
            if (_tonalOverrides.TryGetValue(channel.Name, out var tonal))
                row.Tonal = tonal;
            ChannelAngles.Add(row);
        }

        HasChannelAngles = ChannelAngles.Count > 0;
    }

    private void OnAngleEdited(ChannelAngleRow row)
    {
        // التونال بيتسجل بس لما يختلف عن قرار المحرك: كتابته مع أي تعديل زاوية كانت بتثبّت
        // قرار أول فصل، وبعدها تغيير LPI أو انتشار الحبر مايقدرش يغيّره تاني.
        if (row.Tonal != row.AutoTonal) _tonalOverrides[row.Name] = row.Tonal;
        else _tonalOverrides.Remove(row.Name);

        var text = (row.AngleText ?? string.Empty).Trim();
        if (text.Length == 0 ||
            !double.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var angle))
        {
            _angleOverrides.Remove(row.Name);
            return;
        }

        _angleOverrides[row.Name] = Math.Clamp(angle, 0, 179.9);
    }

    [RelayCommand]
    private void ResetAngles()
    {
        _angleOverrides.Clear();
        _tonalOverrides.Clear();
        foreach (var row in ChannelAngles)
        {
            row.ResetToAuto();
            row.ResetTonal();
        }

        StatusText = "الزوايا والتونال رجعوا للتلقائي — الفصل الجاي هيوزعهم من جديد.";
    }

    // ==================== حفظ إعدادات الهافتون بين الجلسات ====================

    /// <summary>مفتاح الإعدادات في جدول AppSettings — بيتحفظ على الديسك مع باقي إعدادات البرنامج.</summary>
    private const string HalftoneSettingsKey = "Separation.HalftoneSettings";

    /// <summary>
    /// عمود Value في AppSettings محدود بـ٢٥٠ حرف، فالإعدادات بتتخزن سطر مضغوط
    /// (كل حقل بين علامتين |) مش JSON — الـJSON كان بيتقص وميتحفظش.
    /// </summary>
    private const int MaxSettingLength = 240;

    /// <summary>ترتيب الحقول في السطر المحفوظ — لازم يفضل زي ما هو.</summary>
    private static readonly string[] HalftoneFieldOrder =
    {
        "mesh", "lpi", "shape", "strength", "minDot", "maxDot", "dotGain",
        "curve", "t10", "t25", "t50", "t75", "underlap", "underlapMm"
    };

    /// <summary>بيقرأ إعدادات الهافتون المحفوظة ويرجّعها للشاشة أول ما تفتح.</summary>
    private async Task LoadHalftoneSettingsAsync()
    {
        _loadingHalftone = true;
        try
        {
            var raw = await new SettingsService(_db).GetAsync(HalftoneSettingsKey);
            if (string.IsNullOrWhiteSpace(raw)) return;

            var parts = raw.Split('|');
            if (parts.Length != HalftoneFieldOrder.Length) return;

            string F(string name) => parts[Array.IndexOf(HalftoneFieldOrder, name)];
            double? mesh = double.TryParse(F("mesh"), NumberStyles.Number, CultureInfo.InvariantCulture, out var m)
                ? m : null;

            // كل التعيينات تحت قفل _syncingCurve: المنحنى ما يسحبش رقم الانتشار معاه بالغلط.
            _syncingCurve = true;
            try
            {
                SelectedMesh = MeshOptions.FirstOrDefault(x => x.LinesPerCm == mesh) ?? MeshOptions.FirstOrDefault();
                var lpi = F("lpi");
                SelectedLpi = LpiOptions.Contains(lpi) ? lpi : "تلقائي";
                var shape = F("shape");
                SelectedShape = ShapeOptions.FirstOrDefault(x => x.Shape.ToString() == shape) ?? SelectedShape;
                DotStrengthPercent = Math.Clamp(
                    ParseDouble(F("strength"), HalftoneSettings.DefaultDotStrengthPercent, 50, 200),
                    HalftonePlan.MinStrengthPercent, HalftonePlan.MaxStrengthPercent);
                MinDotPercent = F("minDot");
                MaxDotPercent = F("maxDot");
                DotGainPercent = F("dotGain");
                var curve = F("curve");
                SelectedToneCurve = ToneCurveOptions.FirstOrDefault(o => o.Key == curve) ?? SelectedToneCurve;
                TonePoint10 = F("t10");
                TonePoint25 = F("t25");
                TonePoint50 = F("t50");
                TonePoint75 = F("t75");
                Underlap = F("underlap") != "0";
                UnderlapMm = F("underlapMm");
                IsMeasuredCurve = SelectedToneCurve?.Key == MeasuredCurveKey;
            }
            finally
            {
                _syncingCurve = false;
            }

            RefreshHalftoneHints();
        }
        catch
        {
            // إعدادات قديمة أو تالفة ما توقفش الشاشة — بنكمل بالافتراضي.
        }
        finally
        {
            _loadingHalftone = false;
        }
    }

    /// <summary>قفل الحفظ وقت التحميل: قراية الإعداد المحفوظ مش تعديل من المستخدم.</summary>
    private bool _loadingHalftone;

    private CancellationTokenSource? _halftoneSaveDelay;

    /// <summary>
    /// حفظ إعدادات الهافتون بعد أي تعديل، مش بس بعد فصل ناجح — الشاشة اللي بتتقفل بعد تعديل
    /// كانت بتضيّع الإعداد. الكتابة مؤجّلة ٠٫٨ ثانية عشان خانة رقم بتتكتب حرف بحرف
    /// ما تعملش عشرين كتابة على قاعدة البيانات.
    /// </summary>
    private async void QueueHalftoneSave()
    {
        if (_loadingHalftone) return;

        _halftoneSaveDelay?.Cancel();
        var cts = new CancellationTokenSource();
        _halftoneSaveDelay = cts;
        try
        {
            await Task.Delay(800, cts.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        if (cts.IsCancellationRequested) return;
        await SaveHalftoneSettingsAsync();
    }

    /// <summary>بيحفظ إعدادات الهافتون على الديسك بعد كل فصل ناجح.</summary>
    private async Task SaveHalftoneSettingsAsync()
    {
        try
        {
            var fields = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["mesh"] = SelectedMesh?.LinesPerCm?.ToString("0.##", CultureInfo.InvariantCulture) ?? string.Empty,
                ["lpi"] = SelectedLpi ?? "تلقائي",
                ["shape"] = (SelectedShape?.Shape ?? DotShape.Round).ToString(),
                ["strength"] = DotStrengthPercent.ToString("0.##", CultureInfo.InvariantCulture),
                ["minDot"] = MinDotPercent ?? "2",
                ["maxDot"] = MaxDotPercent ?? "95",
                ["dotGain"] = DotGainPercent ?? "20",
                ["curve"] = SelectedToneCurve?.Key ?? string.Empty,
                ["t10"] = TonePoint10 ?? string.Empty,
                ["t25"] = TonePoint25 ?? string.Empty,
                ["t50"] = TonePoint50 ?? string.Empty,
                ["t75"] = TonePoint75 ?? string.Empty,
                ["underlap"] = Underlap ? "1" : "0",
                ["underlapMm"] = UnderlapMm ?? "0.1",
            };

            var line = string.Join("|", HalftoneFieldOrder.Select(name => fields[name]));
            // أي قيمة فوق سقف العمود بتوقف الحفظ بدل ما تتحفظ مقصوصة.
            if (line.Length > MaxSettingLength) return;

            await new SettingsService(_db).SetAsync(HalftoneSettingsKey, line);
        }
        catch
        {
            // الحفظ على الديسك ما يفشلش الفصل نفسه.
        }
    }

    // ==================== ورقة البروفة ====================

    private void ClearProof()
    {
        _proofPath = null;
        ProofThumbnail = null;
        HasProof = false;
        ProofText = string.Empty;
    }

    /// <summary>ورقة بروفة PNG للشبلونات المهفّتة بس — تتولد بعد الفصل، مش جوّاه.</summary>
    [RelayCommand]
    private async Task BuildProofAsync()
    {
        if (IsBusy) return;
        if (_result is null || _workFolder is null)
        {
            Fail("اعمل الفصل الأول — ورقة البروفة بتتبني من نتيجة الفصل.");
            return;
        }

        var rows = _result.Channels
            .Where(channel => channel.Plan is { IsHalftone: true })
            .OrderBy(channel => channel.PressOrder)
            .Select(channel => (Label: ProofLabel(channel), Plan: channel.Plan!))
            .ToList();

        if (rows.Count == 0)
        {
            Fail("مفيش شبلونة هافتون في الفصل ده — كله سادة، فورقة البروفة مالهاش معنى.");
            return;
        }

        IsBusy = true;
        StatusText = "بحضّر ورقة البروفة…";

        try
        {
            var name = $"proof-{SafeName(ProofJobName())}.png";
            var path = Path.Combine(_workFolder, name);
            var thumbPath = Path.Combine(_workFolder, $"proof-thumb-{Guid.NewGuid():N}.png");
            var count = rows.Count;
            // دقة البروفة تتبع دقة الفيلم نفسه (٦٠٠ على الأقل): الورقة لازم تورّي نفس اللي على الفيلم،
            // مش تفاصيل أكتر منه ولا أقل.
            var proofDpi = Math.Max(600, _result.Dpi);

            await Task.Run(() =>
            {
                HalftoneProofSheet.Save(rows, path, new HalftoneProofOptions { Dpi = proofDpi });
                PngExporter.Save(HalftoneProofSheet.Render(rows, new HalftoneProofOptions { Dpi = 300 }), thumbPath);
            });

            _proofPath = path;
            ProofThumbnail = LoadImage(thumbPath);
            HasProof = ProofThumbnail is not null;
            ProofText = HasProof
                ? $"ورقة بروفة {count} شبلونة · {name} · {proofDpi:0} DPI (بتتحفظ جنب الأفلام)"
                : $"ورقة بروفة {count} شبلونة اتحفظت في {path}";
            StatusText = "ورقة البروفة جاهزة.";
        }
        catch (Exception ex)
        {
            Fail($"ورقة البروفة ما اتعملتش: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenProof()
    {
        if (string.IsNullOrWhiteSpace(_proofPath) || !File.Exists(_proofPath))
        {
            Fail("مفيش ورقة بروفة محفوظة — دوس «ورقة البروفة» الأول.");
            return;
        }

        Process.Start(new ProcessStartInfo(_proofPath) { UseShellExecute = true });
    }

    /// <summary>عنوان الصف في ورقة البروفة: الراسم بيطبع حروف لاتينية بس، فالاسم العربي بيتشال.</summary>
    private static string ProofLabel(SeparationChannel channel)
    {
        var latin = new string(channel.Name.Where(ch => ch < 128).ToArray()).Trim();
        if (latin.Length == 0) latin = "SCREEN";
        return $"{channel.PressOrder:00} {latin.ToUpperInvariant()}";
    }

    private string ProofJobName()
    {
        if (SelectedJob is not null) return JobNumber(SelectedJob);
        if (SelectedDesign is not null) return SelectedDesign.Label.Split('·')[0].Trim();
        return string.IsNullOrWhiteSpace(_sourcePath) ? "job" : Path.GetFileNameWithoutExtension(_sourcePath);
    }

    private static string SafeName(string text)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(text.Select(ch => invalid.Contains(ch) || ch == ' ' ? '-' : ch).ToArray())
            .Trim('-', '.');
        return clean.Length == 0 ? "job" : clean;
    }

    private void Fail(string text)
    {
        Message = text;
        HasMessage = true;
    }

    /// <summary>قراية التصميم أول ما يختاره المستخدم: تحذير الدقة ونوع التصميم قبل أي فصل.</summary>
    private async Task LoadDiagnosticsAsync(string path)
    {
        try
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            var diagnostics = await Task.Run(() =>
            {
                PixelBuffer image = extension switch
                {
                    ".svg" => SvgImporter.Load(path, 300),
                    ".pdf" => PdfImporter.Load(path, 300),
                    _ => RasterImporter.Load(path)
                };
                return ImageDiagnostics.Analyze(image, new SeparationOptions());
            });

            DiagnosticsText = diagnostics.ResolutionWarning
                ?? $"الدقة كافية ({diagnostics.EffectiveDpi:0} DPI على {diagnostics.PrintWidthMm:0} مم) — {diagnostics.KindLabel}.";
            HasDiagnostics = true;
        }
        catch
        {
            HasDiagnostics = false;
            DiagnosticsText = string.Empty;
        }
    }

    private static SeparationRun Separate(string path, string extension, int colors, double dpi, bool blackLast,
        Rgb garment, double underbaseMm, HalftoneInputs halftone, bool higherQuality,
        double printWidthMm, string filmSheet, bool trapUnder, double trapMm,
        IReadOnlyDictionary<string, bool> tonalOverrides, double inkGramsPerCm2, bool mirrorFilms)
    {
        PixelBuffer image = extension switch
        {
            ".svg" => SvgImporter.Load(path, dpi),
            ".pdf" => PdfImporter.Load(path, dpi),
            _ => RasterImporter.Load(path)
        };

        var halftoneOptions = BuildHalftoneOptions(halftone);
        var options = new SeparationOptions
        {
            // «٠ = تلقائي» معناها: المحرك هو اللي يحدد عدد الألوان. المحرك بيقيّد الرقم بين
            // ١ وMaxChannels، فلو بعتناه ٠ كان بيطلع شبلونة واحدة لكل تصميم — ده كان باج.
            // تلقائي = الافتراضي بتاع المحرك (٧) وهو بيدمج الألوان المتقاربة لوحده.
            TargetChannelCount = colors > 0 ? colors : new SeparationOptions().TargetChannelCount,
            Dpi = dpi,
            BlackEarly = !blackLast,
            MeshLinesPerCm = halftone.MeshLinesPerCm,
            Underbase = { AmountMm = underbaseMm },
            Halftone = halftoneOptions,
            // عرض الطباعة هو مصدر الحقيقة: المحرك بيطبّع دقة الصورة على العرض ده قبل
            // أي حساب بالمليمتر (تنضيف، تخويش، أرضية، تحبير، مقاس الفيلم).
            Quality =
            {
                AutoRetry = higherQuality,
                PrintWidthMm = printWidthMm,
            }
        };
        options.Garment.Color = garment;
        // نفس وزن الحبر اللي قسم السلك سكرين بيحسب بيه — الرقم واحد في الإعدادات.
        if (inkGramsPerCm2 > 0) options.GramsPerCm2AtSolid = inkGramsPerCm2;
        // تحبير تحت الحروف: اختيار المشغّل — المحرك بيوسّع القناة الأولى تحت اللي بعدها.
        options.TrapUnder = trapUnder;
        options.TrapMm = trapMm;

        // السبوت صلب افتراضيًا، واللي المشغّل فتحه تونال من صف الشبلونة بيتحط بالاسم.
        foreach (var pair in tonalOverrides)
            options.ChannelTonalOverrides[pair.Key] = pair.Value;

        // الفيلم بالمقاس الطبيعي: المحرك بقى هو اللي بيطبّع المقاس على عرض الطباعة،
        // فالضرب في Scale هنا كان بيضاعف المقاس (٢٨٠ مم بقت ١٢٥٨ مم).
        var printHeightMm = printWidthMm * image.Height / Math.Max(1, image.Width);
        var film = options.Film;
        film.Scale = 1.0;
        film.MirrorForExposure = mirrorFilms;
        film.MarginMm = 10;
        // التقسيم شغال: تصميم أكبر من A2 كان بيطلّع صفحة أكبر من أي ورق (٦٢٠ مم مثلاً)
        // والطابعة بتصغّرها، فالفيلم يطلع بمقاس غلط. دلوقتي بيتقسم أجزاء بتداخل.
        film.Tile = true;
        film.Size = SheetFor(filmSheet, printWidthMm, printHeightMm);

        // الزوايا اللي المستخدم كتبها بتتحط override على القناة بنفس كل إعدادات الهافتون،
        // وإلا القناة دي كانت هتاخد افتراضي المحرك وتنسى الشكل والمنحنى والقوة.
        foreach (var pair in halftone.AngleOverrides)
            options.ChannelOverrides[pair.Key] = CloneHalftone(halftoneOptions, pair.Value);

        var gradient = GradientDetector.Analyze(image);
        var result = new SeparationEngine().Separate(image, options);

        var folder = Path.Combine(Path.GetTempPath(), "AllamERP", $"separation-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);

        var paths = new List<string>();
        foreach (var channel in result.Channels.OrderBy(c => c.PressOrder))
        {
            var file = Path.Combine(folder, $"channel-{channel.PressOrder:00}.png");
            SeparationPreview.SaveChannel(channel, garment, file);
            paths.Add(file);
        }

        // معاينة «قبل/بعد» لكل قناة: نفس الجزء ونفس المقاس — قبل الهافتون (تغطية مستمرة)
        // وبعده (النقط اللي هتتحرق فعلًا على الشبلونة).
        var details = new Dictionary<int, (string Before, string After)>();
        foreach (var channel in result.Channels.OrderBy(c => c.PressOrder))
        {
            var detail = ChannelProof.Render(channel, garment, result.Dpi);
            var before = Path.Combine(folder, $"channel-{channel.PressOrder:00}-before.png");
            var after = Path.Combine(folder, $"channel-{channel.PressOrder:00}-after.png");
            PngExporter.Save(detail.Before, before);
            PngExporter.Save(detail.After, after);
            details[channel.PressOrder] = (before, after);
        }

        var composite = Path.Combine(folder, "composite.png");
        SeparationPreview.SaveComposite(result, composite);

        return new SeparationRun(result, gradient, folder, composite, paths, details);
    }

    private sealed record SeparationRun(SeparationResult Result, GradientReport Gradient, string Folder,
        string CompositePath, IReadOnlyList<string> ChannelPaths,
        IReadOnlyDictionary<int, (string Before, string After)> Details);

    /// <summary>ورق الفيلم: «تلقائي» بيختار أصغر ورق يدخل عرض الطباعة + الهامش + علامات الريجستري.</summary>
    private static FilmSizeKind SheetFor(string sheet, double printWidthMm, double printHeightMm)
    {
        const double margin = 10, band = 6 + 8;
        var needW = printWidthMm + 2 * margin;
        var needH = printHeightMm + 2 * band + 2 * margin;
        switch (sheet)
        {
            case "A3": return FilmSizeKind.A3;
            case "A3+": return FilmSizeKind.A3Plus;
            case "A2": return FilmSizeKind.A2;
        }
        if (needW <= 297 && needH <= 420) return FilmSizeKind.A3;
        if (needW <= 329 && needH <= 483) return FilmSizeKind.A3Plus;
        return FilmSizeKind.A2;
    }

    // ==================== تكلفة التجهيز اللي الفصل بيضيفها ====================

    /// <summary>
    /// الفصل هو اللي بيحدد عدد الأفلام والشبلونات: فيلم لكل قناة وشبلونة لكل قناة.
    /// السعر إدخال المشغّل ومحفوظ في الإعدادات — مفيش رقم ثابت في الكود.
    /// </summary>
    private void RefreshPrepCost()
    {
        var count = Channels.Count;
        var hasFilm = decimal.TryParse(FilmCostPerScreen, NumberStyles.Number, CultureInfo.InvariantCulture,
            out var film);
        var hasEmulsion = decimal.TryParse(EmulsionCostPerScreen, NumberStyles.Number, CultureInfo.InvariantCulture,
            out var emulsion);

        if (count == 0)
        {
            HasPrepCost = false;
            PrepCostLine = "شغّل الفصل الأول عشان عدد الأفلام والشبلونات يتحسب.";
            return;
        }

        if (!hasFilm && !hasEmulsion)
        {
            HasPrepCost = false;
            PrepCostLine = $"{count} فيلم و{count} شبلونة — اكتب سعر الفيلم والإيمولشن للشبلونة عشان التكلفة تظهر.";
            return;
        }

        var filmCost = hasFilm ? film * count : 0m;
        var emulsionCost = hasEmulsion ? emulsion * count : 0m;
        var total = filmCost + emulsionCost;
        PrepCostLine = $"{count} فيلم × {film:0.##} = {filmCost:0.##} ج.م · " +
                       $"{count} شبلونة × {emulsion:0.##} = {emulsionCost:0.##} ج.م · " +
                       $"الإجمالي {total:0.##} ج.م على أمر التشغيل";
        HasPrepCost = true;
    }

    private async Task LoadPrepCostAsync()
    {
        try
        {
            var settings = new SettingsService(_db);
            FilmCostPerScreen = await settings.GetAsync(FilmCostKey) ?? string.Empty;
            EmulsionCostPerScreen = await settings.GetAsync(EmulsionCostKey) ?? string.Empty;
            InkGramsPerCm2 = await settings.GetAsync(InkGramsKey)
                             ?? InkGramsFallback.ToString("0.####", CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            // مفيش إعدادات محفوظة بعد — الخانات تفضل فاضية والمشغّل بيكتب السعر.
        }

        RefreshPrepCost();
    }

    private async Task SavePrepCostAsync()
    {
        try
        {
            var settings = new SettingsService(_db);
            await settings.SetAsync(FilmCostKey, FilmCostPerScreen);
            await settings.SetAsync(EmulsionCostKey, EmulsionCostPerScreen);
            await settings.SetAsync(InkGramsKey, InkGramsPerCm2);
        }
        catch (Exception)
        {
            // فشل حفظ السعر مايوقفش الفصل.
        }
    }

    // ==================== ورقة المحضر: كل قناة على ورقة ====================

    /// <summary>
    /// الورقة اللي بتتطبع للمحضر: صفحة لكل قناة، أسود بس، ومن غير تعبئة — سقوط الطبعة
    /// والمقاسات وترتيب الألوان مع كل شبلونة. الأفلام بالحجم الحقيقي بتفضل في films.pdf.
    /// </summary>
    [RelayCommand]
    private async Task PrintSheetAsync()
    {
        if (_result is null || _workFolder is null)
        {
            Fail("شغّل الفصل الأول قبل طباعة الورقة.");
            return;
        }

        try
        {
            var path = Path.Combine(_workFolder, "separation-sheet.pdf");
            var model = SheetModel(_result);
            await Task.Run(() => PaperSeparation.SaveTechnicianSheet(model, path));
            StatusText = $"ورقة المحضر اتحفظت: {path}";
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Fail($"ورقة المحضر ما اتولدتش: {ex.Message}");
        }
    }

    private SeparationSheetModel SheetModel(SeparationResult result)
    {
        var channels = Channels.OrderBy(c => c.PressOrder)
            .Select(c => new SeparationSheetChannel(
                c.PressOrder, c.Name, c.KindLabel, c.InkHex, c.TechLine, c.ToneLine, c.IsHalftone,
                c.PreviewPath))
            .ToList();

        return new SeparationSheetModel(
            Number: SelectedJob is null ? "بلا أمر" : JobNumber(SelectedJob),
            DesignName: SelectedDesign is null
                ? Path.GetFileNameWithoutExtension(_sourcePath ?? string.Empty)
                : SelectedDesign.Label.Split('·')[0].Trim(),
            Placement: PlacementLabel,
            PrintWidthMm: result.Layout.DesignWidthMm,
            PrintHeightMm: result.Layout.DesignHeightMm,
            FilmPaper: SelectedFilmSheet,
            Underlap: Underlap,
            UnderlapMm: ParseDouble(UnderlapMm, 0.1, 0, 1),
            UnderlapAppliedMm: result.Trap.AppliedMm,
            Status: IsPrintReady ? "جاهز للطباعة (فيه تجربة)" : "معاينة — ماتطبعش على إنتاج قبل تجربة",
            Channels: channels,
            InkGramsPerPiece: result.Ink.TotalInkGrams,
            Date: DateOnly.FromDateTime(DateTime.Now));
    }

    // ==================== تجربة الطباعة: من معاينة لجاهز ====================

    /// <summary>
    /// الفصل بيفضل «معاينة» لحد ما تتعمل تجربة طباعة فعلية على قماش. التجربة بتتسجل
    /// على الفصل المحفوظ، وبعدها بس بيظهر «جاهز للطباعة» والأفلام تتعلم جاهزة على الأمر.
    /// </summary>
    [RelayCommand]
    private async Task RecordTrialAsync()
    {
        if (_savedSeparationId is not { } id)
        {
            Fail("احفظ الفصل الأول، وبعدها سجّل تجربة الطباعة.");
            return;
        }

        IsBusy = true;
        try
        {
            var outcome = await _separations.RecordTrialAsync(id, new SeparationTrialRequest(
                DateOnly.FromDateTime(DateTime.Now),
                TrialFabric,
                TrialGarmentColor,
                TrialResult == "طاب تمام" ? SeparationTrialResult.Ok : SeparationTrialResult.Adjust,
                TrialNotes));

            if (outcome.IsFailure)
            {
                Fail(outcome.Error.Message);
                return;
            }

            ApplyStatus(outcome.Value);
            await LoadSavedAsync();
        }
        catch (Exception ex)
        {
            Fail($"تجربة الطباعة ما اتسجلتش: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyStatus(SeparationTrialInfo? trial)
    {
        IsPrintReady = trial?.IsReady == true;
        StatusBadge = IsPrintReady ? "جاهز للطباعة" : "معاينة";
        HasTrialSummary = trial is not null;
        TrialSummary = trial is null
            ? "لسه مفيش تجربة طباعة على القماش — الفصل معاينة."
            : $"تجربة {trial.Date:yyyy-MM-dd} · {trial.Fabric} · " +
              (trial.IsReady ? "طاب تمام" : "محتاج تعديل") +
              (string.IsNullOrWhiteSpace(trial.Notes) ? string.Empty : $" · {trial.Notes}");
    }

    /// <summary>
    /// أعمدة السجل في قاعدة البيانات nvarchar(250): قائمة تحذيرات أو مسار طويل بيتخطى الحد
    /// ويرمي SqlException وقت الحفظ (الحفظ كله بيفشل). بنقص عند الحد قبل الإرسال — النص
    /// الكامل بيبقى في الشاشة والملف، والسجل بيحفظ اللي يدخل.
    /// </summary>
    private static string Fit(string value) => value.Length <= MaxColumnChars ? value : value[..MaxColumnChars];

    private const int MaxColumnChars = 250;

    private static int ParseInt(string text, int fallback, int min, int max) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;

    private static double ParseDouble(string text, double fallback, double min, double max) =>
        double.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;

    private static Rgb ParseColor(string text, Rgb fallback)
    {
        try
        {
            return Rgb.FromHex(text);
        }
        catch
        {
            return fallback;
        }
    }

    private static string KindLabel(ChannelKind kind) => kind switch
    {
        ChannelKind.Underbase => "أرضية",
        ChannelKind.Black => "أسود",
        ChannelKind.White => "أبيض",
        ChannelKind.Special => "خاص",
        _ => "لون"
    };

    private static Brush BrushOf(Rgb color)
    {
        var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    private static ImageSource? LoadImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
