using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.ViewModels;

/// <summary>عميل في فورم الأمر.</summary>
public sealed record SewingCustomerOption(int Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>نوع التشغيل في الفورم — العنوان والشرح من العقد المشترك.</summary>
public sealed record SewingModeOption(OperationMode Mode, string Title, string Hint)
{
    public override string ToString() => Title;
}

/// <summary>مرحلة في فورم الأمر: داخلة ولا لأ، والكمية والمصنعية والأجر والوقت.</summary>
public sealed partial class SewingStageFormRow : ObservableObject
{
    public SewingStageFormRow(int stageId, string stageName, int qty, decimal feePerPiece, decimal wagePerPiece,
        decimal minutesPerPiece, bool isIncluded)
    {
        StageId = stageId;
        StageName = stageName;
        Qty = qty;
        FeePerPiece = feePerPiece;
        WagePerPiece = wagePerPiece;
        MinutesPerPiece = minutesPerPiece;
        IsIncluded = isIncluded;
    }

    public int StageId { get; }
    public string StageName { get; }

    [ObservableProperty] private bool isIncluded;
    [ObservableProperty] private int qty;
    [ObservableProperty] private decimal feePerPiece;
    [ObservableProperty] private decimal wagePerPiece;
    [ObservableProperty] private decimal minutesPerPiece;

    public string FeeLabel => ArFormat.Number(FeePerPiece, "N2");
    public string WageLabel => ArFormat.Number(WagePerPiece, "N2");

    partial void OnFeePerPieceChanged(decimal value) => OnPropertyChanged(nameof(FeeLabel));
    partial void OnWagePerPieceChanged(decimal value) => OnPropertyChanged(nameof(WageLabel));
}

/// <summary>سطر في جدول الربحية على الشاشة: نسبة الهامش والسعر المطلوب وإجمالي الأمر وربحه.</summary>
public sealed record SewingMarginRow(int MarginPct, string MarginLabel, string PricePerPiece, string OrderTotal,
    string OrderProfit, bool IsTheoretical)
{
    public string Note => IsTheoretical ? "حد نظري — مفيش سعر بيوصل 100٪ ربح صافي" : string.Empty;
}

/// <summary>
/// فورم أمر الخياطة — نفس الفورم اللي شاشة الأوامر الموحّدة بتنادي عليه عبر
/// <see cref="IDepartmentOrderForm"/>، وبيتعرض كمان جوه شاشة قسم الخياطة.
/// نوع التشغيل الافتراضي تصنيع للغير، والماكنة ملكي، والهالك مدخل، والقسم متعبّي ومعطّل.
/// </summary>
public sealed partial class SewingOrderFormViewModel : ObservableObject, IDepartmentOrderForm,
    IDepartmentOrderPrintouts, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveOrderCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SewingService _sewing;
    private readonly IClock _clock;
    private int? _editingOrderId;

    public SewingOrderFormViewModel(SewingService sewing, IClock clock)
    {
        _sewing = sewing;
        _clock = clock;
        var today = clock.Today;
        FormOrderDate = today.ToDateTime(TimeOnly.MinValue);
        FormDueDate = today.AddDays(7).ToDateTime(TimeOnly.MinValue);

        Modes.Add(new SewingModeOption(OperationMode.CmtForOthers, OperationModes.TitleAr(OperationMode.CmtForOthers),
            "قماش العميل — القماش مستبعد من التكلفة، والمصنعية هي الإيراد."));
        Modes.Add(new SewingModeOption(OperationMode.OwnAccount, OperationModes.TitleAr(OperationMode.OwnAccount),
            "بضاعتك: القماش داخل في التكلفة، والإيراد سعر البيع."));
        Modes.Add(new SewingModeOption(OperationMode.PrintForOthers, OperationModes.TitleAr(OperationMode.PrintForOthers),
            "خامة العميل — المواد مستبعدة، والأجرة هي الإيراد."));

        FormMode = Modes.FirstOrDefault(m => m.Mode == OperationModes.DefaultFor(Departments.Sewing));
    }

    public string Department => Departments.Sewing;

    public string DepartmentTitle => Departments.TitleAr(Departments.Sewing);

    public ObservableCollection<SewingCustomerOption> Customers { get; } = new();
    public ObservableCollection<SewingModeOption> Modes { get; } = new();
    public ObservableCollection<SewingStageFormRow> StageRows { get; } = new();
    public ObservableCollection<SewingMarginRow> MarginRows { get; } = new();

    public event EventHandler<int>? Saved;
    public event EventHandler? Closed;

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الفتحات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>أول فتحة: الهيكل الرمادي بيغطي الفورم بدل ما يبان فاضي (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>فتح أمر تاني فوق بيانات موجودة: علامة بس — مش بيغطي الفورم ومش بيمنع الاستخدام.</summary>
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

    [ObservableProperty] private bool isOpen;
    [ObservableProperty] private string formTitle = "أمر خياطة جديد";
    [ObservableProperty] private bool isSaving;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string messageTone = "info";

    [ObservableProperty] private SewingCustomerOption? formCustomer;
    [ObservableProperty] private string formProduct = string.Empty;
    [ObservableProperty] private SewingModeOption? formMode;
    [ObservableProperty] private bool formMachineOwned = true;
    [ObservableProperty] private int formQty = 100;
    [ObservableProperty] private decimal formWastePercent = OrderDefaults.WastePercentForDisplay;
    [ObservableProperty] private decimal formSalePrice;
    [ObservableProperty] private decimal formTargetMargin = 20m;
    [ObservableProperty] private decimal formMachineRate;
    [ObservableProperty] private decimal formMachineMinutes;
    [ObservableProperty] private decimal formFabricCost;
    [ObservableProperty] private decimal formOtherCost;
    [ObservableProperty] private DateTime formOrderDate = DateTime.Today;
    [ObservableProperty] private DateTime formDueDate = DateTime.Today.AddDays(7);
    [ObservableProperty] private string formNotes = string.Empty;

    [ObservableProperty] private string formRevenue = "0.00";
    [ObservableProperty] private string formCost = "0.00";
    [ObservableProperty] private string formProfit = "0.00";
    [ObservableProperty] private string formMargin = "0%";

    /// سطر التحذير اللي بيظهر تحت الهامش لما العمالة تبقى مش محسوبة.
    [ObservableProperty] private string formCostWarning = string.Empty;
    [ObservableProperty] private string formUnitCost = "0.00";
    [ObservableProperty] private string formSuggested = "0.00";
    [ObservableProperty] private string formFabricNote = "القماش مستبعد من التكلفة — خامة العميل.";
    [ObservableProperty] private string formProfitBrush = "#0B4A38";

    // ── حاسبة الربحية: المستخدم بيدخل التكلفة، والبرنامج بيقول السعر لكل نسبة ربح ──
    [ObservableProperty] private double marginSlider = 30;
    [ObservableProperty] private string marginPrice = "0.00";
    [ObservableProperty] private string marginOrderTotal = "0.00";
    [ObservableProperty] private string marginOrderProfit = "0.00";
    [ObservableProperty] private string marginUnitLabel = "قطعة";
    [ObservableProperty] private string marginExplanation = string.Empty;
    /// <summary>تحذير إن التكلفة والهامش مبنيين على تقديرات مش على صرف فعلي.</summary>
    [ObservableProperty] private string costBasisNote = string.Empty;

    public bool HasCostBasisNote => !string.IsNullOrWhiteSpace(CostBasisNote);

    partial void OnCostBasisNoteChanged(string value) => OnPropertyChanged(nameof(HasCostBasisNote));
    [ObservableProperty] private string marginTone = "#0B4A38";

    /// <summary>القسم متعبّي ومعطّل في الفورم — الأمر بيتعمل من جوه القسم.</summary>
    public string DepartmentLabel => DepartmentTitle;

    /// <summary>
    /// الفورم بيتفتح على ثريد الواجهة بسياق مربوط بالـDispatcher: الشاشة بتحط العملاء والمراحل
    /// في ObservableCollections متربطة بـCollectionView، وأي تعديل عليها من ثريد تاني بيرمي
    /// NotSupportedException. <see cref="AllamErp.Wpf.Services.UiThread"/> بتضمن إن كل await
    /// جوه العملية يرجع على نفس الثريد مهما كان المضيف اللي نادى الأمر.
    /// </summary>
    public Task OpenNewAsync() => AllamErp.Wpf.Services.UiThread.RunAsync(OpenNewCoreAsync);

    private async Task OpenNewCoreAsync()
    {
        _editingOrderId = null;
        FormTitle = "أمر خياطة جديد";
        HasMessage = false;

        // البانل المستضيف بيظهر بـIsOpen، فبنفتحه قبل التحميل عشان الهيكل الرمادي يبان
        // من أول لحظة بدل ما الشاشة تفضل فاضية لحد ما العملاء والمراحل ترجع.
        IsOpen = true;

        var loadOk = false;
        BeginLoadVisual();
        try
        {
            await ResetFormAsync();
            loadOk = true;
        }
        finally
        {
            EndLoadVisual(loadOk);
        }
    }

    public Task<bool> OpenExistingAsync(int orderId) =>
        AllamErp.Wpf.Services.UiThread.RunAsync(() => OpenExistingCoreAsync(orderId));

    private async Task<bool> OpenExistingCoreAsync(int orderId)
    {
        // نفس سبب الفتح الجديد: البانل بيظهر بـIsOpen، فبنفتحه قبل التحميل عشان الهيكل يبان.
        // ولو الأمر مش موجود بنقفل البانل زي ما كان بيحصل قبل كده (الفورم مايفضلش مفتوح فاضي).
        IsOpen = true;

        var loadOk = false;
        BeginLoadVisual();
        try
        {
        var detail = await _sewing.GetAsync(orderId);
        if (detail is null)
        {
            IsOpen = false;
            return false;
        }

        _editingOrderId = detail.Id;
        FormTitle = $"تعديل أمر {detail.OrderNumber}";
        HasMessage = false;
        if (Customers.Count == 0) await LoadCustomersAsync();

        FormCustomer = Customers.FirstOrDefault(c => c.Id == detail.CustomerId) ?? Customers.FirstOrDefault();
        FormProduct = detail.ProductName ?? string.Empty;
        FormMode = Modes.FirstOrDefault(m => m.Mode == detail.Mode) ?? Modes.FirstOrDefault();
        FormMachineOwned = detail.MachineOwned;
        FormQty = detail.Qty;
        FormWastePercent = detail.WastePercent;
        FormSalePrice = detail.SalePricePerPiece;
        FormTargetMargin = detail.TargetMarginPct;
        FormMachineRate = detail.MachineRatePerHour;
        FormMachineMinutes = detail.MachineMinutes;
        FormFabricCost = detail.FabricCost;
        FormOtherCost = detail.OtherCost;
        FormOrderDate = detail.OrderDate.ToDateTime(TimeOnly.MinValue);
        FormDueDate = detail.DueDate.ToDateTime(TimeOnly.MinValue);
        FormNotes = detail.PaymentTermsNote ?? string.Empty;

        await FillStageRowsAsync(detail.Stages);
        RecomputeForm();

        // نفس تحذير ورقة التكلفة: الرقم الظاهر مبني على تقدير لحد ما الصرف الفعلي يتسجل.
        CostBasisNote = detail.CostIsEstimated
            ? "التكلفة والهامش محسوبين بالتقديري — مفيش صرف فعلي مسجّل على الأمر ده، فالرقم مش نهائي."
            : string.Empty;
        loadOk = true;
        return true;
        }
        finally
        {
            EndLoadVisual(loadOk);
        }
    }

    public void Close()
    {
        IsOpen = false;
        _editingOrderId = null;
        HasMessage = false;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private async Task LoadCustomersAsync()
    {
        var customers = await _sewing.CustomersAsync();
        Customers.Clear();
        foreach (var customer in customers) Customers.Add(new SewingCustomerOption(customer.Id, customer.Name));
        FormCustomer ??= Customers.FirstOrDefault();
    }

    private async Task ResetFormAsync()
    {
        if (Customers.Count == 0) await LoadCustomersAsync();
        FormCustomer = Customers.FirstOrDefault();
        FormProduct = string.Empty;
        FormMode = Modes.FirstOrDefault(m => m.Mode == OperationModes.DefaultFor(Departments.Sewing)) ?? Modes.FirstOrDefault();
        FormMachineOwned = true;
        FormQty = 100;
        FormWastePercent = OrderDefaults.WastePercentForDisplay;
        FormSalePrice = 0m;
        FormTargetMargin = 20m;
        FormMachineRate = 0m;
        FormMachineMinutes = 0m;
        FormFabricCost = 0m;
        FormOtherCost = 0m;
        FormOrderDate = _clock.Today.ToDateTime(TimeOnly.MinValue);
        FormDueDate = _clock.Today.AddDays(7).ToDateTime(TimeOnly.MinValue);
        FormNotes = string.Empty;
        await FillStageRowsAsync(Array.Empty<SewingStageValue>());
        RecomputeForm();
    }

    /// <summary>مراحل الفورم: الافتراضي من بيانات المستخدم (وقت المرحلة وأجر القطعة المتسجل)، والقيم المحفوظة بتحل محله.</summary>
    private async Task FillStageRowsAsync(IReadOnlyList<SewingStageValue> saved)
    {
        var defaults = await _sewing.StageDefaultsAsync();
        foreach (var row in StageRows) row.PropertyChanged -= OnStageRowChanged;
        StageRows.Clear();

        foreach (var stage in defaults)
        {
            var stored = saved.FirstOrDefault(s => s.StageId == stage.StageId);
            // أمر جديد، أو أمر اتعمل من الشاشة الموحّدة من غير بنود مراحل: كل المراحل داخلة
            // افتراضيًا عشان الحفظ مايفشلش و«الحاسبة» تلاقي تكلفة تحسب عليها.
            var included = stored is not null || saved.Count == 0;
            var row = new SewingStageFormRow(stage.StageId, stage.StageName,
                stored?.Qty ?? FormQty,
                stored?.FeePerPiece ?? 0m,
                stored?.WagePerPiece ?? stage.WagePerPiece,
                stored?.MinutesPerPiece ?? stage.MinutesPerPiece,
                included);
            row.PropertyChanged += OnStageRowChanged;
            StageRows.Add(row);
        }
    }

    private void OnStageRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SewingStageFormRow.Qty) or nameof(SewingStageFormRow.FeePerPiece)
            or nameof(SewingStageFormRow.WagePerPiece) or nameof(SewingStageFormRow.MinutesPerPiece)
            or nameof(SewingStageFormRow.IsIncluded))
        {
            RecomputeForm();
        }
    }

    // كل تغيير في الفورم بيعيد الحساب فورًا — بنفس محرك الحساب اللي بيحفظ.
    partial void OnFormQtyChanged(int value) => RecomputeForm();
    partial void OnFormWastePercentChanged(decimal value) => RecomputeForm();
    partial void OnFormSalePriceChanged(decimal value) => RecomputeForm();
    partial void OnFormTargetMarginChanged(decimal value) => RecomputeForm();
    partial void OnFormMachineRateChanged(decimal value) => RecomputeForm();
    partial void OnFormMachineMinutesChanged(decimal value) => RecomputeForm();
    partial void OnFormFabricCostChanged(decimal value) => RecomputeForm();
    partial void OnFormOtherCostChanged(decimal value) => RecomputeForm();
    partial void OnFormMachineOwnedChanged(bool value) => RecomputeForm();

    partial void OnFormModeChanged(SewingModeOption? value)
    {
        FormFabricNote = value?.Mode is OperationMode.OwnAccount
            ? "القماش داخل في التكلفة."
            : "القماش مستبعد من التكلفة — خامة العميل.";
        RecomputeForm();
    }

    public SewingCostingInput BuildInput() => new(
        FormMode?.Mode ?? OperationModes.DefaultFor(Departments.Sewing),
        FormQty,
        FormSalePrice,
        FormTargetMargin,
        FormMachineOwned,
        FormWastePercent,
        FormMachineRate,
        FormMachineMinutes,
        FormFabricCost,
        FormOtherCost,
        StageRows.Where(r => r.IsIncluded)
            .Select(r => new SewingStageInput(r.StageName, r.Qty > 0 ? r.Qty : FormQty, r.FeePerPiece,
                r.WagePerPiece, r.MinutesPerPiece))
            .ToList());

    private void RecomputeForm()
    {
        var result = SewingCosting.Compute(BuildInput());
        FormRevenue = ArFormat.Number(result.Revenue, "N2");
        FormCost = ArFormat.Number(result.TotalCost, "N2");
        FormProfit = ArFormat.Number(result.Profit, "N2");
        // إيراد صفر = مفيش أساس للهامش. «٠٪» بتتقري «بعت بلا ربح»، والحقيقة إن مفيش سعر بيع.
        FormMargin = result.Revenue > 0m
            ? ArFormat.Percent(result.MarginPct, "0.#")
            : MoneyFormat.Placeholder;
        FormUnitCost = ArFormat.Number(result.UnitCost, "N2");
        FormSuggested = ArFormat.Number(result.SuggestedPricePerPiece, "N2");
        FormProfitBrush = result.Profit < 0m ? "#B42318" : "#0B4A38";
        FormFabricNote = result.FabricInCost ? "القماش داخل في التكلفة." : "القماش مستبعد من التكلفة — خامة العميل.";
        // صفر تكلفة عمالة مش هامش ١٠٠٪ — الرقم ناقص والشاشة لازم تقول كده.
        FormCostWarning = result.Labour > 0m
            ? string.Empty
            : "التكلفة ناقصة: مفيش أجر قطعة مسجّل على أي مرحلة — الهامش محسوب على باقي البنود بس.";
        RecomputeMargin(result);
    }

    /// <summary>
    /// حاسبة الربحية: التكلفة للقطعة من محرك القسم، والسعر المطلوب لكل نسبة = التكلفة ÷ (١ − الهامش).
    /// الهامش على سعر البيع مش markup على التكلفة. ١٠٠٪ حد نظري (قسمة على صفر) فبيتعرض من غير رقم.
    /// </summary>
    private void RecomputeMargin(SewingCostingResult? computed = null)
    {
        var input = BuildInput();
        var qty = input.Qty > 0 ? input.Qty : 0;
        var costing = computed ?? SewingCosting.Compute(input);
        var unitCost = costing.UnitCost;

        MarginUnitLabel = "قطعة";
        MarginRows.Clear();
        foreach (var step in SewingCosting.Ladder(unitCost, qty))
        {
            MarginRows.Add(new SewingMarginRow(step.MarginPct,
                ArFormat.Percent(step.MarginPct, "0"),
                step.IsTheoretical ? "—" : ArFormat.Number(step.PricePerPiece, "N2"),
                step.IsTheoretical ? "—" : ArFormat.Number(step.OrderRevenue, "N2"),
                step.IsTheoretical ? "—" : ArFormat.Number(step.OrderProfit, "N2"),
                step.IsTheoretical));
        }

        var percent = SnapMargin(MarginSlider);
        var selected = SewingCosting.Ladder(unitCost, qty, percent, percent, 10).FirstOrDefault();
        if (selected is null || selected.IsTheoretical)
        {
            MarginPrice = "—";
            MarginOrderTotal = "—";
            MarginOrderProfit = "—";
            MarginTone = "#B42318";
        }
        else
        {
            MarginPrice = ArFormat.Number(selected.PricePerPiece, "N2");
            MarginOrderTotal = ArFormat.Number(selected.OrderRevenue, "N2");
            MarginOrderProfit = ArFormat.Number(selected.OrderProfit, "N2");
            MarginTone = selected.OrderProfit < 0m ? "#B42318" : "#0B4A38";
        }

        MarginExplanation = costing.FabricInCost
            ? "لحسابي: القماش داخل في التكلفة — السعر المطلوب ده سعر بيع القطعة."
            : "تصنيع للغير (CMT): القماش خامة العميل ومستبعد من التكلفة — السعر المطلوب ده مصنعية القطعة.";
    }

    partial void OnMarginSliderChanged(double value) => RecomputeMargin();

    /// <summary>السلايدر بيتحرك بخطوة ١٠٪ — أي قيمة حرة بتتقرّب لأقرب خطوة عشان الجدول مايفضاش.</summary>
    private static int SnapMargin(double value)
    {
        var clamped = Math.Clamp(value, 10, 100);
        var snapped = (int)Math.Round(clamped / 10.0) * 10;
        return Math.Clamp(snapped, 10, 100);
    }

    /// <summary>«استخدم السعر» — بيحط السعر المطلوب على الأمر: مصنعية المراحل في CMT، أو سعر البيع في «لحسابي».</summary>
    [RelayCommand]
    private void ApplyMargin()
    {
        var percent = SnapMargin(MarginSlider);
        var input = BuildInput();
        var qty = input.Qty > 0 ? input.Qty : 0;
        if (qty == 0) return;

        var unitCost = SewingCosting.Compute(input).UnitCost;
        var step = SewingCosting.Ladder(unitCost, qty, percent, percent, 10).FirstOrDefault();
        if (step is null || step.IsTheoretical) return;

        var included = StageRows.Where(r => r.IsIncluded).ToList();
        var currentFees = included.Sum(r => r.FeePerPiece * (r.Qty > 0 ? r.Qty : FormQty));
        var ownAccount = input.Mode == OperationMode.OwnAccount;

        if (!ownAccount && currentFees > 0m)
        {
            // CMT ومصنعية المراحل متسجلة: بنوزّع السعر المطلوب عليها بنفس نسبها.
            var targetTotal = step.PricePerPiece * qty;
            var factor = targetTotal / currentFees;
            foreach (var row in included)
                row.FeePerPiece = RoundingPolicy.Money(row.FeePerPiece * factor);
        }
        else
        {
            FormSalePrice = step.PricePerPiece;
        }

        RecomputeForm();
    }

    /// <summary>حفظ الأمر: بيتعمل من جوه القسم، والحساب بيتخزّن معاه.</summary>
    public Task<Result<int>> SaveAsync() => AllamErp.Wpf.Services.UiThread.RunAsync(SaveCoreAsync);

    private async Task<Result<int>> SaveCoreAsync()
    {
        if (IsSaving) return Result.Failure<int>(new Error("sewing.saving", "الحفظ شغّال"));
        HasMessage = false;

        if (FormCustomer is null) return Fail("اختار العميل الأول.");
        if (FormQty <= 0) return Fail("الكمية لازم تكون أكبر من صفر.");
        if (FormDueDate.Date < FormOrderDate.Date) return Fail("تاريخ التسليم قبل تاريخ الأمر.");
        if (!StageRows.Any(r => r.IsIncluded)) return Fail("اختار مرحلة واحدة على الأقل.");

        IsSaving = true;
        try
        {
            var request = new SewingOrderRequest(
                FormCustomer.Id,
                FormProduct,
                FormMode?.Mode ?? OperationModes.DefaultFor(Departments.Sewing),
                FormMachineOwned,
                FormWastePercent,
                FormQty,
                FormSalePrice,
                FormTargetMargin,
                FormMachineRate,
                FormMachineMinutes,
                FormFabricCost,
                FormOtherCost,
                DateOnly.FromDateTime(FormOrderDate),
                DateOnly.FromDateTime(FormDueDate),
                string.IsNullOrWhiteSpace(FormNotes) ? null : FormNotes.Trim(),
                StageRows.Where(r => r.IsIncluded)
                    .Select(r => new SewingStageEntry(r.StageId, r.Qty > 0 ? r.Qty : FormQty, r.FeePerPiece,
                        r.WagePerPiece, r.MinutesPerPiece))
                    .ToList());

            var result = await _sewing.SaveAsync(_editingOrderId, request);
            if (result.IsFailure) return Fail(result.Error?.Message ?? "تعذّر حفظ الأمر.");

            var savedId = result.Value;
            IsOpen = false;
            _editingOrderId = null;
            Saved?.Invoke(this, savedId);
            Closed?.Invoke(this, EventArgs.Empty);
            return Result.Success(savedId);
        }
        finally
        {
            IsSaving = false;
        }
    }

    /// <summary>
    /// ورقة المصنعية A4 للأمر: أبيض وأسود بس، خطوط رفيعة من غير أي تعبئة ألوان — توفير حبر.
    /// نفس الورقة اللي بتتطبع من شاشة أوامر القسم عن طريق <see cref="IDepartmentOrderPrintouts"/>.
    /// </summary>
    public async Task<Result<string>> PrintOrderSheetAsync(int orderId)
    {
        var detail = await _sewing.GetAsync(orderId);
        if (detail is null)
            return Result.Failure<string>(new Error("sewing.order", "أمر الخياطة غير موجود"));

        try
        {
            var rows = detail.Stages
                .Select(s => new Infrastructure.Reporting.SewingFeeSheetRow(
                    s.StageName,
                    s.Qty.ToString("N0", CultureInfo.InvariantCulture),
                    s.FeePerPiece.ToString("N2", CultureInfo.InvariantCulture),
                    (s.FeePerPiece * s.Qty).ToString("N2", CultureInfo.InvariantCulture)))
                .ToList();

            var model = new Infrastructure.Reporting.SewingFeeSheetModel(
                Infrastructure.Reporting.CompanyHeader.Default,
                detail.OrderNumber,
                detail.CustomerName,
                detail.ProductName,
                detail.OrderDate,
                detail.DueDate,
                detail.Qty,
                detail.ModeLabel,
                rows,
                detail.Costing.Revenue,
                detail.Costing.UnitRevenue,
                detail.PaymentTermsNote);

            var folder = Services.PrintService.PrintFolder;
            var path = System.IO.Path.Combine(folder, $"ورقة-مصنعية-{detail.OrderNumber}.pdf");
            Infrastructure.Reporting.SewingPrints.FeeSheet(model).GeneratePdf(path);
            Services.PrintService.Open(path);
            return Result.Success(path);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("sewing.print", $"تعذّر تجهيز الورقة: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}"));
        }
    }

    [RelayCommand]
    private async Task SaveOrderAsync() => await SaveAsync();

    [RelayCommand]
    private void Cancel() => Close();

    private Result<int> Fail(string message)
    {
        Message = message;
        MessageTone = "danger";
        HasMessage = true;
        return Result.Failure<int>(new Error("sewing.form", message));
    }
}
