using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed record ReopenOrderOption(int Id, string Label) { public override string ToString() => Label; }

public sealed record ReopenStageOption(int StageId, string Label) { public override string ToString() => Label; }

public sealed record ReopenHistoryRow(string When, string Order, string Stage, string Reason, string By);

/// <summary>
/// إعادة تشغيل ومرتجع: إعادة فتح مرحلة أو أمر بموافقة وسبب (القطعة الراجعة من العميل بتتسجل بنفس المسار).
/// الأجور مش بتتحسب مرتين لأن إعادة الفتح مش بتضيف سطر إنتاج جديد.
/// </summary>
public sealed partial class ProductionReopenViewModel : ObservableObject
{
    private const string ReopenAction = "reopen";

    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;
    private bool _loading;

    public ProductionReopenViewModel(IAppDbContext db, IAuditWriter audit, IClock clock)
    {
        _db = db;
        _audit = audit;
        _clock = clock;
    }

    public ObservableCollection<ReopenOrderOption> Orders { get; } = new();
    public ObservableCollection<ReopenStageOption> Stages { get; } = new();
    public ObservableCollection<ReopenHistoryRow> History { get; } = new();

    private readonly List<ReopenHistoryRow> _allHistory = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyHistoryFilter();

    /// <summary>بحث محلي في سجل إعادة الفتح (الأمر أو المرحلة أو السبب) — من غير إعادة تحميل.</summary>
    private void ApplyHistoryFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(History, _allHistory, SearchText);

    [ObservableProperty] private ReopenOrderOption? selectedOrder;
    [ObservableProperty] private ReopenStageOption? selectedStage;
    [ObservableProperty] private string reasonText = string.Empty;
    [ObservableProperty] private bool approved;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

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
                         .Where(o => !o.IsDeleted && (o.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing)
                         .OrderByDescending(o => o.Id).Take(60).ToListAsync())
            {
                Orders.Add(new ReopenOrderOption(order.Id, $"{order.OrderNumber} — {order.ProductName}"));
            }

            SelectedOrder ??= Orders.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await LoadStagesAsync();
        await LoadHistoryAsync();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    partial void OnSelectedOrderChanged(ReopenOrderOption? value)
    {
        if (!_loading && value is not null) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadStagesAsync);
    }

    private async Task LoadStagesAsync()
    {
        Stages.Clear();
        if (SelectedOrder is null) return;

        var progress = await _db.OrderStageProgress.AsNoTracking()
            .Where(p => p.ProductionOrderId == SelectedOrder.Id).ToListAsync();
        var stages = await _db.ProductionStages.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();
        foreach (var stage in stages)
        {
            var row = progress.FirstOrDefault(p => p.StageId == stage.Id);
            if (row is null) continue;
            // حالة المرحلة كانت بتطلع بكودها الإنجليزي جوه القائمة («done») — بقت عربي
            var statusAr = row.Status switch
            {
                "done" => "خلصت",
                "in_progress" => "شغّالة",
                "pending" => "مستنية",
                _ => row.Status
            };
            Stages.Add(new ReopenStageOption(stage.Id,
                $"{stage.Name} — مكتمل {row.QtyCompleted} ({statusAr})"));
        }

        SelectedStage ??= Stages.FirstOrDefault();
    }

    private async Task LoadHistoryAsync()
    {
        _allHistory.Clear();
        var logs = await _db.AuditLogs.AsNoTracking()
            .Where(l => l.Action == ReopenAction)
            .OrderByDescending(l => l.Id).Take(40).ToListAsync();
        var orders = await _db.ProductionOrders.AsNoTracking()
            .ToDictionaryAsync(o => o.Id, o => o.OrderNumber);
        var users = await _db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName);

        foreach (var log in logs)
        {
            var parts = (log.EntityId ?? string.Empty).Split(':');
            var orderLabel = int.TryParse(parts.FirstOrDefault(), out var orderId)
                             && orders.TryGetValue(orderId, out var number)
                ? number
                : "—";
            _allHistory.Add(new ReopenHistoryRow(log.At.ToString(AppDate.DisplayFormatWithTime, CultureInfo.InvariantCulture),
                orderLabel, parts.Length > 1 ? parts[1] : "—", log.Reason ?? "—",
                log.UserId is { } userId && users.TryGetValue(userId, out var userName)
                    ? userName
                    : "—"));
        }
        ApplyHistoryFilter();
    }

    [RelayCommand]
    private async Task ReopenAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null || SelectedStage is null)
        {
            Message = "اختر الأمر والمرحلة.";
            HasMessage = true;
            return;
        }

        if (!Approved)
        {
            Message = "إعادة الفتح محتاجة موافقة — علّم على «بموافقة» الأول.";
            HasMessage = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(ReasonText))
        {
            Message = "اكتب سبب إعادة الفتح (مرتجع، عيب، إعادة تشغيل…).";
            HasMessage = true;
            return;
        }

        // إعادة الفتح بتغيّر حالة مقفولة، فبتتأكد قبل ما تنفّذ — بنفس ديالوج التأكيد الموحّد.
        var confirmed = await Views.ConfirmDialog.AskAsync(null, "مرحلة مفتوحة",
            $"{SelectedStage.Label} على الأمر {SelectedOrder.Label} — السبب: {ReasonText.Trim()}", "إعادة الفتح");
        if (!confirmed) return;

        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == SelectedOrder.Id);
        if (order is null) return;

        var progress = await _db.OrderStageProgress
            .FirstOrDefaultAsync(p => p.ProductionOrderId == order.Id && p.StageId == SelectedStage.StageId);
        if (progress is null)
        {
            Message = "المرحلة مش موجودة على الأمر.";
            HasMessage = true;
            return;
        }

        var oldStatus = progress.Status;
        progress.Status = "in_progress";
        progress.EndDate = null;
        if (order.Status == "delivered" || order.Status == "done") order.Status = "in_progress";

        await _db.SaveChangesAsync();
        await _audit.WriteAsync(ReopenAction, "OrderStageProgress",
            $"{order.Id}:{SelectedStage.Label}", oldStatus, "in_progress", ReasonText.Trim());

        Message = $"اتعاد فتح {SelectedStage.Label} على الأمر {order.OrderNumber} بموافقة.";
        HasMessage = true;
        ReasonText = string.Empty;
        Approved = false;
        await LoadStagesAsync();
        await LoadHistoryAsync();
    }
}
