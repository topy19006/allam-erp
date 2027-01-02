using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Wpf.Formatting;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>اختيار نوع التشغيل في نموذج أمر القسم.</summary>
public sealed record OperationModeOption(OperationMode Mode, string Title) { public override string ToString() => Title; }

/// <summary>لون على الشبلونة في النموذج — بيتعدّل في الجدول مباشرة.</summary>
public sealed partial class SilkColorRow : ObservableObject
{
    [ObservableProperty] private int colorNo = 1;
    [ObservableProperty] private string name = string.Empty;
    [ObservableProperty] private string inkType = "بلاستيزول";
    [ObservableProperty] private int printOrder = 1;
    [ObservableProperty] private decimal gramsPerPiece;
    [ObservableProperty] private decimal pricePerKg;
    /// <summary>جرامات الحبر للسم٢ — صفر يعني ياخد قيمة الإعدادات.</summary>
    [ObservableProperty] private decimal gramsPerCm2;
    /// <summary>ألوان القطع اللي بيتطبع عليها اللون ده — مفصولة بفاصلة.</summary>
    [ObservableProperty] private string garmentColors = string.Empty;
}

/// <summary>مقاس على الأمر مع سقوط الطبعة.</summary>
public sealed partial class SilkSizeRow : ObservableObject
{
    [ObservableProperty] private string sizeName = string.Empty;
    [ObservableProperty] private int qty;
    [ObservableProperty] private decimal dropNeckCm;
    [ObservableProperty] private decimal dropWidthCm;
}

/// <summary>سطر في سلّم الربحية: النسبة والسعر المطلوب وإجمالي الأمر والربح.</summary>
public sealed record MarginStepRow(string Margin, string UnitPrice, string OrderTotal, string Profit,
    bool IsTheoretical, string Tone);

/// <summary>سطر في ورقة التكلفة المعروضة.</summary>
public sealed record SilkCostLineItem(string Title, string Total, string PerPiece, string Kind, bool IsFixed);

/// <summary>سطر في أعمدة التكلفة الجديدة: تكلفة اللون (حبر + فيلم) أو الشبلونة (شبلونة + إيمولشن + سنسيتايزر).</summary>
public sealed record SilkBreakdownItem(string Title, string PerPiece, string Total);

/// <summary>
/// نموذج أمر السلك سكرين جوه القسم — القسم متعبّي ومعطّل، وكل مدخلات التكلفة من الشاشة.
/// الحساب كله من `SilkOrderCosting` في الـDomain (مفيش حساب هنا)، والحفظ بيمشي على
/// `ISilkDepartmentOrders` / `SilkScreenService` بنفس الـ`SilkOrderSetup`.
/// </summary>
public sealed partial class SilkOrderFormViewModel : ObservableObject, IReloadableScreen, IDepartmentOrderForm, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveOrderCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SilkScreenService _silk;
    private readonly PartiesQueryService _parties;
    private readonly IPricingCalculator _pricing;
    private readonly SalesService _sales;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string departmentTitle = Departments.TitleAr(Departments.Silk);
    [ObservableProperty] private string jobNumber = "جديد";
    [ObservableProperty] private bool isEditing;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";
    [ObservableProperty] private bool hasMessage;

    // رأس الأمر
    [ObservableProperty] private SilkOption? selectedCustomer;
    [ObservableProperty] private string jobTitle = string.Empty;
    [ObservableProperty] private int qtyRequired;
    private bool _screensEditedByUser;
    [ObservableProperty] private decimal sellingPrice;
    [ObservableProperty] private string printLocation = string.Empty;
    [ObservableProperty] private string meshCount = string.Empty;
    [ObservableProperty] private string notes = string.Empty;

    // بيانات التشغيل
    [ObservableProperty] private OperationModeOption? selectedMode;
    [ObservableProperty] private bool machineOwned = true;
    [ObservableProperty] private decimal wastePercent;
    [ObservableProperty] private string machineTitle = "المكن ملكي";
    [ObservableProperty] private int minOrderQty;
    [ObservableProperty] private string minQtyHint = string.Empty;
    [ObservableProperty] private bool needsMinQtyOverride;
    [ObservableProperty] private string minQtyOverrideReason = string.Empty;
    [ObservableProperty] private int screensCount;
    [ObservableProperty] private string inkWarning = string.Empty;
    [ObservableProperty] private bool hasInkWarning;
    [ObservableProperty] private string inkGramsPerCm2Text = string.Empty;
    [ObservableProperty] private string blanksHint = string.Empty;
    [ObservableProperty] private bool blanksInCost;

    // مدخلات التكلفة الحقيقية
    [ObservableProperty] private decimal screenCostPerScreen;
    [ObservableProperty] private decimal filmCostPerColor;
    [ObservableProperty] private decimal emulsionCostPerScreen;
    [ObservableProperty] private decimal sensitizerCostPerScreen;
    [ObservableProperty] private decimal blockerCostTotal;
    [ObservableProperty] private decimal benzineCostTotal;
    [ObservableProperty] private decimal solventCostTotal;
    [ObservableProperty] private decimal labourCostPerPiece;
    [ObservableProperty] private decimal electricityCostPerPiece;
    [ObservableProperty] private decimal blanksCostPerPiece;

    // ورقة التكلفة
    [ObservableProperty] private string materialsTotal = "0.00";

    /// <summary>إجمالي عمود تكلفة الألوان (حبر + فيلم) — لازم يساوي حبر + فيلم في بنود الورقة.</summary>
    [ObservableProperty] private string colorsCostTotal = "0.00";

    /// <summary>إجمالي عمود تكلفة الشبلونات (شبلونة + إيمولشن + سنسيتايزر).</summary>
    [ObservableProperty] private string screensCostTotal = "0.00";

    [ObservableProperty] private bool hasColorCosts;
    [ObservableProperty] private bool hasScreenCosts;
    [ObservableProperty] private bool breakdownMatches;
    [ObservableProperty] private string breakdownNote = string.Empty;
    [ObservableProperty] private string labourTotal = "0.00";
    [ObservableProperty] private string overheadTotal = "0.00";
    [ObservableProperty] private string wasteTotal = "0.00";
    [ObservableProperty] private string costTotal = "0.00";
    [ObservableProperty] private string unitCost = "0.00";
    [ObservableProperty] private string revenueTotal = "0.00";
    [ObservableProperty] private string profitTotal = "0.00";
    [ObservableProperty] private string marginText = "0%";
    [ObservableProperty] private string marginTone = "success";
    [ObservableProperty] private bool isLoss;

    public SilkOrderFormViewModel(SilkScreenService silk, PartiesQueryService parties, IPricingCalculator pricing,
        SalesService sales)
    {
        _silk = silk;
        _parties = parties;
        _pricing = pricing;
        _sales = sales;
    }

    // سلّم الربحية: المستخدم يدخل تكلفته والبرنامج يقول له السعر لكل نسبة
    [ObservableProperty] private double ladderPercent = 30;
    [ObservableProperty] private string ladderUnitPrice = "0.00";
    [ObservableProperty] private string ladderOrderTotal = "0.00";
    [ObservableProperty] private string ladderProfit = "0.00";
    [ObservableProperty] private string ladderNote = string.Empty;
    [ObservableProperty] private string actualMarginText = string.Empty;
    [ObservableProperty] private bool hasActualMargin;

    public ObservableCollection<SilkOption> Customers { get; } = new();
    public ObservableCollection<OperationModeOption> ModeOptions { get; } = new(
        OperationModes.All.Select(m => new OperationModeOption(m, OperationModes.TitleAr(m))));
    public ObservableCollection<string> InkTypes { get; } = new()
    {
        "بلاستيزول", "بلاستيزول فوم", "بلاستيزول رابر", "بلاستيزول مائي", "مائي", "بيجمنت", "فويل", "جلتر"
    };
    public ObservableCollection<SilkColorRow> Colors { get; } = new();
    public ObservableCollection<SilkSizeRow> Sizes { get; } = new();
    public ObservableCollection<SilkCostLineItem> Lines { get; } = new();

    /// <summary>تكلفة كل لون على حدة (حبره + فيلمه) — عمود عرض، مش تكلفة زيادة.</summary>
    public ObservableCollection<SilkBreakdownItem> ColorCosts { get; } = new();

    /// <summary>تكلفة كل شبلونة (شبلونة + إيمولشن + سنسيتايزر) — عمود عرض، مش تكلفة زيادة.</summary>
    public ObservableCollection<SilkBreakdownItem> ScreenCosts { get; } = new();
    public ObservableCollection<MarginStepRow> Ladder { get; } = new();

    private int _jobId;
    private bool _loading;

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
        IsLoading = true;
        try
        {
            var defaults = await _silk.DefaultsAsync();
            DepartmentTitle = defaults.DepartmentTitleAr;
            MinOrderQty = defaults.MinOrderQty;
            MachineOwned = defaults.MachineOwned;
            WastePercent = defaults.WastePercent;
            InkGramsPerCm2Text = "تقدير الحبر: " + defaults.InkGramsPerCm2.ToString("0.####", CultureInfo.InvariantCulture)
                                 + " جم/سم² (من الإعدادات)";
            FilmCostPerColor = defaults.FilmCostPerColor;
            EmulsionCostPerScreen = defaults.EmulsionCostPerScreen;
            SelectedMode = ModeOptions.FirstOrDefault(m => m.Mode == defaults.DefaultMode) ?? ModeOptions.FirstOrDefault();

            var page = await _parties.LoadAsync(new PartiesFilter("customer", null, false, 1, 200));
            Customers.Clear();
            foreach (var row in page.Rows) Customers.Add(new SilkOption(row.Id, row.Name));
            SelectedCustomer ??= Customers.FirstOrDefault();

            var requested = ScreenRequest.Take("SilkOrder");
            if (requested is > 0) await LoadOrderAsync(requested.Value);
            else NewOrder();

            Recalculate();
        }
        finally
        {
            IsLoading = false;
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    public Task ReloadAsync() => LoadAsync();

    private async Task LoadOrderAsync(int jobId)
    {
        var sheet = await _silk.SheetAsync(jobId);
        if (sheet.IsFailure)
        {
            Message = sheet.Error.Message;
            MessageTone = "danger";
            HasMessage = true;
            NewOrder();
            return;
        }

        var view = sheet.Value;
        _jobId = view.JobId;
        IsEditing = true;
        JobNumber = view.JobNumber;
        QtyRequired = view.QtyRequired;
        ScreensCount = view.ScreensCount;
        _screensEditedByUser = true;
        SellingPrice = view.SalePricePerPiece;
        SelectedMode = ModeOptions.FirstOrDefault(m => m.Mode == view.Mode) ?? SelectedMode;
        MachineOwned = view.MachineOwned;
        WastePercent = view.WastePercent;
        JobTitle = view.DesignName ?? string.Empty;
        SelectedCustomer = Customers.FirstOrDefault(c => c.Id == view.CustomerId) ?? SelectedCustomer;

        Colors.Clear();
        foreach (var color in view.Colors)
        {
            Colors.Add(new SilkColorRow
            {
                ColorNo = color.ColorNo,
                Name = color.Name,
                InkType = color.InkType ?? "بلاستيزول",
                PrintOrder = color.PrintOrder,
                GramsPerPiece = color.GramsPerPiece,
                PricePerKg = color.PricePerKg,
                GramsPerCm2 = color.GramsPerCm2,
                GarmentColors = string.Join("، ", color.GarmentColors ?? Array.Empty<string>())
            });
        }

        Sizes.Clear();
        foreach (var size in view.Sizes)
        {
            Sizes.Add(new SilkSizeRow
            {
                SizeName = size.SizeName, Qty = size.Qty,
                DropNeckCm = size.DropNeckCm, DropWidthCm = size.DropWidthCm
            });
        }

        Recalculate();
    }

    private void NewOrder()
    {
        _jobId = 0;
        IsEditing = false;
        JobNumber = "جديد";
        JobTitle = string.Empty;
        QtyRequired = 0;
        SellingPrice = 0m;
        Colors.Clear();
        AddColorRow(new SilkColorRow { ColorNo = 1, Name = "أبيض", PrintOrder = 1, InkType = "بلاستيزول" });
        _screensEditedByUser = false;
        ScreensCount = 1;
        Sizes.Clear();
        Sizes.Add(new SilkSizeRow { SizeName = "L", DropNeckCm = 7m, DropWidthCm = 28m });
        Recalculate();
    }

    [RelayCommand]
    private void AddColor()
    {
        var next = Colors.Count + 1;
        AddColorRow(new SilkColorRow { ColorNo = next, PrintOrder = next, InkType = "بلاستيزول" });
        Recalculate();
    }

    [RelayCommand]
    private void RemoveColor(SilkColorRow? row)
    {
        if (row is null) return;
        Colors.Remove(row);
        Recalculate();
    }

    /// <summary>كل تعديل في صف لون (جرامات أو سعر) بيحدّث ورقة التكلفة فورًا.</summary>
    private void AddColorRow(SilkColorRow row)
    {
        row.PropertyChanged += (_, _) => Recalculate();
        Colors.Add(row);
    }

    [RelayCommand]
    private void AddSize() => Sizes.Add(new SilkSizeRow { SizeName = string.Empty });

    [RelayCommand]
    private void RemoveSize(SilkSizeRow? row)
    {
        if (row is null) return;
        Sizes.Remove(row);
    }

    [RelayCommand]
    private void ToggleMachineOwned()
    {
        MachineOwned = !MachineOwned;
        MachineTitle = MachineOwned ? "المكن ملكي" : "تطبيع عند الغير";
        Recalculate();
    }

    public SilkOrderInput Input() => new(
        SelectedMode?.Mode ?? OperationModes.DefaultFor(Departments.Silk),
        QtyRequired,
        WastePercent,
        Colors.Select(c => new SilkInkSpec(c.ColorNo, c.Name, c.GramsPerPiece, c.PricePerKg)).ToList(),
        Colors.Count,
        Math.Max(1, ScreensCount),
        ScreenCostPerScreen,
        FilmCostPerColor,
        EmulsionCostPerScreen,
        SensitizerCostPerScreen,
        BlockerCostTotal,
        BenzineCostTotal,
        SolventCostTotal,
        LabourCostPerPiece,
        ElectricityCostPerPiece,
        BlanksCostPerPiece,
        SellingPrice);

    /// <summary>معاينة الورقة: البنود بند بند + الإجماليات + الهامش.</summary>
    public void Recalculate()
    {
        // عدد الشبلونات بيتبع عدد الألوان لحد ما المستخدم يعدّله (أرضية + لون = ٢ سكرين).
        if (!_screensEditedByUser && Colors.Count > 0 && ScreensCount != Colors.Count)
        {
            _loading = true;
            ScreensCount = Colors.Count;
            _loading = false;
        }

        var noGrams = Colors.Where(c => c.PricePerKg > 0m && c.GramsPerPiece <= 0m).Select(c => c.Name).ToList();
        HasInkWarning = noGrams.Count > 0;
        InkWarning = HasInkWarning
            ? "ألوان من غير جرامات للقطعة (هتتحسب صفر): " + string.Join("، ", noGrams)
            : string.Empty;

        var sheet = _silk.Preview(Input());

        Lines.Clear();
        foreach (var line in sheet.Lines)
        {
            Lines.Add(new SilkCostLineItem(line.TitleAr, Money(line.Total), Money(line.PerPiece),
                KindOf(line.Kind), line.IsFixed));
        }

        ColorCosts.Clear();
        foreach (var color in sheet.Colors ?? Array.Empty<SilkColorCost>())
            ColorCosts.Add(new SilkBreakdownItem("لون " + color.Name, Money(color.PerPiece), Money(color.Total)));
        ScreenCosts.Clear();
        foreach (var screen in sheet.Screens ?? Array.Empty<SilkScreenCost>())
            ScreenCosts.Add(new SilkBreakdownItem("شبلونة " + screen.ScreenNo, Money(screen.PerPiece), Money(screen.Total)));
        ColorsCostTotal = Money(sheet.ColorsCost);
        ScreensCostTotal = Money(sheet.ScreensCost);
        HasColorCosts = ColorCosts.Count > 0;
        HasScreenCosts = ScreenCosts.Count > 0;
        BreakdownMatches = sheet.BreakdownMatchesTotal;
        BreakdownNote = sheet.BreakdownMatchesTotal
            ? "أعمدة الألوان والشبلونات مجموعها = إجمالي التكلفة"
            : "فرق بين الأعمدة والإجمالي — راجع بنود التكلفة";

        MaterialsTotal = Money(sheet.Materials);
        LabourTotal = Money(sheet.Labour);
        OverheadTotal = Money(sheet.Overhead);
        WasteTotal = Money(sheet.Waste);
        CostTotal = Money(sheet.TotalCost);
        UnitCost = Money(sheet.UnitCost);
        RevenueTotal = Money(sheet.Revenue);
        ProfitTotal = Money(sheet.Profit);
        MarginText = ArFormat.Percent(sheet.MarginPercent, "N1");
        IsLoss = sheet.IsLoss;
        MarginTone = sheet.IsLoss ? "danger" : sheet.MarginPercent >= 40m ? "success" : sheet.MarginPercent >= 20m ? "warning" : "danger";

        BuildLadder(sheet);
        BlanksInCost = sheet.BlanksInCost;
        BlanksHint = sheet.BlanksInCost ? "قماش القطعة داخل التكلفة (لحسابي)" : "قماش القطعة بتاع العميل — مش في التكلفة (طباعة للغير)";

        NeedsMinQtyOverride = MinOrderQty > 0 && QtyRequired > 0 && QtyRequired < MinOrderQty;
        MinQtyHint = MinOrderQty > 0 ? "أقل كمية في الإعدادات: " + MinOrderQty.ToString("N0", CultureInfo.InvariantCulture) + " قطعة" : string.Empty;
    }

    /// <summary>
    /// سلّم ١٠٪ → ١٠٠٪ بخطوة ١٠٪: لكل نسبة سعر القطعة المطلوب وإجمالي الطلب والربح بالجنيه.
    /// السعر من IPricingCalculator (التكلفة ÷ (١ − الهامش))، والتكلفة من ورقة الأمر.
    /// </summary>
    private void BuildLadder(SilkOrderSheet sheet)
    {
        Ladder.Clear();
        var result = _pricing.Build(new MarginLadderRequest(sheet.UnitCost, QtyRequired, PricingUnits.Piece));
        if (result.IsFailure)
        {
            LadderNote = result.Error.Message;
            LadderUnitPrice = LadderOrderTotal = LadderProfit = "—";
            return;
        }

        var ladder = result.Value;
        foreach (var row in ladder.Rows)
        {
            Ladder.Add(new MarginStepRow(
                ArFormat.Percent(row.MarginPct, "N0"),
                row.IsTheoreticalLimit ? "—" : Money(row.PricePerUnit),
                row.IsTheoreticalLimit ? "—" : Money(row.TotalRevenue),
                row.IsTheoreticalLimit ? "—" : Money(row.TotalProfit),
                row.IsTheoreticalLimit,
                row.IsTheoreticalLimit ? "warning" : "success"));
        }

        ApplyLadderStep(ladder.Rows, LadderPercent);

        LadderNote = sheet.UnitCost <= 0m
            ? "أدخل بنود التكلفة الأول عشان السلّم يتحسب."
            : "السعر = التكلفة ÷ (1 − الهامش) — هامش على سعر البيع. 100٪ حد نظري.";

        var actual = SellingPrice > 0m && sheet.UnitCost > 0m
            ? (decimal?)((SellingPrice - sheet.UnitCost) / SellingPrice * 100m)
            : null;
        HasActualMargin = actual is not null;
        ActualMarginText = actual is null
            ? string.Empty
            : "الهامش الفعلي لسعرك " + Money(SellingPrice) + ": "
              + ArFormat.Percent(actual.Value, "N2");
    }

    private void ApplyLadderStep(IReadOnlyList<MarginLadderRow> rows, double percent)
    {
        var step = rows.FirstOrDefault(r => r.MarginPct == (decimal)Math.Round(percent));
        if (step is null) return;
        LadderUnitPrice = step.IsTheoreticalLimit ? "—" : Money(step.PricePerUnit);
        LadderOrderTotal = step.IsTheoreticalLimit ? "—" : Money(step.TotalRevenue);
        LadderProfit = step.IsTheoreticalLimit ? "—" : Money(step.TotalProfit);
    }

    partial void OnLadderPercentChanged(double value)
    {
        var built = _pricing.Build(new MarginLadderRequest(_silk.Preview(Input()).UnitCost, QtyRequired, PricingUnits.Piece));
        if (built.IsFailure) return;
        ApplyLadderStep(built.Value.Rows, value);
    }

    // ===== عقد فورم أمر القسم (IDepartmentOrderForm) =====
    string IDepartmentOrderForm.Department => Departments.Silk;

    public string FormTitle => IsEditing ? "تعديل أمر " + JobNumber : "أمر جديد — سلك سكرين";

    [ObservableProperty] private bool isOpen;

    public event EventHandler<int>? Saved;
    public event EventHandler? Closed;

    public Task OpenNewAsync()
    {
        NewOrder();
        IsOpen = true;
        OnPropertyChanged(nameof(FormTitle));
        return Task.CompletedTask;
    }

    public async Task<bool> OpenExistingAsync(int orderId)
    {
        // العقد بيقول: ترجّع false لو الأمر مش تابع للقسم — عشان ما يتفتحش أمر DTF في نموذج السلك سكرين.
        var sheet = await _silk.SheetAsync(orderId);
        if (sheet.IsFailure || !string.Equals(sheet.Value.Department, Departments.Silk, StringComparison.Ordinal))
        {
            Message = sheet.IsFailure ? sheet.Error.Message : "الأمر ده مش تابع لقسم السلك سكرين.";
            MessageTone = "danger";
            HasMessage = true;
            return false;
        }

        await LoadOrderAsync(orderId);
        IsOpen = _jobId > 0;
        OnPropertyChanged(nameof(FormTitle));
        return IsOpen;
    }

    public void Close()
    {
        IsOpen = false;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>حفظ الأمر من العقد المشترك — بيرجّع رقم الأمر المحفوظ.</summary>
    public async Task<Result<int>> SaveAsync()
    {
        await SaveCoreAsync();
        if (!HasMessage || MessageTone != "success")
            return Result.Failure<int>(new Error("silk.save",
                string.IsNullOrWhiteSpace(Message) ? "فشل الحفظ" : Message));

        Saved?.Invoke(this, _jobId);
        IsOpen = false;
        Closed?.Invoke(this, EventArgs.Empty);
        return Result.Success(_jobId);
    }

    [RelayCommand]
    private Task SaveOrder() => SaveCoreAsync();

    /// <summary>
    /// فاتورة من أمر السِلك. الوصلة موجودة في الخدمة (SalesService.CreateInvoiceFromProductionOrderAsync)
    /// وبتسجّل قيد اليومية، بس مكانش فيه زرار بيوصلها من الشاشة — فالأمر كان بيتقفل وميتفوترش،
    /// وإيراده مايدخلش الحسابات. الزرار ده هو الوصلة، زي زرار DTF بالظبط.
    /// الخدمة نفسها بترفض الأمر المتفوتر (sales.prodInvoiced)، فدوسة تانية مش بتعمل فاتورة تانية.
    /// </summary>
    [RelayCommand]
    private async Task IssueInvoiceAsync()
    {
        if (_jobId <= 0)
        {
            Message = "احفظ الأمر الأول، وبعدها اعمل الفاتورة.";
            MessageTone = "warning";
            HasMessage = true;
            return;
        }

        try
        {
            var orderId = await _silk.ProductionOrderIdAsync(_jobId);
            if (orderId is null)
            {
                Message = "الأمر مش مربوط بأمر إنتاج — مفيش حاجة تتفوتر.";
                MessageTone = "warning";
                HasMessage = true;
                return;
            }

            var issued = await _sales.CreateInvoiceFromProductionOrderAsync(orderId.Value);
            if (issued.IsFailure)
            {
                Message = issued.Error.Message;
                MessageTone = "warning";
                HasMessage = true;
                return;
            }

            Message = $"اتعملت فاتورة {issued.Value.InvoiceNumber} — والقيد اتسجل في اليومية.";
            MessageTone = "success";
            HasMessage = true;
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "السلك سكرين");
            MessageTone = "danger";
            HasMessage = true;
        }
    }

    private async Task SaveCoreAsync()
    {
        HasMessage = false;

        if (string.IsNullOrWhiteSpace(JobTitle))
        {
            Message = "اسم الرسمة مطلوب";
            MessageTone = "danger";
            HasMessage = true;
            return;
        }

        if (SelectedCustomer is null)
        {
            Message = "اختر العميل أولاً";
            MessageTone = "danger";
            HasMessage = true;
            return;
        }

        if (QtyRequired <= 0)
        {
            Message = "الكمية لازم تكون أكبر من صفر";
            MessageTone = "danger";
            HasMessage = true;
            return;
        }

        if (NeedsMinQtyOverride && string.IsNullOrWhiteSpace(MinQtyOverrideReason))
        {
            Message = "الكمية أقل من " + MinOrderQty + " — اكتب سبب تجاوز إداري";
            MessageTone = "danger";
            HasMessage = true;
            return;
        }

        var setup = new SilkOrderSetup(
            SelectedMode?.Mode ?? OperationModes.DefaultFor(Departments.Silk),
            MachineOwned,
            WastePercent,
            ScreenCostPerScreen,
            FilmCostPerColor,
            EmulsionCostPerScreen,
            SensitizerCostPerScreen,
            BlockerCostTotal,
            BenzineCostTotal,
            SolventCostTotal,
            BlanksCostPerPiece,
            Colors.Select(c => new SilkColorSpec(c.ColorNo, c.Name, c.InkType, c.PrintOrder, c.GramsPerPiece,
                c.PricePerKg, GarmentColors(c.GarmentColors), c.GramsPerCm2)).ToList(),
            Sizes.Where(s => !string.IsNullOrWhiteSpace(s.SizeName))
                .Select(s => new SilkSizeSpec(s.SizeName.Trim(), s.Qty, s.DropNeckCm, s.DropWidthCm)).ToList(),
            LabourCostPerPiece,
            ElectricityCostPerPiece);

        var request = new SilkJobRequest(
            ProductionOrderId: null,
            CustomerId: SelectedCustomer.Id,
            JobTitle: JobTitle.Trim(),
            QtyRequired: QtyRequired,
            ColorsCount: Math.Max(1, Colors.Count),
            ScreensCount: Math.Max(1, ScreensCount),
            InkType: Colors.FirstOrDefault()?.InkType ?? "بلاستيزول",
            PrintLocation: string.IsNullOrWhiteSpace(PrintLocation) ? "صدر" : PrintLocation.Trim(),
            MeshCount: string.IsNullOrWhiteSpace(MeshCount) ? null : MeshCount.Trim(),
            DryerTemp: null,
            DesignImage: null,
            FilmReady: false,
            ScreensReady: false,
            Notes: string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim(),
            SellingPricePerPiece: SellingPrice,
            Costing: new SilkScreenCostingParams(
                Quantity: QtyRequired,
                ColorsCount: Math.Max(1, Colors.Count),
                ScreensCount: Math.Max(1, ScreensCount),
                InkCostPerKg: Colors.FirstOrDefault()?.PricePerKg ?? 0m,
                InkGramsPerPrint: Colors.FirstOrDefault()?.GramsPerPiece ?? 0m,
                FilmCostPerColor: FilmCostPerColor,
                EmulsionCostPerScreen: EmulsionCostPerScreen,
                LaborCostPerPiece: LabourCostPerPiece,
                ElectricityCostPerPiece: ElectricityCostPerPiece,
                CleaningSolventsCostTotal: SolventCostTotal,
                SellingPricePerPiece: SellingPrice),
            InitialStatus: null,
            Setup: setup,
            MinQtyOverrideReason: NeedsMinQtyOverride ? MinQtyOverrideReason.Trim() : null);

        var result = IsEditing && _jobId > 0
            ? await _silk.UpdateAsync(_jobId, request)
            : await _silk.CreateAsync(request);

        if (result.IsFailure)
        {
            Message = result.Error.Message;
            MessageTone = "danger";
            HasMessage = true;
            return;
        }

        _jobId = result.Value.Id;
        JobNumber = result.Value.JobNumber;
        IsEditing = true;
        Message = "اتحفظ الأمر " + result.Value.JobNumber;
        MessageTone = "success";
        HasMessage = true;
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("SilkOrders");

    /// <summary>إعادة حساب الورقة بعد تعديل الألوان أو المقاسات في الجدول.</summary>
    [RelayCommand]
    private void RecalculateSheet() => Recalculate();

    private static IReadOnlyList<string> GarmentColors(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? Array.Empty<string>()
            : text.Split(new[] { ',', '،', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();

    private static string KindOf(SilkCostKind kind) => kind switch
    {
        SilkCostKind.Ink => "ink",
        SilkCostKind.Blanks => "blanks",
        SilkCostKind.Waste => "waste",
        SilkCostKind.Labour => "labour",
        SilkCostKind.Electricity => "overhead",
        _ => "materials"
    };

    /// <summary>
    /// رقم بالنقاط. الصفر المطروح من نفسه (أو تقريب سالب صغير) بيتعرض «0.00» مش «-0.00» —
    /// علامة السالب على صفر مش معلومة وبتخلي المستخدم يفتكر فيه خسارة.
    /// </summary>
    private static string Money(decimal value)
    {
        var rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        if (rounded == 0m) rounded = 0m;
        return rounded.ToString("N2", CultureInfo.InvariantCulture);
    }

    partial void OnQtyRequiredChanged(int value) => Recalculate();

    /// <summary>المستخدم عدّل عدد الشبلونات بنفسه — نبطل نزامنه مع عدد الألوان.</summary>
    partial void OnScreensCountChanged(int value)
    {
        if (!_loading) _screensEditedByUser = true;
        Recalculate();
    }
    partial void OnSellingPriceChanged(decimal value) => Recalculate();
    partial void OnWastePercentChanged(decimal value) => Recalculate();
    partial void OnSelectedModeChanged(OperationModeOption? value) => Recalculate();
    partial void OnScreenCostPerScreenChanged(decimal value) => Recalculate();
    partial void OnFilmCostPerColorChanged(decimal value) => Recalculate();
    partial void OnEmulsionCostPerScreenChanged(decimal value) => Recalculate();
    partial void OnSensitizerCostPerScreenChanged(decimal value) => Recalculate();
    partial void OnBlockerCostTotalChanged(decimal value) => Recalculate();
    partial void OnBenzineCostTotalChanged(decimal value) => Recalculate();
    partial void OnSolventCostTotalChanged(decimal value) => Recalculate();
    partial void OnLabourCostPerPieceChanged(decimal value) => Recalculate();
    partial void OnElectricityCostPerPieceChanged(decimal value) => Recalculate();
    partial void OnBlanksCostPerPieceChanged(decimal value) => Recalculate();
}
