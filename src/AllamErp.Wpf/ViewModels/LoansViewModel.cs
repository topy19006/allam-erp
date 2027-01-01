using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed record LoanEmployeeOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>سطر سلفة: المدفوع والمتبقي وشريط تقدم والأقساط الباقية وتاريخ القسط الجاي.</summary>
public sealed class LoanRow
{
    public LoanRow(int id, string employee, decimal amount, decimal installment, decimal paid, decimal remaining,
        string statusLabel, DateOnly? nextDate, int installmentsLeft)
    {
        Id = id;
        Employee = employee;
        Amount = MoneyFormat.Amount(amount);
        Installment = MoneyFormat.Amount(installment);
        Paid = MoneyFormat.Amount(paid);
        Remaining = MoneyFormat.Amount(remaining);
        StatusLabel = statusLabel;
        PaidRatio = amount <= 0m ? 0d : (double)Math.Clamp(paid / amount, 0m, 1m);
        InstallmentsLeftLabel = installmentsLeft <= 0
            ? "خلصت الأقساط"
            : installmentsLeft == 1 ? "باقي قسط واحد" : $"باقي {installmentsLeft} أقساط";
        NextDateLabel = nextDate is null
            ? "—"
            : "القسط الجاي " + nextDate.Value.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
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

    private readonly LoanService _loans;

    public LoansViewModel(IAppDbContext db, IClock clock, LoanService loans)
    {
        _db = db;
        _clock = clock;
        _loans = loans;
    }

    public ObservableCollection<LoanEmployeeOption> Employees { get; } = new();
    public ObservableCollection<LoanRow> Rows { get; } = new();

    /// <summary>كل السلف زي ما نزلت — البحث بيفلتر منها من غير رجوع للداتابيز.</summary>
    private readonly List<LoanRow> _allRows = new();

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    private void BeginLoadVisual()
    {
        if (++_loadDepth != 1) return;
        var token = ++_visualToken;
        _ = ShowLoadingVisualAfterDelayAsync(token);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && _loadDepth > 0) SetLoadingVisual(true);
    }

    private void EndLoadVisual(bool success)
    {
        if (--_loadDepth > 0) return;
        if (success) _hasLoadedOnce = true;
        _visualToken++;
        SetLoadingVisual(false);
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    /// <summary>فلتر بحث باسم العامل أو حالة السلفة.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplySearchFilter();
    }

    /// <summary>زر «امسح البحث» في الحالة الفاضية.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void ApplySearchFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Employee.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.StatusLabel.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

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
        var completed = false;
        BeginLoadVisual();
        try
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
    
            completed = true;
        }
        finally
        {
            EndLoadVisual(completed);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
        try
        {
        _allRows.Clear();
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
            if (DateOnly.TryParseExact(loan.StartMonth + "-01", AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var start))
            {
                nextDate = start.AddMonths(Math.Max(0, paidInstallments));
            }

            _allRows.Add(new LoanRow(loan.Id,
                employees.TryGetValue(loan.EmployeeId, out var name) ? name : "—",
                loan.Amount, loan.InstallmentAmount, paid, loan.Remaining,
                loan.Status == "active" ? "شغّال" : loan.Status == "closed" ? "خلص" : loan.Status,
                nextDate, installmentsLeft));
        }

        ApplySearchFilter();

        var active = loans.Where(l => l.Status == "active").ToList();
        TotalActiveLabel = Money(active.Sum(l => l.Amount));
        TotalRemainingLabel = Money(active.Sum(l => l.Remaining));
        ActiveCountLabel = active.Count.ToString("N0", CultureInfo.InvariantCulture);
    
            completed = true;
        }
        finally
        {
            EndLoadVisual(completed);
        }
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

        if ((string.IsNullOrWhiteSpace(AmountText) || !AllamErp.Shared.ArabicInput.TryNumber(AmountText, out var amount))
            || amount <= 0m)
        {
            Message = "المبلغ لازم يكون رقم أكبر من صفر.";
            HasMessage = true;
            return;
        }

        if ((string.IsNullOrWhiteSpace(InstallmentsText) || !AllamErp.Shared.ArabicInput.TryInt(InstallmentsText, out var count))
            || count <= 0)
        {
            Message = "عدد الأقساط لازم يكون رقم أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var startMonth = string.IsNullOrWhiteSpace(StartMonthText)
            ? _clock.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture)
            : StartMonthText.Trim();

        // السلفة بتتصرف من الخزنة بقيد، مش مجرد سطر في الجدول.
        var cashBoxId = await _db.CashBoxes.AsNoTracking().OrderBy(b => b.Id)
            .Select(b => (int?)b.Id).FirstOrDefaultAsync();
        var issued = await _loans.IssueAsync(SelectedEmployee.Id, amount, count, startMonth, cashBoxId, _clock.Today);
        if (issued.IsFailure)
        {
            Message = issued.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتسجل قرض {Money(amount)} على {SelectedEmployee.Label} بـ{count} قسط — القيد {issued.Value.Entry.EntryNumber}.";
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

        // التحصيل بيدخل الخزنة بقيد، والحساب والمتبقي بيتحرّكوا مع بعض.
        var cashBoxId = await _db.CashBoxes.AsNoTracking().OrderBy(b => b.Id)
            .Select(b => (int?)b.Id).FirstOrDefaultAsync();
        var repaid = await _loans.RepayAsync(loan.Id, null, cashBoxId, _clock.Today);
        if (repaid.IsFailure)
        {
            Message = repaid.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتحصّل قسط {Money(repaid.Value.Loan.InstallmentAmount)} — المتبقي {Money(repaid.Value.Loan.Remaining)} — القيد {repaid.Value.Entry.EntryNumber}.";
        HasMessage = true;
        await RefreshAsync();
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
