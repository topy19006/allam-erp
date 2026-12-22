using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record DailyEntryOption(int Id, string Label);

/// <summary>سطر عامل في ورقة الورشة: الكميات بتتكتب بسرعة والإجمالي بيتحسب لوحده.</summary>
public sealed partial class DailyEntryRow : ObservableObject
{
    public DailyEntryRow(int employeeId, string name, decimal pieceRate)
    {
        EmployeeId = employeeId;
        Name = name;
        PieceRate = pieceRate;
        RateLabel = pieceRate.ToString("N2", CultureInfo.InvariantCulture);
    }

    public int EmployeeId { get; }
    public string Name { get; }
    public decimal PieceRate { get; }
    public string RateLabel { get; }

    [ObservableProperty] private string good = "0";
    [ObservableProperty] private string defect = "0";
    [ObservableProperty] private string minutes = "0";

    public int GoodQty => Parse(Good);
    public int DefectQty => Parse(Defect);
    public int MinutesWorked => Parse(Minutes);

    partial void OnGoodChanged(string value) => OnPropertyChanged(nameof(RowTotalLabel));

    public string RowTotalLabel =>
        (GoodQty * PieceRate).ToString("N2", CultureInfo.InvariantCulture);

    private static int Parse(string? text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : 0;
}

/// <summary>
/// إدخال يومي سريع: العمال في عمود، الكميات سليم وهالك بتتكتب بسرعة بالكيبورد،
/// والإجمالي بيتحسب لوحده، والحفظ مرة واحدة على دفعة الورشة.
/// </summary>
public sealed partial class ProductionDailyEntryViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly ProductionService _production;
    private readonly IClock _clock;
    private bool _loading;

    public ProductionDailyEntryViewModel(IAppDbContext db, ProductionService production, IClock clock)
    {
        _db = db;
        _production = production;
        _clock = clock;
    }

    public ObservableCollection<DailyEntryOption> Orders { get; } = new();
    public ObservableCollection<DailyEntryOption> Stages { get; } = new();
    public ObservableCollection<DailyEntryRow> Rows { get; } = new();

    [ObservableProperty] private DailyEntryOption? selectedOrder;
    [ObservableProperty] private DailyEntryOption? selectedStage;
    [ObservableProperty] private string workDateText = string.Empty;
    [ObservableProperty] private string totalGoodLabel = "0";
    [ObservableProperty] private string totalDefectLabel = "0";
    [ObservableProperty] private string totalWageLabel = "0.00";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            Orders.Clear();
            foreach (var order in await _db.ProductionOrders.AsNoTracking()
                         .Where(o => !o.IsDeleted && o.Department == "sewing" && o.Status != "delivered" && o.Status != "cancelled")
                         .OrderByDescending(o => o.Id).Take(60).ToListAsync())
            {
                Orders.Add(new DailyEntryOption(order.Id, $"{order.OrderNumber} — {order.ProductName}"));
            }

            Stages.Clear();
            foreach (var stage in await _db.ProductionStages.AsNoTracking()
                         .Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToListAsync())
            {
                Stages.Add(new DailyEntryOption(stage.Id, stage.Name));
            }

            WorkDateText = _clock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            SelectedOrder ??= Orders.FirstOrDefault();
            SelectedStage ??= Stages.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await LoadWorkersAsync();
    }

    partial void OnSelectedStageChanged(DailyEntryOption? value)
    {
        if (!_loading && value is not null) _ = LoadWorkersAsync();
    }

    partial void OnSelectedOrderChanged(DailyEntryOption? value)
    {
        if (!_loading && value is not null) _ = LoadWorkersAsync();
    }

    private async Task LoadWorkersAsync()
    {
        Rows.Clear();
        TotalGoodLabel = "0";
        TotalDefectLabel = "0";
        TotalWageLabel = "0.00";

        var stageId = SelectedStage?.Id ?? 0;
        var workers = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && e.Status == "active").OrderBy(e => e.FullName).Take(80).ToListAsync();
        var rates = await _db.EmployeeStageRates.AsNoTracking()
            .Where(r => r.StageId == stageId).ToListAsync();
        // سعر القطعة بيتحل بتاريخ العمل: أحدث سعر ساري، وإلا سعر الإعداد العام، وإلا سعر العامل.
        var today = _clock.Today;
        var dated = await _db.StagePieceRates.AsNoTracking()
            .Where(r => r.StageId == stageId && r.EffectiveFrom <= today).ToListAsync();

        foreach (var worker in workers)
        {
            var rate = dated.Where(r => r.EmployeeId == worker.Id)
                           .OrderByDescending(r => r.EffectiveFrom)
                           .Select(r => (decimal?)r.PieceRate).FirstOrDefault()
                       ?? rates.FirstOrDefault(r => r.EmployeeId == worker.Id)?.PieceRate
                       ?? (worker.PayType == "piece" ? worker.BaseSalaryOrRate : 0m);
            var row = new DailyEntryRow(worker.Id, worker.FullName, rate);
            row.PropertyChanged += (_, _) => Recalculate();
            Rows.Add(row);
        }
    }

    private void Recalculate()
    {
        var good = Rows.Sum(r => r.GoodQty);
        var defect = Rows.Sum(r => r.DefectQty);
        var wage = Rows.Sum(r => r.GoodQty * r.PieceRate);
        TotalGoodLabel = good.ToString("N0", CultureInfo.InvariantCulture);
        TotalDefectLabel = defect.ToString("N0", CultureInfo.InvariantCulture);
        TotalWageLabel = wage.ToString("N2", CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null || SelectedStage is null)
        {
            Message = "اختر الأمر والمرحلة الأول.";
            HasMessage = true;
            return;
        }

        var filled = Rows.Where(r => r.GoodQty > 0 || r.DefectQty > 0).ToList();
        if (filled.Count == 0)
        {
            Message = "مفيش كميات مكتوبة.";
            HasMessage = true;
            return;
        }

        if (!DateOnly.TryParseExact(WorkDateText.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var workDate))
        {
            Message = "التاريخ لازم يكون بالشكل 2026-12-22.";
            HasMessage = true;
            return;
        }

        var rows = filled.Select(r => new ProductionLogRow(r.EmployeeId, SelectedStage.Id, r.GoodQty,
            r.DefectQty, 0, r.MinutesWorked, r.PieceRate)).ToList();

        var result = await _production.LogBatchAsync(SelectedOrder.Id, workDate, rows);
        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "تعذّر تسجيل الإنتاج.";
            HasMessage = true;
            return;
        }

        var skipped = result.Value.Skipped;
        Message = skipped.Count == 0
            ? $"اتسجل {result.Value.Accepted.Count} سطر لـ {filled.Count} عامل."
            : $"اتسجل {result.Value.Accepted.Count} سطر، و{skipped.Count} سطر اتخطى: {skipped[0].Reason}";
        HasMessage = true;

        foreach (var row in Rows)
        {
            row.Good = "0";
            row.Defect = "0";
            row.Minutes = "0";
        }

        Recalculate();
    }
}
