using System.Collections.ObjectModel;
using AllamErp.Domain.Common;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر أمر في شاشة أوامر القسم.</summary>
public sealed class DepartmentOrderItem
{
    public DepartmentOrderItem(DepartmentOrderRow row)
    {
        OrderId = row.OrderId;
        Source = row.Source;
        Number = row.Number;
        Customer = row.Customer;
        ModeTitle = row.ModeTitle;
        // DTF والسبليميشن بيتحسبوا بالمتر: الكمية والسعر بيتعرضوا بالمتر لو الأمر له أمتار،
        // بدل ما يبان «١٦٠ قطعة» في قسم شغله بالمتر.
        var perMetre = row.QtyMetres > 0m;
        // الكمية المعروضة = الكمية اللي الإيراد اتحسب عليها، وإلا سعر × كمية الصف مايديش الإيراد
        // (أمر مطلوب ٢٠٠ ومطبوع ٨٦٠ كان بيعرض ٢٠٠ جنب إيراد ٨٦٠ قطعة).
        var billed = row.QtyBilled is int q && q > 0 && q != row.Qty ? q : (int?)null;
        Qty = perMetre
            ? QtyFormat.Value(row.QtyMetres) + " م"
            : billed is null
                ? row.Qty.ToString("N0", CultureInfo.InvariantCulture)
                : billed.Value.ToString("N0", CultureInfo.InvariantCulture)
                  + " (مطلوب " + row.Qty.ToString("N0", CultureInfo.InvariantCulture) + ")";
        Price = MoneyFormat.Amount(perMetre && row.QtyMetres > 0m ? row.Revenue / row.QtyMetres : row.PricePerUnit);
        Revenue = MoneyFormat.Amount(row.Revenue);
        Cost = MoneyFormat.Amount(row.Cost);
        // تكلفة مش مسجّلة: «—» في الربح والهامش بدل رقم يبان كأنه ربح كامل.
        Profit = row.CostMissing ? "—" : MoneyFormat.Amount(row.Profit);
        Margin = row.CostMissing ? "—" : MoneyFormat.Percent(row.MarginPct);
        Status = row.Status;
        DueDate = row.DueDate?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture) ?? "—";
        CostMissing = row.CostMissing;
        Tone = row.CostMissing ? "warning" : row.Profit < 0m ? "danger" : "success";
        Mode = row.Mode;
        MachineOwned = row.MachineOwned;
        WastePercent = row.WastePercent;
        Materials = MoneyFormat.Amount(row.Materials);
        Labour = MoneyFormat.Amount(row.Labour);
        Waste = MoneyFormat.Amount(row.Waste);
        MachineCost = MoneyFormat.Amount(row.MachineCost);
        CostBasis = row.CostBasis;
        CostBasisLabel = row.CostMissing || row.CostBasis == "unrecorded" ? "التكلفة غير مسجّلة"
            : row.CostBasis == "estimated" ? "تقديري" : "فعلي";
        QtyValue = row.Qty;
        PriceValue = row.PricePerUnit;
        // الكارت بيجمع نفس الأرقام المستديرة اللي المستخدم شايفها في الصفوف،
        // عشان أي فرق كسور يبقى في التقرير التفصيلي مش في كارت الشاشة.
        RevenueValue = RoundingPolicy.Money(row.Revenue);
        CostValue = RoundingPolicy.Money(row.Cost);
        ProfitValue = RoundingPolicy.Money(row.Profit);
    }

    public int OrderId { get; }
    public string Source { get; }
    public string Number { get; }
    public string Customer { get; }
    public string ModeTitle { get; }
    public string Qty { get; }
    public string Price { get; }
    public string Revenue { get; }
    public string Cost { get; }
    public string Profit { get; }
    public string Margin { get; }
    public string Status { get; }
    /// <summary>التكلفة دي تقديرية (من بنود الأمر) ولا فعلية (من حركات مسجّلة)؟</summary>
    public string CostBasis { get; }
    public string CostBasisLabel { get; }
    public string DueDate { get; }
    public string Tone { get; }
    public OperationMode Mode { get; }
    public bool MachineOwned { get; }
    public decimal WastePercent { get; }
    public string Materials { get; }
    public string Labour { get; }
    public string Waste { get; }
    public string MachineCost { get; }
    public int QtyValue { get; }
    public decimal PriceValue { get; }
    /// <summary>تكلفة الأمر مش مسجّلة — الربح مش صفر، الربح مش معروف.</summary>
    public bool CostMissing { get; }
    public decimal RevenueValue { get; }
    public decimal CostValue { get; }
    public decimal ProfitValue { get; }
}

public sealed record ModeOption(OperationMode Mode, string Title)
{
    public override string ToString() => Title;
}

public sealed record CustomerOption(int Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// شاشة أوامر القسم: الأمر بيتولد جوه القسم من مكان الإنشاء (مش من قائمة منسدلة)،
/// والقسم بيدّي افتراضيات نوع التشغيل والماكنة والهالك، والاختيار بيتغيّر على الأمر.
/// شاشة واحدة لكل الأقسام — القسم بيجي من مفتاح الشاشة (SewingOrders / SilkOrders / DtfOrders / SubOrders).
/// </summary>
public sealed partial class DepartmentOrdersViewModel : ObservableObject, IReloadableScreen, AllamErp.Wpf.Shell.IUnsavedWork
{
    // أوامر حفظ متعددة (CreateOrderCommand, SaveOperationModeCommand) — مفيش «احفظ» واحد،
    // فالسؤال بيبقى اتجاهل/رجوع بس. البصمة بتغطي كل الخانات.
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly IReadOnlyList<IDepartmentOrderSource> _sources;
    private readonly IReadOnlyList<IDepartmentOrderForm> _forms;
    private readonly ProductionService? _productionService;
    private readonly PrintingService? _silk;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    /// <summary>مصدر أوامر القسم اللي الشاشة فتحته — بيتحدد من مفتاح الشاشة.</summary>
    private IDepartmentOrderSource? _source;

    [ObservableProperty] private string departmentKey = Departments.Sewing;
    [ObservableProperty] private string departmentTitle = "الخياطة";
    [ObservableProperty] private string unitLabel = "قطعة";
    [ObservableProperty] private bool isPrintingDepartment;
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private bool isEmpty;

    /// <summary>رأس عمود الكمية بالوحدة بتاعة القسم — «قطعة» للخياطة و«متر» لأقسام الطباعة.</summary>
    public string QtyHeader => $"الكمية ({UnitLabel})";

    partial void OnUnitLabelChanged(string value) => OnPropertyChanged(nameof(QtyHeader));
    [ObservableProperty] private string periodLabel = "—";
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string totalRevenue = "0.00";
    [ObservableProperty] private string totalProfit = "0.00";
    /// <summary>لقب رقم الربح: بيقول صريح إنه على أوامر معروفة بس لما فيه أوامر تكلفتها ناقصة.</summary>
    [ObservableProperty] private string profitLabel = "ربح الفترة";
    [ObservableProperty] private string orderCount = "0";
    [ObservableProperty] private bool hasProfitWarning;
    [ObservableProperty] private string profitNote = string.Empty;
    [ObservableProperty] private string profitPillText = "بعد التكلفة الفعلية";
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private string? infoMessage;

    /// <summary>فورم أمر القسم — الخياطة عندها فورم كامل، وباقي الأقسام بتستخدم نموذج مختصر.</summary>
    [ObservableProperty] private IDepartmentOrderForm? departmentForm;

    /// <summary>القسم ده ليه فورم أمر كامل؟ (بيتحكم في زرار الورقة المطبوعة).</summary>
    public bool HasDepartmentForm => DepartmentForm is not null;

    // ── أمر جديد ──
    [ObservableProperty] private bool isNewOrderOpen;
    [ObservableProperty] private CustomerOption? selectedCustomer;
    [ObservableProperty] private ModeOption? selectedMode;
    [ObservableProperty] private string qtyText = "100";
    [ObservableProperty] private string priceText = "0";
    [ObservableProperty] private string dueDateText = string.Empty;
    [ObservableProperty] private string designNameText = string.Empty;
    [ObservableProperty] private string colorsText = "1";
    [ObservableProperty] private string screensText = "1";
    [ObservableProperty] private bool machineOwned = true;
    [ObservableProperty] private string machineOwnedText = "0";
    [ObservableProperty] private string machineOutsourceText = "0";
    [ObservableProperty] private string wastePercentText = "3";
    [ObservableProperty] private string customerGoodsText = "0";

    // ── الأمر المفتوح ──
    [ObservableProperty] private DepartmentOrderItem? selectedOrder;
    [ObservableProperty] private bool hasSelection;
    [ObservableProperty] private string selectedModeTitle = "—";
    [ObservableProperty] private string selectedMachine = "—";
    [ObservableProperty] private string selectedWaste = "—";
    [ObservableProperty] private string selectedCost = "—";
    [ObservableProperty] private string selectedProfit = "—";
    [ObservableProperty] private string selectedMaterials = "—";
    [ObservableProperty] private string selectedLabour = "—";
    [ObservableProperty] private string selectedWasteCost = "—";
    [ObservableProperty] private string selectedMachineCost = "—";

    public DepartmentOrdersViewModel(IEnumerable<IDepartmentOrderSource> sources, ProductionService production,
        PrintingService printing, IAppDbContext db, IClock clock, IEnumerable<IDepartmentOrderForm> forms)
    {
        _sources = sources.ToList();
        _forms = forms.ToList();
        _productionService = production;
        _silk = printing;
        _db = db;
        _clock = clock;
        DueDateText = _clock.Today.AddDays(7).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        FromDate = _clock.Today.AddMonths(-3).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        foreach (var mode in OperationModes.All)
            ModeOptions.Add(new ModeOption(mode, OperationModes.TitleAr(mode)));
    }

    public ObservableCollection<DepartmentOrderItem> Rows { get; } = new();

    private readonly List<DepartmentOrderItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في أوامر القسم (رقم الأمر أو العميل) — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter()
    {
        AllamErp.Wpf.Services.LocalSearch.Apply(Rows, _allRows, SearchText);
        IsEmpty = Rows.Count == 0;
    }
    public ObservableCollection<ModeOption> ModeOptions { get; } = new();
    public ObservableCollection<CustomerOption> Customers { get; } = new();

    public Task ReloadAsync() => LoadAsync();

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
        ResolveDepartment();

        IsLoading = true;
        ErrorMessage = null;
        try
        {
            Customers.Clear();
            foreach (var customer in await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted)
                         .OrderBy(c => c.Name).Take(300).Select(c => new { c.Id, c.Name })
                         .ToListAsync())
                Customers.Add(new CustomerOption(customer.Id, customer.Name));
            SelectedCustomer ??= Customers.FirstOrDefault();

            SelectedMode ??= ModeOptions.FirstOrDefault(m => m.Mode == OperationModes.DefaultFor(DepartmentKey));

            var from = ParseDate(FromDate, _clock.Today.AddMonths(-3));
            var to = ParseDate(ToDate, _clock.Today);
            var rows = _source is null
                ? Array.Empty<DepartmentOrderRow>()
                : await _source.ReadAsync(from, to);

            _allRows.Clear();
            foreach (var row in rows) _allRows.Add(new DepartmentOrderItem(row));
            ApplyRowFilter();

            OrderCount = Rows.Count.ToString(CultureInfo.InvariantCulture);
            TotalRevenue = MoneyFormat.Amount(Rows.Sum(r => r.RevenueValue));
            // ربح الفترة على إيراد 45,896.80 كان بيطلع 0.00 لأن كل الصفوف تكلفتها غير مسجّلة.
            // الصفر هنا مش ربح — ده تكلفة ناقصة. بنجمع اللي معروف بس، ولو مفيش ولا أمر
            // بتكلفة معروفة بنقول «—» بدل ما نقول صفر.
            var missingCost = Rows.Count(r => r.CostMissing);
            var knownProfit = Rows.Where(r => !r.CostMissing).Sum(r => r.ProfitValue);
            TotalProfit = Rows.Count > 0 && missingCost == Rows.Count
                ? "—"
                : MoneyFormat.Amount(knownProfit);
            HasProfitWarning = missingCost > 0;
            ProfitNote = missingCost == 0
                ? string.Empty
                : missingCost == Rows.Count
                    ? "كل الأوامر المعروضة تكلفتها غير مسجّلة — مفيش ربح محسوب"
                    : $"{missingCost.ToString("N0", CultureInfo.InvariantCulture)} من {Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} أمر تكلفته غير مسجّلة — الربح محسوب على الباقي";
            // الرقم بيفضل معروض (مجموع اللي معروف) — بس لقبه لازم يقول إنه ناقص،
            // وإلا «ربح الفترة» بيتقري كإنه ربح كل الأوامر ومحمد بيسعّر عليه.
            var knownCount = Rows.Count - missingCost;
            ProfitLabel = Rows.Count > 0 && missingCost > 0 && missingCost < Rows.Count
                ? $"ربح {knownCount.ToString("N0", CultureInfo.InvariantCulture)} من {Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} أوامر"
                : "ربح الفترة";
            ProfitPillText = missingCost == 0 ? "بعد التكلفة الفعلية" : "تكلفة ناقصة";
            PeriodLabel = $"{DepartmentTitle} — أوامر {from:dd/MM/yyyy} إلى {to:dd/MM/yyyy}";

            if (SelectedOrder is not null)
                SelectedOrder = Rows.FirstOrDefault(r => r.OrderId == SelectedOrder.OrderId && r.Source == SelectedOrder.Source);
        }
        catch (Exception ex)
        {
            // نفس نمط الشاشات التانية: بانر عربي برقم مرجعي والتفاصيل في السجل، مش استثناء غير معالج.
            AllamErp.Wpf.Services.UiTask.Report(ex, "DepartmentOrders");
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

    /// <summary>القسم بيتحدد من مفتاح الشاشة اللي فتحتني — الأمر بيتولد جوه القسم مش من قائمة منسدلة.</summary>
    private void ResolveDepartment()
    {
        var key = NavigationService.CurrentScreenKey;
        DepartmentKey = key switch
        {
            "SilkOrders" => Departments.Silk,
            "DtfOrders" => Departments.Dtf,
            "SubOrders" => Departments.Sub,
            _ => Departments.Sewing
        };

        DepartmentTitle = Departments.TitleAr(DepartmentKey);
        IsPrintingDepartment = DepartmentKey != Departments.Sewing;
        UnitLabel = IsPrintingDepartment ? "متر" : "قطعة";

        // المصدر بيتحدد من القسم — الشاشة نفسها مابتعرفش تفاصيل أي قسم.
        _source = _sources.FirstOrDefault(s => s.DepartmentKey == DepartmentKey);

        // الفورم الكامل بتاع القسم (لو موجود) — الأمر بيتعمل منه، وده اللي بيضمن إن نوع التشغيل
        // والماكنة والهالك بيتحفظوا على الأمر من أول لحظة.
        var form = _forms.FirstOrDefault(f => f.Department == DepartmentKey);
        if (!ReferenceEquals(form, DepartmentForm))
        {
            if (DepartmentForm is not null) DepartmentForm.Saved -= OnDepartmentFormSaved;
            DepartmentForm = form;
            if (DepartmentForm is not null) DepartmentForm.Saved += OnDepartmentFormSaved;
            OnPropertyChanged(nameof(HasDepartmentForm));
        }
    }

    partial void OnSelectedOrderChanged(DepartmentOrderItem? value)
    {
        HasSelection = value is not null;
        if (value is null)
        {
            SelectedModeTitle = "—";
            SelectedMachine = "—";
            SelectedWaste = "—";
            SelectedCost = "—";
            SelectedProfit = "—";
            SelectedMaterials = "—";
            SelectedLabour = "—";
            SelectedWasteCost = "—";
            SelectedMachineCost = "—";
            return;
        }

        SelectedModeTitle = value.ModeTitle;
        SelectedMachine = value.MachineOwned ? "ملكي (إهلاك)" : "عند الغير (تطبيع)";
        SelectedWaste = ArFormat.Percent(value.WastePercent, "0.##");
        SelectedCost = value.Cost;
        SelectedProfit = value.Profit;
        SelectedMaterials = value.Materials;
        SelectedLabour = value.Labour;
        SelectedWasteCost = value.Waste;
        SelectedMachineCost = value.MachineCost;
    }

    [RelayCommand]
    private async Task ToggleNewOrderAsync()
    {
        // السلك سكرين فورم أمره شاشة كاملة (ألوان · لون القطعة · مقاسات وسقوط · بنود تكلفة · سلّم ربحية)،
        // فبنفتح الشاشة بتاعته بدل اللوحة المختصرة اللي جوه الشاشة الموحّدة.
        if (DepartmentForm is not null && DepartmentForm.Department == Departments.Silk)
        {
            IsNewOrderOpen = false;
            ShellNavigation.Show("SilkOrder");
            return;
        }

        // قسم عنده فورم كامل: الأمر بيتعمل من الفورم بتاعه (SewingService.SaveAsync عبر العقد).
        if (DepartmentForm is not null)
        {
            IsNewOrderOpen = false;
            InfoMessage = null;
            await DepartmentForm.OpenNewAsync();
            return;
        }

        IsNewOrderOpen = !IsNewOrderOpen;
    }

    /// <summary>بعد ما الفورم يحفظ: نعيد تحميل القائمة ونفتح الأمر الجديد.</summary>
    private void OnDepartmentFormSaved(object? sender, int orderId) => AllamErp.Wpf.Services.UiTask.Run(async () =>
    {
        await LoadAsync();
        SelectedOrder = Rows.FirstOrDefault(r => r.OrderId == orderId);
        InfoMessage = "اتحفظ الأمر في القسم.";
    }, "DepartmentOrdersView");

    /// <summary>ورقة القسم المطبوعة (الخياطة: ورقة المصنعية A4 — أسود وموفّرة للحبر).</summary>
    [RelayCommand]
    private async Task PrintOrderSheetAsync()
    {
        ErrorMessage = null;
        InfoMessage = null;
        if (SelectedOrder is null)
        {
            ErrorMessage = "افتح أمر الأول.";
            return;
        }

        if (DepartmentForm is not IDepartmentOrderPrintouts printer)
        {
            ErrorMessage = "القسم ده لسه مفيش ليه ورقة مطبوعة.";
            return;
        }

        var result = await printer.PrintOrderSheetAsync(SelectedOrder.OrderId);
        if (result.IsFailure)
        {
            ErrorMessage = result.Error.Message;
            return;
        }

        InfoMessage = $"اتحفظت الورقة: {result.Value}";
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    /// <summary>«امسح الفلتر»: رجوع الفترة الافتراضية (٣ شهور لليوم) وإعادة التحميل.</summary>
    [RelayCommand]
    private Task ResetFilterAsync()
    {
        FromDate = _clock.Today.AddMonths(-3).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        return LoadAsync();
    }

    [RelayCommand]
    private async Task CreateOrderAsync()
    {
        ErrorMessage = null;
        if (SelectedCustomer is null)
        {
            ErrorMessage = "اختر العميل.";
            return;
        }

        if (_source is null)
        {
            ErrorMessage = "قسم الشاشة ده لسه مش موصول بمصدر أوامر.";
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryInt(QtyText, out var qty) || qty <= 0)
        {
            ErrorMessage = "الكمية لازم تكون رقم أكبر من صفر.";
            return;
        }

        // مراجعة ٢٧/١٢: كان أي نص مش رقم بيتحول لصفر في السعر، وأي تاريخ غلط بيتحول لتاريخ النهاردة +٧،
        // فالأمر يتسجل بإيراد صفر أو بتاريخ تسليم المستخدم ماكتبهوش من غير ما حد ياخد باله.
        if (!AllamErp.Shared.ArabicInput.TryNumber(PriceText, out var price))
        {
            ErrorMessage = "سعر البيع مش رقم صحيح — اكتب رقم زي 120 أو 120.5.";
            return;
        }

        DateOnly due;
        if (string.IsNullOrWhiteSpace(DueDateText))
            due = _clock.Today.AddDays(7);
        else if (!AllamErp.Shared.ArabicInput.TryDate(DueDateText, out due))
        {
            ErrorMessage = "تاريخ التسليم مش تاريخ صحيح — اكتبه 2026-12-31 أو 31/12/2026.";
            return;
        }

        // نفس القاعدة للخانات الرقمية الصغيرة: نص غلط بيوقف الحفظ بدل ما يتحوّل صفر.
        foreach (var (label, value) in new[]
                 {
                     ("نسبة الهالك", WastePercentText), ("ماكينة ملك", MachineOwnedText),
                     ("ماكينة غير", MachineOutsourceText), ("خامة العميل", CustomerGoodsText)
                 })
        {
            if (!AllamErp.Shared.ArabicInput.TryNumber(value, out var extra))
            {
                ErrorMessage = $"«{label}» مش رقم — اكتبها بالأرقام.";
                return;
            }

            if (extra < 0m)
            {
                ErrorMessage = $"«{label}» مايكونش بالسالب.";
                return;
            }
        }

        // عدد الألوان والشاشات: نص غلط كان بيتحوّل ١ بصمت.
        var colorsCount = 1;
        if (!string.IsNullOrWhiteSpace(ColorsText))
        {
            if (!AllamErp.Shared.ArabicInput.TryInt(ColorsText, out colorsCount) || colorsCount < 1)
            {
                ErrorMessage = "«عدد الألوان» لازم تكون رقم صحيح من 1 وأكثر.";
                return;
            }
        }

        var screensCount = 1;
        if (!string.IsNullOrWhiteSpace(ScreensText))
        {
            if (!AllamErp.Shared.ArabicInput.TryInt(ScreensText, out screensCount) || screensCount < 1)
            {
                ErrorMessage = "«عدد الشاشات» لازم تكون رقم صحيح من 1 وأكثر.";
                return;
            }
        }

        var draft = new DepartmentOrderDraft(
            SelectedCustomer.Id,
            string.IsNullOrWhiteSpace(DesignNameText) ? null : DesignNameText,
            qty,
            price,
            due,
            SelectedMode?.Mode ?? OperationModes.DefaultFor(DepartmentKey),
            MachineOwned,
            ParseDecimal(WastePercentText),
            ParseDecimal(MachineOwnedText),
            ParseDecimal(MachineOutsourceText),
            ParseDecimal(CustomerGoodsText),
            colorsCount,
            screensCount);

        var result = await _source.CreateAsync(draft);
        if (result.IsFailure)
        {
            ErrorMessage = result.Error.Message;
            return;
        }

        IsNewOrderOpen = false;
        await LoadAsync();
    }

    /// <summary>حفظ نوع التشغيل/الماكنة/الهالك على الأمر المفتوح.</summary>
    [RelayCommand]
    private async Task SaveOperationModeAsync()
    {
        ErrorMessage = null;
        if (SelectedOrder is null)
        {
            ErrorMessage = "افتح أمر الأول.";
            return;
        }

        var mode = SelectedMode?.Mode ?? OperationModes.DefaultFor(DepartmentKey);
        var waste = ParseDecimal(WastePercentText);
        var owned = ParseDecimal(MachineOwnedText);
        var outsource = ParseDecimal(MachineOutsourceText);
        var goods = ParseDecimal(CustomerGoodsText);

        Result result;
        if (SelectedOrder.Source == "job")
        {
            result = _silk is null
                ? Result.Failure(new Error("departmentOrders.silk", "خدمة الطباعة غير متاحة"))
                : await _silk.SetOperationModeAsync(SelectedOrder.OrderId, mode, MachineOwned, waste, owned,
                    outsource, goods);
        }
        else
        {
            result = _productionService is null
                ? Result.Failure(new Error("departmentOrders.production", "خدمة الإنتاج غير متاحة"))
                : await _productionService.SetOperationModeAsync(SelectedOrder.OrderId, mode, MachineOwned, waste,
                    owned, outsource, goods);
        }

        if (result.IsFailure)
        {
            ErrorMessage = result.Error.Message;
            return;
        }

        await LoadAsync();
    }

    [RelayCommand]
    private void OpenOrder()
    {
        if (SelectedOrder is null || _source is null) return;
        if (_source.CanOpenSpecificOrder) ScreenRequest.Set(_source.OpenScreenKey, SelectedOrder.OrderId);
        ShellNavigation.Show(_source.OpenScreenKey);
    }

    [RelayCommand]
    private void CompareModes()
    {
        if (SelectedOrder is null) return;
        ScreenRequest.Set("OperationModes", SelectedOrder.OrderId);
        ShellNavigation.Show("OperationModes");
    }

    private static DateOnly ParseDate(string? text, DateOnly fallback) =>
        DateOnly.TryParseExact(text, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : fallback;

    private static decimal ParseDecimal(string? text) =>
        AllamErp.Shared.ArabicInput.TryNumber(text, out var value) ? value : 0m;
}
