using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Reporting;
using QuestPDF.Fluent;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record DeliveryOrderOption(int Id, string Label) { public override string ToString() => Label; }

public sealed record DeliveryRow(string Number, string Date, string Qty, string ReceivedBy);

/// <summary>
/// إذن تسليم للعميل: يخصم من كمية الأمر، فيه المستلم والتاريخ والتوقيع، ويتطبع.
/// </summary>
public sealed partial class ProductionDeliveryViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly IAppDbContext _db;
    private readonly IDocumentSequenceService _numbers;
    private readonly IClock _clock;
    private bool _loading;

    public ProductionDeliveryViewModel(IAppDbContext db, IDocumentSequenceService numbers, IClock clock)
    {
        _db = db;
        _numbers = numbers;
        _clock = clock;
    }

    public ObservableCollection<DeliveryOrderOption> Orders { get; } = new();
    public ObservableCollection<DeliveryRow> Rows { get; } = new();

    private readonly List<DeliveryRow> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في أذون التسليم (رقم الإذن أو المستلم) — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(Rows, _allRows, SearchText);

    [ObservableProperty] private DeliveryOrderOption? selectedOrder;
    [ObservableProperty] private string qtyText = "0";
    [ObservableProperty] private string receivedBy = string.Empty;
    [ObservableProperty] private string dateText = string.Empty;
    [ObservableProperty] private string noteText = string.Empty;
    [ObservableProperty] private string orderQtyLabel = "0";
    [ObservableProperty] private string deliveredLabel = "0";
    [ObservableProperty] private string remainingLabel = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    /// <summary>أوامر جاهزة للتسليم: كل مراحلها خلصت ولسه فيه متبقي.</summary>
    [ObservableProperty] private string readyCountLabel = "0";
    [ObservableProperty] private string readyPiecesLabel = "0";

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
            Orders.Clear();
            foreach (var order in await _db.ProductionOrders.AsNoTracking()
                         .Where(o => !o.IsDeleted && (o.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing && o.Status != "cancelled")
                         .OrderByDescending(o => o.Id).Take(60).ToListAsync())
            {
                Orders.Add(new DeliveryOrderOption(order.Id, $"{order.OrderNumber} — {order.ProductName}"));
            }

            DateText = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
            SelectedOrder ??= Orders.FirstOrDefault();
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

    /// <summary>الأوامر الجاهزة = كل مراحلها مقفولة ولسه فيه كمية مااتسلّمتش.</summary>
    private async Task<List<(Domain.Entities.ProductionOrder Order, int Remaining)>> ReadyOrdersAsync()
    {
        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && (o.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing && !AllamErp.Domain.Calculators.ProductionLate.ClosedStatuses.Contains(o.Status))
            .ToListAsync();
        var progress = await _db.OrderStageProgress.AsNoTracking().ToListAsync();
        var deliveries = await _db.DeliveryNotes.AsNoTracking()
            .GroupBy(d => d.ProductionOrderId)
            .Select(g => new { OrderId = g.Key, Qty = g.Sum(d => d.Qty) })
            .ToDictionaryAsync(x => x.OrderId, x => x.Qty);

        var ready = new List<(Domain.Entities.ProductionOrder, int)>();
        foreach (var order in orders)
        {
            var rows = progress.Where(p => p.ProductionOrderId == order.Id).ToList();
            if (rows.Count == 0 || rows.Any(p => p.Status is not ("done" or "closed"))) continue;
            var delivered = deliveries.TryGetValue(order.Id, out var qty) ? qty : 0;
            var remaining = Math.Max(0, order.Qty - delivered);
            if (remaining > 0) ready.Add((order, remaining));
        }

        return ready;
    }

    private async Task RefreshReadyAsync()
    {
        var ready = await ReadyOrdersAsync();
        ReadyCountLabel = ready.Count.ToString("N0", CultureInfo.InvariantCulture);
        ReadyPiecesLabel = ready.Sum(r => r.Remaining).ToString("N0", CultureInfo.InvariantCulture);
    }

    /// <summary>تسليم جماعي: بياخد الأوامر الجاهزة كلها ويعرض ملخص قبل التأكيد.</summary>
    [RelayCommand]
    private async Task BulkDeliverAsync()
    {
        HasMessage = false;
        var ready = await ReadyOrdersAsync();
        if (ready.Count == 0)
        {
            Message = "مفيش أوامر جاهزة للتسليم — الأمر بيتسلّم لما كل مراحله تقفل.";
            HasMessage = true;
            return;
        }

        var pieces = ready.Sum(r => r.Remaining);
        var summary = $"{ready.Count.ToString("N0", CultureInfo.InvariantCulture)} أمر · " +
                      $"{pieces.ToString("N0", CultureInfo.InvariantCulture)} قطعة";
        var confirmed = await Views.ConfirmDialog.AskAsync(null, "تسليم جماعي",
            $"{summary} — هيتسجل إذن تسليم لكل أمر بالكمية المتبقية كلها.", "سلّم الكل");
        if (!confirmed) return;

        var date = _clock.Today;
        var count = 0;

        // أوامر الإنتاج كلها باستعلام واحد بدل استعلام لكل أمر في التسليم الجماعي.
        var deliveryOrderIds = ready.Select(r => r.Order.Id).Distinct().ToList();
        var trackedOrders = (await _db.ProductionOrders.Where(o => deliveryOrderIds.Contains(o.Id)).ToListAsync())
            .ToDictionary(o => o.Id);

        foreach (var (order, remaining) in ready)
        {
            var number = await _numbers.NextAsync(DocumentNumber.DeliveryNote, date.Year);
            _db.DeliveryNotes.Add(new DeliveryNote
            {
                DeliveryNumber = number,
                ProductionOrderId = order.Id,
                DeliveryDate = date,
                Qty = remaining,
                Notes = string.IsNullOrWhiteSpace(ReceivedBy) ? null : ReceivedBy.Trim(),
                CreatedAt = _clock.UtcNow
            });

            trackedOrders.TryGetValue(order.Id, out var tracked);
            if (tracked is not null)
            {
                tracked.Status = "delivered";
                tracked.DeliveryDate = date;
            }

            count++;
        }

        await _db.SaveChangesAsync();
        Message = $"اتسجل {count} إذن تسليم لـ {pieces.ToString("N0", CultureInfo.InvariantCulture)} قطعة.";
        HasMessage = true;
        await RefreshAsync();
    }

    partial void OnSelectedOrderChanged(DeliveryOrderOption? value)
    {
        if (!_loading && value is not null) AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), nameof(ProductionDeliveryViewModel));
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        _allRows.Clear();
        Rows.Clear();
        if (SelectedOrder is null) return;

        var order = await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == SelectedOrder.Id);
        if (order is null) return;

        var deliveries = await _db.DeliveryNotes.AsNoTracking()
            .Where(d => d.ProductionOrderId == order.Id).OrderBy(d => d.DeliveryDate).ToListAsync();

        var delivered = 0;
        foreach (var delivery in deliveries)
        {
            delivered += delivery.Qty;
            _allRows.Add(new DeliveryRow(delivery.DeliveryNumber,
                delivery.DeliveryDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                delivery.Qty.ToString("N0", CultureInfo.InvariantCulture),
                delivery.Notes ?? "—"));
        }
        ApplyRowFilter();

        await RefreshReadyAsync();

        OrderQtyLabel = order.Qty.ToString("N0", CultureInfo.InvariantCulture);
        DeliveredLabel = delivered.ToString("N0", CultureInfo.InvariantCulture);
        RemainingLabel = Math.Max(0, order.Qty - delivered).ToString("N0", CultureInfo.InvariantCulture);

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null)
        {
            Message = "اختر الأمر.";
            HasMessage = true;
            return;
        }

        if ((string.IsNullOrWhiteSpace(QtyText) || !AllamErp.Shared.ArabicInput.TryInt(QtyText, out var qty)) || qty <= 0)
        {
            Message = "الكمية لازم تكون رقم أكبر من صفر.";
            HasMessage = true;
            return;
        }

        if (!DateOnly.TryParseExact(DateText.Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
        {
            Message = "التاريخ لازم يكون بالشكل 2026-12-22.";
            HasMessage = true;
            return;
        }

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == SelectedOrder.Id);
        if (order is null) return;

        var delivered = await _db.DeliveryNotes.Where(d => d.ProductionOrderId == order.Id)
            .SumAsync(d => (int?)d.Qty) ?? 0;
        var remaining = Math.Max(0, order.Qty - delivered);
        if (qty > remaining)
        {
            Message = $"المتبقي من الأمر {remaining} قطعة بس.";
            HasMessage = true;
            return;
        }

        var number = await _numbers.NextAsync(DocumentNumber.DeliveryNote, date.Year);
        _db.DeliveryNotes.Add(new DeliveryNote
        {
            DeliveryNumber = number,
            ProductionOrderId = order.Id,
            DeliveryDate = date,
            Qty = qty,
            Notes = string.IsNullOrWhiteSpace(ReceivedBy) ? null : ReceivedBy.Trim(),
            CreatedAt = _clock.UtcNow
        });

        if (delivered + qty >= order.Qty)
        {
            order.Status = "delivered";
            order.DeliveryDate = date;
        }

        await _db.SaveChangesAsync();
        Message = $"اتسجل إذن تسليم {number} بعدد {qty} قطعة.";
        HasMessage = true;
        QtyText = "0";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null)
        {
            Message = "اختر الأمر الأول.";
            HasMessage = true;
            return;
        }

        var order = await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == SelectedOrder.Id);
        if (order is null) return;

        var deliveries = await _db.DeliveryNotes.AsNoTracking()
            .Where(d => d.ProductionOrderId == order.Id).OrderBy(d => d.DeliveryDate).ToListAsync();
        if (deliveries.Count == 0)
        {
            Message = "مفيش تسليمات للأمر ده.";
            HasMessage = true;
            return;
        }

        var last = deliveries[^1];
        var customer = await _db.Customers.AsNoTracking().Where(c => c.Id == order.CustomerId)
                           .Select(c => c.Name).FirstOrDefaultAsync() ?? "—";

        var model = new DeliveryNotePrintModel(CompanyHeader.Default, last.DeliveryNumber, last.DeliveryDate,
            order.OrderNumber, customer, last.Notes,
            new[] { new DeliveryNotePrintLine(order.ProductName ?? "—", last.Qty, last.Notes) },
            order.Qty, deliveries.Sum(d => d.Qty));

        var path = AskPath($"إذن-تسليم-{last.DeliveryNumber}.pdf");
        if (path is null) return;

        ProductionPrints.DeliveryNote(model).GeneratePdf(path);
        Message = $"اتطبع الإذن: {path}";
        HasMessage = true;
    }

    private static string? AskPath(string suggested)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = suggested,
            Filter = "PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf"
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
