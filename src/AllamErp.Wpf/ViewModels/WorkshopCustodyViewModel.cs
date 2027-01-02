using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed record CustodyRow(int Id, string Number, string Custodian, string Date, string Status,
    string Qty, string OpenQty, string Value, bool IsOverdue, string OverdueLabel, int OverdueDays)
{
    public string AutomationName => IsOverdue
        ? $"عهدة {Number} لـ{Custodian} — {OverdueLabel}"
        : $"عهدة {Number} لـ{Custodian}";
}

public sealed record CustodyLineRow(int LineId, string Sku, string Name, string Qty, string Returned, string Consumed,
    string Open, decimal OpenValue);

public sealed record CustodyOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// عهدة الخامات في الورشة: الخامة بتخرج من المخزن باسم ورشة أو عامل ولسه محسوبة مخزون،
/// وبعدها تترجع للمخزن أو تتحول لاستهلاك والفرق يبان.
/// </summary>
public sealed partial class WorkshopCustodyViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly InventoryService _inventory;
    private readonly IAppDbContext _db;

    public WorkshopCustodyViewModel(InventoryService inventory, IAppDbContext db)
    {
        _inventory = inventory;
        _db = db;
        expectedDays = UiState.Get("custody.expectedDays", "14");
    }

    public ObservableCollection<CustodyOption> Warehouses { get; } = new();
    public ObservableCollection<CustodyOption> Items { get; } = new();
    public ObservableCollection<CustodyRow> Custodies { get; } = new();
    public ObservableCollection<CustodyLineRow> Lines { get; } = new();

    [ObservableProperty] private CustodyOption? selectedWarehouse;
    [ObservableProperty] private CustodyOption? selectedItem;
    [ObservableProperty] private CustodyRow? selectedCustody;
    [ObservableProperty] private string custodian = string.Empty;
    [ObservableProperty] private string qty = "0";
    [ObservableProperty] private string moveQty = "0";
    [ObservableProperty] private string openCustodies = "0";
    [ObservableProperty] private string openValue = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string expectedDays;
    [ObservableProperty] private string overdueCount = "0";
    [ObservableProperty] private string? exportMessage;
    [ObservableProperty] private bool hasExportMessage;

    private bool _loading;

    /// <summary>مدة الرجوع المتوقعة للعهدة (أيام) — بتتحفظ مع المستخدم.</summary>
    private int ExpectedReturnDays =>
        AllamErp.Shared.ArabicInput.TryInt(ExpectedDays, out var parsed) && parsed > 0
            ? parsed
            : 14;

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
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        _loading = true;
        try
        {
            Warehouses.Clear();
            foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
                         .OrderBy(w => w.Id).ToListAsync())
            {
                Warehouses.Add(new CustodyOption(warehouse.Id, warehouse.NameAr));
            }

            Items.Clear();
            foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted)
                         .OrderBy(i => i.Sku).Take(500).ToListAsync())
            {
                Items.Add(new CustodyOption(item.Id, item.Sku + " — " + item.Name));
            }

            SelectedWarehouse ??= Warehouses.FirstOrDefault();
            SelectedItem ??= Items.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private readonly List<CustodyRow> _allCustodies = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyCustodyFilter();

    /// <summary>بحث في العُهد برقم الإذن أو اسم العهدة — من غير إعادة تحميل.</summary>
    private void ApplyCustodyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Custodies.Clear();
        foreach (var row in _allCustodies)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Custodian.Contains(term, StringComparison.OrdinalIgnoreCase))
                Custodies.Add(row);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        _allCustodies.Clear();
        var rows = await _db.WorkshopCustodies.AsNoTracking().Include(c => c.Lines)
            .OrderByDescending(c => c.Id).Take(100).ToListAsync();

        var today = DateOnly.FromDateTime(DateTime.Today);
        var mapped = rows.Select(row =>
        {
            var qty = row.Lines.Sum(l => l.Qty);
            var open = row.Lines.Sum(l => l.Qty - l.ReturnedQty - l.ConsumedQty);
            var daysOpen = today.DayNumber - row.IssueDate.DayNumber;
            var overdueDays = row.Status == "closed" ? 0 : daysOpen - ExpectedReturnDays;
            var label = overdueDays > 0
                ? $"متأخر {QtyFormat.Value(overdueDays)} يوم"
                : $"باقي {Math.Max(0, ExpectedReturnDays - daysOpen).ToString("N0", CultureInfo.InvariantCulture)} يوم";
            return new CustodyRow(row.Id, row.CustodyNumber, row.CustodianName,
                row.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                row.Status == "closed" ? "مقفولة" : "مفتوحة",
                QtyFormat.Value(qty),
                QtyFormat.Value(open),
                row.Lines.Sum(l => l.Qty * l.UnitCost).ToString("N2", CultureInfo.InvariantCulture),
                overdueDays > 0, label, Math.Max(0, overdueDays));
        }).ToList();

        // المتأخر الأول، وبعده الأحدث.
        foreach (var row in mapped.OrderByDescending(r => r.OverdueDays).ThenByDescending(r => r.Id))
        {
            _allCustodies.Add(row);
        }
        ApplyCustodyFilter();

        OverdueCount = mapped.Count(r => r.IsOverdue).ToString("N0", CultureInfo.InvariantCulture);

        OpenCustodies = rows.Count(r => r.Status != "closed").ToString("N0", CultureInfo.InvariantCulture);
        OpenValue = rows.Where(r => r.Status != "closed")
            .Sum(r => r.Lines.Sum(l => (l.Qty - l.ReturnedQty - l.ConsumedQty) * l.UnitCost))
            .ToString("N2", CultureInfo.InvariantCulture);

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    partial void OnSelectedCustodyChanged(CustodyRow? value)
    {
        if (!_loading) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadLinesAsync);
    }

    private async Task LoadLinesAsync()
    {
        Lines.Clear();
        if (SelectedCustody is null) return;

        var custody = await _db.WorkshopCustodies.AsNoTracking().Include(c => c.Lines)
            .FirstOrDefaultAsync(c => c.Id == SelectedCustody.Id);
        if (custody is null) return;

        var itemIds = custody.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Sku, i.Name }).ToListAsync();

        foreach (var line in custody.Lines)
        {
            var item = items.FirstOrDefault(i => i.Id == line.ItemId);
            Lines.Add(new CustodyLineRow(line.Id, item?.Sku ?? "—", item?.Name ?? "—",
                QtyFormat.Value(line.Qty),
                QtyFormat.Value(line.ReturnedQty),
                QtyFormat.Value(line.ConsumedQty),
                QtyFormat.Value(line.Qty - line.ReturnedQty - line.ConsumedQty),
                line.Qty - line.ReturnedQty - line.ConsumedQty));
        }
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        HasMessage = false;
        if (SelectedWarehouse is null || SelectedItem is null || string.IsNullOrWhiteSpace(Custodian))
        {
            Message = "اكتب اسم الورشة أو العامل واختار المخزن والصنف.";
            HasMessage = true;
            return;
        }

        if ((string.IsNullOrWhiteSpace(Qty) || !AllamErp.Shared.ArabicInput.TryNumber(Qty, out var quantity)) || quantity <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var created = await _inventory.CreateCustodyAsync(SelectedWarehouse.Id, Custodian,
            DateOnly.FromDateTime(DateTime.Today), new[] { new CustodyLineRequest(SelectedItem.Id, quantity) });

        Message = created.IsSuccess
            ? $"اتسجلت عهدة {created.Value.CustodyNumber} لـ{Custodian}."
            : created.Error.Message;
        HasMessage = true;
        Qty = "0";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ReturnAsync()
    {
        await MoveAsync(consume: false);
    }

    [RelayCommand]
    private async Task ConsumeAsync()
    {
        await MoveAsync(consume: true);
    }

    private async Task MoveAsync(bool consume)
    {
        HasMessage = false;
        if (SelectedCustody is null || Lines.Count == 0)
        {
            Message = "اختار عهدة من القائمة الأول.";
            HasMessage = true;
            return;
        }

        if ((string.IsNullOrWhiteSpace(MoveQty) || !AllamErp.Shared.ArabicInput.TryNumber(MoveQty, out var quantity)) || quantity <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var lines = new List<(int LineId, decimal Qty)>();
        var remaining = quantity;
        foreach (var line in Lines)
        {
            if (remaining <= 0m) break;
            // الكمية المفتوحة رقم من السطر — مش parse لنص معروض.
            var open = line.OpenValue;
            if (open <= 0m) continue;
            var take = Math.Min(open, remaining);
            lines.Add((line.LineId, take));
            remaining -= take;
        }

        if (lines.Count == 0)
        {
            Message = "العهدة دي ملهاش كميات مفتوحة.";
            HasMessage = true;
            return;
        }

        var result = consume
            ? await _inventory.ConsumeCustodyAsync(SelectedCustody.Id, lines)
            : await _inventory.ReturnCustodyAsync(SelectedCustody.Id, lines);

        Message = result.IsSuccess
            ? (consume ? "اتحولت الكمية لاستهلاك واتسجل قيد التكلفة." : "اترجمت الكمية للمخزن.")
            : result.Error.Message;
        HasMessage = true;
        MoveQty = "0";
        await LoadLinesAsync();
        await RefreshAsync();
    }

    partial void OnExpectedDaysChanged(string value)
    {
        UiState.Set("custody.expectedDays", value);
        AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), "WorkshopCustodyView");
    }

    [RelayCommand]
    private void Export()
    {
        var columns = new List<ExportColumn>
        {
            new("رقم العهدة", 1.4f),
            new("الورشة / العامل", 2f),
            new("التاريخ", 1f),
            new("الكمية", 1f, true),
            new("المفتوح", 1f, true),
            new("القيمة", 1.1f, true),
            new("الحالة", 0.9f),
            new("المدة", 1.1f)
        };

        var rows = Custodies.Select(row => (IReadOnlyList<string>)new[]
        {
            row.Number, row.Custodian, row.Date, row.Qty, row.OpenQty, row.Value, row.Status, row.OverdueLabel
        }).ToList();

        var result = AllamErp.Wpf.Services.ScreenExporter.ExportAll("عهدة الورشة", columns, rows, new[]
        {
            $"عهد مفتوحة: {OpenCustodies} · قيمتها: {OpenValue} ج.م",
            $"عهد متأخرة: {OverdueCount} (مدة الرجوع المتوقعة {ExpectedReturnDays.ToString("N0", CultureInfo.InvariantCulture)} يوم)"
        });

        ExportMessage = (result.All(r => r.Ok) ? "اتحفظت 3 ملفات: Excel و PDF و Word" : result.First(r => !r.Ok).Message);
        HasExportMessage = true;
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Stock");
}
