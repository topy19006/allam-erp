using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Wpf.Controls.ProdHr;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Domain.Calculators;

namespace AllamErp.Wpf.ViewModels;

public sealed record LateOrderRow(string OrderNumber, string Customer, string Due, string DaysLate,
    string Remaining, string Stage, int Days);

public sealed record WeekPlanRow(string OrderNumber, string Customer, string Due, string Remaining,
    string PerDay);

/// <summary>
/// جدول التشغيل: شريط زمني بالأيام لكل أمر ومرحلة، وفلاتر القسم والمرحلة والفترة،
/// وإجمالي الأوامر فوق، وبعدها متأخر وخطة الأسبوع.
/// </summary>
public sealed partial class ProductionScheduleViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private bool _loading;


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

    public ProductionScheduleViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<LateOrderRow> LateOrders { get; } = new();
    public ObservableCollection<WeekPlanRow> WeekPlan { get; } = new();
    public ObservableCollection<GanttRowItem> Timeline { get; } = new();
    public ObservableCollection<GanttDayItem> TimelineDays { get; } = new();

    public ObservableCollection<string> Departments { get; } = new() { "كل الأقسام", "خياطة", "طباعة" };
    public ObservableCollection<string> StageOptions { get; } = new() { "كل المراحل" };
    public ObservableCollection<string> Periods { get; } = new() { "الكل", "متأخر", "الأسبوع", "الشهر" };

    [ObservableProperty] private string selectedDepartment = "كل الأقسام";
    [ObservableProperty] private string selectedStage = "كل المراحل";
    [ObservableProperty] private string selectedPeriod = "الكل";
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool isEmptySearch;

    [ObservableProperty] private string lateCountLabel = "0";
    [ObservableProperty] private string latePiecesLabel = "0";
    [ObservableProperty] private string weekCountLabel = "0";
    [ObservableProperty] private string weekPiecesLabel = "0";
    [ObservableProperty] private string totalOrdersLabel = "0";
    [ObservableProperty] private string todayLabel = string.Empty;
    [ObservableProperty] private string rangeLabel = string.Empty;
    [ObservableProperty] private bool isTimelineTab = true;
    [ObservableProperty] private bool isLateTab;
    [ObservableProperty] private bool isWeekTab;

    private List<Domain.Entities.ProductionOrder> _orders = new();
    private List<Domain.Entities.OrderStageProgress> _progress = new();
    private Dictionary<int, string> _stageNames = new();
    private Dictionary<int, string> _customers = new();
    private List<Domain.Entities.ProductionStage> _stages = new();

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var today = _clock.Today;
        TodayLabel = today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

        _orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && !AllamErp.Domain.Calculators.ProductionLate.ClosedStatuses.Contains(o.Status))
            .ToListAsync();
        _customers = await _db.Customers.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name);
        _stages = await _db.ProductionStages.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();
        _stageNames = _stages.ToDictionary(s => s.Id, s => s.Name);
        _progress = await _db.OrderStageProgress.AsNoTracking().ToListAsync();

        if (StageOptions.Count == 1)
        {
            foreach (var stage in _stages) StageOptions.Add(stage.Name);
        }

        Build();
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    partial void OnSelectedDepartmentChanged(string value)
    {
        if (!_loading) Build();
    }

    partial void OnSelectedStageChanged(string value)
    {
        if (!_loading) Build();
    }

    partial void OnSelectedPeriodChanged(string value)
    {
        if (!_loading) Build();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!_loading) Build();
    }

    private void Build()
    {
        _loading = true;
        try
        {
            var today = _clock.Today;
            var orders = _orders.Where(o => SelectedDepartment switch
            {
                "خياطة" => (o.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing,
                "طباعة" => AllamErp.Domain.Entities.Departments.KeyFor(o.Department) == AllamErp.Domain.Entities.Departments.Silk,
                _ => true
            }).ToList();

            var stageId = SelectedStage == "كل المراحل"
                ? 0
                : _stages.FirstOrDefault(s => s.Name == SelectedStage)?.Id ?? 0;

            // البحث برقم الأمر أو اسم العميل: البورد كله (الشريط والمتأخر وخطة الأسبوع والأرقام) بيعرض المطابق بس.
            var term = (SearchText ?? string.Empty).Trim();
            if (term.Length > 0)
            {
                orders = orders.Where(o => o.OrderNumber.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (_customers.TryGetValue(o.CustomerId, out var customerName)
                        && customerName.Contains(term, StringComparison.OrdinalIgnoreCase))).ToList();
            }
            IsEmptySearch = term.Length > 0 && orders.Count == 0;

            // ---- الشريط الزمني ----
            // «الكل» بياخد مدى البيانات نفسها (مع يومين حولينها)، مش نافذة ثابتة حوالين
            // النهارده: النافذة الثابتة كانت بتسيب تلت الكانفس فاضي والأشرطة متكدسة في طرف.
            var dataDates = orders.SelectMany(o => new[] { o.OrderDate, o.DueDate }).ToList();
            var windowStart = SelectedPeriod switch
            {
                "الأسبوع" => today,
                "الشهر" => today.AddDays(-7),
                _ => dataDates.Count > 0 ? dataDates.Min().AddDays(-2) : today.AddDays(-10)
            };
            var windowEnd = SelectedPeriod switch
            {
                "الأسبوع" => today.AddDays(7),
                "الشهر" => today.AddDays(30),
                _ => dataDates.Count > 0 ? dataDates.Max().AddDays(2) : today.AddDays(24)
            };
            if (SelectedPeriod is not ("الأسبوع" or "الشهر"))
            {
                // النهارده لازم يفضل جوه المحور عشان خط النهارده، والمدى ما يقلش عن أسبوعين ولا يزيد عن ٦٠ يوم.
                if (today < windowStart) windowStart = today.AddDays(-2);
                if (today > windowEnd) windowEnd = today.AddDays(2);
                if (windowEnd.DayNumber - windowStart.DayNumber < 14) windowEnd = windowStart.AddDays(14);
                if (windowEnd.DayNumber - windowStart.DayNumber > 60) windowEnd = windowStart.AddDays(60);
            }

            TimelineDays.Clear();
            for (var day = windowStart; day <= windowEnd; day = day.AddDays(1))
            {
                TimelineDays.Add(new GanttDayItem(day.ToString("dd", CultureInfo.InvariantCulture),
                    day == today, day.DayOfWeek is DayOfWeek.Friday));
            }

            RangeLabel = $"{windowStart.ToString("dd/MM", CultureInfo.InvariantCulture)} — {windowEnd.ToString("dd/MM", CultureInfo.InvariantCulture)}";

            Timeline.Clear();
            foreach (var order in orders.OrderBy(o => o.DueDate))
            {
                var rows = _progress.Where(p => p.ProductionOrderId == order.Id).ToList();
                if (rows.Count == 0)
                {
                    if (stageId != 0) continue;
                    AddGanttRow(order, "الأمر كله", order.OrderDate, order.DueDate, order.Status, windowStart, windowEnd, today);
                    continue;
                }

                foreach (var row in rows.OrderBy(p => p.StageId))
                {
                    if (stageId != 0 && row.StageId != stageId) continue;
                    var start = row.StartDate ?? order.OrderDate;
                    var end = row.EndDate ?? (row.Status is "done" ? start : order.DueDate);
                    var status = row.Status is "done" ? "done" : row.Status is "in_progress" or "inprogress" ? "active" : "planned";
                    if (status != "done" && end < today) status = "late";
                    AddGanttRow(order, _stageNames.TryGetValue(row.StageId, out var name) ? name : "مرحلة",
                        start, end, status, windowStart, windowEnd, today);
                }
            }

            // ---- متأخر ----
            LateOrders.Clear();
            var latePieces = 0;
            // «متأخر» بتعريف واحد (ProductionLate) وآخر مرحلة نشطة — مش Max على كل المراحل.
            var activeStages = _stages.Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToList();
            var lastStageId = activeStages.Count > 0 ? activeStages[^1].Id : 0;
            foreach (var order in orders.Where(o => ProductionLate.IsLate(o.DueDate, o.Qty,
                         _progress.Where(p => p.ProductionOrderId == o.Id && p.StageId == lastStageId)
                             .Select(p => p.QtyCompleted).DefaultIfEmpty(0).Max(),
                         o.Status, today)).OrderBy(o => o.DueDate))
            {
                var daysLate = today.DayNumber - order.DueDate.DayNumber;
                var completed = _progress.Where(p => p.ProductionOrderId == order.Id && p.StageId == lastStageId)
                    .Select(p => p.QtyCompleted).DefaultIfEmpty(0).Max();
                var remaining = Math.Max(0, order.Qty - completed);
                latePieces += remaining;
                LateOrders.Add(new LateOrderRow(order.OrderNumber,
                    _customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                    order.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    daysLate.ToString("N0", CultureInfo.InvariantCulture) + " يوم",
                    remaining.ToString("N0", CultureInfo.InvariantCulture),
                    StageName(_stages, _progress, order.Id), daysLate));
            }

            // ---- خطة الأسبوع ----
            WeekPlan.Clear();
            var weekPieces = 0;
            var weekEnd = today.AddDays(7);
            foreach (var order in orders.Where(o => o.DueDate >= today && o.DueDate <= weekEnd).OrderBy(o => o.DueDate))
            {
                var completed = _progress.Where(p => p.ProductionOrderId == order.Id && p.StageId == lastStageId)
                    .Select(p => p.QtyCompleted).DefaultIfEmpty(0).Max();
                var remaining = Math.Max(0, order.Qty - completed);
                weekPieces += remaining;
                var daysLeft = Math.Max(1, order.DueDate.DayNumber - today.DayNumber);
                WeekPlan.Add(new WeekPlanRow(order.OrderNumber,
                    _customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                    order.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    remaining.ToString("N0", CultureInfo.InvariantCulture),
                    Math.Ceiling(remaining / (decimal)daysLeft).ToString("N0", CultureInfo.InvariantCulture)));
            }

            TotalOrdersLabel = orders.Count.ToString("N0", CultureInfo.InvariantCulture);
            LateCountLabel = LateOrders.Count.ToString("N0", CultureInfo.InvariantCulture);
            LatePiecesLabel = latePieces.ToString("N0", CultureInfo.InvariantCulture);
            WeekCountLabel = WeekPlan.Count.ToString("N0", CultureInfo.InvariantCulture);
            WeekPiecesLabel = weekPieces.ToString("N0", CultureInfo.InvariantCulture);
        }
        finally
        {
            _loading = false;
        }
    }

    private void AddGanttRow(Domain.Entities.ProductionOrder order, string stage, DateOnly start, DateOnly end,
        string status, DateOnly windowStart, DateOnly windowEnd, DateOnly today)
    {
        if (end < windowStart || start > windowEnd) return;
        var from = Math.Max(start.DayNumber, windowStart.DayNumber) - windowStart.DayNumber;
        var to = Math.Min(end.DayNumber, windowEnd.DayNumber) - windowStart.DayNumber;
        var span = Math.Max(1, to - from + 1);
        var daysLate = status == "late" ? today.DayNumber - end.DayNumber : 0;
        Timeline.Add(new GanttRowItem(order.OrderNumber, stage, from, span, status, Math.Max(0, daysLate)));
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private void SelectTab(string? key)
    {
        IsTimelineTab = key is "timeline" or null;
        IsLateTab = key == "late";
        IsWeekTab = key == "week";
    }

    private static string StageName(IReadOnlyList<Domain.Entities.ProductionStage> stages,
        IReadOnlyList<Domain.Entities.OrderStageProgress> progress, int orderId)
    {
        var rows = progress.Where(p => p.ProductionOrderId == orderId).ToList();
        var current = rows.FirstOrDefault(p => p.Status is "in_progress" or "inprogress")
                      ?? rows.FirstOrDefault(p => p.QtyCompleted > 0);
        if (current is null) return stages.FirstOrDefault()?.Name ?? "—";
        return stages.FirstOrDefault(s => s.Id == current.StageId)?.Name ?? "—";
    }
}
