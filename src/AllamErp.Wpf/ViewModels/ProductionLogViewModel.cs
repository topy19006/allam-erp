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

        var todayLogs = logs.Where(l => l.WorkDate == today).ToList();
        GoodToday = Num(todayLogs.Sum(l => l.QtyGood));
        DefectToday = Num(todayLogs.Sum(l => l.QtyDefect));
        WagesToday = Money(todayLogs.Sum(l => l.Wage));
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

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private static int ParseQty(string text) =>
        int.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? Math.Max(0, value) : 0;

    private static string Num(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
