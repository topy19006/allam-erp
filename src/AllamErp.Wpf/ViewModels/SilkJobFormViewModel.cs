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

public sealed record SilkOption(int Id, string Name);

/// <summary>اختيار ربط الأمر بأوردر مصنع (null = تشغيل مستقل).</summary>
public sealed record SilkOrderLink(int? OrderId, string Label);

/// <summary>
/// نموذج أمر الطباعة: ١٧ حقل من المشروع القديم + الرقم التلقائي + الحاسبة الحية.
/// كل الأرقام المالية من `SilkScreenCosting` في الـDomain — مفيش حساب هنا.
/// </summary>
public sealed partial class SilkJobFormViewModel : ObservableObject
{
    // ألوان الشرائح: أخضر ≥٤٠٪ · عنبري ٢٠–٤٠٪ · أحمر <٢٠٪ · خسارة أحمر غامق
    private const string ToneGreen = "#4FD1A5";
    private const string ToneGreenInk = "#127A57";
    private const string ToneAmber = "#E0A02B";
    private const string ToneRed = "#FF6B5E";
    private const string ToneLoss = "#B42318";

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
    [ObservableProperty] private bool hasImage;
    [ObservableProperty] private int qtyRequired = 500;
    [ObservableProperty] private int colorsCount = 2;
    [ObservableProperty] private int screensCount = 2;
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
    [ObservableProperty] private decimal sellingPrice = 22m;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;

    // مدخلات الحاسبة (نفس افتراضيات القديم) — ظاهرة وقابلة للتعديل
    [ObservableProperty] private decimal inkCostPerKg = 350m;
    [ObservableProperty] private decimal inkGramsPerPrint = 8m;
    [ObservableProperty] private decimal filmCostPerColor = 50m;
    [ObservableProperty] private decimal emulsionCostPerScreen = 70m;
    [ObservableProperty] private decimal laborCostPerPiece = 3.5m;
    [ObservableProperty] private decimal electricityCostPerPiece = 0.5m;
    [ObservableProperty] private decimal solventsCostTotal = 150m;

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
    [ObservableProperty] private string price20 = "0.00";
    [ObservableProperty] private string price30 = "0.00";
    [ObservableProperty] private string price40 = "0.00";
    [ObservableProperty] private string price50 = "0.00";

    // عرض الحاسبة الغامق
    [ObservableProperty] private string marginTone = ToneGreen;
    [ObservableProperty] private string profitTone = ToneGreen;
    [ObservableProperty] private Geometry marginArc = Geometry.Empty;
    [ObservableProperty] private double inkShare;
    [ObservableProperty] private double prepShare;
    [ObservableProperty] private double laborShare;
    [ObservableProperty] private double overheadShare;
    [ObservableProperty] private string price20Tone = ToneAmber;
    [ObservableProperty] private string price30Tone = ToneAmber;
    [ObservableProperty] private string price40Tone = ToneGreen;
    [ObservableProperty] private string price50Tone = ToneGreen;
    [ObservableProperty] private string price20Margin = "هامش ٢٠٪";
    [ObservableProperty] private string price30Margin = "هامش ٣٠٪";
    [ObservableProperty] private string price40Margin = "هامش ٤٠٪";
    [ObservableProperty] private string price50Margin = "هامش ٥٠٪";
    [ObservableProperty] private bool isBelowBreakEven;
    [ObservableProperty] private string breakEvenMessage = string.Empty;

    public SilkJobFormViewModel(SilkScreenService silk, PartiesQueryService parties)
    {
        _silk = silk;
        _parties = parties;
        Recalculate();
    }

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

    public async Task LoadAsync()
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

            SelectedOrder = Orders[0];
            Status = SilkStatus.Label(SilkStatus.ScreensPrep);
            JobNumber = await _silk.NextJobNumberAsync();
            Recalculate();
        }
        finally
        {
            _loading = false;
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
        var p = SilkScreenCosting.Calculate(Params());

        InkCostPerPiece = Money(p.InkCostPerPiece);
        PrepCostPerPiece = Money(p.ScreensPrepCostPerPiece);
        LaborPerPiece = Money(p.LaborCostPerPiece);
        OverheadPerPiece = Money(p.OverheadCostPerPiece);
        TotalUnitCost = Money(p.TotalUnitCost);
        TotalJobCost = Money(p.TotalJobCost);
        TotalRevenue = Money(p.TotalRevenue);
        NetProfit = Money(p.NetProfit);
        ProfitMargin = p.ProfitMarginPercent.ToString("N2", CultureInfo.InvariantCulture) + "%";
        BreakEven = Money(p.BreakEvenPrice);
        Price20 = Money(p.RecommendedPrice20);
        Price30 = Money(p.RecommendedPrice30);
        Price40 = Money(p.RecommendedPrice40);
        Price50 = Money(p.RecommendedPrice50);

        MarginTone = ToneFor(p);
        ProfitTone = p.IsLoss ? ToneRed : ToneGreen;
        MarginArc = BuildArc((double)p.ProfitMarginPercent / 100d, 134, 13);

        var parts = p.InkCostPerPiece + p.ScreensPrepCostPerPiece + p.LaborCostPerPiece + p.OverheadCostPerPiece;
        InkShare = Share(p.InkCostPerPiece, parts);
        PrepShare = Share(p.ScreensPrepCostPerPiece, parts);
        LaborShare = Share(p.LaborCostPerPiece, parts);
        OverheadShare = Share(p.OverheadCostPerPiece, parts);

        Price20Tone = ToneForMargin(PriceMargin(p.TotalUnitCost, p.RecommendedPrice20));
        Price30Tone = ToneForMargin(PriceMargin(p.TotalUnitCost, p.RecommendedPrice30));
        Price40Tone = ToneForMargin(PriceMargin(p.TotalUnitCost, p.RecommendedPrice40));
        Price50Tone = ToneForMargin(PriceMargin(p.TotalUnitCost, p.RecommendedPrice50));

        Price20Margin = MarginLabel(p.TotalUnitCost, p.RecommendedPrice20);
        Price30Margin = MarginLabel(p.TotalUnitCost, p.RecommendedPrice30);
        Price40Margin = MarginLabel(p.TotalUnitCost, p.RecommendedPrice40);
        Price50Margin = MarginLabel(p.TotalUnitCost, p.RecommendedPrice50);

        IsBelowBreakEven = p.TotalUnitCost > 0m && SellingPrice < p.TotalUnitCost;
        if (IsBelowBreakEven)
        {
            var perPiece = p.TotalUnitCost - SellingPrice;
            BreakEvenMessage = "السعر " + Money(SellingPrice) + " أقل من نقطة التعادل " + Money(p.TotalUnitCost)
                               + " — كل قطعة بتخسر " + Money(perPiece) + " جنيه";
        }
        else
        {
            BreakEvenMessage = string.Empty;
        }
    }

    private static string ToneFor(SilkScreenProfitability p) =>
        p.IsLoss ? ToneLoss : p.ProfitMarginPercent >= 40m ? ToneGreen : p.ProfitMarginPercent >= 20m ? ToneAmber : ToneRed;

    private static string ToneForMargin(decimal marginPct) =>
        marginPct >= 40m ? ToneGreen : marginPct >= 20m ? ToneAmber : ToneRed;

    private static decimal PriceMargin(decimal unitCost, decimal price) =>
        price <= 0m ? 0m : decimal.Round((price - unitCost) / price * 100m, 2);

    private static string MarginLabel(decimal unitCost, decimal price)
    {
        var margin = PriceMargin(unitCost, price);
        return "هامش " + margin.ToString("N0", CultureInfo.InvariantCulture) + "٪";
    }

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

        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamErp", "artwork");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, Guid.NewGuid().ToString("N") + Path.GetExtension(dialog.FileName));
        File.Copy(dialog.FileName, target, overwrite: true);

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

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (SelectedCustomer is null)
        {
            Message = "اختر العميل أولاً";
            HasMessage = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(JobTitle))
        {
            Message = "اسم الرسمة مطلوب";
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
            InitialStatus: StatusValue);

        var result = await _silk.CreateAsync(request);
        if (result.IsSuccess)
        {
            Message = "تم حفظ أمر الطباعة برقم " + result.Value;
            HasMessage = true;
            JobNumber = await _silk.NextJobNumberAsync();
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
        QtyRequired = 500;
        ColorsCount = 2;
        ScreensCount = 2;
        InkType = "بلاستيزول";
        PrintLocation = "صدر";
        MeshCount = "77T";
        DryerTemp = "160°C";
        FilmReady = false;
        ScreensReady = false;
        Notes = string.Empty;
        QtyPrinted = 0;
        DefectQty = 0;
        SellingPrice = 22m;
        HasMessage = false;
        Recalculate();
    }

    private static string Money(decimal value) => ArFormat.Number(value, "N2");

    partial void OnQtyRequiredChanged(int value) => Recalc();
    partial void OnColorsCountChanged(int value) => Recalc();
    partial void OnScreensCountChanged(int value) => Recalc();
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
