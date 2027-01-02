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

public sealed record InstallmentUiItem(int InvoiceId, string Invoice, string Customer, int Seq, string DueDate,
    string Remaining, string DaysLate);

/// <summary>
/// بند ١٢٨: الفواتير الآجلة وتقسيطها — جدول أقساط بتاريخ استحقاق لكل قسط،
/// والأقساط القريبة والمتأخرة في قايمة واحدة.
/// </summary>
public sealed partial class SalesInstallmentsViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "CreateScheduleCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SalesService _sales;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public SalesInstallmentsViewModel(SalesService sales, IAppDbContext db, IClock clock)
    {
        _sales = sales;
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<KeyValuePair<int, string>> OpenInvoices { get; } = new();
    public ObservableCollection<InstallmentUiItem> Upcoming { get; } = new();
    public ObservableCollection<InstallmentUiItem> Overdue { get; } = new();
    public ObservableCollection<InstallmentUiItem> SelectedSchedule { get; } = new();

    private readonly List<InstallmentUiItem> _allUpcoming = new();
    private readonly List<InstallmentUiItem> _allOverdue = new();
    private readonly List<InstallmentUiItem> _allSchedule = new();

    /// <summary>بحث محلي في الأقساط — مش بيروح للداتابيز ولا بيعيد التحميل.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش داتا».</summary>
    [ObservableProperty] private bool isSearching;

    [ObservableProperty] private KeyValuePair<int, string> selectedInvoice;
    [ObservableProperty] private string count = "3";
    [ObservableProperty] private string firstDue = string.Empty;
    [ObservableProperty] private string intervalDays = "30";
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string upcomingTotalLabel = "0.00";
    [ObservableProperty] private string overdueTotalLabel = "0.00";

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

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

    [RelayCommand]
    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        if (FirstDue.Length == 0) FirstDue = _clock.Today.AddDays(30).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        if (OpenInvoices.Count == 0)
        {
            var invoices = await _db.Invoices.AsNoTracking()
                .Where(i => !i.IsDeleted && i.Status != InvoiceStatus.Cancelled && i.Status != InvoiceStatus.Paid)
                .OrderByDescending(i => i.InvoiceDate).Take(100)
                .Select(i => new { i.Id, i.InvoiceNumber, i.Total, i.PaidAmount }).ToListAsync();

            foreach (var invoice in invoices)
            {
                OpenInvoices.Add(new KeyValuePair<int, string>(invoice.Id,
                    $"{invoice.InvoiceNumber} — متبقي {Money(invoice.Total - invoice.PaidAmount)}"));
            }
        }

        var upcoming = await _sales.UpcomingInstallmentsAsync(30);
        _allUpcoming.Clear();
        foreach (var row in upcoming)
        {
            _allUpcoming.Add(new InstallmentUiItem(0, "—", "—", row.Seq, row.DueDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                Money(row.Remaining), row.DaysLate.ToString(CultureInfo.InvariantCulture)));
        }

        UpcomingTotalLabel = Money(upcoming.Sum(r => r.Remaining));

        var overdue = await _sales.OverdueInstallmentsAsync();
        _allOverdue.Clear();
        foreach (var row in overdue)
        {
            _allOverdue.Add(new InstallmentUiItem(row.InvoiceId, row.InvoiceNumber, row.Customer, row.Seq,
                row.DueDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture), Money(row.Remaining),
                row.DaysLate.ToString(CultureInfo.InvariantCulture)));
        }

        OverdueTotalLabel = Money(overdue.Sum(r => r.Remaining));
        ApplySearch();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    partial void OnSearchTextChanged(string value) => ApplySearch();

    /// <summary>بحث محلي في الأقساط بالفاتورة أو العميل أو تاريخ الاستحقاق — من غير إعادة تحميل.</summary>
    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        IsSearching = term.Length > 0;
        FillFiltered(Upcoming, _allUpcoming, term);
        FillFiltered(Overdue, _allOverdue, term);
        FillFiltered(SelectedSchedule, _allSchedule, term);
    }

    private static void FillFiltered(ObservableCollection<InstallmentUiItem> target, List<InstallmentUiItem> source,
        string term)
    {
        target.Clear();
        foreach (var row in source)
        {
            if (term.Length == 0
                || row.Invoice.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Customer.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.DueDate.Contains(term, StringComparison.OrdinalIgnoreCase))
                target.Add(row);
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [RelayCommand]
    private async Task CreateScheduleAsync()
    {
        if (SelectedInvoice.Key == 0)
        {
            Show("اختار فاتورة مفتوحة");
            return;
        }

        if (!ArabicInput.TryDate(FirstDue, out var first))
        {
            Show("تاريخ أول قسط لازم يكون بصيغة يوم/شهر/سنة");
            return;
        }

        var installments = AllamErp.Shared.ArabicInput.TryInt(Count, out var parsedCount) ? parsedCount : 3;
        var interval = AllamErp.Shared.ArabicInput.TryInt(IntervalDays, out var parsedInterval) ? parsedInterval : 30;

        var result = await _sales.CreateInstallmentScheduleAsync(SelectedInvoice.Key, installments, first, interval);
        Show(result.IsFailure ? result.Error.Message : $"اتعمل جدول {result.Value.Count} قسط");
        if (result.IsSuccess) await LoadScheduleAsync();
    }

    [RelayCommand]
    private async Task LoadScheduleAsync()
    {
        if (SelectedInvoice.Key == 0) return;

        var rows = await _sales.InstallmentScheduleAsync(SelectedInvoice.Key);
        _allSchedule.Clear();
        foreach (var row in rows)
        {
            _allSchedule.Add(new InstallmentUiItem(SelectedInvoice.Key, SelectedInvoice.Value, "—", row.Seq,
                row.DueDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture), Money(row.Remaining),
                row.DaysLate.ToString(CultureInfo.InvariantCulture)));
        }

        ApplySearch();
    }

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}

public sealed record ProfitCustomerUiRow(string Name, string Revenue, string Returns, string Cost, string Profit,
    string Margin, string Invoices);

public sealed record LostQuoteUiRow(string Number, string Customer, string Date, string Total, string Reason);

public sealed record LostItemUiRow(string Description, string Qty, string Value);

/// <summary>
/// بند ١٣٥ + ١٤٠: ربحية العملاء بعد المرتجعات والتكلفة، وتحليل فقد المبيعات بالأسباب.
/// </summary>
public sealed partial class SalesProfitLostViewModel : ObservableObject
{
    private readonly SalesService _sales;
    private readonly IClock _clock;

    public SalesProfitLostViewModel(SalesService sales, IClock clock)
    {
        _sales = sales;
        _clock = clock;
    }

    public ObservableCollection<ProfitCustomerUiRow> Customers { get; } = new();
    public ObservableCollection<LostQuoteUiRow> RejectedQuotes { get; } = new();
    public ObservableCollection<LostItemUiRow> LostItems { get; } = new();
    public ObservableCollection<string> Reasons { get; } = new();

    private readonly List<ProfitCustomerUiRow> _allCustomers = new();
    private readonly List<LostItemUiRow> _allLostItems = new();

    /// <summary>بحث محلي في العملاء والأصناف — مش بيروح للداتابيز ولا بيعيد التحميل.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش داتا».</summary>
    [ObservableProperty] private bool isSearching;

    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string lostValueLabel = "—";
    [ObservableProperty] private string cancelledValueLabel = "—";

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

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

    [RelayCommand]
    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        var today = _clock.Today;
        if (FromDate.Length == 0) FromDate = new DateOnly(today.Year, today.Month, 1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        if (ToDate.Length == 0) ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        if (!ArabicInput.TryDate(FromDate, out var from) || !ArabicInput.TryDate(ToDate, out var to)) return;

        var profits = await _sales.CustomerProfitabilityAsync(from, to);
        _allCustomers.Clear();
        foreach (var row in profits)
        {
            // تكلفة مش مسجّلة خالص = «—» للعميل كله (الربح = الإيراد مش ربح). بعضها مسجّل =
            // الرقم + علامة «غير مكتملة». والهامش بيتشال لما المقام مش موجود أو التكلفة ناقصة.
            var net = row.Revenue - row.Returns;
            var incomplete = row.CostIncomplete ? " ⚠" : string.Empty;
            _allCustomers.Add(new ProfitCustomerUiRow(row.Name, Money(row.Revenue), Money(row.Returns),
                row.CostMissing ? "—" : Money(row.Cost) + incomplete,
                row.CostMissing ? "—" : Money(row.Profit) + incomplete,
                row.CostMissing || net <= 0m ? "—" : ArFormat.Percent(row.MarginPct, "0.##"),
                row.InvoiceCount.ToString(CultureInfo.InvariantCulture)));
        }

        var lost = await _sales.LostSalesAnalysisAsync(from, to);
        RejectedQuotes.Clear();
        foreach (var row in lost.RejectedQuotes)
        {
            RejectedQuotes.Add(new LostQuoteUiRow(row.Number, row.Customer, row.Date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                Money(row.Total), row.Reason ?? "بدون سبب"));
        }

        _allLostItems.Clear();
        foreach (var row in lost.LostItems)
        {
            _allLostItems.Add(new LostItemUiRow(row.Description,
                row.Qty.ToString("0.###", CultureInfo.InvariantCulture), Money(row.Value)));
        }

        Reasons.Clear();
        foreach (var reason in lost.Reasons) Reasons.Add(reason);

        LostValueLabel = Money(lost.RejectedValue);
        CancelledValueLabel = Money(lost.CancelledInvoicesValue);
        ApplySearch();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    partial void OnSearchTextChanged(string value) => ApplySearch();

    /// <summary>بحث محلي باسم العميل أو الصنف — من غير إعادة تحميل.</summary>
    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        IsSearching = term.Length > 0;

        Customers.Clear();
        foreach (var row in _allCustomers)
        {
            if (term.Length == 0 || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                Customers.Add(row);
        }

        LostItems.Clear();
        foreach (var row in _allLostItems)
        {
            if (term.Length == 0 || row.Description.Contains(term, StringComparison.OrdinalIgnoreCase))
                LostItems.Add(row);
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;
}
