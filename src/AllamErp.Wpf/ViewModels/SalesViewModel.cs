using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class InvoiceRowItem
{
    public InvoiceRowItem(InvoiceListRow row)
    {
        Number = row.Number;
        Customer = row.CustomerName;
        Date = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Items = row.ItemsCount.ToString("N0", CultureInfo.InvariantCulture);
        Total = MoneyFormat.Plain(row.Total);
        Paid = MoneyFormat.Plain(row.Paid);
        Remaining = row.Remaining.ToString("N0", CultureInfo.InvariantCulture);
        // نفس قاعدة الكارت: متبقي موجب وتاريخ الاستحقاق فات — مش أي فاتورة عليها متبقي.
        IsOverdue = row.Overdue;
        // اللون من التوكنز حسب الحالة، فبيفضل مقروء في الوضع الليلي
        (Status, StatusTone) = row.Status switch
        {
            "paid" => ("مسدد", "success"),
            "partially_paid" => ("مسدد جزئيًا", "warning"),
            "cancelled" => ("ملغي", "neutral"),
            _ => ("غير مسدد", "danger")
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
    public string StatusTone { get; }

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

    [ObservableProperty] private bool isLoading;

    /// <summary>
    /// أول تحميل ناجح خلص؟ قبل كده مفيش أرقام على الشاشة، فالهيكل الرمادي هو اللي بيتعرض؛ وبعديه
    /// أي تحميل تاني «تحديث» فوق أرقام موجودة — لازم تبان قديمة لحد ما الجديدة توصل.
    /// </summary>
    private bool _hasLoadedOnce;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    // ---------------- علامة التحميل متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة ----------------

    /// <summary>
    /// مدة التأخير البصري قبل ما الهيكل أو العلامة يظهروا: الشاشة اللي بتحمّل في أقل من كده
    /// مش بتشوف ومضة خالص — والبطيئة بس هي اللي بتشوف العلامة.
    /// </summary>
    private const int VisualDelayMs = 180;

    private bool _showLoadingVisual;
    private int _visualToken;

    partial void OnIsLoadingChanged(bool value)
    {
        if (value)
        {
            var token = ++_visualToken;
            _ = ShowLoadingVisualAfterDelayAsync(token);
            return;
        }

        _visualToken++;
        SetLoadingVisual(false);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && IsLoading) SetLoadingVisual(true);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    /// <summary>التحميل نجح وطلع بيانات — من هنا ورايح أي تحميل تاني «تحديث».</summary>
    private void MarkLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusFilter = "الكل";
    [ObservableProperty] private string totalLabel = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string collectedLabel = "—";
    [ObservableProperty] private string outstandingLabel = "—";
    [ObservableProperty] private string overdueLabel = "—";
    [ObservableProperty] private string collectedHint = string.Empty;
    [ObservableProperty] private string outstandingHint = string.Empty;
    [ObservableProperty] private string overdueHint = string.Empty;
    [ObservableProperty] private string totalHint = string.Empty;

    /// <summary>
    /// سطر تحت «إجمالي الفواتير»: منها ضريبة كذا · صافي المبيعات كذا.
    /// الرقم الكبير شامل الضريبة (اللي بيتحصّل)، والصافي هو إيراد البيع —
    /// والاتنين بيتحسبوا مرة واحدة في <c>SalesSummary</c> مش هنا ولا في الـXAML.
    /// </summary>
    [ObservableProperty] private string totalTaxNetHint = string.Empty;
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string pageLabel = "1";
    [ObservableProperty] private string pageInfo = string.Empty;
    [ObservableProperty] private string pageCount = string.Empty;

    private int _page = 1;
    private int _total;

    // ---- التصفية المتقدمة (مدى الإجمالي + اللي عليه متبقي)
    [ObservableProperty] private bool isAdvancedOpen;
    [ObservableProperty] private string minTotalText = string.Empty;
    [ObservableProperty] private string maxTotalText = string.Empty;
    /// <summary>مدى الفترة (نصّي زي شاشة التحصيل) — الافتراضي أول الشهر → النهارده.</summary>
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private bool remainingOnly;
    [ObservableProperty] private string advancedSummary = string.Empty;
    [ObservableProperty] private bool hasAdvanced;

    /// <summary>تأخير البحث ٢٠٠ مللي (بند ٨٢) — مفيش استعلام على كل حرف.</summary>
    private readonly AllamErp.Wpf.Services.Debouncer _searchDebounce = new();

    public SalesViewModel(SalesService sales, AllamErp.Shared.IClock clock,
        AllamErp.Application.Services.SettingsService settings)
    {
        _sales = sales;
        _clock = clock;
        _share = new AllamErp.Wpf.Services.DocumentShareService(settings);

        var today = clock.Today;
        fromDate = new DateOnly(today.Year, today.Month, 1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        toDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    [ObservableProperty] private string printMessage = string.Empty;

    /// <summary>الشاشة بتسمع الحدث ده عشان تحط المؤشر في مربع البحث (Ctrl+F).</summary>
    public event EventHandler? SearchFocusRequested;
    [ObservableProperty] private InvoiceRowItem? selectedRow;

    public ObservableCollection<InvoiceRowItem> Rows { get; } = new();
    public ObservableCollection<string> StatusOptions { get; } = new() { "الكل", "مسدد", "مسدد جزئيًا", "غير مسدد" };

    /// <summary>
    /// الفترة اللي البيانات المعروضة عليها فعلًا. البيل في التولبار كان مكتوب فيه «ديسمبر 2026»
    /// بالإيد، والفلتر بيروح لأول الشهر الحالي — فالرقم اللي المستخدم بيشوفه ماكانش بيوصف اللي قدامه.
    /// </summary>
    public string PeriodLabel
    {
        get
        {
            var today = _clock.Today;
            var from = DateOnly.TryParseExact(FromDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsedFrom) ? parsedFrom : new DateOnly(today.Year, today.Month, 1);
            var to = DateOnly.TryParseExact(ToDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsedTo) ? parsedTo : today;
            return $"{AppDate.Short(from)} — {AppDate.Short(to)}";
        }
    }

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

            // الفترة من الحقلين، ولو النص مش مفهوم بترجع لنفس الافتراضي القديم (أول الشهر → النهارده).
            var from = DateOnly.TryParseExact(FromDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsedFrom)
                ? parsedFrom
                : new DateOnly(today.Year, today.Month, 1);
            var to = DateOnly.TryParseExact(ToDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsedTo)
                ? parsedTo
                : today;

            var page = await _sales.SalesOverviewAsync(from, to, StatusKey, SearchText, _page, PageSize,
                cancellationToken: default, minTotal: ParseAmount(MinTotalText), maxTotal: ParseAmount(MaxTotalText),
                remainingOnly: RemainingOnly);

            Rows.Clear();
            foreach (var row in page.Rows) Rows.Add(new InvoiceRowItem(row));

            _total = page.TotalCount;
            var s = page.Summary;
            TotalLabel = MoneyFormat.Plain(s.Total);
            CollectedLabel = s.Collected.ToString("N0", CultureInfo.InvariantCulture);
            OutstandingLabel = s.Outstanding.ToString("N0", CultureInfo.InvariantCulture);
            OverdueLabel = MoneyFormat.Plain(s.Overdue);

            TotalTaxNetHint =
                $"منها ضريبة: {MoneyFormat.Plain(s.Tax)} · " +
                $"صافي المبيعات: {MoneyFormat.Plain(s.Net)}";

            var rate = s.Total <= 0 ? 0 : (int)Math.Round(s.Collected / s.Total * 100);
            TotalHint = $"{s.InvoiceCount.ToString("N0", CultureInfo.InvariantCulture)} فاتورة";
            CollectedHint = $"{ArFormat.Percent(rate, "N0")} من الإجمالي";
            OutstandingHint = $"{s.OpenCount.ToString("N0", CultureInfo.InvariantCulture)} فاتورة مفتوحة";
            OverdueHint = $"{QtyFormat.Value(s.OverdueCount)} فاتورة تجاوزت المهلة";
            Subtitle = $"فواتير البيع · {today.ToString("MMMM yyyy", new CultureInfo("ar-EG"))} · " +
                       $"{s.InvoiceCount.ToString("N0", CultureInfo.InvariantCulture)} فاتورة";

            var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
            PageLabel = _page.ToString("N0", CultureInfo.InvariantCulture);
            PageInfo = $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {_total.ToString("N0", CultureInfo.InvariantCulture)} فاتورة";
            PageCount = $"{pages.ToString("N0", CultureInfo.InvariantCulture)} صفحة";
            OnPropertyChanged(nameof(HasMore));
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void OpenInvoice() => AllamErp.Wpf.Navigation.ShellNavigation.Show("Invoice");

    /// <summary>«تصدير» — كل الفواتير المطابقة للفلتر (مش الصفحة المعروضة بس) بنفس أعمدة الشاشة.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        var today = _clock.Today;
        var from = new DateOnly(today.Year, today.Month, 1);
        var page = await _sales.SalesOverviewAsync(from, today, StatusKey, SearchText, 1, 5000);

        var columns = new List<AllamErp.Infrastructure.Reporting.ExportColumn>
        {
            new("رقم الفاتورة", 1.2f),
            new("العميل", 2f),
            new("التاريخ", 0.9f),
            new("الأصناف", 0.7f, true),
            new("الإجمالي", 1f, true),
            new("المدفوع", 1f, true),
            new("المتبقي", 1f, true),
            new("الحالة", 1f)
        };

        var rows = page.Rows.Select(row => (IReadOnlyList<string>)new[]
        {
            row.Number,
            row.CustomerName,
            row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            row.ItemsCount.ToString("N0", CultureInfo.InvariantCulture),
            row.Total.ToString("N2", CultureInfo.InvariantCulture),
            row.Paid.ToString("N2", CultureInfo.InvariantCulture),
            row.Remaining.ToString("N2", CultureInfo.InvariantCulture),
            StatusLabel(row.Status)
        }).ToList();

        var s = page.Summary;
        var summary = new[]
        {
            $"فواتير: {QtyFormat.Plain(page.TotalCount)}",
            $"الإجمالي: {ArFormat.Number(s.Total, "N2")} ج.م",
            $"المحصّل: {ArFormat.Number(s.Collected, "N2")} ج.م",
            $"المتبقي: {ArFormat.Number(s.Outstanding, "N2")} ج.م"
        };

        var results = AllamErp.Wpf.Services.ScreenExporter.ExportAll("فواتير البيع", columns, rows, summary);
        AllamErp.Wpf.Navigation.ShellNavigation.Toast(results.All(r => r.Ok)
            ? "اتحفظت 3 ملفات: Excel و PDF و Word"
            : results.First(r => !r.Ok).Message);
    }

    /// <summary>نفس تعريب الحالة اللي على الشاشة، عشان التصدير يطابقها.</summary>
    private static string StatusLabel(string status) => status switch
    {
        "paid" => "مسدد",
        "partially_paid" => "مسدد جزئيًا",
        "cancelled" => "ملغي",
        _ => "غير مسدد"
    };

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
            new AllamErp.Shared.PageRequest(_page + 1, PageSize),
            minTotal: ParseAmount(MinTotalText), maxTotal: ParseAmount(MaxTotalText), remainingOnly: RemainingOnly);

        foreach (var row in next.Items) Rows.Add(new InvoiceRowItem(row));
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

    // فلتر الإجمالي/المتبقي: الأرقام العربية تتقري، والخانة الفاضية = مفيش فلتر.
    private static decimal? ParseAmount(string text) =>
        string.IsNullOrWhiteSpace(text) ? null
            : AllamErp.Shared.ArabicInput.TryNumber(text, out var value) ? value : null;

    /// <summary>«تصفية متقدمة»: بتفتح بانل فلتر الإجمالي والمتبقي.</summary>
    [RelayCommand]
    private void ToggleAdvanced() => IsAdvancedOpen = !IsAdvancedOpen;

    [RelayCommand]
    private async Task ApplyAdvancedAsync()
    {
        var min = ParseAmount(MinTotalText);
        var max = ParseAmount(MaxTotalText);
        HasAdvanced = min is not null || max is not null || RemainingOnly;
        AdvancedSummary = HasAdvanced
            ? $"مفلتر متقدم: {(min is decimal from ? $"من {(from).ToString("N0", CultureInfo.InvariantCulture)} " : string.Empty)}" +
              $"{(max is decimal to ? $"لـ {(to).ToString("N0", CultureInfo.InvariantCulture)} " : string.Empty)}" +
              $"{(RemainingOnly ? "· عليه متبقي" : string.Empty)}"
            : string.Empty;

        _page = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ClearAdvancedAsync()
    {
        MinTotalText = string.Empty;
        MaxTotalText = string.Empty;
        RemainingOnly = false;
        HasAdvanced = false;
        AdvancedSummary = string.Empty;
        _page = 1;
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

    partial void OnStatusFilterChanged(string value) => AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), "SalesView");
    partial void OnFromDateChanged(string value)
    {
        OnPropertyChanged(nameof(PeriodLabel));
        AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), "SalesView");
    }

    partial void OnToDateChanged(string value)
    {
        OnPropertyChanged(nameof(PeriodLabel));
        AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), "SalesView");
    }

    private async Task ReloadAsync()
    {
        _page = 1;
        await LoadAsync();
    }
}
