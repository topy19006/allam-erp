using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class PurchaseRowItem
{
    public PurchaseRowItem(PurchaseRow row)
    {
        Number = row.Number;
        Supplier = row.Supplier;
        OrderDate = row.OrderDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        ExpectedDate = row.ExpectedDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
        Total = row.Total.ToString("N2", CultureInfo.InvariantCulture);
        Lines = row.Lines.ToString("N0", CultureInfo.InvariantCulture);
        IsLate = row.IsLate;
        (Status, PillBackground, PillForeground) = row.Status switch
        {
            "received" => ("مستلم", "#EAF2ED", "#0B4A38"),
            "partially_received" => ("مستلم جزئيًا", "#F7EDD6", "#8C6420"),
            "cancelled" => ("ملغي", "#EFE6D5", "#6B6154"),
            "draft" => ("مسودة", "#EFE6D5", "#6B6154"),
            _ => row.IsLate ? ("متأخر", "#F7E3DC", "#A84A32") : ("مفتوح", "#E7EEF6", "#2E5A87")
        };
    }

    public string Number { get; }
    public string Supplier { get; }
    public string OrderDate { get; }
    public string ExpectedDate { get; }
    public string Total { get; }
    public string Lines { get; }
    public string Status { get; }
    public bool IsLate { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

/// <summary>A row of the awaiting-receipt list.</summary>
public sealed class PendingPurchaseItem
{
    public PendingPurchaseItem(PurchaseRow row, DateOnly today)
    {
        Number = row.Number;
        Supplier = row.Supplier;
        Total = row.Total.ToString("N0", CultureInfo.InvariantCulture);
        if (row.ExpectedDate is { } due)
        {
            var days = due.DayNumber - today.DayNumber;
            DueLabel = days switch
            {
                0 => "اليوم",
                > 0 => $"بعد {days.ToString(CultureInfo.InvariantCulture)} يوم",
                _ => $"متأخر {Math.Abs(days).ToString(CultureInfo.InvariantCulture)} يوم"
            };
            DateLabel = due.ToString("dd/MM", CultureInfo.InvariantCulture);
        }
        else
        {
            DueLabel = "بدون تاريخ";
            DateLabel = "—";
        }

        IsLate = row.IsLate;
        AccentBackground = row.IsLate ? "#F7E3DC" : "#F7EDD6";
        AccentForeground = row.IsLate ? "#A84A32" : "#8C6420";
    }

    public string Number { get; }
    public string Supplier { get; }
    public string Total { get; }
    public string DueLabel { get; }
    public string DateLabel { get; }
    public bool IsLate { get; }
    public string AccentBackground { get; }
    public string AccentForeground { get; }
}

/// <summary>Purchases screen: orders table, awaiting receipt and month figures.</summary>
public sealed partial class PurchasesViewModel : ObservableObject
{
    private const int PageSize = 10;

    private static readonly string[] ArabicMonths =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    private readonly PurchasesQueryService _purchases;
    private readonly AllamErp.Shared.IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusFilter = "الكل";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string monthTotalLabel = "0";
    [ObservableProperty] private string monthCountLabel = "0";
    [ObservableProperty] private string receivedLabel = "0";
    [ObservableProperty] private string pendingCountLabel = "0";
    [ObservableProperty] private string pendingValueLabel = "0";
    [ObservableProperty] private string pendingHint = string.Empty;
    [ObservableProperty] private string pageLabel = "1";
    [ObservableProperty] private string pageInfo = string.Empty;
    [ObservableProperty] private string monthLabel = string.Empty;

    private int _page = 1;
    private int _total;

    public PurchasesViewModel(PurchasesQueryService purchases, AllamErp.Shared.IClock clock)
    {
        _purchases = purchases;
        _clock = clock;
        var today = _clock.Today;
        MonthLabel = $"{ArabicMonths[today.Month - 1]} {today.Year.ToString(CultureInfo.InvariantCulture)}";
    }

    public ObservableCollection<PurchaseRowItem> Rows { get; } = new();
    public ObservableCollection<PendingPurchaseItem> Pending { get; } = new();
    public ObservableCollection<string> StatusOptions { get; } = new()
        { "الكل", "مسودة", "مفتوح", "مستلم جزئيًا", "مستلم", "ملغي" };

    private string? StatusKey => StatusFilter switch
    {
        "مسودة" => "draft",
        "مفتوح" => "issued",
        "مستلم جزئيًا" => "partially_received",
        "مستلم" => "received",
        "ملغي" => "cancelled",
        _ => null
    };

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var page = await _purchases.LoadAsync(new PurchasesFilter(SearchText, StatusKey, _page, PageSize));
            Rows.Clear();
            foreach (var row in page.Rows) Rows.Add(new PurchaseRowItem(row));

            Pending.Clear();
            var today = _clock.Today;
            foreach (var row in page.Pending) Pending.Add(new PendingPurchaseItem(row, today));

            _total = page.TotalCount;
            var s = page.Summary;
            MonthTotalLabel = s.MonthTotal.ToString("N0", CultureInfo.InvariantCulture);
            MonthCountLabel = s.MonthCount.ToString("N0", CultureInfo.InvariantCulture);
            ReceivedLabel = s.ReceivedValue.ToString("N0", CultureInfo.InvariantCulture);
            PendingCountLabel = s.PendingCount.ToString("N0", CultureInfo.InvariantCulture);
            PendingValueLabel = s.PendingValue.ToString("N0", CultureInfo.InvariantCulture);
            PendingHint = s.NextArrival is { } next
                ? $"أقرب استلام {next.ToString("dd/MM", CultureInfo.InvariantCulture)}"
                : "لا يوجد استلام مجدول";
            Subtitle = $"أوامر الشراء · {MonthLabel} · {s.MonthCount.ToString("N0", CultureInfo.InvariantCulture)} أمر · " +
                       $"{s.MonthTotal.ToString("N0", CultureInfo.InvariantCulture)} ج.م";

            var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
            PageLabel = _page.ToString("N0", CultureInfo.InvariantCulture);
            PageInfo = $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {_total.ToString("N0", CultureInfo.InvariantCulture)} أمر";
        }
        finally
        {
            IsLoading = false;
        }
    }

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

    // شاشات المشتريات التانية بتتفتح من هنا، عشان كلها من نفس القسم.
    [RelayCommand]
    private void OpenOrderEditor() => AllamErp.Wpf.Navigation.ShellNavigation.Show("PurchaseOrderEditor");

    [RelayCommand]
    private void OpenReceipt() => AllamErp.Wpf.Navigation.ShellNavigation.Show("GoodsReceiptEntry");

    [RelayCommand]
    private void OpenSupplierInvoice() => AllamErp.Wpf.Navigation.ShellNavigation.Show("SupplierInvoice");

    [RelayCommand]
    private void OpenSupplierReturn() => AllamErp.Wpf.Navigation.ShellNavigation.Show("SupplierReturn");

    [RelayCommand]
    private void OpenRequest() => AllamErp.Wpf.Navigation.ShellNavigation.Show("PurchaseRequest");

    [RelayCommand]
    private void OpenReports() => AllamErp.Wpf.Navigation.ShellNavigation.Show("PurchaseReports");

    [RelayCommand]
    private void OpenMaterials() => AllamErp.Wpf.Navigation.ShellNavigation.Show("PrintingMaterials");
}
