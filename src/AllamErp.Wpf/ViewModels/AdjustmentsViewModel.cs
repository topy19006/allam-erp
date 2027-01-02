using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record AdjustmentEmployeeOption(int Id, string Label) { public override string ToString() => Label; }

public sealed record AdjustmentRow(int Id, string Employee, string Kind, string Amount, string Remaining,
    string Reason, string Date, string StatusLabel, bool IsPending);

/// <summary>
/// المكافآت والجزاءات: بند بمبلغ وسبب وتاريخ وموافقة قبل المسير، وبيبان في كشف الموظف.
/// </summary>
public sealed partial class AdjustmentsViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public AdjustmentsViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<AdjustmentEmployeeOption> Employees { get; } = new();
    public ObservableCollection<AdjustmentRow> Rows { get; } = new();
    // العناصر صفوف فيها المفتاح والنص العربي: البحث بالكتابة بيدوّر في «مكافأة» و«جزاء»
    // اللي على الشاشة، مش في "bonus"/"penalty".
    public ObservableCollection<LabeledOption> Kinds { get; } = new()
    {
        new("bonus", Converters.StatusToArabicConverter.Translate("bonus")),
        new("penalty", Converters.StatusToArabicConverter.Translate("penalty"))
    };

    [ObservableProperty] private AdjustmentEmployeeOption? selectedEmployee;
    [ObservableProperty] private string selectedKind = "bonus";
    // الخانة بتفتح فاضية بدل «0» — التحقق عند الحفظ بيرفض الصفر والفراغ مع بعض.
    [ObservableProperty] private string amountText = "";
    [ObservableProperty] private string reasonText = string.Empty;
    [ObservableProperty] private string dateText = string.Empty;
    [ObservableProperty] private string bonusTotalLabel = "0.00";
    [ObservableProperty] private string penaltyTotalLabel = "0.00";
    [ObservableProperty] private string pendingLabel = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    /// <summary>بحث نصي في المكافآت والجزاءات: اسم الموظف أو السبب.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    private readonly List<AdjustmentRow> _allRows = new();

    partial void OnSearchTextChanged(string value) => ApplySearch();

    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Employee.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                || (row.Reason ?? string.Empty).Contains(term, StringComparison.CurrentCultureIgnoreCase))
                Rows.Add(row);
        }
    }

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
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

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
            Employees.Add(new AdjustmentEmployeeOption(employee.Id, employee.FullName));
        }

        DateText = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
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
        var adjustments = await _db.EmployeeAdjustments.AsNoTracking()
            .OrderByDescending(a => a.Id).Take(150).ToListAsync();
        var employees = await _db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.FullName);

        foreach (var adjustment in adjustments)
        {
            _allRows.Add(new AdjustmentRow(adjustment.Id,
                employees.TryGetValue(adjustment.EmployeeId, out var name) ? name : "—",
                adjustment.Kind == "penalty" ? "جزاء" : "مكافأة",
                Money(adjustment.Amount),
                // المتبقي: الجزاء اللي أكبر من الراتب بيتخصم على شهور — ده اللي لسه على الموظف.
                adjustment.Kind == "penalty"
                    ? Money(Math.Max(0m, adjustment.Amount - adjustment.DeductedAmount))
                    : "—",
                adjustment.Reason,
                adjustment.EffectiveDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                StatusArabic(adjustment.Status), adjustment.Status == "pending"));
        }

        ApplySearch();

        var approved = adjustments.Where(a => a.Status == "approved").ToList();
        BonusTotalLabel = Money(approved.Where(a => a.Kind == "bonus").Sum(a => a.Amount));
        PenaltyTotalLabel = Money(approved.Where(a => a.Kind == "penalty").Sum(a => a.Amount));
        PendingLabel = adjustments.Count(a => a.Status == "pending").ToString("N0", CultureInfo.InvariantCulture);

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

        if (string.IsNullOrWhiteSpace(ReasonText))
        {
            Message = "اكتب سبب المكافأة أو الجزاء.";
            HasMessage = true;
            return;
        }

        if (!DateOnly.TryParseExact(DateText.Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
        {
            Message = "التاريخ لازم يكون بالشكل 2026-12-22.";
            HasMessage = true;
            return;
        }

        _db.EmployeeAdjustments.Add(new EmployeeAdjustment
        {
            EmployeeId = SelectedEmployee.Id,
            Kind = string.IsNullOrWhiteSpace(SelectedKind) ? "bonus" : SelectedKind,
            Amount = amount,
            Reason = ReasonText.Trim(),
            EffectiveDate = date,
            Status = "pending",
            CreatedAt = _clock.UtcNow
        });
        await _db.SaveChangesAsync();

        Message = $"اتسجل بند {(SelectedKind == "penalty" ? "جزاء" : "مكافأة")} {Money(amount)} — مستني الموافقة قبل المسير.";
        HasMessage = true;
        AmountText = "";
        ReasonText = string.Empty;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ApproveAsync(AdjustmentRow? row)
    {
        HasMessage = false;
        if (row is null) return;

        var adjustment = await _db.EmployeeAdjustments.FirstOrDefaultAsync(a => a.Id == row.Id);
        if (adjustment is null || adjustment.Status != "pending")
        {
            Message = "البند مش معلّق.";
            HasMessage = true;
            return;
        }

        adjustment.Status = "approved";
        await _db.SaveChangesAsync();
        Message = "اتوافق على البند.";
        HasMessage = true;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task CancelAsync(AdjustmentRow? row)
    {
        HasMessage = false;
        if (row is null) return;

        var adjustment = await _db.EmployeeAdjustments.FirstOrDefaultAsync(a => a.Id == row.Id);
        if (adjustment is null) return;

        adjustment.Status = "cancelled";
        await _db.SaveChangesAsync();
        Message = "اتلغي البند.";
        HasMessage = true;
        await RefreshAsync();
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private static string StatusArabic(string status) => status switch
    {
        "pending" => "معلّق",
        "approved" => "موافق عليه",
        "cancelled" => "ملغي",
        "settled" => "محسوبة في مخالصة",
        _ => status
    };
}
