using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed record StockRowItem(string Sku, string Name, string Warehouse, string Unit, string Qty,
    string AvgCost, string Value, string MinQty, string Status, string Level, string LevelHint);

/// <summary>سطر حركة في شاشة حركات المخزون.</summary>
public sealed record StockMovementRow(string At, string Type, string Sku, string Name, string Warehouse,
    string InQty, string OutQty, string Value, string Reference, bool IsIn)
{
    public string AutomationName => $"{Type} في {At} — {(IsIn ? "وارد " + InQty : "صادر " + OutQty)}";
}

public sealed record StockOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// حركات المخزون والجرد: أرصدة الأصناف بالمتوسط المرجح، وحدود الدنيا، وصرف خامات لأمر إنتاج،
/// وحركات الفترة (وارد/صادر/صافي) بفلتر فترة بيفضل محفوظ معاك وانت بتتنقل بين الشاشات.
/// الأرقام من `InventoryQueryService` و`InventoryService` — مفيش حساب في الواجهة.
/// </summary>
public sealed partial class StockViewModel : ObservableObject
{
    private const string FromKey = "stock.movements.from";
    private const string ToKey = "stock.movements.to";

    private readonly InventoryQueryService _inventory;
    private readonly InventoryService _movements;
    private readonly IAppDbContext _db;

    public StockViewModel(InventoryQueryService inventory, InventoryService movements, IAppDbContext db)
    {
        _inventory = inventory;
        _movements = movements;
        _db = db;

        var today = DateOnly.FromDateTime(DateTime.Today);
        movementFrom = UiState.Get(FromKey, Iso(today.AddDays(-29)));
        movementTo = UiState.Get(ToKey, Iso(today));
    }

    public ObservableCollection<StockRowItem> Rows { get; } = new();
    public ObservableCollection<StockMovementRow> Movements { get; } = new();
    public ObservableCollection<StockOption> Warehouses { get; } = new();
    public ObservableCollection<StockOption> Items { get; } = new();
    public ObservableCollection<StockOption> Orders { get; } = new();

    [ObservableProperty] private string search = UiState.Get("stock.search");
    [ObservableProperty] private string itemCountLabel = "0";
    [ObservableProperty] private string totalValue = "0.00";

    /// <summary>سطر صغير تحت «قيمة المخزون»: قيمة المخزن المختار بس. فاضي لما مفيش فلتر مخزن.</summary>
    [ObservableProperty] private string selectedWarehouseValueHint = string.Empty;
    [ObservableProperty] private string belowMinimumLabel = "0";
    [ObservableProperty] private string lastUpdateLabel = "—";
    [ObservableProperty] private StockOption? selectedWarehouse;
    [ObservableProperty] private StockOption? selectedItem;
    [ObservableProperty] private StockOption? selectedOrder;
    [ObservableProperty] private string issueQty = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    // حركات الفترة
    [ObservableProperty] private string movementFrom;
    [ObservableProperty] private string movementTo;
    [ObservableProperty] private string totalIn = "0";
    [ObservableProperty] private string totalOut = "0";
    [ObservableProperty] private string netMovement = "0";
    [ObservableProperty] private string totalsHint = "0 حركة في الفترة";
    [ObservableProperty] private string periodLabel = string.Empty;
    [ObservableProperty] private string? exportMessage;
    [ObservableProperty] private bool hasExportMessage;

    public bool HasSearch => !string.IsNullOrWhiteSpace(Search);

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
        BeginLoadVisual();
        var completed = false;
        try
        {
        Warehouses.Clear();
        foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
                     .OrderBy(w => w.Id).ToListAsync())
        {
            Warehouses.Add(new StockOption(warehouse.Id, warehouse.NameAr));
        }
        SelectedWarehouse ??= Warehouses.FirstOrDefault();

        Orders.Clear();
        foreach (var order in await _db.ProductionOrders.AsNoTracking()
                     .Where(o => !AllamErp.Domain.Calculators.ProductionLate.ClosedStatuses.Contains(o.Status))
                     .OrderByDescending(o => o.Id).Take(50).ToListAsync())
        {
            Orders.Add(new StockOption(order.Id, order.OrderNumber));
        }
        SelectedOrder ??= Orders.FirstOrDefault();

        await RefreshAsync();
            completed = true;
        }
        finally
        {
            EndLoadVisual(completed);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        BeginLoadVisual();
        var completed = false;
        try
        {
        var page = await _inventory.LoadAsync(new InventoryFilter(
            string.IsNullOrWhiteSpace(Search) ? null : Search.Trim(),
            SelectedWarehouse?.Id, null, 1, 200));

        Rows.Clear();
        foreach (var row in page.Rows)
        {
            var level = row.Qty <= 0m || (row.MinQty > 0m && row.Qty < row.MinQty)
                ? "below"
                : row.MinQty > 0m && row.Qty < row.MinQty * 1.2m
                    ? "near"
                    : "ok";

            Rows.Add(new StockRowItem(row.Sku, row.Name, row.Warehouse, row.Unit, QtyFormat.Value(row.Qty),
                Money(row.AvgCost), Money(row.Value), QtyFormat.Value(row.MinQty), row.Status, level,
                $"الرصيد {QtyFormat.Value(row.Qty)} — الحد الأدنى {QtyFormat.Value(row.MinQty)}"));
        }

        // «قيمة المخزون» لازم تبقى إجمالي كل المخازن — نفس رقم Warehouses وStockReports وOwnerDashboard.
        // الفلتر بيأثر على الجدول، وقيمة المخزن المختار بتظهر في سطر صغير تحت الرقم.
        var totals = SelectedWarehouse is null
            ? page.Summary
            : (await _inventory.LoadAsync(new InventoryFilter(null, null, null, 1, 1))).Summary;

        ItemCountLabel = page.Summary.ItemCount.ToString("N0", CultureInfo.InvariantCulture);
        TotalValue = Money(totals.TotalValue);
        SelectedWarehouseValueHint = SelectedWarehouse is null
            ? string.Empty
            : $"المخزن المختار: {Money(page.Summary.TotalValue)}";
        BelowMinimumLabel = page.Summary.BelowMinimum.ToString("N0", CultureInfo.InvariantCulture);
        LastUpdateLabel = page.Summary.LastUpdate is { } date
            ? date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture)
            : "—";

        Items.Clear();
        foreach (var row in page.Rows.Take(200))
        {
            Items.Add(new StockOption(row.ItemId, row.Sku + " — " + row.Name));
        }
        SelectedItem ??= Items.FirstOrDefault();

        await LoadMovementsAsync();
            completed = true;
        }
        finally
        {
            EndLoadVisual(completed);
        }
    }

    // ---------------- حركات الفترة ----------------

    partial void OnMovementFromChanged(string value)
    {
        UiState.Set(FromKey, value);
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadMovementsAsync);
    }

    partial void OnMovementToChanged(string value)
    {
        UiState.Set(ToKey, value);
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadMovementsAsync);
    }

    private async Task LoadMovementsAsync()
    {
        // الشاشة بتعرض يوم/شهر/سنة، فالفلاتر لازم تتقرا بنفس الصيغة (AppDate بيقبل dd/MM/yyyy وISO).
        var from = AppDate.TryParse(MovementFrom, out DateOnly parsedFrom)
            ? parsedFrom
            : DateOnly.FromDateTime(DateTime.Today).AddDays(-29);
        var to = AppDate.TryParse(MovementTo, out DateOnly parsedTo)
            ? parsedTo
            : DateOnly.FromDateTime(DateTime.Today);

        if (to < from) (from, to) = (to, from);

        var page = await _inventory.MovementsAsync(new MovementFilter(SelectedWarehouse?.Id, from, to,
            string.IsNullOrWhiteSpace(Search) ? null : Search.Trim()));

        Movements.Clear();
        foreach (var row in page.Rows)
        {
            Movements.Add(new StockMovementRow(
                row.At.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), row.TypeLabel, row.Sku, row.Name,
                row.Warehouse,
                row.InQty > 0m ? QtyFormat.Value(row.InQty) : "—",
                row.OutQty > 0m ? QtyFormat.Value(row.OutQty) : "—",
                Money(row.Value), row.Reference, row.IsIn));
        }

        TotalIn = QtyFormat.Value(page.Totals.InQty);
        TotalOut = QtyFormat.Value(page.Totals.OutQty);
        NetMovement = QtyFormat.Value(page.Totals.NetQty);
        // «من … إلى …» بدل الشرطة: في RTL الشرطة بين تاريخين بتقرا مقلوبة (31/12 — 02/12).
        PeriodLabel = $"من {from:dd/MM/yyyy} إلى {to:dd/MM/yyyy}";
        TotalsHint = $"{QtyFormat.Value(page.Totals.Count)} حركة · " +
                     $"وارد {Money(page.Totals.InValue)} ج.م · صادر {Money(page.Totals.OutValue)} ج.م";
    }

    [RelayCommand]
    private Task TodayAsync() => SetPeriod(DateOnly.FromDateTime(DateTime.Today), DateOnly.FromDateTime(DateTime.Today));

    [RelayCommand]
    private Task ThisWeekAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var start = today.AddDays(-(((int)today.DayOfWeek + 6) % 7)); // السبت أول الأسبوع
        return SetPeriod(start, today);
    }

    [RelayCommand]
    private Task ThisMonthAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return SetPeriod(new DateOnly(today.Year, today.Month, 1), today);
    }

    [RelayCommand]
    private Task LastMonthAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var first = new DateOnly(today.Year, today.Month, 1);
        return SetPeriod(first.AddMonths(-1), first.AddDays(-1));
    }

    private Task SetPeriod(DateOnly from, DateOnly to)
    {
        movementFrom = Iso(from);
        movementTo = Iso(to);
        OnPropertyChanged(nameof(MovementFrom));
        OnPropertyChanged(nameof(MovementTo));
        UiState.Set(FromKey, MovementFrom);
        UiState.Set(ToKey, MovementTo);
        return LoadMovementsAsync();
    }

    [RelayCommand]
    private async Task ClearSearchAsync()
    {
        Search = string.Empty;
        await RefreshAsync();
    }

    partial void OnSearchChanged(string value)
    {
        UiState.Set("stock.search", value);
        OnPropertyChanged(nameof(HasSearch));
        AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), "StockView");
    }

    [RelayCommand]
    private void ExportMovements()
    {
        var columns = new List<ExportColumn>
        {
            new("التاريخ", 1.5f),
            new("نوع الحركة", 1.4f),
            new("الكود", 1f),
            new("الصنف", 2f),
            new("المخزن", 1.3f),
            new("وارد", 1f, true),
            new("صادر", 1f, true),
            new("القيمة", 1.2f, true),
            new("المستند", 1.4f)
        };

        var rows = Movements.Select(m => (IReadOnlyList<string>)new[]
        {
            m.At, m.Type, m.Sku, m.Name, m.Warehouse, m.InQty, m.OutQty, m.Value, m.Reference
        }).ToList();

        var result = AllamErp.Wpf.Services.ScreenExporter.ExportAll("حركات المخزون", columns, rows, new[]
        {
            $"الفترة: {PeriodLabel}",
            $"الوارد: {TotalIn} · الصادر: {TotalOut} · الصافي: {NetMovement}",
            TotalsHint
        });

        ExportMessage = (result.All(r => r.Ok) ? "اتحفظت 3 ملفات: Excel و PDF و Word" : result.First(r => !r.Ok).Message);
        HasExportMessage = true;
    }

    [RelayCommand]
    private async Task IssueAsync()
    {
        HasMessage = false;
        if (SelectedWarehouse is null || SelectedItem is null || SelectedOrder is null)
        {
            Message = "اختر المخزن والصنف وأمر الإنتاج.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(IssueQty, out var qty) || qty <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var result = await _movements.IssueAsync(SelectedWarehouse.Id, DateOnly.FromDateTime(DateTime.Today),
            new[] { (SelectedItem.Id, qty) }, SelectedOrder.Id);

        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "تعذّر صرف الخامات.";
            HasMessage = true;
            return;
        }

        Message = $"اتصرف {QtyFormat.Value(qty)} من {SelectedItem.Label} لأمر {SelectedOrder.Label}.";
        HasMessage = true;
        IssueQty = "0";
        await RefreshAsync();
    }

    [RelayCommand]
    private void OpenCount() => AllamErp.Wpf.Navigation.ShellNavigation.Show("StockCount");

    [RelayCommand]
    private void OpenTransfer() => AllamErp.Wpf.Navigation.ShellNavigation.Show("StockTransfer");

    [RelayCommand]
    private void OpenCustody() => AllamErp.Wpf.Navigation.ShellNavigation.Show("WorkshopCustody");

    [RelayCommand]
    private void OpenReports() => AllamErp.Wpf.Navigation.ShellNavigation.Show("StockReports");

    private static string Iso(DateOnly date) => date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

    private static string Num(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
