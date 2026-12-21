using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed record LogRowItem(string WorkDate, string OrderNumber, string Stage, string Employee,
    string QtyGood, string QtyDefect, string PieceRate, string Wage);

/// <summary>سطر في كشف الدفعة — بيتحول لـProductionLogRow عند الحفظ.</summary>
public sealed class BatchRow
{
    public int? EmployeeId { get; set; }
    public int StageId { get; set; }
    public int Good { get; set; }
    public int Defect { get; set; }
}

public sealed record StageAnalyticsItem(string Stage, string Good, string Defect, string Wages, string Share);
public sealed record WorkerAnalyticsItem(string Worker, string Good, string Defect, string Wages);

public sealed record LogOrderOption(int Id, string Label);
public sealed record LogStageOption(int Id, string Label);
public sealed record LogEmployeeOption(int? Id, string Label);

/// <summary>
/// سجل الإنتاج ويومية العمال — تسجيل إنتاج فردي وأجور بالقطعة/المرحلة،
/// والأرقام كلها من `ProductionService` (مفيش حساب في الواجهة).
/// </summary>
public sealed partial class ProductionLogViewModel : ObservableObject
{
    private readonly ProductionService _production;
    private readonly IAppDbContext _db;

    public ProductionLogViewModel(ProductionService production, IAppDbContext db)
    {
        _production = production;
        _db = db;
    }

    public ObservableCollection<LogRowItem> Rows { get; } = new();
    public ObservableCollection<BatchRow> BatchRows { get; } = new();
    public ObservableCollection<StageAnalyticsItem> StageAnalytics { get; } = new();
    public ObservableCollection<WorkerAnalyticsItem> WorkerAnalytics { get; } = new();
    public ObservableCollection<LogOrderOption> Orders { get; } = new();
    public ObservableCollection<LogStageOption> Stages { get; } = new();
    public ObservableCollection<LogEmployeeOption> Employees { get; } = new();

    [ObservableProperty] private string goodToday = "0";
    [ObservableProperty] private string defectToday = "0";
    [ObservableProperty] private string wagesToday = "0.00";
    [ObservableProperty] private string entriesLabel = "0 سطر";
    [ObservableProperty] private string monthLabel = string.Empty;
    [ObservableProperty] private LogOrderOption? selectedOrder;
    [ObservableProperty] private LogStageOption? selectedStage;
    [ObservableProperty] private LogEmployeeOption? selectedEmployee;
    [ObservableProperty] private string qtyGood = "0";
    [ObservableProperty] private string qtyDefect = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private bool isLogTab = true;
    [ObservableProperty] private bool isBatchTab;
    [ObservableProperty] private bool isAnalyticsTab;
    [ObservableProperty] private string analyticsScope = string.Empty;
    [ObservableProperty] private string batchResult = string.Empty;
    [ObservableProperty] private bool hasBatchResult;

    public async Task LoadAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = new DateOnly(today.Year, today.Month, 1);
        MonthLabel = $"{from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} — {today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

        Stages.Clear();
        foreach (var stage in await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
                     .OrderBy(s => s.SortOrder).ToListAsync())
        {
            Stages.Add(new LogStageOption(stage.Id, stage.Name));
        }
        SelectedStage = Stages.FirstOrDefault();

        Employees.Clear();
        Employees.Add(new LogEmployeeOption(null, "بدون عامل"));
        foreach (var employee in await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted)
                     .OrderBy(e => e.FullName).ToListAsync())
        {
            Employees.Add(new LogEmployeeOption(employee.Id, employee.FullName));
        }
        SelectedEmployee = Employees.FirstOrDefault();

        Orders.Clear();
        foreach (var order in await _db.ProductionOrders.AsNoTracking()
                     .Where(o => o.Status != "delivered" && o.Status != "cancelled")
                     .OrderByDescending(o => o.Id).Take(50).ToListAsync())
        {
            Orders.Add(new LogOrderOption(order.Id, order.OrderNumber));
        }
        SelectedOrder = Orders.FirstOrDefault();

        if (BatchRows.Count == 0 && Stages.Count > 0)
        {
            BatchRows.Add(new BatchRow { StageId = Stages[0].Id, Good = 0, Defect = 0 });
        }

        var logs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate >= from && l.WorkDate <= today)
            .OrderByDescending(l => l.WorkDate).ThenByDescending(l => l.Id)
            .Take(60).ToListAsync();

        var orderNumbers = await _db.ProductionOrders.AsNoTracking()
            .ToDictionaryAsync(o => o.Id, o => o.OrderNumber);
        var stageNames = await _db.ProductionStages.AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name);
        var employeeNames = await _db.Employees.AsNoTracking()
            .ToDictionaryAsync(e => e.Id, e => e.FullName);

        Rows.Clear();
        foreach (var log in logs)
        {
            Rows.Add(new LogRowItem(
                log.WorkDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                orderNumbers.TryGetValue(log.ProductionOrderId, out var number) ? number : "—",
                log.StageId is { } stageId && stageNames.TryGetValue(stageId, out var stage) ? stage : "—",
                log.EmployeeId is { } employeeId && employeeNames.TryGetValue(employeeId, out var name) ? name : "بدون عامل",
                Num(log.QtyGood), Num(log.QtyDefect), Money(log.PieceRate), Money(log.Wage)));
        }

        BuildAnalytics(logs, stageNames, employeeNames, orderNumbers);

        // الكروت بنفس نطاق الجدول (فلتر الفترة) — مفيش رقمين مختلفين على نفس الشاشة.
        GoodToday = Num(logs.Sum(l => l.QtyGood));
        DefectToday = Num(logs.Sum(l => l.QtyDefect));
        WagesToday = Money(logs.Sum(l => l.Wage));
        EntriesLabel = Rows.Count.ToString("N0", CultureInfo.InvariantCulture) + " سطر";
    }

    [RelayCommand]
    private async Task SaveEntryAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null || SelectedStage is null)
        {
            Message = "اختر أمر الإنتاج والمرحلة الأول.";
            HasMessage = true;
            return;
        }

        var good = ParseQty(QtyGood);
        var defect = ParseQty(QtyDefect);
        if (good <= 0 && defect <= 0)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var row = new ProductionLogRow(SelectedEmployee?.Id, SelectedStage.Id, good, defect, 0, 0);
        var result = await _production.LogBatchAsync(SelectedOrder.Id, DateOnly.FromDateTime(DateTime.Today),
            new[] { row });

        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "تعذّر تسجيل الإنتاج.";
            HasMessage = true;
            return;
        }

        Message = $"اتسجل {good} قطعة على مرحلة {SelectedStage.Label}.";
        HasMessage = true;
        await LoadAsync();
    }

    /// <summary>تحليلات الفترة: توزيع على المراحل + صدارة العمال — من نفس سطور السجل.</summary>
    private void BuildAnalytics(List<ProductionLog> logs, IReadOnlyDictionary<int, string> stageNames,
        IReadOnlyDictionary<int, string> employeeNames, IReadOnlyDictionary<int, string> orderNumbers)
    {
        var totalGood = logs.Sum(l => l.QtyGood);
        var totalWages = logs.Sum(l => l.Wage);

        StageAnalytics.Clear();
        foreach (var group in logs.GroupBy(l => l.StageId).OrderByDescending(g => g.Sum(l => l.QtyGood)))
        {
            var name = group.Key is { } id && stageNames.TryGetValue(id, out var stage) ? stage : "بدون مرحلة";
            var good = group.Sum(l => l.QtyGood);
            var share = totalGood > 0 ? Math.Round((decimal)good / totalGood * 100m, 1) : 0m;
            StageAnalytics.Add(new StageAnalyticsItem(name, Num(good), Num(group.Sum(l => l.QtyDefect)),
                Money(group.Sum(l => l.Wage)), share.ToString("0.0", CultureInfo.InvariantCulture) + "٪"));
        }

        WorkerAnalytics.Clear();
        foreach (var group in logs.GroupBy(l => l.EmployeeId).OrderByDescending(g => g.Sum(l => l.Wage)))
        {
            var name = group.Key is { } id && employeeNames.TryGetValue(id, out var worker) ? worker : "بدون عامل";
            WorkerAnalytics.Add(new WorkerAnalyticsItem(name, Num(group.Sum(l => l.QtyGood)),
                Num(group.Sum(l => l.QtyDefect)), Money(group.Sum(l => l.Wage))));
        }

        AnalyticsScope = $"{logs.Count:N0} سطر إنتاج · {Num(totalGood)} قطعة سليمة · أجور {Money(totalWages)}";
    }

    [RelayCommand]
    private void SelectTab(string? key)
    {
        IsLogTab = key is null or "log";
        IsBatchTab = key == "batch";
        IsAnalyticsTab = key == "analytics";
    }

    [RelayCommand]
    private void AddBatchRow() => BatchRows.Add(new BatchRow { Good = 0, Defect = 0 });

    [RelayCommand]
    private void RemoveBatchRow(BatchRow? row)
    {
        if (row is not null) BatchRows.Remove(row);
    }

    [RelayCommand]
    private async Task SubmitBatchAsync()
    {
        HasBatchResult = false;
        if (SelectedOrder is null)
        {
            BatchResult = "اختر أمر الإنتاج الأول.";
            HasBatchResult = true;
            return;
        }

        var rows = BatchRows
            .Where(r => r.Good > 0 || r.Defect > 0)
            .Select(r => new ProductionLogRow(r.EmployeeId, r.StageId, r.Good, r.Defect, 0, 0))
            .ToList();

        if (rows.Count == 0)
        {
            BatchResult = "أضف سطر واحد على الأقل بكمية أكبر من صفر.";
            HasBatchResult = true;
            return;
        }

        var result = await _production.LogBatchAsync(SelectedOrder.Id, DateOnly.FromDateTime(DateTime.Today), rows);
        if (result.IsFailure)
        {
            BatchResult = result.Error?.Message ?? "تعذّر تسجيل الدفعة.";
            HasBatchResult = true;
            return;
        }

        var accepted = result.Value?.Accepted.Count ?? 0;
        var skipped = result.Value?.Skipped.Count ?? 0;
        BatchResult = skipped == 0
            ? $"اتسجل {accepted} سطر في يومية {SelectedOrder.Label}."
            : $"اتسجل {accepted} سطر، و{skipped} سطر اتجاهل: " +
              string.Join(" · ", result.Value!.Skipped.Select(x => $"سطر {x.RowIndex + 1}: {x.Reason}"));

        HasBatchResult = true;
        BatchRows.Clear();
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private static int ParseQty(string text) =>
        int.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? Math.Max(0, value) : 0;

    private static string Num(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
