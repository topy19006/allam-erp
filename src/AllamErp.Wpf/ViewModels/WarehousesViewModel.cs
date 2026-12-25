using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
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
    string Note, bool IsCustodyLine, bool HasNote)
{
    public Thickness Indent => new(Depth * 26, 0, 0, 0);
    public bool IsCentral => Depth == 0;
    public bool IsBranch => Depth == 1;
}

/// <summary>سطر في جدول أمانة العملاء.</summary>
public sealed record CustodyTableRowVm(int CustodyId, string Customer, string Fabric, string RollWidth, string Rolls,
    string MetresIn, string MetresOut, string Balance, string Order, string Status, string StatusKind);

/// <summary>خيار عميل أو أمر في القوائم المنسدلة.</summary>
public sealed record CustodyPickOption(int Id, string Label);

/// <summary>
/// شاشة المخازن: شجرة (المركزي فوق ومخازن الأقسام تحته) + مخازن الأقسام بالتفصيل
/// + تبويب «أمانة عملاء» اللي فيه قماش العملاء ورصيده وسنداته.
/// القماش ده باين في المخزن، وبيتجرد لوحده، ومش في قيمة المخزن.
/// </summary>
public sealed partial class WarehousesViewModel : ObservableObject
{
    private readonly InventoryQueryService _inventory;
    private readonly CustomerCustodyService _custody;
    private readonly IAppDbContext _db;

    public WarehousesViewModel(InventoryQueryService inventory, CustomerCustodyService custody, IAppDbContext db)
    {
        _inventory = inventory;
        _custody = custody;
        _db = db;
    }

    // ===== التبويبات =====
    [ObservableProperty] private bool isTree = true;
    [ObservableProperty] private bool isDepartments;
    [ObservableProperty] private bool isCustody;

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

    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        await LoadTreeAsync();
        await LoadDepartmentsAsync();
        await LoadCustodyAsync();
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
                !string.IsNullOrWhiteSpace(row.Note)));
        }

        TreeSummary = $"{tree.BranchItemCount:N0} صنف في الفروع · قيمة الفروع {MoneyFormat.Amount(tree.BranchValue)} ج.م " +
                      $"· إجمالي المركزي {MoneyFormat.Amount(tree.CentralValue)} ج.م";

        TreeBalanced = tree.Balanced;
        TreeEquation = tree.Balanced
            ? $"مجموع الفروع = المركزي: {tree.CentralItemCount:N0} صنف · {MoneyFormat.Amount(tree.CentralValue)} ج.م ✓"
            : $"مجموع الفروع {tree.BranchItemCount:N0} صنف · {MoneyFormat.Amount(tree.BranchValue)} ج.م — " +
              $"فيه {tree.CentralOwnItemCount:N0} صنف · {MoneyFormat.Amount(tree.CentralOwnValue)} ج.م " +
              "لسه في المخزن المركزي نفسه (السطر الأخير في الشجرة)";

        TreeCustodyLine = tree.CustodyMetres <= 0m
            ? string.Empty
            : $"+ {tree.CustodyMetres.ToString("N0", CultureInfo.InvariantCulture)} م أمانة عملاء — جرد منفصل · مش في القيمة";
    }

    // ===== مخازن الأقسام =====
    private async Task LoadDepartmentsAsync()
    {
        var rows = await _inventory.WarehousesByDepartmentAsync(Department);
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(new WarehouseDepartmentRow(row.WarehouseId, row.Code, row.Name,
                row.ItemCount.ToString(CultureInfo.InvariantCulture),
                row.Qty.ToString("N0", CultureInfo.InvariantCulture),
                MoneyFormat.Amount(row.Value),
                row.LastMovement?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—"));
        }

        Title = InventoryQueryService.DepartmentTitle(Department);
        Summary = $"{rows.Count} مخزن · {rows.Sum(r => r.ItemCount)} صنف · قيمة {MoneyFormat.Amount(rows.Sum(r => r.Value))} ج.م";
    }

    // ===== أمانة العملاء =====
    private async Task LoadCustodyAsync()
    {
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

        var totals = await _custody.TotalsAsync();
        CustodyBalance = totals.Balance.ToString("N2", CultureInfo.InvariantCulture);
        CustodyIn = totals.MetresIn.ToString("N2", CultureInfo.InvariantCulture);
        CustodyOut = totals.MetresOut.ToString("N2", CultureInfo.InvariantCulture);
        CustodyRecords = $"{totals.Records:N0} سجل · {totals.Customers:N0} عميل · {totals.Rolls:N0} رول";
        CustodyShortCount = totals.ShortCount.ToString("N0", CultureInfo.InvariantCulture);
        CustodyTotalLine =
            $"الإجمالي: {totals.MetresIn:N2} م مستلم − {totals.MetresOut:N2} م مصروف = " +
            $"{totals.Balance:N2} م رصيد · {totals.Records:N0} سجل · {totals.Customers:N0} عميل";

        var shortages = await _custody.ShortagesAsync();
        HasShortage = shortages.Count > 0;
        ShortageWarning = HasShortage
            ? $"تحذير: {shortages.Count:N0} أمر شغال رصيد عميله مش كافي — " +
              string.Join(" · ", shortages.Take(3).Select(s =>
                  $"{s.CustomerName} / {s.OrderNumber} ناقص {s.Shortfall:N2} م"))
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

        if (!decimal.TryParse(ReceiveMetres, NumberStyles.Any, CultureInfo.InvariantCulture, out var metres) || metres <= 0m)
        {
            Message = "عدد الأمتار لازم يكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        _ = decimal.TryParse(RollWidth, NumberStyles.Any, CultureInfo.InvariantCulture, out var width);
        _ = int.TryParse(RollCount, NumberStyles.Any, CultureInfo.InvariantCulture, out var rolls);

        var result = await _custody.ReceiveAsync(new ReceiveCustodyRequest(SelectedCustomer.Id, FabricDesc, width,
            rolls, metres, DateOnly.FromDateTime(DateTime.Today), await SublimationWarehouseIdAsync(),
            SelectedOrder is { Id: > 0 } ? SelectedOrder.Id : null, null));

        Message = result.IsSuccess
            ? $"اتسجل استلام {metres:N2} م لـ{SelectedCustomer.Label} — رصيد الأمانة بقى {result.Value.Balance:N2} م."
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

        if (!decimal.TryParse(IssueMetres, NumberStyles.Any, CultureInfo.InvariantCulture, out var metres) || metres <= 0m)
        {
            Message = "عدد الأمتار المصروفة لازم يكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var result = await _custody.IssueAsync(new IssueCustodyRequest(SelectedCustody.CustodyId, metres,
            DateOnly.FromDateTime(DateTime.Today), SelectedOrder is { Id: > 0 } ? SelectedOrder.Id : null, null));

        Message = result.IsSuccess
            ? $"اتصرف {metres:N2} م من أمانة {SelectedCustody.Customer} بسند {result.Value.VoucherNumber}."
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
            ? $"اتعملت ورقة جرد أمانة {session.Value.SessionNumber} بـ{session.Value.Lines.Count:N0} سطر — " +
              "كمّل المعدود واعتمدها من شاشة «أمانة القماش»."
            : session.Error.Message;
        HasMessage = true;
    }

    [RelayCommand]
    private void OpenCustodyScreen() => ShellNavigation.Show("CustomerFabricCustody");

    /// <summary>مخزن السبلميشن — القماش بيتسجل عليه لأنه القسم اللي بيشتغل بالمتر.</summary>
    private async Task<int?> SublimationWarehouseIdAsync()
    {
        var warehouses = await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
            .Select(w => new { w.Id, w.Kind })
            .ToListAsync();
        return warehouses.FirstOrDefault(w => InventoryQueryService.DepartmentOf(w.Kind) ==
                                               InventoryQueryService.SubDepartment)?.Id;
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
    }

    [RelayCommand]
    private async Task ShowDepartmentsAsync()
    {
        IsTree = false;
        IsDepartments = true;
        IsCustody = false;
        await LoadDepartmentsAsync();
    }

    [RelayCommand]
    private async Task ShowCustodyAsync()
    {
        IsTree = false;
        IsDepartments = false;
        IsCustody = true;
        await LoadCustodyAsync();
    }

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
