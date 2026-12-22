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

public sealed record DistributionOrderOption(int Id, string Label);

public sealed record DistributionRow(string Stage, string Worker, string Qty, string Remaining);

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

    [ObservableProperty] private DistributionOrderOption? selectedOrder;
    [ObservableProperty] private string orderQtyLabel = "0";
    [ObservableProperty] private string remainingLabel = "0";
    [ObservableProperty] private string workersLabel = "0";
    [ObservableProperty] private string dateLabel = string.Empty;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            Orders.Clear();
            foreach (var order in await _db.ProductionOrders.AsNoTracking()
                         .Where(o => !o.IsDeleted && o.Department == "sewing" && o.Status != "delivered"
                                     && o.Status != "cancelled")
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
    }

    partial void OnSelectedOrderChanged(DistributionOrderOption? value)
    {
        if (!_loading && value is not null) _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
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

        var workerCount = 0;
        foreach (var stage in stages)
        {
            var completed = progress.FirstOrDefault(p => p.StageId == stage.Id)?.QtyCompleted ?? 0;
            var remaining = Math.Max(0, order.Qty - completed);
            var workers = rates.Where(r => r.StageId == stage.Id && employees.ContainsKey(r.EmployeeId))
                .Select(r => r.EmployeeId).Distinct().ToList();
            if (workers.Count == 0)
            {
                Rows.Add(new DistributionRow(stage.Name, "مفيش عمال مسجّلين على المرحلة",
                    "0", remaining.ToString("N0", CultureInfo.InvariantCulture)));
                continue;
            }

            workerCount += workers.Count;
            var perWorker = (int)Math.Ceiling(remaining / (decimal)workers.Count);
            foreach (var workerId in workers)
            {
                Rows.Add(new DistributionRow(stage.Name, employees[workerId],
                    perWorker.ToString("N0", CultureInfo.InvariantCulture),
                    remaining.ToString("N0", CultureInfo.InvariantCulture)));
            }
        }

        OrderQtyLabel = order.Qty.ToString("N0", CultureInfo.InvariantCulture);
        var overall = progress.Select(p => p.QtyCompleted).DefaultIfEmpty(0).Max();
        RemainingLabel = Math.Max(0, order.Qty - overall).ToString("N0", CultureInfo.InvariantCulture);
        WorkersLabel = workerCount.ToString("N0", CultureInfo.InvariantCulture);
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
