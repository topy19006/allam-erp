using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class InvoiceRowItem
{
    public InvoiceRowItem(InvoiceListRow row, AllamErp.Application.Abstractions.EtaInvoiceStatus? eta = null)
    {
        InvoiceId = row.Id;
        Number = row.Number;
        Customer = row.CustomerName;
        Date = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Items = row.ItemsCount.ToString("N0", CultureInfo.InvariantCulture);
        Total = row.Total.ToString("N0", CultureInfo.InvariantCulture);
        Paid = row.Paid.ToString("N0", CultureInfo.InvariantCulture);
        Remaining = row.Remaining.ToString("N0", CultureInfo.InvariantCulture);
        IsOverdue = row.Remaining > 0;
        // اللون من التوكنز حسب الحالة، فبيفضل مقروء في الوضع الليلي
        (Status, StatusTone) = row.Status switch
        {
            "paid" => ("مسدد", "success"),
            "partially_paid" => ("مسدد جزئيًا", "warning"),
            "cancelled" => ("ملغي", "neutral"),
            _ => ("غير مسدد", "danger")
        };

        (EtaState, EtaTone) = EtaStatusText.Describe(eta?.Status
            ?? AllamErp.Application.Abstractions.EtaStatus.NotSent);
        EtaUuid = string.IsNullOrWhiteSpace(eta?.Uuid) ? "—" : eta!.Uuid;
        EtaSentAt = eta?.SentAt is { } sent
            ? sent.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
            : "—";
        EtaError = eta?.Error ?? string.Empty;
        EtaHasError = !string.IsNullOrWhiteSpace(eta?.Error);
    }

    public int InvoiceId { get; }
    public string Number { get; }
    public string Customer { get; }
    public string Date { get; }
    public string Items { get; }
    public string Total { get; }
    public string Paid { get; }
    public string Remaining { get; }
    public bool IsOverdue { get; }
    public string Status { get; }
    public string StatusTone { get; }

    /// <summary>حالة الفاتورة الإلكترونية جنب الفاتورة — نص ولون من نفس التوكنز.</summary>
    public string EtaState { get; }
    public string EtaTone { get; }
    public string EtaUuid { get; }
    public string EtaSentAt { get; }
    public string EtaError { get; }
    public bool EtaHasError { get; }

    /// <summary>اختيار الفاتورة لطباعة دفعة واحدة.</summary>
    public bool IsSelected { get; set; }
}

/// <summary>Sales screen: invoice list, summary strip, filters and paging.</summary>
public sealed partial class SalesViewModel : ObservableObject
{
    private const int PageSize = 10;

    private readonly SalesService _sales;
    private readonly AllamErp.Shared.IClock _clock;
    private readonly AllamErp.Wpf.Services.DocumentShareService? _share;
    private readonly AllamErp.Application.Abstractions.IEtaInvoicingService _eta;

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

    /// <summary>تأخير البحث ٢٠٠ مللي (بند ٨٢) — مفيش استعلام على كل حرف.</summary>
    private readonly AllamErp.Wpf.Services.Debouncer _searchDebounce = new();

    public SalesViewModel(SalesService sales, AllamErp.Shared.IClock clock,
        AllamErp.Application.Services.SettingsService settings,
        AllamErp.Application.Abstractions.IEtaInvoicingService eta)
    {
        _sales = sales;
        _clock = clock;
        _eta = eta;
        _share = new AllamErp.Wpf.Services.DocumentShareService(settings);
    }

    [ObservableProperty] private string printMessage = string.Empty;

    /// <summary>الشاشة بتسمع الحدث ده عشان تحط المؤشر في مربع البحث (Ctrl+F).</summary>
    public event EventHandler? SearchFocusRequested;
    [ObservableProperty] private InvoiceRowItem? selectedRow;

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

            // حالة الفاتورة الإلكترونية بتتجاب مرة واحدة لكل صفحة — مش استعلام لكل صف.
            var etaStatuses = await _eta.GetStatusesAsync(page.Rows.Select(row => row.Id).ToList());

            Rows.Clear();
            foreach (var row in page.Rows)
            {
                Rows.Add(new InvoiceRowItem(row, etaStatuses.GetValueOrDefault(row.Id)));
            }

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
            OnPropertyChanged(nameof(HasMore));
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void OpenInvoice() => AllamErp.Wpf.Navigation.ShellNavigation.Show("Invoice");

    /// <summary>Ctrl+N — فاتورة جديدة.</summary>
    [RelayCommand]
    private void NewInvoice() => AllamErp.Wpf.Navigation.ShellNavigation.Show("InvoiceEditor");

    /// <summary>Ctrl+D — نسخ الفاتورة المحددة في محرر جديد (بند ١٠٣).</summary>
    [RelayCommand]
    private void CopySelected()
    {
        if (SelectedRow is null)
        {
            PrintMessage = "اختار فاتورة الأول";
            return;
        }

        AllamErp.Wpf.Navigation.InvoiceDraftHandoff.CopyFromInvoiceNumber = SelectedRow.Number;
        AllamErp.Wpf.Navigation.ShellNavigation.Show("InvoiceEditor");
    }

    /// <summary>Ctrl+Enter — طباعة الفواتير المعلّمة، كل فاتورة في ملف لوحدها (بند ١١٦).</summary>
    [RelayCommand]
    private async Task PrintSelectedAsync()
    {
        var selected = Rows.Where(r => r.IsSelected).ToList();
        if (selected.Count == 0)
        {
            PrintMessage = "علّم الفواتير اللي عايز تطبعها من المربع اللي على الشمال";
            return;
        }

        if (_share is null)
        {
            PrintMessage = "تعذر تجهيز الطباعة";
            return;
        }

        var printed = 0;
        string? firstPath = null;
        foreach (var row in selected)
        {
            var path = await _share.ExportPdfAsync($"فاتورة {row.Number}", row.Customer, new[]
            {
                new AllamErp.Infrastructure.Reporting.ExportSection($"فاتورة {row.Number}", new[]
                {
                    new AllamErp.Infrastructure.Reporting.ExportColumn("البيان", 2f),
                    new AllamErp.Infrastructure.Reporting.ExportColumn("القيمة", 1f, true)
                }, new[]
                {
                    new[] { "العميل", row.Customer },
                    new[] { "التاريخ", row.Date },
                    new[] { "عدد الأصناف", row.Items },
                    new[] { "الإجمالي", row.Total },
                    new[] { "المحصّل", row.Paid },
                    new[] { "المتبقي", row.Remaining }
                }, Array.Empty<string>())
            }, false, AllamErp.Wpf.Services.DocumentShareService.PrintPathFor($"فاتورة-{row.Number}"));

            printed++;
            firstPath ??= path;
        }

        PrintMessage = $"اتجهّز {printed} ملف في مجلد الطباعة";
        if (firstPath is not null) AllamErp.Wpf.Services.DocumentShareService.Open(firstPath);
    }

    /// <summary>فيه صفوف لسه ما اتحملتش — زرار «حمّل المزيد» بيظهر عليه (بند ٧١).</summary>
    public bool HasMore => _total > Rows.Count;

    /// <summary>بيحمّل الصفحة اللي بعدها ويضيفها تحت — من غير ما يمسح اللي متحمّل.</summary>
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (!HasMore) return;

        var today = _clock.Today;
        var from = new DateOnly(today.Year, today.Month, 1);
        var next = await _sales.ListInvoicesPagedAsync(from, today, StatusKey, SearchText,
            new AllamErp.Shared.PageRequest(_page + 1, PageSize));

        var moreStatuses = await _eta.GetStatusesAsync(next.Items.Select(row => row.Id).ToList());
        foreach (var row in next.Items)
        {
            Rows.Add(new InvoiceRowItem(row, moreStatuses.GetValueOrDefault(row.Id)));
        }
        _page = next.Page;
        _total = next.TotalCount;
        PageLabel = _page.ToString("N0", CultureInfo.InvariantCulture);
        PageInfo = $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {_total.ToString("N0", CultureInfo.InvariantCulture)} فاتورة";
        OnPropertyChanged(nameof(HasMore));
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

    /// <summary>حالة الفاتورة الإلكترونية لفاتورة واحدة + إعادة الإرسال — من نفس صف الفاتورة.</summary>
    [RelayCommand]
    private async Task OpenEtaStatusAsync(InvoiceRowItem? row)
    {
        if (row is null) return;
        AllamErp.Wpf.Views.EtaInvoiceWindow.Open(null, _eta, row.InvoiceId, row.Number);
        await LoadAsync();
    }

    [RelayCommand]
    private void FocusSearch() => SearchFocusRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private async Task RefreshListAsync() => await LoadAsync();

    /// <summary>بند ٨٢: البحث بيتأخر ٢٠٠ مللي وبيبدأ من حرفين — والفلتر نفسه على السيرفر.</summary>
    partial void OnSearchTextChanged(string value)
    {
        if (value.Length > 0 && value.Length < AllamErp.Wpf.Services.Debouncer.MinimumLength) return;
        _searchDebounce.Run(async () =>
        {
            _page = 1;
            await ReloadAsync();
        });
    }

    partial void OnStatusFilterChanged(string value) => _ = ReloadAsync();

    private async Task ReloadAsync()
    {
        _page = 1;
        await LoadAsync();
    }
}
