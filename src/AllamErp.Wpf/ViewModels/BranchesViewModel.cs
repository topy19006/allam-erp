using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>صف فرع في القائمة.</summary>
public sealed partial class BranchRow : ObservableObject
{
    public BranchRow(int id, string code, string name, string address, string phone, bool isActive)
    {
        Id = id;
        Code = code;
        Name = name;
        Address = address;
        Phone = phone;
        IsActive = isActive;
    }

    public int Id { get; }
    public string Code { get; }
    public string Name { get; }
    public string Address { get; }
    public string Phone { get; }
    public bool IsActive { get; }
    public string StatusLabel => IsActive ? "شغال" : "موقوف";
}

/// <summary>مخزن أو خزنة مع الفرع اللي بتتبعه.</summary>
public sealed record BranchLinkRow(int Id, string Name, string BranchName);

/// <summary>
/// شاشة الفروع (بند ١٨٣): تعريف فرع، ربط المخازن والخزائن بيه، وتقرير لكل فرع
/// وتجميع على مستوى الشركة.
/// </summary>
public sealed partial class BranchesViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly BranchService _branches;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private BranchRow? selectedBranch;
    [ObservableProperty] private string newCode = string.Empty;
    [ObservableProperty] private string newName = string.Empty;
    [ObservableProperty] private string newAddress = string.Empty;
    [ObservableProperty] private string newPhone = string.Empty;
    [ObservableProperty] private string totalsLabel = string.Empty;
    [ObservableProperty] private string reportTitle = "تقرير الفروع";

    public ObservableCollection<BranchRow> Branches { get; } = new();
    public ObservableCollection<BranchLinkRow> Warehouses { get; } = new();
    public ObservableCollection<BranchLinkRow> CashBoxes { get; } = new();
    public ObservableCollection<BranchReportRow> Report { get; } = new();

    public BranchesViewModel(BranchService branches, IAppDbContext db, IClock clock)
    {
        _branches = branches;
        _db = db;
        _clock = clock;
    }

    private readonly List<BranchRow> _allBranches = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyBranchFilter();

    /// <summary>بحث في الفروع بالكود أو الاسم أو العنوان — من غير إعادة تحميل.</summary>
    private void ApplyBranchFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Branches.Clear();
        foreach (var row in _allBranches)
        {
            if (term.Length == 0
                || row.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Address.Contains(term, StringComparison.OrdinalIgnoreCase))
                Branches.Add(row);
        }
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
        IsLoading = true;
        try
        {
            _allBranches.Clear();
            foreach (var branch in await _branches.ListAsync())
                _allBranches.Add(new BranchRow(branch.Id, branch.Code, branch.Name, branch.Address ?? "—",
                    branch.Phone ?? "—", branch.IsActive));
            ApplyBranchFilter();

            SelectedBranch ??= Branches.FirstOrDefault();
            await LoadLinksAsync();
            await RefreshReportAsync();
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

    private async Task LoadLinksAsync()
    {
        var branchNames = await _db.Branches.AsNoTracking()
            .ToDictionaryAsync(b => b.Id, b => b.Name);

        Warehouses.Clear();
        foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
                     .OrderBy(w => w.Code).ToListAsync())
        {
            Warehouses.Add(new BranchLinkRow(warehouse.Id, $"{warehouse.Code} · {warehouse.NameAr}",
                warehouse.BranchId is int id && branchNames.TryGetValue(id, out var name) ? name : "بدون فرع"));
        }

        CashBoxes.Clear();
        foreach (var box in await _db.CashBoxes.AsNoTracking().OrderBy(c => c.Code).ToListAsync())
        {
            CashBoxes.Add(new BranchLinkRow(box.Id, $"{box.Code} · {box.Name}",
                box.BranchId is int id && branchNames.TryGetValue(id, out var name) ? name : "بدون فرع"));
        }
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        var result = await _branches.CreateAsync(NewCode, NewName,
            string.IsNullOrWhiteSpace(NewAddress) ? null : NewAddress,
            string.IsNullOrWhiteSpace(NewPhone) ? null : NewPhone);

        StatusMessage = result.IsSuccess
            ? $"اتعمل الفرع {result.Value.Name}"
            : FriendlyErrors.Message(new InvalidOperationException(result.Error.Message), "Branches");

        if (result.IsSuccess)
        {
            NewCode = string.Empty;
            NewName = string.Empty;
            NewAddress = string.Empty;
            NewPhone = string.Empty;
            await LoadAsync();
        }
    }

    [RelayCommand]
    private void Select(BranchRow? row) => SelectedBranch = row;

    /// <summary>ربط مخزن بالفرع المختار (أو فك الربط لو مفيش فرع مختار).</summary>
    [RelayCommand]
    private async Task AssignWarehouseAsync(BranchLinkRow? row)
    {
        if (row is null) return;
        var result = await _branches.AssignWarehouseAsync(row.Id, SelectedBranch?.Id);
        StatusMessage = result.IsSuccess ? $"اتربط {row.Name} بـ {SelectedBranch?.Name ?? "بدون فرع"}" : result.Error.Message;
        await LoadLinksAsync();
        await RefreshReportAsync();
    }

    [RelayCommand]
    private async Task AssignCashBoxAsync(BranchLinkRow? row)
    {
        if (row is null) return;
        var result = await _branches.AssignCashBoxAsync(row.Id, SelectedBranch?.Id);
        StatusMessage = result.IsSuccess ? $"اتربطت {row.Name} بـ {SelectedBranch?.Name ?? "بدون فرع"}" : result.Error.Message;
        await LoadLinksAsync();
        await RefreshReportAsync();
    }

    /// <summary>زر «تحديث الفروع» في الهيدر: الـXAML بينادي LoadCommand، فبنعرّفه هنا.</summary>
    [RelayCommand]
    private Task Load() => LoadAsync();

    [RelayCommand]
    private async Task RefreshReportAsync()
    {
        var today = _clock.Today;
        var from = new DateOnly(today.Year, today.Month, 1);

        Report.Clear();
        if (SelectedBranch is { } branch)
        {
            var one = await _branches.ReportAsync(branch.Id, from, today);
            Report.Add(new BranchReportRow(one));
            ReportTitle = $"تقرير {branch.Name} — {from:dd/MM/yyyy} إلى {today:dd/MM/yyyy}";
        }

        var company = await _branches.ConsolidatedAsync(from, today);
        foreach (var row in company.Branches.Where(b => b.BranchId != SelectedBranch?.Id))
            Report.Add(new BranchReportRow(row));

        Report.Add(new BranchReportRow(company.Unassigned));

        TotalsLabel = $"إجمالي الشركة: مخزون {MoneyFormat.Plain(company.TotalStockValue)} · خزائن {(company.TotalCashBalance).ToString("N0", CultureInfo.InvariantCulture)} · " +
                      $"{(company.Branches.Count).ToString("N0", CultureInfo.InvariantCulture)} فرع";
    }
}

/// <summary>صف تقرير فرع للعرض.</summary>
public sealed record BranchReportRow(BranchReport Report)
{
    public string Name => Report.BranchName;
    public string Warehouses => Report.Warehouses.ToString("N0", CultureInfo.InvariantCulture);
    public string CashBoxes => Report.CashBoxes.ToString("N0", CultureInfo.InvariantCulture);
    public string StockValue => MoneyFormat.Plain(Report.StockValue);
    public string CashBalance => MoneyFormat.Plain(Report.CashBalance);
    public string Movements => Report.StockMovements.ToString("N0", CultureInfo.InvariantCulture);
    public string MovementValue => Report.MovementValue.ToString("N0", CultureInfo.InvariantCulture);
}
