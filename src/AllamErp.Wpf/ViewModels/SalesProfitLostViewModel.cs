using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record InstallmentUiItem(int InvoiceId, string Invoice, string Customer, int Seq, string DueDate,
    string Remaining, string DaysLate);

/// <summary>
/// بند ١٢٨: الفواتير الآجلة وتقسيطها — جدول أقساط بتاريخ استحقاق لكل قسط،
/// والأقساط القريبة والمتأخرة في قايمة واحدة.
/// </summary>
public sealed partial class SalesInstallmentsViewModel : ObservableObject
{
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

    [ObservableProperty] private KeyValuePair<int, string> selectedInvoice;
    [ObservableProperty] private string count = "3";
    [ObservableProperty] private string firstDue = string.Empty;
    [ObservableProperty] private string intervalDays = "30";
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string upcomingTotalLabel = "0.00";
    [ObservableProperty] private string overdueTotalLabel = "0.00";

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    [RelayCommand]
    public async Task LoadAsync()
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
        Upcoming.Clear();
        foreach (var row in upcoming)
        {
            Upcoming.Add(new InstallmentUiItem(0, "—", "—", row.Seq, row.DueDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                Money(row.Remaining), row.DaysLate.ToString(CultureInfo.InvariantCulture)));
        }

        UpcomingTotalLabel = Money(upcoming.Sum(r => r.Remaining));

        var overdue = await _sales.OverdueInstallmentsAsync();
        Overdue.Clear();
        foreach (var row in overdue)
        {
            Overdue.Add(new InstallmentUiItem(row.InvoiceId, row.InvoiceNumber, row.Customer, row.Seq,
                row.DueDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture), Money(row.Remaining),
                row.DaysLate.ToString(CultureInfo.InvariantCulture)));
        }

        OverdueTotalLabel = Money(overdue.Sum(r => r.Remaining));
    }

    [RelayCommand]
    private async Task CreateScheduleAsync()
    {
        if (SelectedInvoice.Key == 0)
        {
            Show("اختار فاتورة مفتوحة");
            return;
        }

        if (!DateOnly.TryParse(FirstDue, out var first))
        {
            Show("تاريخ أول قسط لازم يكون بصيغة يوم/شهر/سنة");
            return;
        }

        var installments = int.TryParse(Count, out var parsedCount) ? parsedCount : 3;
        var interval = int.TryParse(IntervalDays, out var parsedInterval) ? parsedInterval : 30;

        var result = await _sales.CreateInstallmentScheduleAsync(SelectedInvoice.Key, installments, first, interval);
        Show(result.IsFailure ? result.Error.Message : $"اتعمل جدول {result.Value.Count} قسط");
        if (result.IsSuccess) await LoadScheduleAsync();
    }

    [RelayCommand]
    private async Task LoadScheduleAsync()
    {
        if (SelectedInvoice.Key == 0) return;

        var rows = await _sales.InstallmentScheduleAsync(SelectedInvoice.Key);
        SelectedSchedule.Clear();
        foreach (var row in rows)
        {
            SelectedSchedule.Add(new InstallmentUiItem(SelectedInvoice.Key, SelectedInvoice.Value, "—", row.Seq,
                row.DueDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture), Money(row.Remaining),
                row.DaysLate.ToString(CultureInfo.InvariantCulture)));
        }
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

    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string lostValueLabel = "0.00";
    [ObservableProperty] private string cancelledValueLabel = "0.00";

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    [RelayCommand]
    public async Task LoadAsync()
    {
        var today = _clock.Today;
        if (FromDate.Length == 0) FromDate = new DateOnly(today.Year, today.Month, 1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        if (ToDate.Length == 0) ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        if (!DateOnly.TryParse(FromDate, out var from) || !DateOnly.TryParse(ToDate, out var to)) return;

        var profits = await _sales.CustomerProfitabilityAsync(from, to);
        Customers.Clear();
        foreach (var row in profits)
        {
            Customers.Add(new ProfitCustomerUiRow(row.Name, Money(row.Revenue), Money(row.Returns),
                Money(row.Cost), Money(row.Profit), $"{row.MarginPct:0.##}%",
                row.InvoiceCount.ToString(CultureInfo.InvariantCulture)));
        }

        var lost = await _sales.LostSalesAnalysisAsync(from, to);
        RejectedQuotes.Clear();
        foreach (var row in lost.RejectedQuotes)
        {
            RejectedQuotes.Add(new LostQuoteUiRow(row.Number, row.Customer, row.Date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                Money(row.Total), row.Reason ?? "بدون سبب"));
        }

        LostItems.Clear();
        foreach (var row in lost.LostItems)
        {
            LostItems.Add(new LostItemUiRow(row.Description,
                row.Qty.ToString("0.###", CultureInfo.InvariantCulture), Money(row.Value)));
        }

        Reasons.Clear();
        foreach (var reason in lost.Reasons) Reasons.Add(reason);

        LostValueLabel = Money(lost.RejectedValue);
        CancelledValueLabel = Money(lost.CancelledInvoicesValue);
    }
}
