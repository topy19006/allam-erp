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

public sealed record DuesEmployeeOption(int Id, string Label);

public sealed record DuesRow(string Date, string OrderNumber, string Stage, string QtyGood, string Rate, string Wage);

/// <summary>
/// كشف مستحقات العامل من إنتاجه بالقطعة لكل عامل، أسبوعي أو شهري، يطبع A4 ويتوقّع.
/// </summary>
public sealed partial class WorkerDuesViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private bool _loading;

    public WorkerDuesViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<DuesEmployeeOption> Employees { get; } = new();
    public ObservableCollection<DuesRow> Rows { get; } = new();

    [ObservableProperty] private DuesEmployeeOption? selectedEmployee;
    [ObservableProperty] private string fromText = string.Empty;
    [ObservableProperty] private string toText = string.Empty;
    [ObservableProperty] private string totalLabel = "0.00";
    [ObservableProperty] private string qtyLabel = "0";
    [ObservableProperty] private string daysLabel = "0";
    [ObservableProperty] private string periodLabel = string.Empty;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            Employees.Clear();
            foreach (var employee in await _db.Employees.AsNoTracking()
                         .Where(e => !e.IsDeleted).OrderBy(e => e.FullName).ToListAsync())
            {
                Employees.Add(new DuesEmployeeOption(employee.Id, employee.FullName));
            }

            var today = _clock.Today;
            FromText = new DateOnly(today.Year, today.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            ToText = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            SelectedEmployee ??= Employees.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();
    }

    partial void OnSelectedEmployeeChanged(DuesEmployeeOption? value)
    {
        if (!_loading && value is not null) _ = RefreshAsync();
    }

    [RelayCommand]
    private Task ChangePeriodAsync() => RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Rows.Clear();
        if (SelectedEmployee is null) return;

        var from = ParseDate(FromText, _clock.Today.AddDays(-30));
        var to = ParseDate(ToText, _clock.Today);
        if (to < from) (from, to) = (to, from);

        var logs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.EmployeeId == SelectedEmployee.Id && l.WorkDate >= from && l.WorkDate <= to)
            .OrderBy(l => l.WorkDate).ToListAsync();
        var orders = await _db.ProductionOrders.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.OrderNumber);
        var stages = await _db.ProductionStages.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name);

        foreach (var log in logs)
        {
            Rows.Add(new DuesRow(log.WorkDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                orders.TryGetValue(log.ProductionOrderId, out var number) ? number : "—",
                log.StageId is not null && stages.TryGetValue(log.StageId.Value, out var stage) ? stage : "—",
                log.QtyGood.ToString("N0", CultureInfo.InvariantCulture),
                log.PieceRate.ToString("N2", CultureInfo.InvariantCulture),
                log.Wage.ToString("N2", CultureInfo.InvariantCulture)));
        }

        TotalLabel = logs.Sum(l => l.Wage).ToString("N2", CultureInfo.InvariantCulture);
        QtyLabel = logs.Sum(l => l.QtyGood).ToString("N0", CultureInfo.InvariantCulture);
        DaysLabel = logs.Select(l => l.WorkDate).Distinct().Count().ToString("N0", CultureInfo.InvariantCulture);
        PeriodLabel = $"من {from:yyyy-MM-dd} إلى {to:yyyy-MM-dd}";
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null || Rows.Count == 0)
        {
            Message = "مفيش مستحقات في الفترة دي.";
            HasMessage = true;
            return;
        }

        var from = ParseDate(FromText, _clock.Today.AddDays(-30));
        var to = ParseDate(ToText, _clock.Today);
        var path = AskPath($"كشف-مستحقات-{SelectedEmployee.Label}.pdf");
        if (path is null) return;

        var model = new WorkerDuesPrintModel(CompanyHeader.Default, SelectedEmployee.Label, from, to,
            Rows.Select(r => new DuesPrintRow(r.Date, r.OrderNumber, r.Stage,
                int.TryParse(r.QtyGood, NumberStyles.Any, CultureInfo.InvariantCulture, out var qty) ? qty : 0,
                decimal.TryParse(r.Rate, NumberStyles.Any, CultureInfo.InvariantCulture, out var rate) ? rate : 0m,
                decimal.TryParse(r.Wage, NumberStyles.Any, CultureInfo.InvariantCulture, out var wage) ? wage : 0m))
                .ToList(),
            decimal.TryParse(TotalLabel, NumberStyles.Any, CultureInfo.InvariantCulture, out var total) ? total : 0m,
            PeriodLabel);

        ProductionPrints.WorkerDues(model).GeneratePdf(path);
        Message = $"اتطبع الكشف: {path}";
        HasMessage = true;
        await Task.CompletedTask;
    }

    private static DateOnly ParseDate(string? text, DateOnly fallback) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var value)
            ? value
            : fallback;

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
