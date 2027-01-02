using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Reporting;
using QuestPDF.Fluent;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record DistributionOrderOption(int Id, string Label) { public override string ToString() => Label; }

public sealed class DistributionRow
{
    public DistributionRow(int stageId, string stage, string worker, string qty, string remaining, int load)
    {
        StageId = stageId;
        Stage = stage;
        Worker = worker;
        Qty = qty;
        Remaining = remaining;
        LoadLabel = load.ToString("N0", CultureInfo.InvariantCulture) + " مرحلة";
    }

    public int StageId { get; }
    public string Stage { get; }
    public string Worker { get; }
    public string Qty { get; }
    public string Remaining { get; }
    public string LoadLabel { get; }
}

/// <summary>كارت عامل بيتسحب على المرحلة — وبيّن عليه حمله الحالي.</summary>
public sealed class WorkerCard
{
    public WorkerCard(int id, string name, int stages, int pieces)
    {
        Id = id;
        Name = name;
        Initials = Controls.ProdHr.AvatarTile.Initials(name);
        LoadLabel = stages == 0 ? "مش موزّع" : $"{stages} مرحلة · {pieces.ToString("N0", CultureInfo.InvariantCulture)} قطعة";
        IsLoaded = stages > 0;
    }

    public int Id { get; }
    public string Name { get; }
    public string Initials { get; }
    public string LoadLabel { get; }
    public bool IsLoaded { get; }
}

/// <summary>
/// توزيع العمل على العمال: المرحلة، العامل، الكمية، والمتبقي — لوحة تتطبع وتتعلق في الورشة.
/// </summary>
public sealed partial class ProductionDistributionViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private bool _loading;

    public ProductionDistributionViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<DistributionOrderOption> Orders { get; } = new();
    public ObservableCollection<DistributionRow> Rows { get; } = new();

    private readonly List<DistributionRow> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في توزيع العمل (المرحلة أو اسم العامل) — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(Rows, _allRows, SearchText);
    public ObservableCollection<WorkerCard> Workers { get; } = new();

    [ObservableProperty] private DistributionOrderOption? selectedOrder;
    [ObservableProperty] private string orderQtyLabel = "0";
    [ObservableProperty] private string remainingLabel = "0";
    [ObservableProperty] private string workersLabel = "0";
    [ObservableProperty] private string dateLabel = string.Empty;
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
                         .Where(o => !o.IsDeleted && (o.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing && !AllamErp.Domain.Calculators.ProductionLate.ClosedStatuses.Contains(o.Status))
                         .OrderBy(o => o.DueDate).Take(60).ToListAsync())
            {
                Orders.Add(new DistributionOrderOption(order.Id, $"{order.OrderNumber} — {order.ProductName}"));
            }

            DateLabel = _clock.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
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

    partial void OnSelectedOrderChanged(DistributionOrderOption? value)
    {
        if (!_loading && value is not null) AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), nameof(ProductionDistributionViewModel));
    }

    /// <summary>إفلات كارت عامل على مرحلة = ربط العامل بالمرحلة بسعرها الافتراضي.</summary>
    public async Task AssignWorkerAsync(int employeeId, int stageId)
    {
        HasMessage = false;
        var exists = await _db.EmployeeStageRates
            .AnyAsync(r => r.EmployeeId == employeeId && r.StageId == stageId);
        if (exists)
        {
            Message = "العامل مربوط بالمرحلة دي بالفعل.";
            HasMessage = true;
            return;
        }

        var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId);
        var stage = await _db.ProductionStages.AsNoTracking().FirstOrDefaultAsync(s => s.Id == stageId);
        if (employee is null || stage is null) return;

        _db.EmployeeStageRates.Add(new Domain.Entities.EmployeeStageRate
        {
            EmployeeId = employeeId,
            StageId = stageId,
            PieceRate = employee.PayType == "piece" ? employee.BaseSalaryOrRate : 0m
        });
        await _db.SaveChangesAsync();

        Message = $"اتربط {employee.FullName} بمرحلة {stage.Name}.";
        HasMessage = true;
        await RefreshAsync();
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

        var stages = await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ToListAsync();
        var progress = await _db.OrderStageProgress.AsNoTracking()
            .Where(p => p.ProductionOrderId == order.Id).ToListAsync();
        var rates = await _db.EmployeeStageRates.AsNoTracking().ToListAsync();
        var employees = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && e.Status == "active").ToDictionaryAsync(e => e.Id, e => e.FullName);

        // كروت العمال مع حمل كل واحد (كام مرحلة وكام قطعة).
        Workers.Clear();
        foreach (var employee in employees.OrderBy(e => e.Value))
        {
            var employeeStages = rates.Where(r => r.EmployeeId == employee.Key).Select(r => r.StageId).Distinct().ToList();
            var pieces = 0;
            foreach (var stageId in employeeStages)
            {
                var completed = progress.FirstOrDefault(p => p.StageId == stageId)?.QtyCompleted ?? 0;
                var remainingForStage = Math.Max(0, order.Qty - completed);
                var stageWorkers = rates.Count(r => r.StageId == stageId && employees.ContainsKey(r.EmployeeId));
                if (stageWorkers > 0) pieces += (int)Math.Ceiling(remainingForStage / (decimal)stageWorkers);
            }

            Workers.Add(new WorkerCard(employee.Key, employee.Value, employeeStages.Count, pieces));
        }

        var workerCount = 0;
        foreach (var stage in stages)
        {
            var completed = progress.FirstOrDefault(p => p.StageId == stage.Id)?.QtyCompleted ?? 0;
            var remaining = Math.Max(0, order.Qty - completed);
            var workers = rates.Where(r => r.StageId == stage.Id && employees.ContainsKey(r.EmployeeId))
                .Select(r => r.EmployeeId).Distinct().ToList();
            if (workers.Count == 0)
            {
                _allRows.Add(new DistributionRow(stage.Id, stage.Name, "مفيش عمال مسجّلين على المرحلة",
                    "0", remaining.ToString("N0", CultureInfo.InvariantCulture), 0));
                continue;
            }

            workerCount += workers.Count;
            var perWorker = (int)Math.Ceiling(remaining / (decimal)workers.Count);
            foreach (var workerId in workers)
            {
                var load = rates.Where(r => r.EmployeeId == workerId).Select(r => r.StageId).Distinct().Count();
                _allRows.Add(new DistributionRow(stage.Id, stage.Name, employees[workerId],
                    perWorker.ToString("N0", CultureInfo.InvariantCulture),
                    remaining.ToString("N0", CultureInfo.InvariantCulture), load));
            }
        }
        ApplyRowFilter();

        OrderQtyLabel = order.Qty.ToString("N0", CultureInfo.InvariantCulture);
        // «المتبقي للتسليم» = كمية الأمر − اللي اتحمّل فعلاً على العربية (DeliveryNotes).
        // إنجاز المراحل مش تسليم، ومش هيتقال عليه تسليم.
        var delivered = await _db.DeliveryNotes.AsNoTracking()
            .Where(d => d.ProductionOrderId == order.Id)
            .SumAsync(d => (int?)d.Qty) ?? 0;
        RemainingLabel = Math.Max(0, order.Qty - delivered).ToString("N0", CultureInfo.InvariantCulture);
        WorkersLabel = workerCount.ToString("N0", CultureInfo.InvariantCulture);

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null || Rows.Count == 0)
        {
            Message = "مفيش بيانات تتطبع.";
            HasMessage = true;
            return;
        }

        var path = AskPath($"توزيع-{SelectedOrder.Label}.pdf");
        if (path is null) return;

        var model = new DistributionPrintModel(CompanyHeader.Default, _clock.Today, SelectedOrder.Label,
            Rows.Select(r => new DistributionPrintRow(r.Stage, r.Worker, r.Qty, r.Remaining)).ToList());
        ProductionPrints.WorkDistribution(model).GeneratePdf(path);
        Message = $"اتطبع التوزيع: {path}";
        HasMessage = true;
        await Task.CompletedTask;
    }

    private static string? AskPath(string suggested)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = suggested.Replace('/', '-'),
            Filter = "PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf"
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
