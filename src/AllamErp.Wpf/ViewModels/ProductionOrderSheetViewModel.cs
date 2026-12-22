using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record OrderSheetOption(int Id, string Label);

public sealed record OrderStageRow(string Stage, string Completed, string Remaining, string StatusLabel,
    string StatusBrush);

public sealed record OrderDeliveryRow(string Number, string Date, string Qty);

public sealed record OrderIssueRow(string Number, string Date, string Lines, string Cost);

public sealed record OrderCostRow(string Category, string Description, string Estimated, string Actual);

/// <summary>
/// صفحة الأمر الكاملة: الكمية والمراحل والصرف والتسليمات والتكلفة الفعلية جنب المقدرة في شاشة واحدة،
/// بدل ما المستخدم يتنقل بين شاشات. الشاشة قراءة بس — التسجيل بيتم من شاشاته.
/// </summary>
public sealed partial class ProductionOrderSheetViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private bool _loading;

    public ProductionOrderSheetViewModel(IAppDbContext db) => _db = db;

    public ObservableCollection<OrderSheetOption> Orders { get; } = new();
    public ObservableCollection<OrderStageRow> Stages { get; } = new();
    public ObservableCollection<OrderDeliveryRow> Deliveries { get; } = new();
    public ObservableCollection<OrderIssueRow> Issues { get; } = new();
    public ObservableCollection<OrderCostRow> Costs { get; } = new();

    [ObservableProperty] private OrderSheetOption? selectedOrder;
    [ObservableProperty] private string orderNumber = "—";
    [ObservableProperty] private string customerName = "—";
    [ObservableProperty] private string productName = "—";
    [ObservableProperty] private string dueLabel = "—";
    [ObservableProperty] private string statusLabel = "—";
    [ObservableProperty] private string qtyLabel = "0";
    [ObservableProperty] private string deliveredLabel = "0";
    [ObservableProperty] private string remainingLabel = "0";
    [ObservableProperty] private string estimatedLabel = "0.00";
    [ObservableProperty] private string actualLabel = "0.00";
    [ObservableProperty] private string varianceLabel = "0.00";
    [ObservableProperty] private string variancePercentLabel = "0٪";
    [ObservableProperty] private string varianceBrush = "#1F1B16";
    [ObservableProperty] private bool isLoading = true;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            Orders.Clear();
            foreach (var order in await _db.ProductionOrders.AsNoTracking()
                         .Where(o => !o.IsDeleted && o.Department == "sewing")
                         .OrderByDescending(o => o.Id).Take(60).ToListAsync())
            {
                Orders.Add(new OrderSheetOption(order.Id, $"{order.OrderNumber} — {order.ProductName}"));
            }

            SelectedOrder ??= Orders.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();
    }

    partial void OnSelectedOrderChanged(OrderSheetOption? value)
    {
        if (!_loading && value is not null) _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsLoading = true;
        try
        {
            Stages.Clear();
            Deliveries.Clear();
            Issues.Clear();
            Costs.Clear();

            if (SelectedOrder is null)
            {
                OrderNumber = "—";
                return;
            }

            var order = await _db.ProductionOrders.AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == SelectedOrder.Id);
            if (order is null) return;

            OrderNumber = order.OrderNumber;
            ProductName = string.IsNullOrWhiteSpace(order.ProductName) ? "بدون اسم صنف" : order.ProductName!;
            CustomerName = await _db.Customers.AsNoTracking().Where(c => c.Id == order.CustomerId)
                                 .Select(c => c.Name).FirstOrDefaultAsync() ?? "—";
            DueLabel = order.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            StatusLabel = StatusArabic(order.Status);
            QtyLabel = order.Qty.ToString("N0", CultureInfo.InvariantCulture);

            // المراحل
            var progress = await _db.OrderStageProgress.AsNoTracking()
                .Where(p => p.ProductionOrderId == order.Id).ToListAsync();
            var stages = await _db.ProductionStages.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();
            foreach (var stage in stages)
            {
                var row = progress.FirstOrDefault(p => p.StageId == stage.Id);
                var completed = row?.QtyCompleted ?? 0;
                var remaining = OrderSheetMath.RemainingToDeliver(order.Qty, completed);
                var status = row?.Status ?? "pending";
                Stages.Add(new OrderStageRow(stage.Name,
                    completed.ToString("N0", CultureInfo.InvariantCulture),
                    remaining.ToString("N0", CultureInfo.InvariantCulture),
                    StatusArabic(status), StatusBrush(status)));
            }

            // التسليمات
            var deliveries = await _db.DeliveryNotes.AsNoTracking()
                .Where(d => d.ProductionOrderId == order.Id).OrderBy(d => d.DeliveryDate).ToListAsync();
            var delivered = 0;
            foreach (var delivery in deliveries)
            {
                delivered += delivery.Qty;
                Deliveries.Add(new OrderDeliveryRow(delivery.DeliveryNumber,
                    delivery.DeliveryDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    delivery.Qty.ToString("N0", CultureInfo.InvariantCulture)));
            }

            DeliveredLabel = delivered.ToString("N0", CultureInfo.InvariantCulture);
            RemainingLabel = OrderSheetMath.RemainingToDeliver(order.Qty, delivered)
                .ToString("N0", CultureInfo.InvariantCulture);

            // الصرف
            var issues = await _db.MaterialIssues.AsNoTracking()
                .Where(i => i.ProductionOrderId == order.Id).Include(i => i.Lines).ToListAsync();
            foreach (var issue in issues)
            {
                var cost = issue.Lines.Sum(l => l.TotalCost);
                Issues.Add(new OrderIssueRow(issue.IssueNumber,
                    issue.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    issue.Lines.Count.ToString("N0", CultureInfo.InvariantCulture) + " بند",
                    Money(cost)));
            }

            // التكلفة: المقدر والفعلي جنب بعض
            var costLines = await _db.OrderCostLines.AsNoTracking()
                .Where(l => l.ProductionOrderId == order.Id).ToListAsync();
            foreach (var line in costLines)
            {
                Costs.Add(new OrderCostRow(line.Category, line.Description ?? "—",
                    Money(line.Estimated), Money(line.Actual)));
            }

            var estimated = order.EstimatedCost;
            if (estimated == 0m) estimated = costLines.Sum(l => l.Estimated);
            var actual = OrderSheetMath.ActualCost(costLines.Select(l => l.Actual), order.ActualCost);

            EstimatedLabel = Money(estimated);
            ActualLabel = Money(actual);
            var variance = OrderSheetMath.Variance(actual, estimated);
            VarianceLabel = Money(variance);
            VariancePercentLabel = OrderSheetMath.VariancePercent(actual, estimated)
                .ToString("0.##", CultureInfo.InvariantCulture) + "٪";
            VarianceBrush = variance > 0m ? "#B42318" : variance < 0m ? "#0B4A38" : "#1F1B16";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private static string StatusArabic(string status) => status switch
    {
        "new" => "جديد",
        "pending" => "لم تبدأ",
        "in_progress" or "inprogress" => "شغّالة",
        "done" or "completed" => "خلصت",
        "delivered" => "اتسلّم",
        "cancelled" => "ملغي",
        "on_hold" => "موقوفة",
        _ => status
    };

    private static string StatusBrush(string status) => status switch
    {
        "done" or "completed" or "delivered" => "#0B4A38",
        "in_progress" or "inprogress" => "#B98A2E",
        "cancelled" => "#B42318",
        _ => "#8A8073"
    };
}
