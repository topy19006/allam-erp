using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record RateEmployeeOption(int Id, string Label);

public sealed record RateStageOption(int Id, string Label);

public sealed record RateRow(int EmployeeId, int StageId, string Employee, string Stage, string Current,
    string EffectiveFrom, string Source);

/// <summary>
/// أسعار القطعة لكل عامل على كل مرحلة بتاريخ سريان — تعديل السعر مايغيّرش أجور الشهور القديمة،
/// لأن كل سطر إنتاج بيسجل السعر الساري يوم العمل.
/// </summary>
public sealed partial class PieceRatesViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public PieceRatesViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<RateEmployeeOption> Employees { get; } = new();
    public ObservableCollection<RateStageOption> Stages { get; } = new();
    public ObservableCollection<RateRow> Rows { get; } = new();

    [ObservableProperty] private RateEmployeeOption? selectedEmployee;
    [ObservableProperty] private RateStageOption? selectedStage;
    [ObservableProperty] private string rateText = "0";
    [ObservableProperty] private string effectiveFromText = string.Empty;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        Employees.Clear();
        foreach (var employee in await _db.Employees.AsNoTracking()
                     .Where(e => !e.IsDeleted && e.Status == "active").OrderBy(e => e.FullName).ToListAsync())
        {
            Employees.Add(new RateEmployeeOption(employee.Id, employee.FullName));
        }

        Stages.Clear();
        foreach (var stage in await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
                     .OrderBy(s => s.SortOrder).ToListAsync())
        {
            Stages.Add(new RateStageOption(stage.Id, stage.Name));
        }

        EffectiveFromText = _clock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        SelectedEmployee ??= Employees.FirstOrDefault();
        SelectedStage ??= Stages.FirstOrDefault();
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Rows.Clear();

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted).ToListAsync();
        var stages = await _db.ProductionStages.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();
        var baseRates = await _db.EmployeeStageRates.AsNoTracking().ToListAsync();
        var dated = await _db.StagePieceRates.AsNoTracking().ToListAsync();
        var today = _clock.Today;

        foreach (var employee in employees)
        {
            foreach (var stage in stages)
            {
                var latest = dated.Where(r => r.EmployeeId == employee.Id && r.StageId == stage.Id
                                              && r.EffectiveFrom <= today)
                    .OrderByDescending(r => r.EffectiveFrom).FirstOrDefault();
                var baseRate = baseRates.FirstOrDefault(r => r.EmployeeId == employee.Id && r.StageId == stage.Id);
                if (latest is null && baseRate is null) continue;

                var rate = latest?.PieceRate ?? baseRate!.PieceRate;
                Rows.Add(new RateRow(employee.Id, stage.Id, employee.FullName, stage.Name,
                    rate.ToString("N2", CultureInfo.InvariantCulture),
                    latest is null ? "—" : latest.EffectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    latest is null ? "الإعداد العام" : "سعر بتاريخ سريان"));
            }
        }
    }

    [RelayCommand]
    private async Task SaveRateAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null || SelectedStage is null)
        {
            Message = "اختر العامل والمرحلة.";
            HasMessage = true;
            return;
        }

        if (!decimal.TryParse(RateText, NumberStyles.Any, CultureInfo.InvariantCulture, out var rate) || rate < 0m)
        {
            Message = "السعر لازم يكون رقم.";
            HasMessage = true;
            return;
        }

        if (!DateOnly.TryParseExact(EffectiveFromText.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var effectiveFrom))
        {
            Message = "تاريخ السريان لازم يكون بالشكل 2026-12-22.";
            HasMessage = true;
            return;
        }

        var existing = await _db.StagePieceRates.FirstOrDefaultAsync(r =>
            r.EmployeeId == SelectedEmployee.Id && r.StageId == SelectedStage.Id
            && r.EffectiveFrom == effectiveFrom);

        if (existing is null)
        {
            _db.StagePieceRates.Add(new StagePieceRate
            {
                EmployeeId = SelectedEmployee.Id,
                StageId = SelectedStage.Id,
                PieceRate = rate,
                EffectiveFrom = effectiveFrom,
                CreatedAt = _clock.UtcNow
            });
        }
        else
        {
            existing.PieceRate = rate;
        }

        await _db.SaveChangesAsync();
        Message = $"اتحفظ سعر {rate:N2} لـ {SelectedEmployee.Label} على {SelectedStage.Label} من {effectiveFrom:yyyy-MM-dd}.";
        HasMessage = true;
        await RefreshAsync();
    }
}
