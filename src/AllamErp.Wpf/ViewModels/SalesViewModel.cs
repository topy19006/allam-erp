using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class InvoiceRowItem
{
    public InvoiceRowItem(InvoiceListRow row)
    {
        Number = row.Number;
        Customer = row.CustomerName;
        Date = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Items = row.ItemsCount.ToString("N0", CultureInfo.InvariantCulture);
        Total = row.Total.ToString("N0", CultureInfo.InvariantCulture);
        Paid = row.Paid.ToString("N0", CultureInfo.InvariantCulture);
        Remaining = row.Remaining.ToString("N0", CultureInfo.InvariantCulture);
        IsOverdue = row.Remaining > 0;
        (Status, PillBackground, PillForeground) = row.Status switch
        {
            "paid" => ("مسدد", "#EAF2ED", "#0B4A38"),
            "partially_paid" => ("مسدد جزئيًا", "#F7EDD6", "#8C6420"),
            "cancelled" => ("ملغي", "#EFE6D5", "#6B6154"),
            _ => ("غير مسدد", "#F7E3DC", "#A84A32")
        };
    }

    public string Number { get; }
    public string Customer { get; }
    public string Date { get; }
    public string Items { get; }
    public string Total { get; }
    public string Paid { get; }
    public string Remaining { get; }
    public bool IsOverdue { get; }
    public string Status { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

/// <summary>Sales screen: invoice list, summary strip, filters and paging.</summary>
public sealed partial class SalesViewModel : ObservableObject
{
    private const int PageSize = 10;

    private readonly SalesService _sales;
    private readonly AllamErp.Shared.IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusFilter = "الكل";
    [ObservableProperty] private string totalLabel = "0";
    [ObservableProperty] private string collectedLabel = "0";
    [ObservableProperty] private string outstandingLabel = "0";
    [ObservableProperty] private string overdueLabel = "0";
    [ObservableProperty] private string collectedHint = string.Empty;
    [ObservableProperty] private string outstandingHint = string.Empty;
    [ObservableProperty] private string overdueHint = string.Empty;
    [ObservableProperty] private string totalHint = string.Empty;
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string pageLabel = "1";
    [ObservableProperty] private string pageInfo = string.Empty;
    [ObservableProperty] private string pageCount = string.Empty;

    private int _page = 1;
    private int _total;

    public SalesViewModel(SalesService sales, AllamErp.Shared.IClock clock)
    {
        _sales = sales;
        _clock = clock;
    }

    public ObservableCollection<InvoiceRowItem> Rows { get; } = new();
    public ObservableCollection<string> StatusOptions { get; } = new() { "الكل", "مسدد", "مسدد جزئيًا", "غير مسدد" };

    private string? StatusKey => StatusFilter switch
    {
        "مسدد" => "paid",
        "مسدد جزئيًا" => "partially_paid",
        "غير مسدد" => "issued",
        _ => null
    };

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var today = _clock.Today;
            var from = new DateOnly(today.Year, today.Month, 1);
            var page = await _sales.SalesOverviewAsync(from, today, StatusKey, SearchText, _page, PageSize);

            Rows.Clear();
            foreach (var row in page.Rows) Rows.Add(new InvoiceRowItem(row));

            _total = page.TotalCount;
            var s = page.Summary;
            TotalLabel = s.Total.ToString("N0", CultureInfo.InvariantCulture);
            CollectedLabel = s.Collected.ToString("N0", CultureInfo.InvariantCulture);
            OutstandingLabel = s.Outstanding.ToString("N0", CultureInfo.InvariantCulture);
            OverdueLabel = s.Overdue.ToString("N0", CultureInfo.InvariantCulture);

            var rate = s.Total <= 0 ? 0 : (int)Math.Round(s.Collected / s.Total * 100);
            TotalHint = $"{s.InvoiceCount.ToString("N0", CultureInfo.InvariantCulture)} فاتورة";
            CollectedHint = $"{rate}% من الإجمالي";
            OutstandingHint = $"{s.OpenCount.ToString("N0", CultureInfo.InvariantCulture)} فاتورة مفتوحة";
            OverdueHint = $"{s.OverdueCount.ToString("N0", CultureInfo.InvariantCulture)} فاتورة تجاوزت المهلة";
            Subtitle = $"فواتير البيع · {today:MMMM yyyy} · {s.InvoiceCount.ToString("N0", CultureInfo.InvariantCulture)} فاتورة";

            var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
            PageLabel = _page.ToString("N0", CultureInfo.InvariantCulture);
            PageInfo = $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {_total.ToString("N0", CultureInfo.InvariantCulture)} فاتورة";
            PageCount = $"{pages.ToString("N0", CultureInfo.InvariantCulture)} صفحة";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void OpenInvoice() => AllamErp.Wpf.Navigation.ShellNavigation.Show("Invoice");

    [RelayCommand]
    private async Task NextPageAsync()
    {
        var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
        if (_page >= pages) return;
        _page++;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (_page <= 1) return;
        _page--;
        await LoadAsync();
    }

    partial void OnSearchTextChanged(string value) => _ = ReloadAsync();

    partial void OnStatusFilterChanged(string value) => _ = ReloadAsync();

    private async Task ReloadAsync()
    {
        _page = 1;
        await LoadAsync();
    }
}
