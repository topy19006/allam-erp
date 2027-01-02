using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed record SilkOption(int Id, string Name) { public override string ToString() => Name; }

/// <summary>اختيار ربط الأمر بأوردر مصنع (null = تشغيل مستقل).</summary>
public sealed record SilkOrderLink(int? OrderId, string Label);

/// <summary>علامة على مسطرة السعر.</summary>
public sealed record SilkRulerMark(double X, double ChipLeft, double ChipWidth, string Price, string Margin,
    string Tone, string ChipFill, string ChipStroke);

/// <summary>
/// نموذج أمر الطباعة: ١٧ حقل من المشروع القديم + الرقم التلقائي + الحاسبة الحية.
/// كل الأرقام المالية من `SilkScreenCosting` في الـDomain — مفيش حساب هنا.
/// </summary>
public sealed partial class SilkJobFormViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    // ألوان الشرائح: أخضر ≥٤٠٪ · عنبري ٢٠–٤٠٪ · أحمر <٢٠٪ · خسارة أحمر غامق
    private const string ToneGreen = "#4FD1A5";
    private const string ToneAmber = "#E0A02B";
    private const string ToneRed = "#FF6B5E";
    private const string ToneLoss = "#B42318";

    /// <summary>عرض مسطرة السعر بالبكسل — الأساس اللي بتتحسب عليه كل العلامات.</summary>
    public const double RulerWidth = 288;

    private const double RulerPadding = 24;
    private const double RulerBelowPad = 0.6;
    private const double RulerAbovePad = 0.9;

    private readonly SilkScreenService _silk;
    private readonly PartiesQueryService _parties;
    private bool _loading;

    [ObservableProperty] private string jobNumber = "PRINT-…";
    [ObservableProperty] private string jobTitle = string.Empty;
    [ObservableProperty] private SilkOption? selectedCustomer;
    [ObservableProperty] private SilkOrderLink? selectedOrder;
    [ObservableProperty] private string designImage = string.Empty;
    [ObservableProperty] private string imageName = string.Empty;
    [ObservableProperty] private string? imagePreviewPath;

    /// <summary>المعاينة كصورة — الربط على Image.Source محتاج ImageSource مش نص.</summary>
    public System.Windows.Media.ImageSource? ImagePreview =>
        AllamErp.Wpf.Controls.ImageSourceHelper.FromPath(ImagePreviewPath);

    partial void OnImagePreviewPathChanged(string? value) => OnPropertyChanged(nameof(ImagePreview));
    [ObservableProperty] private bool hasImage;
    /// <summary>الفورم مفتوح على أمر محفوظ (تعديل) مش إنشاء جديد.</summary>
    [ObservableProperty] private bool isEditing;
    [ObservableProperty] private bool canEditQtyField = true;
    [ObservableProperty] private bool canEditPriceField = true;
    [ObservableProperty] private string editNotice = string.Empty;
    [ObservableProperty] private bool hasEditNotice;
    private int _editingJobId;
    private int? _loadedProductionOrderId;
    /// تاريخ الأمر (شغل العميل) — مش تاريخ التسجيل. الافتراضي النهارده.
    [ObservableProperty] private DateTime? orderDate = DateTime.Today;
    [ObservableProperty] private int qtyRequired;
    [ObservableProperty] private int colorsCount = 1;
    [ObservableProperty] private int screensCount = 1;
    [ObservableProperty] private string inkType = "بلاستيزول";
    [ObservableProperty] private string printLocation = "صدر";
    [ObservableProperty] private string meshCount = "77T";
    [ObservableProperty] private string dryerTemp = "160°C";
    [ObservableProperty] private string status = SilkStatus.Label(SilkStatus.ScreensPrep);
    [ObservableProperty] private bool filmReady;
    [ObservableProperty] private bool screensReady;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private int qtyPrinted;
    [ObservableProperty] private int defectQty;
    [ObservableProperty] private decimal sellingPrice;
    [ObservableProperty] private string message = string.Empty;
    /// <summary>رسالة الحاسبة لما يكون فيه مدخل ناقص — بدل ما تعرض تكلفة محسوبة بأرقام مخترعة.</summary>
    [ObservableProperty] private string costHint = string.Empty;
    [ObservableProperty] private bool hasMessage;

    // حالات الحقول
    [ObservableProperty] private bool titleInvalid;
    [ObservableProperty] private string titleError = string.Empty;
    [ObservableProperty] private bool hasOrders = true;

    // مدخلات الحاسبة (نفس افتراضيات القديم) — ظاهرة وقابلة للتعديل
    [ObservableProperty] private decimal inkCostPerKg;
    [ObservableProperty] private decimal inkGramsPerPrint;
    [ObservableProperty] private decimal filmCostPerColor;
    [ObservableProperty] private decimal emulsionCostPerScreen;
    [ObservableProperty] private decimal laborCostPerPiece;
    [ObservableProperty] private decimal electricityCostPerPiece;
    [ObservableProperty] private decimal solventsCostTotal;

    // نواتج الحاسبة
    [ObservableProperty] private string inkCostPerPiece = "0.00";
    [ObservableProperty] private string prepCostPerPiece = "0.00";
    [ObservableProperty] private string laborPerPiece = "0.00";
    [ObservableProperty] private string overheadPerPiece = "0.00";
    [ObservableProperty] private string totalUnitCost = "0.00";
    [ObservableProperty] private string totalJobCost = "0.00";
    [ObservableProperty] private string totalRevenue = "0.00";
    [ObservableProperty] private string netProfit = "0.00";
    [ObservableProperty] private string profitMargin = "0.00%";
    [ObservableProperty] private string breakEven = "0.00";

    /// <summary>
    /// ليب «التعادل» على مسطرة السعر. الرقم محسوب من تكاليف الأمر — قبل كده كان مكتوب في
    /// الـXAML بالأرقام (10.38) فكان بيبان زي ما هو حتى وكل بنود التكلفة صفر.
    /// </summary>
    public string BreakEvenCaption => $"التعادل {BreakEven}";

    // عرض الحاسبة الغامق
    [ObservableProperty] private string marginTone = ToneGreen;
    [ObservableProperty] private string profitTone = ToneGreen;
    [ObservableProperty] private Geometry marginArc = Geometry.Empty;
    [ObservableProperty] private double inkShare;
    [ObservableProperty] private double laborShare;
    [ObservableProperty] private double prepShare;
    [ObservableProperty] private double overheadShare;
    partial void OnBreakEvenChanged(string value) => OnPropertyChanged(nameof(BreakEvenCaption));

    [ObservableProperty] private bool isBelowBreakEven;
    [ObservableProperty] private string breakEvenMessage = string.Empty;
    [ObservableProperty] private string priceNote = string.Empty;

    // مسطرة السعر — كل الإحداثيات من نفس المعادلة الخطية
    [ObservableProperty] private double rulerAxisStart;
    [ObservableProperty] private double rulerAxisEnd;
    [ObservableProperty] private double rulerBreakEvenX;
    [ObservableProperty] private double rulerPinX;
    [ObservableProperty] private string rulerPinLabel = string.Empty;
    [ObservableProperty] private string rulerPinTone = "#5FE0B4";
    [ObservableProperty] private double rulerBreakEvenLabelX;
    [ObservableProperty] private double rulerPinLabelX;
    [ObservableProperty] private double rulerBreakEvenLabelTop = 43;
    [ObservableProperty] private double rulerPinLabelTop = 43;
    public ObservableCollection<SilkRulerMark> RulerMarks { get; } = new();

    /// <summary>رسمات المكتبة — تختار منها بدل ما ترفع كل مرة.</summary>
    public ObservableCollection<AllamErp.Infrastructure.Services.DesignPickerItem> LibraryDesigns { get; } = new();
    [ObservableProperty] private AllamErp.Infrastructure.Services.DesignPickerItem? selectedLibraryDesign;
    [ObservableProperty] private string libraryHint = "من مكتبة الرسمات";

    public SilkJobFormViewModel(SilkScreenService silk, PartiesQueryService parties,
        AllamErp.Infrastructure.Services.DesignLibraryService designs)
    {
        _silk = silk;
        _parties = parties;
        _designs = designs;
        Recalculate();
        AllamErp.Wpf.Services.UiTask.Fire(() => LoadLibraryAsync(), "SilkJobFormView");
    }

    private readonly AllamErp.Infrastructure.Services.DesignLibraryService _designs;

    private async Task LoadLibraryAsync()
    {
        try
        {
            var list = await _designs.PickerAsync();
            LibraryDesigns.Clear();
            foreach (var item in list) LibraryDesigns.Add(item);
            LibraryHint = LibraryDesigns.Count == 0
                ? "المكتبة فاضية — ارفع رسمة من شاشة مكتبة الرسمات"
                : "من مكتبة الرسمات";
        }
        catch
        {
            LibraryHint = "من مكتبة الرسمات";
        }
    }

    /// <summary>معاينة الرسمة مكبّرة — من نفس الصورة أو من الرسمة المختارة من المكتبة.</summary>
    [RelayCommand]
    private void PreviewDesign()
    {
        var path = SelectedLibraryDesign?.FilePath ?? ImagePreviewPath;
        var title = SelectedLibraryDesign?.Name ?? (string.IsNullOrWhiteSpace(ImageName) ? "الرسمة" : ImageName);
        var facts = SelectedLibraryDesign is { } picked
            ? $"{picked.Code} · نسخة {picked.Version}"
            : "صورة أمر الطباعة";

        var window = new AllamErp.Wpf.Views.DesignPreviewWindow(path, title, facts)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };
        window.ShowDialog();
    }

    partial void OnSelectedLibraryDesignChanged(AllamErp.Infrastructure.Services.DesignPickerItem? value)
    {
        if (value is null) return;
        DesignImage = value.FilePath;
        ImageName = value.Name;
        HasImage = true;
        ImagePreviewPath = value.FilePath;
    }

    public string ColorsScreensText => ColorsCount + " / " + ScreensCount;

    public ObservableCollection<SilkOption> Customers { get; } = new();
    public ObservableCollection<SilkOrderLink> Orders { get; } = new();

    public ObservableCollection<string> InkTypes { get; } = new()
    {
        "بلاستيزول", "مائي", "فوليوم", "بيجمنت", "تفريغ", "فويل", "جلتر"
    };

    public ObservableCollection<string> PrintLocations { get; } = new()
    {
        "صدر", "ظهر", "صدر وظهر", "كم", "جيب", "شاملة"
    };

    public ObservableCollection<string> Meshes { get; } = new() { "43T", "77T", "90T", "120T" };

    public ObservableCollection<string> Statuses { get; } = new(SilkStatus.All.Select(SilkStatus.Label));

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    private void BeginLoadVisual()
    {
        if (++_loadDepth != 1) return;
        var token = ++_visualToken;
        _ = ShowLoadingVisualAfterDelayAsync(token);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && _loadDepth > 0) SetLoadingVisual(true);
    }

    private void EndLoadVisual(bool success)
    {
        if (--_loadDepth > 0) return;
        if (success) _hasLoadedOnce = true;
        _visualToken++;
        SetLoadingVisual(false);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _loading = true;
        try
        {
            var page = await _parties.LoadAsync(new PartiesFilter("customer", null, false, 1, 200));
            Customers.Clear();
            foreach (var row in page.Rows) Customers.Add(new SilkOption(row.Id, row.Name));
            SelectedCustomer = Customers.FirstOrDefault();

            Orders.Clear();
            Orders.Add(new SilkOrderLink(null, "بدون ربط (تشغيل مستقل)"));
            foreach (var option in await _silk.ListOrderOptionsAsync())
            {
                Orders.Add(new SilkOrderLink(option.Id, option.Label));
            }

            HasOrders = Orders.Count > 1;
            SelectedOrder = Orders[0];
            Status = SilkStatus.Label(SilkStatus.ScreensPrep);
            JobNumber = await _silk.NextJobNumberAsync();

            // جاي من «تعديل» في قائمة الأوامر؟ بنحمّل الأمر بدل ما نبدأ جديد.
            if (AllamErp.Wpf.Navigation.ScreenRequest.Peek("SilkJob") is { } editJobId)
            {
                AllamErp.Wpf.Navigation.ScreenRequest.Take("SilkJob");
                await LoadExistingAsync(editJobId);
                return;
            }

            Recalculate();
        }
        finally
        {
            _loading = false;
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private string StatusValue =>
        SilkStatus.All.FirstOrDefault(s => SilkStatus.Label(s) == Status) ?? SilkStatus.ScreensPrep;

    public SilkScreenCostingParams Params() => new(
        Quantity: QtyRequired,
        ColorsCount: ColorsCount,
        ScreensCount: ScreensCount,
        InkCostPerKg: InkCostPerKg,
        InkGramsPerPrint: InkGramsPerPrint,
        FilmCostPerColor: FilmCostPerColor,
        EmulsionCostPerScreen: EmulsionCostPerScreen,
        LaborCostPerPiece: LaborCostPerPiece,
        ElectricityCostPerPiece: ElectricityCostPerPiece,
        CleaningSolventsCostTotal: SolventsCostTotal,
        SellingPricePerPiece: SellingPrice);

    public void Recalculate()
    {
        // مفيش أرقام مخترعة: لو أي مدخل ناقص بنقول للمستخدم يكتبه بدل ما نطلع تكلفة وهمية.
        var missing = SilkScreenCosting.MissingInputs(Params());
        if (missing.Count > 0)
        {
            CostHint = "اكتب: " + string.Join(" · ", missing);
            InkCostPerPiece = PrepCostPerPiece = LaborPerPiece = OverheadPerPiece = "0.00";
            TotalUnitCost = TotalJobCost = TotalRevenue = NetProfit = BreakEven = "0.00";
            ProfitMargin = "0.00%";
            return;
        }

        CostHint = string.Empty;
        var p = SilkScreenCosting.Calculate(Params());

        InkCostPerPiece = Money(p.InkCostPerPiece);
        PrepCostPerPiece = Money(p.ScreensPrepCostPerPiece);
        LaborPerPiece = Money(p.LaborCostPerPiece);
        OverheadPerPiece = Money(p.OverheadCostPerPiece);
        TotalUnitCost = Money(p.TotalUnitCost);
        TotalJobCost = Money(p.TotalJobCost);
        TotalRevenue = Money(p.TotalRevenue);
        NetProfit = Money(p.NetProfit);
        ProfitMargin = ArFormat.Percent(p.ProfitMarginPercent, "N2");
        BreakEven = Money(p.BreakEvenPrice);

        MarginTone = ToneFor(p);
        ProfitTone = p.IsLoss ? ToneRed : ToneGreen;
        MarginArc = BuildArc((double)p.ProfitMarginPercent / 100d, 158, 14);

        var parts = p.InkCostPerPiece + p.LaborCostPerPiece + p.ScreensPrepCostPerPiece + p.OverheadCostPerPiece;
        InkShare = Share(p.InkCostPerPiece, parts);
        LaborShare = Share(p.LaborCostPerPiece, parts);
        PrepShare = Share(p.ScreensPrepCostPerPiece, parts);
        OverheadShare = Share(p.OverheadCostPerPiece, parts);

        IsBelowBreakEven = p.TotalUnitCost > 0m && SellingPrice < p.TotalUnitCost;
        BreakEvenMessage = IsBelowBreakEven
            ? "السعر " + Money(SellingPrice) + " أقل من نقطة التعادل " + Money(p.TotalUnitCost)
              + " — كل قطعة بتخسر " + Money(p.TotalUnitCost - SellingPrice) + " جنيه"
            : string.Empty;

        PriceNote = IsBelowBreakEven
            ? "سعرك تحت التعادل بـ " + Money(p.TotalUnitCost - SellingPrice) + " جنيه للقطعة"
            : "سعرك أعلى من التعادل بـ " + Money(SellingPrice - p.TotalUnitCost) + " جنيه للقطعة";

        BuildRuler(p);
    }

    /// <summary>
    /// مسطرة السعر: مقياس خطي واحد. النطاق من أقل قيمة (التعادل أو سعر البيع) ناقص هامش صغير،
    /// لأعلى قيمة (أعلى سعر مقترح أو سعر البيع) زائد هامش صغير — وكل علامة بنفس الدالة.
    /// </summary>
    private void BuildRuler(SilkScreenProfitability p)
    {
        var topRecommended = Math.Max(
            Math.Max(p.RecommendedPrice20, p.RecommendedPrice30),
            Math.Max(p.RecommendedPrice40, p.RecommendedPrice50));

        var lowValue = Math.Min(p.BreakEvenPrice, SellingPrice);
        var highValue = Math.Max(topRecommended, SellingPrice);

        var lo = (double)lowValue - RulerBelowPad;
        var hi = (double)highValue + RulerAbovePad;
        var span = Math.Max(0.01d, hi - lo);
        var usable = RulerWidth - (2 * RulerPadding);

        double X(decimal value) => RulerPadding + ((double)value - lo) / span * usable;

        RulerAxisStart = RulerPadding;
        RulerAxisEnd = RulerWidth - RulerPadding;
        RulerBreakEvenX = X(p.BreakEvenPrice);
        RulerPinX = X(SellingPrice);
        RulerPinLabel = "سعرك " + Money(SellingPrice);
        RulerPinTone = IsBelowBreakEven ? "#FF6B5E" : "#5FE0B4";
        RulerPinLabelX = Math.Clamp(RulerPinX - 40d, 0d, RulerWidth - 80d);
        RulerBreakEvenLabelX = Math.Clamp(RulerBreakEvenX + 4d, 0d, RulerWidth - 86d);
        // «سعرك» و«التعادل» تحت الخط سوا، ولو اتلامسوا نرفع «التعادل» فوق الخط.
        var collide = Math.Abs(RulerPinLabelX - RulerBreakEvenLabelX) < 88d;
        RulerBreakEvenLabelTop = collide ? 4d : 43d;
        RulerPinLabelTop = 43d;

        var marks = new List<(double X, decimal Price, decimal Cost, string Tone)>
        {
            (X(p.RecommendedPrice20), p.RecommendedPrice20, p.TotalUnitCost, ToneAmber),
            (X(p.RecommendedPrice30), p.RecommendedPrice30, p.TotalUnitCost, ToneAmber),
            (X(p.RecommendedPrice40), p.RecommendedPrice40, p.TotalUnitCost, ToneGreen),
            (X(p.RecommendedPrice50), p.RecommendedPrice50, p.TotalUnitCost, ToneGreen),
        };

        // شيبس متساوية العرض جنب بعضها من غير تراكب — محسوبة من مواضع الأسعار مش إحداثيات ثابتة.
        const double chipWidth = 42d;
        const double chipGap = 3d;
        var lefts = new List<double>(marks.Count);
        var cursor = double.NegativeInfinity;
        foreach (var m in marks)
        {
            var left = Math.Max(m.X - (chipWidth / 2d), cursor + chipWidth + chipGap);
            lefts.Add(left);
            cursor = left;
        }

        var overflow = (lefts[^1] + chipWidth) - (RulerWidth - 2d);
        if (overflow > 0d)
        {
            for (var i = 0; i < lefts.Count; i++) lefts[i] -= overflow;
        }

        if (lefts[0] < 2d)
        {
            var shift = 2d - lefts[0];
            for (var i = 0; i < lefts.Count; i++) lefts[i] += shift;
        }

        RulerMarks.Clear();
        for (var i = 0; i < marks.Count; i++)
        {
            AddMark(marks[i].X, lefts[i], chipWidth, marks[i].Price, marks[i].Cost, marks[i].Tone);
        }
    }

    private void AddMark(double x, double chipLeft, double chipWidth, decimal price, decimal unitCost, string tone)
    {
        // تكلفة صفر = التكلفة مش مسجّلة: الشريحة كانت بتقول «هامش ٠٪» وجنبها ربح = السعر كله —
        // تناقض في نفس الشاشة. دلوقتي بتقول «هامش —» في الحالتين.
        var margin = MarginMath.MarginPct(price, unitCost, costRecorded: unitCost > 0m);
        var amber = tone == ToneAmber;
        RulerMarks.Add(new SilkRulerMark(
            x,
            chipLeft,
            chipWidth,
            Money(price),
            margin is { } marginValue
                ? "هامش " + ArFormat.Isolate(marginValue.ToString("N0", CultureInfo.InvariantCulture) + "٪")
                : "هامش " + MoneyFormat.Placeholder,
            amber ? "#F6D79A" : "#8FE7C4",
            amber ? "#33E0A02B" : "#2E4FD1A5",
            amber ? "#73E0A02B" : "#734FD1A5"));
    }

    private static string ToneFor(SilkScreenProfitability p) =>
        p.IsLoss ? ToneLoss : p.ProfitMarginPercent >= 40m ? ToneGreen : p.ProfitMarginPercent >= 20m ? ToneAmber : ToneRed;

    private static double Share(decimal part, decimal total) =>
        total <= 0m ? 0d : Math.Round((double)(part / total) * 100d, 2);

    /// <summary>قوس الهامش: بيتقفل مع عقارب الساعة بدءًا من فوق.</summary>
    private static Geometry BuildArc(double percent, double size, double thickness)
    {
        var geometry = new StreamGeometry();
        if (percent <= 0.001d)
        {
            geometry.Freeze();
            return geometry;
        }

        var radius = (size - thickness) / 2d;
        var center = size / 2d;
        var sweep = Math.Min(percent, 1d) * 359.99d;
        var endAngle = (-90d + sweep) * Math.PI / 180d;

        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(center, center - radius), isFilled: false, isClosed: false);
            ctx.ArcTo(
                new Point(center + radius * Math.Cos(endAngle), center + radius * Math.Sin(endAngle)),
                new Size(radius, radius),
                0d,
                sweep > 180d,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }

    [RelayCommand]
    private void PickImage()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "اختيار صورة التصميم",
            Filter = "صور|*.png;*.jpg;*.jpeg;*.bmp;*.webp|كل الملفات|*.*"
        };

        if (dialog.ShowDialog() != true) return;

        // بند ٦٢: تحقق من النوع والحجم، وضغط الصورة قبل الحفظ.
        var prepared = AllamErp.Wpf.Services.ImageFiles.Prepare(dialog.FileName);
        if (prepared.IsFailure)
        {
            Message = prepared.Error.Message;
            HasMessage = true;
            return;
        }

        var target = prepared.Value;
        DesignImage = target;
        ImagePreviewPath = target;
        ImageName = Path.GetFileName(dialog.FileName);
        HasImage = true;
    }

    [RelayCommand]
    private void ClearImage()
    {
        DesignImage = string.Empty;
        ImagePreviewPath = null;
        ImageName = string.Empty;
        HasImage = false;
    }

    /// <summary>أزرار الزيادة والنقصان على الحقول الرقمية: "colors+", "colors-", "printed+", …</summary>
    [RelayCommand]
    private void Step(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec) || spec.Length < 2) return;
        var up = spec.EndsWith("+", StringComparison.Ordinal);
        var key = spec[..^1];
        var delta = up ? 1 : -1;

        switch (key)
        {
            case "colors":
                ColorsCount = Math.Clamp(ColorsCount + delta, 1, 12);
                break;
            case "screens":
                ScreensCount = Math.Clamp(ScreensCount + delta, 1, 12);
                break;
            case "printed":
                QtyPrinted = Math.Max(0, QtyPrinted + delta);
                break;
            case "defects":
                DefectQty = Math.Max(0, DefectQty + delta);
                break;
        }
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");

    [RelayCommand]
    /// <summary>تحميل أمر محفوظ في الفورم للتعديل — كل حقل بيرجع زي ما اتحفظ.</summary>
    public async Task LoadExistingAsync(int jobId)
    {
        var detail = await _silk.GetAsync(jobId);
        if (detail is null)
        {
            Message = "الأمر غير موجود.";
            HasMessage = true;
            return;
        }

        _editingJobId = detail.Id;
        _loadedProductionOrderId = detail.ProductionOrderId;
        IsEditing = true;

        JobNumber = detail.JobNumber;
        SelectedCustomer = Customers.FirstOrDefault(c => c.Id == detail.CustomerId) ?? SelectedCustomer;
        SelectedOrder = detail.ProductionOrderId is int orderId
            ? Orders.FirstOrDefault(o => o.OrderId == orderId) ?? Orders.FirstOrDefault()
            : Orders.FirstOrDefault();
        JobTitle = detail.JobTitle;
        QtyRequired = detail.QtyRequired;
        ColorsCount = Math.Max(1, detail.ColorsCount);
        ScreensCount = Math.Max(1, detail.ScreensCount);
        if (!string.IsNullOrWhiteSpace(detail.InkType)) InkType = detail.InkType;
        if (!string.IsNullOrWhiteSpace(detail.PrintLocation)) PrintLocation = detail.PrintLocation;
        if (!string.IsNullOrWhiteSpace(detail.MeshCount)) MeshCount = detail.MeshCount;
        if (!string.IsNullOrWhiteSpace(detail.DryerTemp)) DryerTemp = detail.DryerTemp;
        DesignImage = detail.DesignImage ?? string.Empty;
        FilmReady = detail.FilmReady;
        ScreensReady = detail.ScreensReady;
        Notes = detail.Notes ?? string.Empty;
        SellingPrice = detail.SellingPricePerPiece;
        if (detail.Costing is { } costing)
        {
            // الأمر محفوظ بمدخلاته: الفورم بيفتح بنفس أرقام التكلفة مش بافتراضيات جديدة.
            if (costing.InkCostPerKg is { } inkKg) InkCostPerKg = inkKg;
            if (costing.InkGramsPerPrint is { } grams) InkGramsPerPrint = grams;
            if (costing.FilmCostPerColor is { } film) FilmCostPerColor = film;
            if (costing.EmulsionCostPerScreen is { } emulsion) EmulsionCostPerScreen = emulsion;
            if (costing.LaborCostPerPiece is { } labor) LaborCostPerPiece = labor;
            if (costing.ElectricityCostPerPiece is { } electricity) ElectricityCostPerPiece = electricity;
            if (costing.CleaningSolventsCostTotal is { } solvents) SolventsCostTotal = solvents;
        }
        QtyPrinted = detail.QtyPrinted;
        DefectQty = detail.DefectQty;
        Status = SilkStatus.Label(detail.Status);
        OrderDate = detail.OrderDate.ToDateTime(TimeOnly.MinValue);

        CanEditQtyField = detail.Limits.CanEditQty;
        CanEditPriceField = detail.Limits.CanEditPrice;
        EditNotice = detail.Limits.Notice ?? string.Empty;
        HasEditNotice = !string.IsNullOrWhiteSpace(EditNotice);

        Recalculate();
        MarkClean();

        // مدخلات الحاسبة (سعر الكيلو، الجرامات، الفيلم…) مش محفوظة على الأمر — المحفوظ هو ناتج
        // التكلفة. فبنعرض المحفوظ، والحاسبة تحت بتحسب من المدخلات اللي تتكتب دلوقتي.
        var savedCost = detail.Costing is null
            ? " الأمر قديم ومدخلات حاسبته مش محفوظة — الحاسبة تحت هتحسب من الأرقام اللي تكتبها."
            : string.Empty;
        savedCost += detail.CostPerPiece > 0m
            ? " التكلفة المحفوظة للقطعة: " + detail.CostPerPiece.ToString("N2", CultureInfo.InvariantCulture) + " ج.م."
            : string.Empty;
        Message = (detail.Limits.CanEdit
            ? "بتعدّل أمر محفوظ — التكلفة هتتحسب من جديد على الأرقام اللي فوق."
            : EditNotice) + savedCost;
        HasMessage = true;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        TitleInvalid = false;
        TitleError = string.Empty;

        if (string.IsNullOrWhiteSpace(JobTitle))
        {
            TitleInvalid = true;
            TitleError = "اسم الرسمة مطلوب";
            Message = "اسم الرسمة مطلوب";
            HasMessage = true;
            return;
        }

        if (SelectedCustomer is null)
        {
            Message = "اختر العميل أولاً";
            HasMessage = true;
            return;
        }

        var request = new SilkJobRequest(
            ProductionOrderId: SelectedOrder?.OrderId,
            CustomerId: SelectedCustomer.Id,
            JobTitle: JobTitle.Trim(),
            QtyRequired: QtyRequired,
            ColorsCount: ColorsCount,
            ScreensCount: ScreensCount,
            InkType: InkType,
            PrintLocation: PrintLocation,
            MeshCount: MeshCount,
            DryerTemp: DryerTemp,
            DesignImage: string.IsNullOrWhiteSpace(DesignImage) ? null : DesignImage,
            FilmReady: FilmReady,
            ScreensReady: ScreensReady,
            Notes: string.IsNullOrWhiteSpace(Notes) ? null : Notes,
            SellingPricePerPiece: SellingPrice,
            Costing: Params(),
            InitialStatus: StatusValue,
            OrderDate: OrderDate is { } date ? DateOnly.FromDateTime(date) : null);

        // أمر محفوظ: نفس الطلب بيمر على UpdateAsync (بيعيد حساب التكلفة ويزامن تكلفة أمر الإنتاج).
        // ربط أمر الإنتاج بيتحفظ زي ما هو لو المستخدم ما اختارش ربط تاني.
        var result = _editingJobId > 0
            ? await _silk.UpdateAsync(_editingJobId, request with
            {
                ProductionOrderId = SelectedOrder?.OrderId ?? _loadedProductionOrderId
            })
            : await _silk.CreateAsync(request);
        if (result.IsSuccess && SelectedLibraryDesign is { } picked)
        {
            // الرسمة المختارة من المكتبة بتتربط بالأمر وتتسجل في سجل استخدامها.
            await _designs.AttachToJobNumberAsync(result.Value.JobNumber, picked.Id);
        }

        if (result.IsSuccess)
        {
            Message = _editingJobId > 0
                ? "تم تحديث أمر الطباعة رقم " + result.Value
                : "تم حفظ أمر الطباعة برقم " + result.Value;
            HasMessage = true;
            if (_editingJobId == 0) JobNumber = await _silk.NextJobNumberAsync();
            ShellNavigation.Show("Silk");
        }
        else
        {
            Message = result.Error.Message;
            HasMessage = true;
        }
    }

    [RelayCommand]
    private void Reset()
    {
        JobTitle = string.Empty;
        DesignImage = string.Empty;
        ImagePreviewPath = null;
        ImageName = string.Empty;
        HasImage = false;
        SelectedOrder = Orders.FirstOrDefault();
        Status = SilkStatus.Label(SilkStatus.ScreensPrep);
        QtyRequired = 0;
        ColorsCount = 1;
        ScreensCount = 1;
        InkType = "بلاستيزول";
        PrintLocation = "صدر";
        MeshCount = "77T";
        DryerTemp = "160°C";
        FilmReady = false;
        ScreensReady = false;
        Notes = string.Empty;
        QtyPrinted = 0;
        DefectQty = 0;
        SellingPrice = 0m;
        HasMessage = false;
        TitleInvalid = false;
        TitleError = string.Empty;
        Recalculate();
    }

    private static string Money(decimal value) => ArFormat.Number(value, "N2");

    partial void OnQtyRequiredChanged(int value) => Recalc();
    partial void OnColorsCountChanged(int value)
    {
        OnPropertyChanged(nameof(ColorsScreensText));
        Recalc();
    }
    partial void OnScreensCountChanged(int value)
    {
        OnPropertyChanged(nameof(ColorsScreensText));
        Recalc();
    }
    partial void OnInkCostPerKgChanged(decimal value) => Recalc();
    partial void OnInkGramsPerPrintChanged(decimal value) => Recalc();
    partial void OnFilmCostPerColorChanged(decimal value) => Recalc();
    partial void OnEmulsionCostPerScreenChanged(decimal value) => Recalc();
    partial void OnLaborCostPerPieceChanged(decimal value) => Recalc();
    partial void OnElectricityCostPerPieceChanged(decimal value) => Recalc();
    partial void OnSolventsCostTotalChanged(decimal value) => Recalc();
    partial void OnSellingPriceChanged(decimal value) => Recalc();

    private void Recalc()
    {
        if (_loading) return;
        Recalculate();
    }
}
