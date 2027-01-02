using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed partial class PurchaseRowItem : ObservableObject
{
    public PurchaseRowItem(PurchaseScreenRow row)
    {
        Id = row.Id;
        Number = row.Number;
        Supplier = row.Supplier;
        OrderDate = row.OrderDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        ExpectedDate = row.ExpectedDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
        Total = MoneyFormat.Amount(row.Total);
        Remaining = MoneyFormat.Amount(row.RemainingValue);
        HasRemaining = row.IsPartiallySupplied;
        Lines = row.Lines.ToString("N0", CultureInfo.InvariantCulture);
        IsLate = row.IsLate;
        IsOpen = row.IsOpen;
        (Status, PillBackground, PillForeground) = row.Status switch
        {
            "received" => ("مستلم", "#EAF2ED", "#0B4A38"),
            "partially_received" => ("مستلم جزئيًا", "#F7EDD6", "#B07A1E"),
            "cancelled" => ("ملغي", "#EFE6D5", "#5A5145"),
            "draft" => ("مسودة", "#EFE6D5", "#5A5145"),
            _ => row.IsLate ? ("متأخر", "#F7E3DC", "#A84A32") : ("مفتوح", "#E7EEF6", "#2E5A87")
        };
    }

    public int Id { get; }
    public string Number { get; }
    public string Supplier { get; }
    public string OrderDate { get; }
    public string ExpectedDate { get; }
    public string Total { get; }
    public string Remaining { get; }
    public bool HasRemaining { get; }
    public string Lines { get; }
    public string Status { get; }
    public bool IsLate { get; }
    public bool IsOpen { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }

    /// <summary>تحديد الأمر للإجراءات الجماعية.</summary>
    [ObservableProperty] private bool isSelected;

    public string AutomationName =>
        $"أمر {Number} — {Supplier} — {Total} ج.م — {Status}" + (HasRemaining ? $" — متبقي {Remaining}" : string.Empty);
}

/// <summary>خيار مورد في فلتر المشتريات.</summary>
public sealed record SupplierFilterOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// المشتريات: فلتر المورد والحالة والفترة مع عدّاد نتائج، وكروت ملخص (مشتريات الشهر،
/// المستحق للموردين، الأوامر المفتوحة)، والمتبقي لكل أمر، وإجراءات جماعية بتأكيد.
/// </summary>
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
    private readonly AllamErp.Wpf.Services.PaperPrintService _paper;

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
    [ObservableProperty] private string searchText = UiState.Get("purchases.search");
    [ObservableProperty] private string statusFilter = "الكل";
    [ObservableProperty] private SupplierFilterOption? supplierFilter;
    [ObservableProperty] private string fromDate;
    [ObservableProperty] private string toDate;
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string monthTotalLabel = "—";
    [ObservableProperty] private string monthCountLabel = "—";
    [ObservableProperty] private string payableLabel = "—";
    [ObservableProperty] private string openCountLabel = "—";
    [ObservableProperty] private string openValueLabel = "—";
    [ObservableProperty] private string lateLabel = "—";
    [ObservableProperty] private string pageLabel = "1";
    [ObservableProperty] private string pageInfo = string.Empty;
    [ObservableProperty] private string resultsLabel = "0 نتيجة";
    [ObservableProperty] private string monthLabel = string.Empty;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    private int _page = 1;
    private int _total;

    public PurchasesViewModel(PurchasesQueryService purchases, AllamErp.Shared.IClock clock,
        AllamErp.Wpf.Services.PaperPrintService paper)
    {
        _purchases = purchases;
        _clock = clock;
        _paper = paper;
        var today = _clock.Today;
        MonthLabel = $"{ArabicMonths[today.Month - 1]} {today.Year.ToString(CultureInfo.InvariantCulture)}";

        // الفترة الافتراضية: الشهر الحالي — وبتفضل محفوظة بعد كده.
        fromDate = UiState.Get("purchases.from", new DateOnly(today.Year, today.Month, 1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture));
        toDate = UiState.Get("purchases.to", today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture));
    }

    public ObservableCollection<PurchaseRowItem> Rows { get; } = new();
    public ObservableCollection<string> StatusOptions { get; } = new()
        { "الكل", "مسودة", "مفتوح", "مستلم جزئيًا", "مستلم", "ملغي" };
    public ObservableCollection<SupplierFilterOption> Suppliers { get; } = new()
        { new SupplierFilterOption(0, "كل الموردين") };

    public int SelectedCount => Rows.Count(r => r.IsSelected);

    public bool HasSelection => SelectedCount > 0;

    /// <summary>كل الأوامر محددة؟ (تشيك بوكس رأس العمود بتعرض الحالة دي).</summary>
    public bool AllSelected => Rows.Count > 0 && SelectedCount == Rows.Count;

    private string? StatusKey => StatusFilter switch
    {
        "مسودة" => "draft",
        "مفتوح" => "issued",
        "مستلم جزئيًا" => "partially_received",
        "مستلم" => "received",
        "ملغي" => "cancelled",
        _ => null
    };

    /// <summary>تحميل واحد بس في المرة — نفس الـDbContext مايستحملش عمليتين مع بعض.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);

    /// <summary>تعيين المورد من داخل LoadAsync — التحميل شغّال بالفعل، فمفيش تحميل تاني.</summary>
    private bool _suppressSupplierReload;

    public async Task LoadAsync()
    {
        await _gate.WaitAsync();
        IsLoading = true;
        try
        {
            if (Suppliers.Count == 1)
            {
                var suppliers = await _purchases.SupplierListAsync();
                foreach (var supplier in suppliers) Suppliers.Add(new SupplierFilterOption(supplier.Id, supplier.Name));

                // الحارس: تعيين المورد بيفجّر OnSupplierFilterChanged اللي بيعيد التحميل من أوله —
                // يعني نفس الشاشة كانت بتتحمّل مرتين في كل فتحة أولى.
                _suppressSupplierReload = true;
                try
                {
                    SupplierFilter = Suppliers[0];
                }
                finally
                {
                    _suppressSupplierReload = false;
                }
            }

            var page = await _purchases.ScreenAsync(new PurchaseScreenFilter(SearchText, StatusKey,
                SupplierFilter?.Id is > 0 ? SupplierFilter.Id : null, ParseDate(FromDate), ParseDate(ToDate),
                _page, PageSize));

            Rows.Clear();
            foreach (var row in page.Rows)
            {
                var item = new PurchaseRowItem(row);
                item.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(PurchaseRowItem.IsSelected))
                    {
                        OnPropertyChanged(nameof(SelectedCount));
                        OnPropertyChanged(nameof(HasSelection));
                        OnPropertyChanged(nameof(AllSelected));
                    }
                };
                Rows.Add(item);
            }

            _total = page.TotalCount;
            MonthTotalLabel = page.MonthTotal.ToString("N0", CultureInfo.InvariantCulture);
            MonthCountLabel = page.MonthCount.ToString("N0", CultureInfo.InvariantCulture);
            PayableLabel = page.SupplierPayable.ToString("N0", CultureInfo.InvariantCulture);
            OpenCountLabel = page.OpenCount.ToString("N0", CultureInfo.InvariantCulture);
            OpenValueLabel = page.OpenValue.ToString("N0", CultureInfo.InvariantCulture);
            LateLabel = page.LateCount.ToString("N0", CultureInfo.InvariantCulture);
            Subtitle = $"أوامر الشراء · {MonthLabel} · {page.MonthCount.ToString("N0", CultureInfo.InvariantCulture)} أمر · " +
                       $"{page.MonthTotal.ToString("N0", CultureInfo.InvariantCulture)} ج.م";

            var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
            PageLabel = _page.ToString("N0", CultureInfo.InvariantCulture);

            PageInfo = $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {QtyFormat.Value(_total)} أمر";
            ResultsLabel = $"{QtyFormat.Value(_total)} نتيجة";
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
            _gate.Release();
        }
    }

    private static DateOnly? ParseDate(string value) =>
        AppDate.TryParse(value, out DateOnly parsed) ? parsed : null;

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

    partial void OnSearchTextChanged(string value)
    {
        UiState.Set("purchases.search", value);
        AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), "PurchasesView");
    }

    partial void OnStatusFilterChanged(string value) => AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), "PurchasesView");

    partial void OnSupplierFilterChanged(SupplierFilterOption? value)
    {
        if (_suppressSupplierReload) return;
        AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), "PurchasesView");
    }

    partial void OnFromDateChanged(string value)
    {
        UiState.Set("purchases.from", value);
        AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), "PurchasesView");
    }

    partial void OnToDateChanged(string value)
    {
        UiState.Set("purchases.to", value);
        AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), "PurchasesView");
    }

    private async Task ReloadAsync()
    {
        _page = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private Task ThisMonthAsync()
    {
        var today = _clock.Today;
        fromDate = new DateOnly(today.Year, today.Month, 1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        toDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(FromDate));
        OnPropertyChanged(nameof(ToDate));
        return ReloadAsync();
    }

    [RelayCommand]
    private Task LastMonthAsync()
    {
        var today = _clock.Today;
        var first = new DateOnly(today.Year, today.Month, 1);
        fromDate = first.AddMonths(-1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        toDate = first.AddDays(-1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(FromDate));
        OnPropertyChanged(nameof(ToDate));
        return ReloadAsync();
    }

    [RelayCommand]
    private Task AllPeriodAsync()
    {
        fromDate = string.Empty;
        toDate = string.Empty;
        OnPropertyChanged(nameof(FromDate));
        OnPropertyChanged(nameof(ToDate));
        return ReloadAsync();
    }

    // ---------------- إجراءات جماعية ----------------

    [RelayCommand]
    private void SelectAll()
    {
        var select = SelectedCount != Rows.Count;
        foreach (var row in Rows) row.IsSelected = select;
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(AllSelected));
    }

    /// <summary>طباعة الأوامر المختارة: ملف واحد بكل أمر وسطوره.</summary>
    [RelayCommand]
    private async Task BulkPrintAsync()
    {
        HasMessage = false;
        var selected = Rows.Where(r => r.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Message = "حدّد أمر واحد على الأقل.";
            HasMessage = true;
            return;
        }

        if (!await Views.ConfirmDialog.AskAsync(null, "طباعة أوامر",
                $"هيتطبع {selected.Count.ToString("N0", CultureInfo.InvariantCulture)} أمر شراء في ملف واحد. نكمل؟",
                "اطبع")) return;

        // مستند مورد رسمي لكل أمر — مش تقرير جدول: ترويسة الشركة وبيانات المورد والبنود
        // وقبل الضريبة والضريبة والإجمالي، وصفحة لكل أمر في نفس الملف.
        try
        {
            var printed = await _paper.PrintPurchaseOrdersAsync(selected.Select(order => order.Id).ToList());
            if (printed.IsFailure)
            {
                Message = printed.Error.Message;
                HasMessage = true;
                return;
            }

            Message = $"اتحفظ ملف الأوامر: {printed.Value}";
            AllamErp.Wpf.Services.PrintService.Open(printed.Value);
        }
        catch (Exception ex)
        {
            Message = "تعذّرت الطباعة: " + AllamErp.Application.Services.FriendlyErrors.Message(ex);
        }

        HasMessage = true;
    }

    /// <summary>إلغاء الأوامر المختارة — بتأكيد بعدد الأوامر.</summary>
    [RelayCommand]
    private async Task BulkCancelAsync()
    {
        HasMessage = false;
        var selected = Rows.Where(r => r.IsSelected && r.IsOpen).ToList();
        if (selected.Count == 0)
        {
            Message = "حدّد أمر واحد على الأقل لسه مفتوح.";
            HasMessage = true;
            return;
        }

        if (!await Views.ConfirmDialog.AskAsync(null, "إلغاء أوامر شراء",
                $"هيتم إلغاء {selected.Count.ToString("N0", CultureInfo.InvariantCulture)} أمر شراء: " +
                string.Join("، ", selected.Select(r => r.Number)) + ". نكمل؟",
                "إلغاء الأوامر", danger: true)) return;

        var cancelled = await _purchases.CancelOrdersAsync(selected.Select(r => r.Id).ToList());
        Message = cancelled == selected.Count
            ? $"اتلغى {cancelled.ToString("N0", CultureInfo.InvariantCulture)} أمر."
            : $"اتلغى {cancelled.ToString("N0", CultureInfo.InvariantCulture)} من {selected.Count.ToString("N0", CultureInfo.InvariantCulture)} أمر — الباقي كان مستلم أو ملغي.";
        HasMessage = true;
        await LoadAsync();
    }

    /// <summary>الاستلام محتاج كميات لكل سطر، فبيفتح شاشة الاستلام على أول أمر مختار.</summary>
    [RelayCommand]
    private void BulkReceive()
    {
        HasMessage = false;
        var selected = Rows.Where(r => r.IsSelected && r.IsOpen).ToList();
        if (selected.Count == 0)
        {
            Message = "حدّد أمر مفتوح للاستلام.";
            HasMessage = true;
            return;
        }

        UiState.Set("receipt.orderId", selected[0].Id.ToString(CultureInfo.InvariantCulture));
        AllamErp.Wpf.Navigation.ShellNavigation.Show("GoodsReceiptEntry");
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
