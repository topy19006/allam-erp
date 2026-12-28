using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.ViewModels;

public sealed record SettlementEmployeeOption(int Id, string Label);

/// <summary>
/// مخالصة نهاية الخدمة: مستحقات، سلف متبقية، بدل إجازات، خصومات — بسند وتوقيع.
/// </summary>
public sealed partial class SettlementViewModel : ObservableObject
{
    private const string EntitlementKey = "hr.leave.annual.days";

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private bool _loading;

    public SettlementViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<SettlementEmployeeOption> Employees { get; } = new();

    [ObservableProperty] private SettlementEmployeeOption? selectedEmployee;
    [ObservableProperty] private string employeeLabel = "—";
    [ObservableProperty] private string hireLabel = "—";
    [ObservableProperty] private string baseSalaryLabel = "0.00";
    [ObservableProperty] private string leaveDaysLabel = "0";
    [ObservableProperty] private string leaveValueLabel = "0.00";
    [ObservableProperty] private string loanRemainingLabel = "0.00";
    [ObservableProperty] private string penaltiesLabel = "0.00";
    [ObservableProperty] private string bonusesLabel = "0.00";
    [ObservableProperty] private string otherDeductionText = "0";
    [ObservableProperty] private string netLabel = "0.00";
    /// <summary>ملخص التصفية: المستحقات − الخصومات − السلف = الصافي.</summary>
    [ObservableProperty] private string grossLabel = "0.00";
    [ObservableProperty] private string deductionsLabel = "0.00";
    [ObservableProperty] private string loansLabel = "0.00";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            Employees.Clear();
            foreach (var employee in await _db.Employees.AsNoTracking()
                         .Where(e => !e.IsDeleted && e.Status == "active").OrderBy(e => e.FullName).ToListAsync())
            {
                Employees.Add(new SettlementEmployeeOption(employee.Id, employee.FullName));
            }

            SelectedEmployee ??= Employees.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();
    }

    partial void OnSelectedEmployeeChanged(SettlementEmployeeOption? value)
    {
        if (!_loading && value is not null) _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (SelectedEmployee is null) return;

        var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == SelectedEmployee.Id);
        if (employee is null) return;

        EmployeeLabel = employee.FullName;
        HireLabel = employee.HireDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        var baseSalary = employee.BaseSalaryOrRate;
        BaseSalaryLabel = Money(baseSalary);

        var setting = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == EntitlementKey);
        var entitlement = setting is not null
                          && decimal.TryParse(setting.Value, NumberStyles.Any, CultureInfo.InvariantCulture,
                              out var value)
            ? value
            : 21m;

        var year = _clock.Today.Year;
        var taken = await _db.LeaveRequests.AsNoTracking()
            .Where(r => r.EmployeeId == employee.Id && r.Status == "approved" && r.FromDate.Year == year)
            .SumAsync(r => (int?)r.Days) ?? 0;
        var remainingDays = Math.Max(0m, entitlement - taken);
        var daily = Math.Round(baseSalary / 30m, 2);

        LeaveDaysLabel = remainingDays.ToString("0.#", CultureInfo.InvariantCulture);
        LeaveValueLabel = Money(daily * remainingDays);

        var loan = await _db.Loans.AsNoTracking()
            .Where(l => l.EmployeeId == employee.Id && l.Status == "active").SumAsync(l => (decimal?)l.Remaining) ?? 0m;
        LoanRemainingLabel = Money(loan);

        var adjustments = await _db.EmployeeAdjustments.AsNoTracking()
            .Where(a => a.EmployeeId == employee.Id && a.Status == "approved").ToListAsync();
        var bonuses = adjustments.Where(a => a.Kind == "bonus").Sum(a => a.Amount);
        var penalties = adjustments.Where(a => a.Kind == "penalty").Sum(a => a.Amount);
        BonusesLabel = Money(bonuses);
        PenaltiesLabel = Money(penalties);

        var other = decimal.TryParse(OtherDeductionText, NumberStyles.Any, CultureInfo.InvariantCulture,
            out var otherValue) ? otherValue : 0m;
        var net = daily * remainingDays + bonuses - loan - penalties - other;
        NetLabel = Money(net < 0m ? 0m : net);
        GrossLabel = Money(daily * remainingDays + bonuses);
        DeductionsLabel = Money(penalties + other);
        LoansLabel = Money(loan);
    }

    [RelayCommand]
    private async Task PrintAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null)
        {
            Message = "اختر الموظف.";
            HasMessage = true;
            return;
        }

        await RefreshAsync();

        var model = new SettlementPrintModel(CompanyHeader.Default, EmployeeLabel, HireLabel, _clock.Today,
            BaseSalaryLabel, LeaveDaysLabel, LeaveValueLabel, LoanRemainingLabel, BonusesLabel, PenaltiesLabel,
            OtherDeductionText, NetLabel);

        var path = AskPath($"مخالصة-{EmployeeLabel}.pdf");
        if (path is null) return;

        SettlementPrints.EndOfService(model).GeneratePdf(path);
        Message = $"اتطبع المخالصة: {path}";
        HasMessage = true;
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null)
        {
            Message = "اختر الموظف.";
            HasMessage = true;
            return;
        }

        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == SelectedEmployee.Id);
        if (employee is null) return;

        employee.Status = "terminated";
        foreach (var loan in await _db.Loans.Where(l => l.EmployeeId == employee.Id && l.Status == "active").ToListAsync())
        {
            loan.Status = "closed";
            loan.Remaining = 0m;
        }

        _db.EmployeeJobHistory.Add(new EmployeeJobHistory
        {
            EmployeeId = employee.Id,
            EventKind = "terminated",
            EventDate = _clock.Today,
            Title = employee.JobTitle,
            Department = employee.Department,
            Note = $"مخالصة نهاية خدمة بصافي {NetLabel}",
            CreatedAt = _clock.UtcNow
        });

        await _db.SaveChangesAsync();
        Message = $"اتعملت مخالصة {employee.FullName} واتقفلت سلفه.";
        HasMessage = true;
        await LoadAsync();
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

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
