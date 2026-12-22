using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record LoanEmployeeOption(int Id, string Label);

/// <summary>سطر سلفة: المدفوع والمتبقي وشريط تقدم والأقساط الباقية وتاريخ القسط الجاي.</summary>
public sealed class LoanRow
{
    public LoanRow(int id, string employee, decimal amount, decimal installment, decimal paid, decimal remaining,
        string statusLabel, DateOnly? nextDate, int installmentsLeft)
    {
        Id = id;
        Employee = employee;
        Amount = amount.ToString("N2", CultureInfo.InvariantCulture);
        Installment = installment.ToString("N2", CultureInfo.InvariantCulture);
        Paid = paid.ToString("N2", CultureInfo.InvariantCulture);
        Remaining = remaining.ToString("N2", CultureInfo.InvariantCulture);
        StatusLabel = statusLabel;
        PaidRatio = amount <= 0m ? 0d : (double)Math.Clamp(paid / amount, 0m, 1m);
        InstallmentsLeftLabel = installmentsLeft <= 0
            ? "خلصت الأقساط"
            : installmentsLeft == 1 ? "باقي قسط واحد" : $"باقي {installmentsLeft} أقساط";
        NextDateLabel = nextDate is null
            ? "—"
            : "القسط الجاي " + nextDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        IsActive = remaining > 0m;
    }

    public int Id { get; }
    public string Employee { get; }
    public string Amount { get; }
    public string Installment { get; }
    public string Paid { get; }
    public string Remaining { get; }
    public string StatusLabel { get; }
    public double PaidRatio { get; }
    public string InstallmentsLeftLabel { get; }
    public string NextDateLabel { get; }
    public bool IsActive { get; }
}

/// <summary>
/// السلف والأقساط: قرض بأقساط بيتخصم تلقائي من المسير، ومتابعة المتبقي لكل عامل.
/// </summary>
public sealed partial class LoansViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public LoansViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<LoanEmployeeOption> Employees { get; } = new();
    public ObservableCollection<LoanRow> Rows { get; } = new();

    [ObservableProperty] private LoanEmployeeOption? selectedEmployee;
    [ObservableProperty] private string amountText = "0";
    [ObservableProperty] private string installmentsText = "12";
    [ObservableProperty] private string startMonthText = string.Empty;
    [ObservableProperty] private string totalActiveLabel = "0.00";
    [ObservableProperty] private string totalRemainingLabel = "0.00";
    [ObservableProperty] private string activeCountLabel = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        Employees.Clear();
        foreach (var employee in await _db.Employees.AsNoTracking()
                     .Where(e => !e.IsDeleted && e.Status == "active").OrderBy(e => e.FullName).ToListAsync())
        {
            Employees.Add(new LoanEmployeeOption(employee.Id, employee.FullName));
        }

        StartMonthText = _clock.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        SelectedEmployee ??= Employees.FirstOrDefault();
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Rows.Clear();
        var loans = await _db.Loans.AsNoTracking().OrderByDescending(l => l.Id).Take(100).ToListAsync();
        var employees = await _db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.FullName);

        foreach (var loan in loans)
        {
            var paid = loan.Amount - loan.Remaining;
            var paidInstallments = loan.InstallmentAmount > 0m
                ? (int)Math.Floor(paid / loan.InstallmentAmount)
                : 0;
            var installmentsLeft = loan.InstallmentAmount > 0m
                ? Math.Max(0, (int)Math.Ceiling(loan.Remaining / loan.InstallmentAmount))
                : 0;
            DateOnly? nextDate = null;
            if (DateOnly.TryParseExact(loan.StartMonth + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var start))
            {
                nextDate = start.AddMonths(Math.Max(0, paidInstallments));
            }

            Rows.Add(new LoanRow(loan.Id,
                employees.TryGetValue(loan.EmployeeId, out var name) ? name : "—",
                loan.Amount, loan.InstallmentAmount, paid, loan.Remaining,
                loan.Status == "active" ? "شغّال" : loan.Status == "closed" ? "خلص" : loan.Status,
                nextDate, installmentsLeft));
        }

        var active = loans.Where(l => l.Status == "active").ToList();
        TotalActiveLabel = Money(active.Sum(l => l.Amount));
        TotalRemainingLabel = Money(active.Sum(l => l.Remaining));
        ActiveCountLabel = active.Count.ToString("N0", CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null)
        {
            Message = "اختر العامل.";
            HasMessage = true;
            return;
        }

        if (!decimal.TryParse(AmountText, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0m)
        {
            Message = "المبلغ لازم يكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        if (!int.TryParse(InstallmentsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
            || count <= 0)
        {
            Message = "عدد الأقساط لازم يكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var startMonth = string.IsNullOrWhiteSpace(StartMonthText)
            ? _clock.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture)
            : StartMonthText.Trim();

        _db.Loans.Add(new Loan
        {
            EmployeeId = SelectedEmployee.Id,
            Amount = amount,
            InstallmentCount = count,
            InstallmentAmount = Math.Round(amount / count, 2),
            Remaining = amount,
            StartMonth = startMonth,
            Status = "active"
        });
        await _db.SaveChangesAsync();

        Message = $"اتسجل قرض {Money(amount)} على {SelectedEmployee.Label} بـ{count} قسط.";
        HasMessage = true;
        AmountText = "0";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task PayInstallmentAsync(LoanRow? row)
    {
        HasMessage = false;
        if (row is null) return;

        var loan = await _db.Loans.FirstOrDefaultAsync(l => l.Id == row.Id);
        if (loan is null || loan.Status != "active")
        {
            Message = "القرض مش شغّال.";
            HasMessage = true;
            return;
        }

        var installment = loan.InstallmentAmount <= 0m ? loan.Remaining : loan.InstallmentAmount;
        loan.Remaining = Math.Max(0m, Math.Round(loan.Remaining - installment, 2));
        if (loan.Remaining == 0m) loan.Status = "closed";

        await _db.SaveChangesAsync();
        Message = $"اتخصم قسط {Money(installment)} — المتبقي {Money(loan.Remaining)}.";
        HasMessage = true;
        await RefreshAsync();
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
