using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed record SublimationCustomerOption(int Id, string Label) { public override string ToString() => Label; }

public sealed record SublimationModeOption(OperationMode Value, string Label) { public override string ToString() => Label; }

/// <summary>أمانة قماش العميل كخيار في شاشة الأمر — الرصيد بالمتر.</summary>
public sealed record SublimationCustodyOption(int Id, string FabricDesc, decimal Balance, decimal RollWidthCm)
{
    public string Label => $"{FabricDesc} — متاح {ArFormat.Number((Balance), "N2")} متر · عرض {(RollWidthCm).ToString("N0", CultureInfo.InvariantCulture)} سم";

    public override string ToString() => Label;
}

/// <summary>صنف القماش من المخزن (لما القماش بتاعنا).</summary>
public sealed record SublimationItemOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>سطر في ورقة التكلفة على الشاشة، ومعه بوكيه البند بالعربي.</summary>
public sealed record SublimationCostLineItem(string Label, string Bucket, string PerMetre, string Total, string Basis,
    bool IsExcluded)
{
    public string BucketLabel => Bucket switch
    {
        nameof(CostBucket.Materials) => "مواد",
        nameof(CostBucket.Labour) => "عمالة",
        nameof(CostBucket.Expenses) => "مصاريف",
        nameof(CostBucket.Waste) => "هالك",
        _ => Bucket
    };

    public string Tone => IsExcluded ? "warning" : "neutral";
}

/// <summary>
/// أمر سبليميشن: بالمتر وعرض الرول. القماش بتاعنا أو بتاع العميل (سطر بصفر ومستبعد)،
/// ورقة التكلفة كل بند فيها بإدخال، والنتيجة بتعرض المقارنة لو القماش كان بتاعنا.
/// </summary>
public sealed partial class SublimationOrderViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private static decimal Parse(string? value) =>
        AllamErp.Shared.ArabicInput.TryNumber(value, out var parsedNumber) ? parsedNumber : 0m;

    private static int ParseInt(string? value) =>
        AllamErp.Shared.ArabicInput.TryInt(value, out var parsedInt) ? parsedInt : 0;

    private static string N(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    /// <summary>رقم ممكن يكون مش معروف: null بتتعرض «—» مش صفر.</summary>
    private static string N(decimal? value) => value is { } number ? N(number) : MoneyFormat.Placeholder;

    private readonly SublimationService _service;
    private readonly IAppDbContext? _db;

    private readonly AllamErp.Application.Services.SalesService _sales;
    private int _orderId;
    private bool _loading;

    /// <summary>
    /// قفل واحد لكل قراءة من الـDbContext في الشاشة. اختيار العميل كان بيولّد تحميل أمانة
    /// القماش في نفس وقت باقي تحميل الشاشة على نفس الـcontext (UiTask.Fire مش متسلسل)،
    /// وده اللي بيكسر الشاشة على «A second operation was started on this context instance».
    /// </summary>
    private readonly SemaphoreSlim _dbGate = new(1, 1);

    public SublimationOrderViewModel(SublimationService service, IAppDbContext db,
        AllamErp.Application.Services.SalesService sales)
    {
        _service = service;
        _db = db;
        _sales = sales;
        OrderDate = DateTime.Today;
        DueDate = DateTime.Today.AddDays(7);
    }

    public ObservableCollection<SublimationCustomerOption> Customers { get; } = new();
    public ObservableCollection<SublimationModeOption> Modes { get; } = new()
    {
        new SublimationModeOption(OperationMode.OwnAccount, OperationModes.TitleAr(OperationMode.OwnAccount)),
        new SublimationModeOption(OperationMode.PrintForOthers, OperationModes.TitleAr(OperationMode.PrintForOthers)),
        new SublimationModeOption(OperationMode.CmtForOthers, OperationModes.TitleAr(OperationMode.CmtForOthers))
    };
    public ObservableCollection<SublimationCustodyOption> CustodyOptions { get; } = new();
    public ObservableCollection<SublimationItemOption> FabricItems { get; } = new();
    public ObservableCollection<SublimationCostLineItem> Lines { get; } = new();
    public ObservableCollection<SublimationStageRow> Stages { get; } = new();

    // ── رأس الأمر ─────────────────────────────────────────────────────────
    [ObservableProperty] private string orderNumber = "أمر جديد";
    [ObservableProperty] private string statusLabel = "مسودة";
    [ObservableProperty] private string designName = string.Empty;
    [ObservableProperty] private SublimationCustomerOption? selectedCustomer;
    [ObservableProperty] private SublimationModeOption? selectedMode;
    [ObservableProperty] private DateTime orderDate;
    [ObservableProperty] private DateTime dueDate;
    [ObservableProperty] private bool isSaved;
    [ObservableProperty] private bool machineOwned = true;
    [ObservableProperty] private string wastePercent = "0";

    // ── القماش ────────────────────────────────────────────────────────────
    [ObservableProperty] private string fabricMetres = "0";
    [ObservableProperty] private string rollWidthCm = "0";
    [ObservableProperty] private bool fabricIsCustomerOwned;

    /// <summary>أمانة القماش اللي الأمر بيتخصم منها (لما القماش بتاع العميل).</summary>
    [ObservableProperty] private SublimationCustodyOption? selectedCustody;

    /// <summary>صنف القماش من المخزن (لما القماش بتاعنا).</summary>
    [ObservableProperty] private SublimationItemOption? selectedFabricItem;
    [ObservableProperty] private string fabricPricePerMetre = "0";
    [ObservableProperty] private string salePricePerMetre = "0";

    // ── كارت المكبس ───────────────────────────────────────────────────────
    [ObservableProperty] private string pressTemperature = "0";
    [ObservableProperty] private string pressSeconds = "0";
    [ObservableProperty] private string pressPressure = "0";
    [ObservableProperty] private string pressProfile = string.Empty;

    // ── ورقة التكلفة (كلها بإدخال — مفيش رقم ثابت) ────────────────────────
    [ObservableProperty] private string paperPricePerSqm = "0";
    [ObservableProperty] private string paperWidthCm = "0";
    [ObservableProperty] private string inkMlPerSqm = "0";
    [ObservableProperty] private string inkPricePerLitre = "0";
    [ObservableProperty] private string protectivePaperPricePerSqm = "0";
    [ObservableProperty] private string electricityCostPerMetre = "0";
    [ObservableProperty] private string labourCostPerMetre = "0";
    [ObservableProperty] private string cuttingPrepCostPerMetre = "0";
    [ObservableProperty] private string maintenanceCostPerMetre = "0";
    [ObservableProperty] private string rentCostPerMetre = "0";
    [ObservableProperty] private string depreciationCostPerMetre = "0";
    [ObservableProperty] private string outsourceCostPerMetre = "0";

    // ── النتيجة ───────────────────────────────────────────────────────────
    [ObservableProperty] private string materialsCost = "0.00";
    [ObservableProperty] private string labourCost = "0.00";
    [ObservableProperty] private string expensesCost = "0.00";
    [ObservableProperty] private string wasteCost = "0.00";
    [ObservableProperty] private string fabricCost = "0.00";
    [ObservableProperty] private string totalCost = "0.00";
    [ObservableProperty] private string costPerMetre = "0.00";
    [ObservableProperty] private string revenue = "0.00";
    [ObservableProperty] private string profit = "0.00";
    [ObservableProperty] private string margin = "0.00";
    [ObservableProperty] private string profitTone = "success";
    [ObservableProperty] private string comparisonNote = string.Empty;
    [ObservableProperty] private string consumedMetres = "0.00";
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";

    /// <summary>[7] ملكية القماش بتتحسب من نوع التشغيل: «لحسابي» = بتاعنا، وغيره = بتاع العميل.</summary>
    public string FabricOwnershipLabel => FabricIsCustomerOwned
        ? "قماش العميل — مستبعد من التكلفة (نوع التشغيل: للغير)"
        : "قماش بتاعنا — محسوب في التكلفة (نوع التشغيل: لحسابي)";

    public string MachineLabel => MachineOwned ? "ماكينة بتاعتنا — إهلاك" : "تطبيع عند غيرنا";

    partial void OnFabricIsCustomerOwnedChanged(bool value)
    {
        OnPropertyChanged(nameof(FabricOwnershipLabel));
        if (!_loading) Preview();
    }

    partial void OnSelectedModeChanged(SublimationModeOption? value)
    {
        // [7] نوع التشغيل هو مصدر الحقيقة لملكية القماش.
        FabricIsCustomerOwned = value is not null && !OperationModes.MaterialsInCost(value.Value);
        if (!FabricIsCustomerOwned) SelectedCustody = null;
        if (FabricIsCustomerOwned) SelectedFabricItem = null;
    }

    partial void OnSelectedCustomerChanged(SublimationCustomerOption? value)
    {
        // أثناء التحميل الأول بنقرا الأمانة مرة واحدة في آخره — مش هنا.
        if (!_loading) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadCustodyAsync);
    }

    partial void OnMachineOwnedChanged(bool value)
    {
        OnPropertyChanged(nameof(MachineLabel));
        if (!_loading) Preview();
    }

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
            await _dbGate.WaitAsync();
            try
            {
                _loading = true;
                try
                {
                    if (_db is not null && Customers.Count == 0)
                    {
                        var customers = await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted)
                            .OrderBy(c => c.Name).Take(400).Select(c => new { c.Id, c.Name, c.Code }).ToListAsync();
                        foreach (var customer in customers)
                            Customers.Add(new SublimationCustomerOption(customer.Id, $"{customer.Name} — {customer.Code}"));
                    }

                    SelectedMode ??= Modes.First(m => m.Value == OperationModes.DefaultFor(Departments.Sub));

                    if (_db is not null && FabricItems.Count == 0)
                    {
                        var items = await _db.Items.AsNoTracking().Where(i => !i.IsDeleted && i.IsActive)
                            .OrderBy(i => i.Name).Take(400).Select(i => new { i.Id, i.Name, i.Sku }).ToListAsync();
                        foreach (var item in items)
                            FabricItems.Add(new SublimationItemOption(item.Id, $"{item.Name} — {item.Sku}"));
                    }

                    var requested = ScreenRequest.Take("SublimationOrder") ?? 0;
                    if (requested > 0) await LoadOrderAsync(requested);
                    else SelectedCustomer ??= Customers.FirstOrDefault();

                    // أمانة القماش للعميل المختار — مرة واحدة، جوه نفس القفل.
                    await LoadCustodyCoreAsync();
                }
                finally
                {
                    _loading = false;
                }
            }
            finally
            {
                _dbGate.Release();
            }

            Preview();
            completed = true;
        }
        finally
        {
            EndLoadVisual(completed);
        }
    }

    /// <summary>أمانة القماش المتاحة للعميل المختار — الرصيد بالمتر.</summary>
    private async Task LoadCustodyAsync()
    {
        await _dbGate.WaitAsync();
        try
        {
            await LoadCustodyCoreAsync();
        }
        finally
        {
            _dbGate.Release();
        }
    }

    private async Task LoadCustodyCoreAsync()
    {
        CustodyOptions.Clear();
        SelectedCustody = null;
        if (_db is null || SelectedCustomer is null) return;

        var rows = await _db.CustomerCustodies.AsNoTracking()
            .Where(c => !c.IsDeleted && c.CustomerId == SelectedCustomer.Id)
            .OrderBy(c => c.Id).ToListAsync();

        foreach (var row in rows)
            CustodyOptions.Add(new SublimationCustodyOption(row.Id, row.FabricDesc, row.Balance, row.RollWidthCm));

        SelectedCustody = CustodyOptions.FirstOrDefault();
    }

    private async Task LoadOrderAsync(int orderId)
    {
        var detail = await _service.LoadAsync(orderId);
        if (detail is null)
        {
            Message = "الأمر غير موجود";
            MessageTone = "danger";
            return;
        }

        _orderId = detail.Id;
        IsSaved = true;
        OrderNumber = detail.OrderNumber;
        StatusLabel = detail.StatusLabel;
        DesignName = detail.DesignName ?? string.Empty;
        SelectedCustomer = Customers.FirstOrDefault(c => c.Id == detail.CustomerId) ?? SelectedCustomer;
        SelectedMode = Modes.FirstOrDefault(m => m.Value == detail.Mode) ?? SelectedMode;
        OrderDate = detail.OrderDate.ToDateTime(TimeOnly.MinValue);
        DueDate = detail.DueDate.ToDateTime(TimeOnly.MinValue);
        MachineOwned = detail.MachineOwned;
        WastePercent = detail.WastePercent.ToString("0.##", CultureInfo.InvariantCulture);
        FabricMetres = detail.FabricMetres.ToString("0.###", CultureInfo.InvariantCulture);
        RollWidthCm = detail.RollWidthCm.ToString("0.##", CultureInfo.InvariantCulture);
        FabricIsCustomerOwned = detail.FabricIsCustomerOwned;
        FabricPricePerMetre = detail.FabricPricePerMetre.ToString("0.##", CultureInfo.InvariantCulture);
        SalePricePerMetre = detail.SalePricePerMetre.ToString("0.##", CultureInfo.InvariantCulture);
        PressTemperature = detail.PressTemperatureC.ToString("0.##", CultureInfo.InvariantCulture);
        PressSeconds = detail.PressSeconds.ToString(CultureInfo.InvariantCulture);
        PressPressure = detail.PressPressure.ToString("0.##", CultureInfo.InvariantCulture);
        PressProfile = detail.PressProfile ?? string.Empty;

        var inputs = detail.CostInputs;
        PaperPricePerSqm = inputs.PaperPricePerSqm.ToString("0.##", CultureInfo.InvariantCulture);
        PaperWidthCm = inputs.PaperWidthCm.ToString("0.##", CultureInfo.InvariantCulture);
        InkMlPerSqm = inputs.InkMlPerSqm.ToString("0.##", CultureInfo.InvariantCulture);
        InkPricePerLitre = inputs.InkPricePerLitre.ToString("0.##", CultureInfo.InvariantCulture);
        ProtectivePaperPricePerSqm = inputs.ProtectivePaperPricePerSqm.ToString("0.##", CultureInfo.InvariantCulture);
        ElectricityCostPerMetre = inputs.ElectricityCostPerMetre.ToString("0.##", CultureInfo.InvariantCulture);
        LabourCostPerMetre = inputs.LabourCostPerMetre.ToString("0.##", CultureInfo.InvariantCulture);
        CuttingPrepCostPerMetre = inputs.CuttingPrepCostPerMetre.ToString("0.##", CultureInfo.InvariantCulture);
        MaintenanceCostPerMetre = inputs.MaintenanceCostPerMetre.ToString("0.##", CultureInfo.InvariantCulture);
        RentCostPerMetre = inputs.RentCostPerMetre.ToString("0.##", CultureInfo.InvariantCulture);
        DepreciationCostPerMetre = inputs.DepreciationCostPerMetre.ToString("0.##", CultureInfo.InvariantCulture);
        OutsourceCostPerMetre = inputs.OutsourceCostPerMetre.ToString("0.##", CultureInfo.InvariantCulture);

        Lines.Clear();
        foreach (var line in detail.Lines)
            Lines.Add(new SublimationCostLineItem(line.Label, line.Bucket, N(line.PerMetre), MoneyFormat.Amount(line.Total),
                line.Basis, line.IsExcluded));

        Stages.Clear();
        foreach (var stage in detail.Stages) Stages.Add(stage);

        MaterialsCost = MoneyFormat.Amount(detail.MaterialsCost);
        LabourCost = MoneyFormat.Amount(detail.LabourCost);
        ExpensesCost = MoneyFormat.Amount(detail.ExpensesCost);
        WasteCost = MoneyFormat.Amount(detail.WasteCost);
        FabricCost = MoneyFormat.Amount(detail.FabricCost);
        TotalCost = MoneyFormat.Amount(detail.TotalCost);
        CostPerMetre = MoneyFormat.Amount(detail.CostPerMetre);
        Revenue = MoneyFormat.Amount(detail.Revenue);
        Profit = MoneyFormat.Amount(detail.Profit);
        Margin = N(detail.MarginPct);
        ProfitTone = detail.Profit < 0m ? "danger" : "success";
        ComparisonNote = detail.FabricExcluded
            ? $"القماش بتاع العميل: السطر مستبعد من التكلفة والفاتورة. لو كان بتاعنا كانت التكلفة وصلت {MoneyFormat.Amount(detail.CostIfFabricOwned)} (فرق {MoneyFormat.Amount(detail.FabricOwnedDelta)})"
            : $"القماش بتاعنا: سطر القماش محسوب في التكلفة. لو كان بتاع العميل كانت التكلفة نزلت {MoneyFormat.Amount(detail.FabricOwnedDelta)}";
    }

    private SublimationCostInput BuildInput() => new(
        Parse(FabricMetres), Parse(RollWidthCm), Parse(WastePercent), FabricIsCustomerOwned,
        Parse(FabricPricePerMetre), Parse(PaperPricePerSqm), Parse(PaperWidthCm), Parse(InkMlPerSqm),
        Parse(InkPricePerLitre), Parse(ProtectivePaperPricePerSqm), Parse(ElectricityCostPerMetre),
        Parse(LabourCostPerMetre), Parse(CuttingPrepCostPerMetre), Parse(MaintenanceCostPerMetre),
        Parse(RentCostPerMetre), MachineOwned, Parse(DepreciationCostPerMetre), Parse(OutsourceCostPerMetre),
        Parse(SalePricePerMetre));

    /// <summary>معاينة على الشاشة قبل الحفظ — نفس محرك التكلفة.</summary>
    /// <summary>أمر جديد كل خاناته صفر: مفيش تكلفة تتحسب أصلاً.</summary>
    private bool HasCostInputs => Parse(FabricMetres) > 0m && Parse(RollWidthCm) > 0m;

    /// <summary>صفر النتيجة من غير أي رسالة — الحالة الطبيعية لأمر لسه بيتكتب.</summary>
    private void ResetResult()
    {
        MaterialsCost = "0.00";
        LabourCost = "0.00";
        ExpensesCost = "0.00";
        WasteCost = "0.00";
        FabricCost = "0.00";
        TotalCost = "0.00";
        CostPerMetre = "0.00";
        Revenue = "0.00";
        Profit = "0.00";
        Margin = "0.00";
        ProfitTone = "success";
        ConsumedMetres = "0.00";
        ComparisonNote = string.Empty;
        Lines.Clear();
        Message = string.Empty;
        MessageTone = "neutral";
    }

    [RelayCommand]
    private void Preview()
    {
        // أمر جديد (أمتار أو عرض رول = صفر): محرك التكلفة بيرمي قاعدة عمل، وكانت بتظهر
        // على الشاشة كأنها «حصل خطأ غير متوقع» برقم مرجعي لحظة الفتح (REF-20270101-061643-368E).
        if (!HasCostInputs)
        {
            ResetResult();
            // إرشاد محايد بدل صفر رسالة: المستخدم يعرف إن التكلفة مستنية الأمتار.
            Message = "اكتب أمتار القماش وعرض الرول عشان التكلفة تتحسب";
            MessageTone = "neutral";
            return;
        }

        try
        {
            var result = SublimationCosting.Calculate(BuildInput());
            ApplyResult(result);
            Message = string.Empty;
            MessageTone = "neutral";
        }
        catch (DomainException ex)
        {
            // قاعدة عمل من الـDomain — النص من FriendlyErrors (بدون رقم مرجعي للدعم).
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "السبليميشن");
            MessageTone = "warning";
        }
    }

    private void ApplyResult(SublimationCostResult result)
    {
        MaterialsCost = MoneyFormat.Amount(result.MaterialsCost);
        LabourCost = MoneyFormat.Amount(result.LabourCost);
        ExpensesCost = MoneyFormat.Amount(result.ExpensesCost);
        WasteCost = MoneyFormat.Amount(result.WasteCost);
        FabricCost = MoneyFormat.Amount(result.FabricCost);
        TotalCost = MoneyFormat.Amount(result.TotalCost);
        CostPerMetre = MoneyFormat.Amount(result.CostPerMetre);
        Revenue = MoneyFormat.Amount(result.Revenue);
        Profit = MoneyFormat.Amount(result.Profit);
        Margin = N(result.MarginPct);
        ProfitTone = result.Profit < 0m ? "danger" : "success";
        ConsumedMetres = N(result.ConsumedMetres);

        Lines.Clear();
        foreach (var line in result.Lines)
            Lines.Add(new SublimationCostLineItem(line.Label, line.Bucket.ToString(), N(line.PerMetre),
                MoneyFormat.Amount(line.Total), line.Basis, line.IsExcluded));

        ComparisonNote = FabricIsCustomerOwned
            ? $"القماش بتاع العميل: السطر مستبعد من التكلفة والفاتورة. لو كان بتاعنا كانت التكلفة وصلت {MoneyFormat.Amount(result.CostIfFabricOwned)} (فرق {MoneyFormat.Amount(result.FabricOwnedDelta)})"
            : $"القماش بتاعنا: سطر القماش محسوب في التكلفة. لو كان بتاع العميل كانت التكلفة نزلت {MoneyFormat.Amount(result.FabricOwnedDelta)}";
    }

    /// <summary>
    /// أول خانة رقمية فيها نص مش رقم أو رقم سالب، أو null لو كله سليم.
    /// قبل كده أي نص كان بيتحوّل صفر وورقة التكلفة تتحفظ بأرقام ناقصة من غير تنبيه.
    /// </summary>
    private string? ValidateInputs()
    {
        (string Label, string Value)[] numbers =
        {
            ("أمتار القماش", FabricMetres),
            ("عرض الرول (سم)", RollWidthCm),
            ("نسبة الهالك %", WastePercent),
            ("سعر القماش للمتر", FabricPricePerMetre),
            ("سعر البيع للمتر", SalePricePerMetre),
            ("حرارة الكبس", PressTemperature),
            ("ضغط الكبس", PressPressure),
            ("سعر الورق للمتر المربع", PaperPricePerSqm),
            ("عرض الورق (سم)", PaperWidthCm),
            ("استهلاك الحبر (مل/م²)", InkMlPerSqm),
            ("سعر الحبر للتر", InkPricePerLitre),
            ("سعر الورق الواقي", ProtectivePaperPricePerSqm),
            ("كهربا للمتر", ElectricityCostPerMetre),
            ("عمالة للمتر", LabourCostPerMetre),
            ("تجهيز وقص للمتر", CuttingPrepCostPerMetre),
            ("صيانة للمتر", MaintenanceCostPerMetre),
            ("إيجار للمتر", RentCostPerMetre),
            ("إهلاك للمتر", DepreciationCostPerMetre),
            ("تكلفة التوريد للغير للمتر", OutsourceCostPerMetre),
        };

        foreach (var (label, value) in numbers)
        {
            if (!AllamErp.Shared.ArabicInput.TryNumber(value, out var number))
                return $"«{label}» مش رقم — اكتبها بالأرقام";
            if (number < 0m)
                return $"«{label}» مايكونش بالسالب";
        }

        if (!AllamErp.Shared.ArabicInput.TryInt(PressSeconds, out var seconds))
            return "«زمن الكبس بالثواني» مش رقم صحيح";
        if (seconds < 0)
            return "«زمن الكبس بالثواني» مايكونش بالسالب";

        return null;
    }

    /// <summary>حفظ: ينشئ الأمر أول مرة من جوه القسم، وبعد كده بيحفظ ورقة التكلفة عليه.</summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        if (SelectedCustomer is null)
        {
            Message = "اختار العميل الأول";
            MessageTone = "danger";
            return;
        }

        var invalid = ValidateInputs();
        if (invalid is not null)
        {
            Message = invalid;
            MessageTone = "danger";
            return;
        }

        if (_orderId == 0)
        {
            var request = new SublimationOrderRequest(
                SelectedCustomer.Id,
                Parse(FabricMetres),
                Parse(RollWidthCm),
                Parse(SalePricePerMetre),
                DateOnly.FromDateTime(OrderDate),
                DateOnly.FromDateTime(DueDate),
                DesignName,
                SelectedMode?.Value ?? OperationModes.DefaultFor(Departments.Sub),
                MachineOwned,
                Parse(WastePercent),
                Parse(FabricPricePerMetre),
                SelectedFabricItem?.Id,
                SelectedCustody?.Id,
                PressTemperatureC: Parse(PressTemperature),
                PressSeconds: ParseInt(PressSeconds),
                PressPressure: Parse(PressPressure),
                PressProfile: PressProfile);

            var created = await _service.CreateAsync(request);
            if (!created.IsSuccess)
            {
                Message = created.Error?.Message ?? "ماحصلش إنشاء الأمر";
                MessageTone = "danger";
                return;
            }

            _orderId = created.Value.Id;
            IsSaved = true;
            OrderNumber = created.Value.OrderNumber;
            StatusLabel = SublimationStatus.Label(created.Value.Status);

            if (FabricIsCustomerOwned && SelectedCustody is null)
            {
                Message = "الأمر اتعمل، بس مفيش أمانة قماش مربوطة — القماش مش هيتخصم من رصيد العميل";
                MessageTone = "warning";
            }
        }

        var cost = new SublimationCostRequest(
            Parse(PaperPricePerSqm), Parse(PaperWidthCm), Parse(InkMlPerSqm), Parse(InkPricePerLitre),
            Parse(ProtectivePaperPricePerSqm), Parse(ElectricityCostPerMetre), Parse(LabourCostPerMetre),
            Parse(CuttingPrepCostPerMetre), Parse(MaintenanceCostPerMetre), Parse(RentCostPerMetre),
            Parse(DepreciationCostPerMetre), Parse(OutsourceCostPerMetre));

        var saved = await _service.SaveCostAsync(_orderId, cost);
        if (!saved.IsSuccess)
        {
            Message = saved.Error?.Message ?? "ماحصلش حفظ التكلفة";
            MessageTone = "danger";
            return;
        }

        ApplyResult(saved.Value);
        Message = $"اتحفظ — تكلفة المتر {CostPerMetre} ج والربح {Profit} ج";
        MessageTone = "success";
    }

    /// <summary>نقل الأمر للمرحلة اللي بعدها من شاشة الأمر.</summary>
    [RelayCommand]
    private async Task AdvanceAsync()
    {
        if (_orderId == 0)
        {
            Message = "احفظ الأمر الأول";
            MessageTone = "warning";
            return;
        }

        var result = await _service.MoveStageAsync(_orderId, null, Parse(FabricMetres), 0m, null, 0m, 0m);
        if (!result.IsSuccess)
        {
            Message = result.Error?.Message ?? "ماحصلش نقل المرحلة";
            MessageTone = "danger";
            return;
        }

        var detail = await _service.LoadAsync(_orderId);
        if (detail is not null)
        {
            StatusLabel = detail.StatusLabel;
            Stages.Clear();
            foreach (var stage in detail.Stages) Stages.Add(stage);
        }

        Message = $"اتنقل لمرحلة {StatusLabel}";
        MessageTone = "success";
    }

    /// <summary>فاتورة من الأمر — إيراد السبليميشن كان عايش على الأمر بس ومش واصل للمبيعات.</summary>
    [RelayCommand]
    private void Invoice()
    {
        if (_orderId <= 0)
        {
            Message = "احفظ الأمر الأول قبل ما تعمل فاتورة";
            MessageTone = "warning";
            return;
        }

        AllamErp.Wpf.Services.UiTask.Run(async () =>
        {
            var result = await _sales.CreateInvoiceFromSublimationAsync(_orderId);
            if (result.IsFailure)
            {
                Message = result.Error.Message;
                MessageTone = "danger";
                return;
            }

            Message = $"فاتورة {result.Value.InvoiceNumber} اتعملت من الأمر";
            MessageTone = "success";
        }, "SublimationOrder");
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("SublimationBoard");

    [RelayCommand]
    private void OpenRolls() => ShellNavigation.Show("SublimationRolls");
}
