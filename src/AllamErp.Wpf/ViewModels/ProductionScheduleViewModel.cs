using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record LateOrderRow(string OrderNumber, string Customer, string Due, string DaysLate,
    string Remaining, string Stage, string Brush);

public sealed record WeekPlanRow(string OrderNumber, string Customer, string Due, string Remaining,
    string PerDay);

/// <summary>
/// متابعة التأخير والتسليم: تاب «متأخر» بالأيام، وخطة الأسبوع الجاي مرتبة بتاريخ التسليم
/// والمطلوب يوميًا لكل أمر عشان تلحق الميعاد.
/// </summary>
public sealed partial class ProductionScheduleViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public ProductionScheduleViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<LateOrderRow> LateOrders { get; } = new();
    public ObservableCollection<WeekPlanRow> WeekPlan { get; } = new();

    [ObservableProperty] private string lateCountLabel = "0";
    [ObservableProperty] private string latePiecesLabel = "0";
    [ObservableProperty] private string weekCountLabel = "0";
    [ObservableProperty] private string weekPiecesLabel = "0";
    [ObservableProperty] private string todayLabel = string.Empty;

    public async Task LoadAsync()
    {
        var today = _clock.Today;
        TodayLabel = today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.Department == "sewing" && o.Status != "delivered" && o.Status != "cancelled")
            .ToListAsync();
        var customers = await _db.Customers.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name);
        var stages = await _db.ProductionStages.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();
        var progress = await _db.OrderStageProgress.AsNoTracking().ToListAsync();

        LateOrders.Clear();
        WeekPlan.Clear();

        var latePieces = 0;
        foreach (var order in orders.Where(o => o.DueDate < today).OrderBy(o => o.DueDate))
        {
            var daysLate = today.DayNumber - order.DueDate.DayNumber;
            var completed = progress.Where(p => p.ProductionOrderId == order.Id)
                .Select(p => p.QtyCompleted).DefaultIfEmpty(0).Max();
            var remaining = Math.Max(0, order.Qty - completed);
            latePieces += remaining;
            var stageName = StageName(stages, progress, order.Id);
            LateOrders.Add(new LateOrderRow(order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                order.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                daysLate.ToString("N0", CultureInfo.InvariantCulture) + " يوم",
                remaining.ToString("N0", CultureInfo.InvariantCulture), stageName,
                daysLate > 7 ? "#B42318" : "#B98A2E"));
        }

        var weekPieces = 0;
        var weekEnd = today.AddDays(7);
        foreach (var order in orders.Where(o => o.DueDate >= today && o.DueDate <= weekEnd).OrderBy(o => o.DueDate))
        {
            var completed = progress.Where(p => p.ProductionOrderId == order.Id)
                .Select(p => p.QtyCompleted).DefaultIfEmpty(0).Max();
            var remaining = Math.Max(0, order.Qty - completed);
            weekPieces += remaining;
            var daysLeft = Math.Max(1, order.DueDate.DayNumber - today.DayNumber);
            WeekPlan.Add(new WeekPlanRow(order.OrderNumber,
                customers.TryGetValue(order.CustomerId, out var name) ? name : "—",
                order.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                remaining.ToString("N0", CultureInfo.InvariantCulture),
                Math.Ceiling(remaining / (decimal)daysLeft).ToString("N0", CultureInfo.InvariantCulture)));
        }

        LateCountLabel = LateOrders.Count.ToString("N0", CultureInfo.InvariantCulture);
        LatePiecesLabel = latePieces.ToString("N0", CultureInfo.InvariantCulture);
        WeekCountLabel = WeekPlan.Count.ToString("N0", CultureInfo.InvariantCulture);
        WeekPiecesLabel = weekPieces.ToString("N0", CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    private static string StageName(IReadOnlyList<Domain.Entities.ProductionStage> stages,
        IReadOnlyList<Domain.Entities.OrderStageProgress> progress, int orderId)
    {
        var rows = progress.Where(p => p.ProductionOrderId == orderId).ToList();
        var current = rows.FirstOrDefault(p => p.Status is "in_progress" or "inprogress")
                      ?? rows.FirstOrDefault(p => p.QtyCompleted < int.MaxValue && p.QtyCompleted > 0);
        if (current is null) return stages.FirstOrDefault()?.Name ?? "—";
        return stages.FirstOrDefault(s => s.Id == current.StageId)?.Name ?? "—";
    }
}
