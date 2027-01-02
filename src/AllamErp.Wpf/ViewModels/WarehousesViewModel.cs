using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>صف مخزن في تبويب مخازن الأقسام.</summary>
public sealed record WarehouseDepartmentRow(int Id, string Code, string Name, string Items, string Qty, string Value,
    string LastMovement);

/// <summary>سطر في شجرة المخازن — المركزي فوق ومخازن الأقسام تحته.</summary>
public sealed record WarehouseTreeRowVm(int Depth, string Name, string KindLabel, string Items, string Qty, string Value,
    string Note, bool IsCustodyLine, bool HasNote, int? WarehouseId = null)
{
    /// <summary>سطر حقيقي بيقابل مخزن في القاعدة (مش سطر أمانة أو غير مصنف) — عليه بيظهر زر التعديل.</summary>
    public bool CanEdit => WarehouseId is not null;

    public Thickness Indent => new(Depth * 26, 0, 0, 0);
    public bool IsCentral => Depth == 0;
    public bool IsBranch => Depth == 1;
}

/// <summary>سطر في جدول أمانة العملاء.</summary>
public sealed record CustodyTableRowVm(int CustodyId, string Customer, string Fabric, string RollWidth, string Rolls,
    string MetresIn, string MetresOut, string Balance, string Order, string Status, string StatusKind);

/// <summary>سطر تحويل داخلي بين قسمين في القائمة.</summary>
public sealed record DepartmentTransferRowVm(string Number, string From, string To, string Value);

/// <summary>خيار عميل أو أمر أو مخزن أو صنف في القوائم المنسدلة.</summary>
public sealed record CustodyPickOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// شاشة المخازن: شجرة (المركزي فوق ومخازن الأقسام تحته) + مخازن الأقسام بالتفصيل
/// + تبويب «أمانة عملاء» اللي فيه قماش العملاء ورصيده وسنداته.
/// القماش ده باين في المخزن، وبيتجرد لوحده، ومش في قيمة المخزن.
/// </summary>
public sealed partial class WarehousesViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "CreateDepartmentTransferCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly InventoryQueryService _inventory;
    private readonly CustomerCustodyService _custody;
    private readonly DepartmentTransferService _transfers;
    private readonly IAppDbContext _db;

    public WarehousesViewModel(InventoryQueryService inventory, CustomerCustodyService custody,
        DepartmentTransferService transfers, IAppDbContext db)
    {
        _inventory = inventory;
        _custody = custody;
        _transfers = transfers;
        _db = db;
    }

    // ===== التبويبات =====
    [ObservableProperty] private bool isTree = true;
    [ObservableProperty] private bool isDepartments;
    [ObservableProperty] private bool isCustody;
    [ObservableProperty] private bool isTransfers;

    // ===== الشجرة =====
    public ObservableCollection<WarehouseTreeRowVm> TreeRows { get; } = new();
    [ObservableProperty] private string treeSummary = string.Empty;
    [ObservableProperty] private string treeEquation = string.Empty;
    [ObservableProperty] private bool treeBalanced = true;
    [ObservableProperty] private string treeCustodyLine = string.Empty;

    // ===== مخازن الأقسام =====
    public ObservableCollection<WarehouseDepartmentRow> Rows { get; } = new();
    [ObservableProperty] private string department = InventoryQueryService.SewingDepartment;
    [ObservableProperty] private string title = "مخزن الخياطة";
    [ObservableProperty] private string summary = string.Empty;
    [ObservableProperty] private bool isSewing = true;
    [ObservableProperty] private bool isSilk;
    [ObservableProperty] private bool isDtf;
    [ObservableProperty] private bool isSub;

    // ===== أمانة العملاء =====
    public ObservableCollection<CustodyTableRowVm> CustodyRows { get; } = new();
    public ObservableCollection<CustodyPickOption> Customers { get; } = new();
    public ObservableCollection<CustodyPickOption> Orders { get; } = new();

    [ObservableProperty] private CustodyTableRowVm? selectedCustody;
    [ObservableProperty] private CustodyPickOption? selectedCustomer;
    [ObservableProperty] private CustodyPickOption? selectedOrder;
    [ObservableProperty] private string custodyBalance = "0";
    [ObservableProperty] private string custodyIn = "0";
    [ObservableProperty] private string custodyOut = "0";
    [ObservableProperty] private string custodyRecords = "0";
    [ObservableProperty] private string custodyShortCount = "0";
    [ObservableProperty] private string custodyNote = "باين في المخزن، وبيتجرد لوحده، ومش في قيمة المخزن";
    [ObservableProperty] private string custodyTotalLine = string.Empty;
    [ObservableProperty] private string? shortageWarning;
    [ObservableProperty] private bool hasShortage;

    // نموذج الاستلام
    [ObservableProperty] private string fabricDesc = string.Empty;
    [ObservableProperty] private string rollWidth = "160";
    [ObservableProperty] private string rollCount = "0";
    [ObservableProperty] private string receiveMetres = "0";

    // نموذج الصرف
    [ObservableProperty] private string issueMetres = "0";

    // ===== التحويل بين الأقسام =====
    public ObservableCollection<CustodyPickOption> DepartmentWarehouses { get; } = new();
    public ObservableCollection<CustodyPickOption> TransferItems { get; } = new();
    public ObservableCollection<DepartmentTransferRowVm> RecentTransfers { get; } = new();

    [ObservableProperty] private CustodyPickOption? selectedFromWarehouse;
    [ObservableProperty] private CustodyPickOption? selectedToWarehouse;
    [ObservableProperty] private CustodyPickOption? selectedTransferItem;
    [ObservableProperty] private string transferQty = "0";
    [ObservableProperty] private string transferReason = string.Empty;
    [ObservableProperty] private string transferSummary = string.Empty;

    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
        try
        {
        await LoadTreeAsync();
        await LoadDepartmentsAsync();
        await LoadCustodyAsync();
        await LoadTransferPickersAsync();
    
            completed = true;
        }
        finally
        {
            EndLoadVisual(completed);
        }
    }

    // ===== الشجرة =====
    private async Task LoadTreeAsync()
    {
        var tree = await _inventory.WarehouseTreeAsync();
        TreeRows.Clear();
        foreach (var row in tree.Rows)
        {
            TreeRows.Add(new WarehouseTreeRowVm(row.Depth, row.Name, row.KindLabel,
                row.ItemCount.ToString("N0", CultureInfo.InvariantCulture),
                row.Qty.ToString("N0", CultureInfo.InvariantCulture),
                MoneyFormat.Amount(row.Value), row.Note ?? string.Empty, row.IsCustodyLine,
                !string.IsNullOrWhiteSpace(row.Note), row.WarehouseId));
        }

        TreeSummary = $"{(tree.BranchItemCount).ToString("N0", CultureInfo.InvariantCulture)} صنف في الفروع · قيمة الفروع {MoneyFormat.Amount(tree.BranchValue)} ج.م " +
                      $"· إجمالي المركزي {MoneyFormat.Amount(tree.CentralValue)} ج.م";

        TreeBalanced = tree.Balanced;

        // المعادلة اللي بتظهر على الشاشة بتتحسب من نفس الصفوف اللي فوقيها، مش من أرقام تانية.
        // لو الصفوف مش متساوية، السطر يقول الفرق بالرقة ومش بيدّعي إن فيه تطابق.
        var centralRow = tree.Rows.FirstOrDefault(r => r.Depth == 0);
        // التصنيف بدور السطر اللي جاي من الشجرة، مش بمقارنة كود مخزن مكتوب هنا.
        var branchRows = tree.Rows
            .Where(r => r.Depth == 1 && r.Role == WarehouseTreeRoles.Branch)
            .ToList();
        var restRows = tree.Rows
            .Where(r => r.Depth == 1 && r.Role is WarehouseTreeRoles.CentralOwned or WarehouseTreeRoles.Unclassified)
            .ToList();
        var rowBranchItems = branchRows.Sum(r => r.ItemCount);
        var rowBranchValue = Math.Round(branchRows.Sum(r => r.Value), 2, MidpointRounding.AwayFromZero);
        var rowRestItems = restRows.Sum(r => r.ItemCount);
        var rowRestValue = Math.Round(restRows.Sum(r => r.Value), 2, MidpointRounding.AwayFromZero);
        var rowCentralItems = centralRow?.ItemCount ?? 0;
        var rowCentralValue = centralRow?.Value ?? 0m;
        var rowSumItems = rowBranchItems + rowRestItems;
        var rowSumValue = rowBranchValue + rowRestValue;

        // الفروع مجموعة جزئية من المركزي: الفروع + اللي لسه في المركزي = المركزي.
        // بنقارن نفس الصفوف اللي فوقيها، ولو مااتساووش بنقول الأرقام الحقيقية من غير علامة تطابق.
        TreeEquation = rowSumItems == rowCentralItems && rowSumValue == rowCentralValue
            ? $"الفروع {(rowBranchItems).ToString("N0", CultureInfo.InvariantCulture)} صنف · {MoneyFormat.Amount(rowBranchValue)} ج.م + المتبقي في المركزي {(rowRestItems).ToString("N0", CultureInfo.InvariantCulture)} صنف · {MoneyFormat.Amount(rowRestValue)} ج.م = المركزي {(rowCentralItems).ToString("N0", CultureInfo.InvariantCulture)} صنف · {MoneyFormat.Amount(rowCentralValue)} ج.م ✓"
            : $"الفروع {(rowBranchItems).ToString("N0", CultureInfo.InvariantCulture)} صنف · {MoneyFormat.Amount(rowBranchValue)} ج.م + المتبقي في المركزي {(rowRestItems).ToString("N0", CultureInfo.InvariantCulture)} صنف · {MoneyFormat.Amount(rowRestValue)} ج.م = {(rowSumItems).ToString("N0", CultureInfo.InvariantCulture)} صنف · {MoneyFormat.Amount(rowSumValue)} ج.م، " +
              $"والمركزي مكتوب فيه {(rowCentralItems).ToString("N0", CultureInfo.InvariantCulture)} صنف · {MoneyFormat.Amount(rowCentralValue)} ج.م — الرقمين مش متساويين";

        TreeCustodyLine = tree.CustodyMetres <= 0m
            ? string.Empty
            : $"+ {tree.CustodyMetres.ToString("N0", CultureInfo.InvariantCulture)} م أمانة عملاء — جرد منفصل · مش في القيمة";
    }

    // ===== مخازن الأقسام =====
    private readonly List<WarehouseDepartmentRow> _allDepartmentRows = new();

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
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyWarehouseFilter();

    /// <summary>بحث في مخازن القسم بالكود أو الاسم — من غير إعادة تحميل.</summary>
    private void ApplyWarehouseFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allDepartmentRows)
        {
            if (term.Length == 0
                || row.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    private async Task LoadDepartmentsAsync()
    {
        var rows = await _inventory.WarehousesByDepartmentAsync(Department);
        _allDepartmentRows.Clear();
        foreach (var row in rows)
        {
            _allDepartmentRows.Add(new WarehouseDepartmentRow(row.WarehouseId, row.Code, row.Name,
                row.ItemCount.ToString(CultureInfo.InvariantCulture),
                row.Qty.ToString("N0", CultureInfo.InvariantCulture),
                MoneyFormat.Amount(row.Value),
                row.LastMovement?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture) ?? "—"));
        }
        ApplyWarehouseFilter();

        Title = InventoryQueryService.DepartmentTitle(Department);
        Summary = $"{rows.Count} مخزن · {rows.Sum(r => r.ItemCount)} صنف · قيمة {MoneyFormat.Amount(rows.Sum(r => r.Value))} ج.م";
    }

    // ===== أمانة العملاء =====
    private async Task LoadCustodyAsync()
    {
        // بنفتكر السطر المختار قبل ما نعيد بناء الجدول، ونرجّع الاختيار عليه بعد التحديث
        // عشان المستخدم مايضطرش يختار تاني بعد كل استلام أو صرف.
        var selectedId = SelectedCustody?.CustodyId;
        var rows = await _custody.TableAsync();
        CustodyRows.Clear();
        foreach (var row in rows)
        {
            CustodyRows.Add(new CustodyTableRowVm(row.CustodyId, row.CustomerName, row.FabricDesc,
                row.RollWidthCm.ToString("0.#", CultureInfo.InvariantCulture),
                row.RollCount.ToString("N0", CultureInfo.InvariantCulture),
                row.MetresIn.ToString("N2", CultureInfo.InvariantCulture),
                row.MetresOut.ToString("N2", CultureInfo.InvariantCulture),
                row.Balance.ToString("N2", CultureInfo.InvariantCulture),
                row.OrderNumber ?? "—", row.Status, row.StatusKind));
        }

        SelectedCustody = CustodyRows.FirstOrDefault(r => r.CustodyId == selectedId) ?? SelectedCustody;

        // الإجماليات بتتجمع من نفس الصفوف اللي على الشاشة — مفيش استعلام تاني بيعيد نفس الجدول.
        var inSum = rows.Sum(r => r.MetresIn);
        var outSum = rows.Sum(r => r.MetresOut);
        var balanceSum = rows.Sum(r => r.Balance);
        var customers = rows.Select(r => r.CustomerId).Distinct().Count();
        var rolls = rows.Sum(r => r.RollCount);
        var shortCount = rows.Count(r => r.StatusKind is "short" or "low");

        // الرصيد ممكن يبقى سالب (إعداد «السماح بالمخزون السالب»)، فبيمشي على MoneyFormat
        // عشان السالب يظهر «(1,500.00)» معزول الاتجاه بدل «1,500.00-».
        CustodyBalance = MoneyFormat.Amount(balanceSum);
        CustodyIn = inSum.ToString("N2", CultureInfo.InvariantCulture);
        CustodyOut = outSum.ToString("N2", CultureInfo.InvariantCulture);
        CustodyRecords = $"{(rows.Count).ToString("N0", CultureInfo.InvariantCulture)} سجل · {(customers).ToString("N0", CultureInfo.InvariantCulture)} عميل · {(rolls).ToString("N0", CultureInfo.InvariantCulture)} رول";
        CustodyShortCount = shortCount.ToString("N0", CultureInfo.InvariantCulture);
        CustodyTotalLine =
            $"الإجمالي: {ArFormat.Number((inSum), "N2")} م مستلم − {ArFormat.Number((outSum), "N2")} م مصروف = " +
            $"{MoneyFormat.Amount(balanceSum)} م رصيد · {(rows.Count).ToString("N0", CultureInfo.InvariantCulture)} سجل · {(customers).ToString("N0", CultureInfo.InvariantCulture)} عميل";

        var shortages = await _custody.ShortagesAsync();
        HasShortage = shortages.Count > 0;
        ShortageWarning = HasShortage
            ? $"تحذير: {(shortages.Count).ToString("N0", CultureInfo.InvariantCulture)} أمر شغال رصيد عميله مش كافي — " +
              string.Join(" · ", shortages.Take(3).Select(s =>
                  $"{ArFormat.Isolate($"{s.CustomerName} / {s.OrderNumber}")} ناقص {ArFormat.Number((s.Shortfall), "N2")} م"))
            : null;

        await LoadPickersAsync();
    }

    private async Task LoadPickersAsync()
    {
        var customers = await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted)
            .OrderBy(c => c.Name).Take(300)
            .Select(c => new { c.Id, c.Name, c.Code })
            .ToListAsync();

        var previousCustomer = SelectedCustomer?.Id;
        Customers.Clear();
        foreach (var customer in customers)
        {
            Customers.Add(new CustodyPickOption(customer.Id, customer.Code + " — " + customer.Name));
        }

        SelectedCustomer = Customers.FirstOrDefault(c => c.Id == previousCustomer) ?? Customers.FirstOrDefault();

        var orders = await _custody.RunningOrdersAsync();
        var previousOrder = SelectedOrder?.Id;
        Orders.Clear();
        Orders.Add(new CustodyPickOption(0, "بدون أمر مرتبط"));
        foreach (var order in orders)
        {
            Orders.Add(new CustodyPickOption(order.OrderId, order.OrderNumber + " — " + order.OrderKind));
        }

        SelectedOrder = Orders.FirstOrDefault(o => o.Id == previousOrder) ?? Orders.FirstOrDefault();
    }

    partial void OnSelectedCustodyChanged(CustodyTableRowVm? value)
    {
        if (value is null) return;
        IssueMetres = "0";
    }

    [RelayCommand]
    private async Task ReceiveAsync()
    {
        HasMessage = false;
        if (SelectedCustomer is null)
        {
            Message = "اختار العميل الأول.";
            HasMessage = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(FabricDesc))
        {
            Message = "اكتب وصف القماش (نوعه ولونه).";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(ReceiveMetres, out var metres) || metres <= 0m)
        {
            Message = "عدد الأمتار لازم يكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        // عرض الرول وعدد الرولات: النتيجة كانت مترمية (‎_ =)، فنص غلط كان بيتحفظ صفر من غير ما حد يعرف.
        if (!AllamErp.Shared.ArabicInput.TryNumber(RollWidth, out var width))
        {
            Message = "عرض الرول مش رقم صحيح.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryInt(RollCount, out var rolls))
        {
            Message = "عدد الرولات مش رقم صحيح.";
            HasMessage = true;
            return;
        }

        var result = await _custody.ReceiveAsync(new ReceiveCustodyRequest(SelectedCustomer.Id, FabricDesc, width,
            rolls, metres, DateOnly.FromDateTime(DateTime.Today), await SublimationWarehouseIdAsync(),
            SelectedOrder is { Id: > 0 } ? SelectedOrder.Id : null, null));

        Message = result.IsSuccess
            ? $"اتسجل استلام {ArFormat.Number((metres), "N2")} م لـ{SelectedCustomer.Label} — رصيد الأمانة بقى {MoneyFormat.Amount(result.Value.Balance)} م."
            : result.Error.Message;
        HasMessage = true;
        if (result.IsSuccess)
        {
            FabricDesc = string.Empty;
            ReceiveMetres = "0";
        }

        await LoadTreeAsync();
        await LoadCustodyAsync();
    }

    [RelayCommand]
    private async Task IssueAsync()
    {
        HasMessage = false;
        if (SelectedCustody is null)
        {
            Message = "اختار سطر أمانة من الجدول الأول.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(IssueMetres, out var metres) || metres <= 0m)
        {
            Message = "عدد الأمتار المصروفة لازم يكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var result = await _custody.IssueAsync(new IssueCustodyRequest(SelectedCustody.CustodyId, metres,
            DateOnly.FromDateTime(DateTime.Today), SelectedOrder is { Id: > 0 } ? SelectedOrder.Id : null, null));

        Message = result.IsSuccess
            ? $"اتصرف {ArFormat.Number((metres), "N2")} م من أمانة {SelectedCustody.Customer} بسند {result.Value.VoucherNumber}."
            : result.Error.Message;
        HasMessage = true;
        if (result.IsSuccess) IssueMetres = "0";

        await LoadTreeAsync();
        await LoadCustodyAsync();
    }

    [RelayCommand]
    private async Task StartCustodyCountAsync()
    {
        HasMessage = false;
        var session = await _custody.StartCountAsync(null, DateOnly.FromDateTime(DateTime.Today));
        Message = session.IsSuccess
            ? $"اتعملت ورقة جرد أمانة {session.Value.SessionNumber} بـ{(session.Value.Lines.Count).ToString("N0", CultureInfo.InvariantCulture)} سطر — " +
              "كمّل المعدود واعتمدها من شاشة «أمانة القماش»."
            : session.Error.Message;
        HasMessage = true;
    }

    [RelayCommand]
    private void OpenCustodyScreen() => ShellNavigation.Show("CustomerFabricCustody");

    /// <summary>مخزن السبليميشن — القماش بيتسجل عليه لأنه القسم اللي بيشتغل بالمتر.</summary>
    private async Task<int?> SublimationWarehouseIdAsync()
    {
        var warehouses = await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
            .Select(w => new { w.Id, w.Kind })
            .ToListAsync();
        return warehouses.FirstOrDefault(w => InventoryQueryService.DepartmentOf(w.Kind) ==
                                               InventoryQueryService.SubDepartment)?.Id;
    }

    /// <summary>قوائم التحويل: مخازن الأقسام بس، والأصناف اللي ليها رصيد.</summary>
    private async Task LoadTransferPickersAsync()
    {
        var warehouses = await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
            .Select(w => new { w.Id, w.Code, w.NameAr, w.Kind })
            .ToListAsync();

        var previousFrom = SelectedFromWarehouse?.Id;
        var previousTo = SelectedToWarehouse?.Id;
        DepartmentWarehouses.Clear();
        foreach (var warehouse in warehouses.Where(w => WarehouseKinds.IsDepartmentKind(w.Kind)))
        {
            DepartmentWarehouses.Add(new CustodyPickOption(warehouse.Id,
                warehouse.NameAr + " · " + Departments.TitleAr(InventoryQueryService.DepartmentOf(warehouse.Kind))));
        }

        SelectedFromWarehouse = DepartmentWarehouses.FirstOrDefault(w => w.Id == previousFrom) ??
                                DepartmentWarehouses.FirstOrDefault();
        SelectedToWarehouse = DepartmentWarehouses.FirstOrDefault(w => w.Id == previousTo) ??
                              DepartmentWarehouses.Skip(1).FirstOrDefault();

        var previousItem = SelectedTransferItem?.Id;
        TransferItems.Clear();
        foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted)
                     .OrderBy(i => i.Sku).Take(500)
                     .Select(i => new { i.Id, i.Sku, i.Name })
                     .ToListAsync())
        {
            TransferItems.Add(new CustodyPickOption(item.Id, item.Sku + " — " + item.Name));
        }

        SelectedTransferItem = TransferItems.FirstOrDefault(i => i.Id == previousItem) ?? TransferItems.FirstOrDefault();

        RecentTransfers.Clear();
        foreach (var row in await _transfers.RecentAsync())
        {
            RecentTransfers.Add(new DepartmentTransferRowVm(row.TransferNumber, row.FromDepartment, row.ToDepartment,
                MoneyFormat.Amount(row.Value)));
        }

        TransferSummary = RecentTransfers.Count == 0
            ? "مفيش تحويلات داخلية مسجلة"
            : $"{(RecentTransfers.Count).ToString("N0", CultureInfo.InvariantCulture)} تحويل داخلي مسجل — كل تحويل إيراد لقسم وتكلفة للقسم التاني";
    }

    [RelayCommand]
    private async Task CreateDepartmentTransferAsync()
    {
        HasMessage = false;
        if (SelectedFromWarehouse is null || SelectedToWarehouse is null || SelectedTransferItem is null)
        {
            Message = "اختار مخزن القسم المرسل والمستلم والصنف.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(TransferQty, out var qty) || qty <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var result = await _transfers.CreateAsync(new DepartmentTransferRequest(SelectedFromWarehouse.Id,
            SelectedToWarehouse.Id, DateOnly.FromDateTime(DateTime.Today),
            new[] { new DepartmentTransferLine(SelectedTransferItem.Id, qty) }, TransferReason));

        Message = result.IsSuccess
            ? $"اتعمل تحويل {result.Value.TransferNumber}: {result.Value.FromDepartment} ← {result.Value.ToDepartment} " +
              $"بقيمة {ArFormat.Number((result.Value.Value), "N2")} ج.م — المخزون اتحرك والتحويل اتسجل في أرباح الأقسام."
            : result.Error.Message;
        HasMessage = true;
        if (result.IsSuccess) TransferQty = "0";

        await LoadTreeAsync();
        await LoadTransferPickersAsync();
    }

    /// <summary>تعديل المخزن من شجرة المخازن.</summary>
    [RelayCommand]
    private async Task EditWarehouseAsync(int? warehouseId)
    {
        if (warehouseId is null) return;
        var saved = AllamErp.Wpf.Views.WarehouseEditorWindow.ShowEditor(
            System.Windows.Application.Current?.MainWindow, warehouseId);
        if (saved == true) await LoadAsync();
    }

    /// <summary>إضافة مخزن من الشاشة — المخازن كانت بتتعمل في التهيئة الأولية بس.</summary>
    [RelayCommand]
    private async Task NewWarehouseAsync()
    {
        var saved = AllamErp.Wpf.Views.WarehouseEditorWindow.ShowEditor(
            System.Windows.Application.Current?.MainWindow, null);
        if (saved == true) await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    // ===== التبويبات =====
    [RelayCommand]
    private void ShowTree()
    {
        IsTree = true;
        IsDepartments = false;
        IsCustody = false;
        IsTransfers = false;
    }

    [RelayCommand]
    private async Task ShowDepartmentsAsync()
    {
        IsTree = false;
        IsDepartments = true;
        IsCustody = false;
        IsTransfers = false;
        await LoadDepartmentsAsync();
    }

    [RelayCommand]
    private async Task ShowCustodyAsync()
    {
        IsTree = false;
        IsDepartments = false;
        IsCustody = true;
        IsTransfers = false;
        await LoadCustodyAsync();
    }

    [RelayCommand]
    private async Task ShowTransfersAsync()
    {
        IsTree = false;
        IsDepartments = false;
        IsCustody = false;
        IsTransfers = true;
        await LoadTransferPickersAsync();
    }

    [RelayCommand]
    private void OpenTreeSetup() => ShellNavigation.Show("WarehouseTreeSetup");

    [RelayCommand]
    private async Task ShowSewingAsync()
    {
        Department = InventoryQueryService.SewingDepartment;
        IsSewing = true;
        IsSilk = false;
        IsDtf = false;
        IsSub = false;
        await LoadDepartmentsAsync();
    }

    [RelayCommand]
    private async Task ShowSilkAsync()
    {
        Department = InventoryQueryService.SilkDepartment;
        IsSewing = false;
        IsSilk = true;
        IsDtf = false;
        IsSub = false;
        await LoadDepartmentsAsync();
    }

    [RelayCommand]
    private async Task ShowDtfAsync()
    {
        Department = InventoryQueryService.DtfDepartment;
        IsSewing = false;
        IsSilk = false;
        IsDtf = true;
        IsSub = false;
        await LoadDepartmentsAsync();
    }

    [RelayCommand]
    private async Task ShowSubAsync()
    {
        Department = InventoryQueryService.SubDepartment;
        IsSewing = false;
        IsSilk = false;
        IsDtf = false;
        IsSub = true;
        await LoadDepartmentsAsync();
    }
}
