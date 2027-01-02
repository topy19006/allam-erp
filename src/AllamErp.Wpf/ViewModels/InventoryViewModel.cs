using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class InventoryRowItem
{
    public InventoryRowItem(InventoryRow row)
    {
        Sku = row.Sku;
        Name = row.Name;
        Warehouse = row.Warehouse;
        Unit = row.Unit;
        QtyValue = row.Qty;
        MinQtyValue = row.MinQty;
        Qty = row.Qty.ToString("N0", CultureInfo.InvariantCulture);
        MinLabel = row.MinQty.ToString("N0", CultureInfo.InvariantCulture);
        AvgCost = MoneyFormat.Amount(row.AvgCost);
        Value = row.Value.ToString("N0", CultureInfo.InvariantCulture);
        Status = row.Status;
        // «مفيش حد أدنى محدد» مش حالة نقص: الرصيد موجود، اللي ناقص هو الحد نفسه.
        IsLow = row.Status is ItemStockStatus.LowLabel or ItemStockStatus.OutOfStockLabel;

        // لون الرصيد: أحمر تحت الحد، برتقالي قريب منه (أقل من ١٢٠٪ من الحد)، عادي غير كده.
        Level = row.Qty <= 0m || (row.MinQty > 0m && row.Qty < row.MinQty)
            ? "below"
            : row.MinQty > 0m && row.Qty < row.MinQty * 1.2m
                ? "near"
                : "ok";

        (PillBackground, PillForeground) = row.Status switch
        {
            "منعدم" or ItemStockStatus.OutOfStockLabel => ("#F7E3DC", "#A84A32"),
            ItemStockStatus.LowLabel => ("#F7EDD6", "#B07A1E"),
            ItemStockStatus.NoMinimumLabel => ("#EEF1F4", "#5A6472"),
            _ => ("#EAF2ED", "#0B4A38")
        };
    }

    public string Sku { get; }
    public string Name { get; }
    public string Warehouse { get; }
    public string Unit { get; }
    public string Qty { get; }
    public decimal QtyValue { get; }
    public decimal MinQtyValue { get; }
    public string MinLabel { get; }
    public string AvgCost { get; }
    public string Value { get; }
    public string Status { get; }
    public bool IsLow { get; }

    /// <summary>below = تحت الحد، near = قريب من الحد، ok = طبيعي.</summary>
    public string Level { get; }

    public string LevelHint => Level switch
    {
        "below" => $"الرصيد {Qty} تحت الحد الأدنى {MinLabel}",
        "near" => $"الرصيد {Qty} قريب من الحد الأدنى {MinLabel}",
        _ => $"الرصيد {Qty}"
    };

    public string PillBackground { get; }
    public string PillForeground { get; }
}

/// <summary>Inventory screen: filters, stock rows, summary strip and paging.</summary>
public sealed partial class InventoryViewModel : ObservableObject
{
    private const int PageSize = 12;
    private const string SearchKey = "inventory.items.search";

    private readonly InventoryQueryService _service;
    private readonly AllamErp.Wpf.Services.DocumentShareService _share;

    [ObservableProperty] private string searchText = UiState.Get(SearchKey);
    [ObservableProperty] private string statusFilter = "الكل";
    [ObservableProperty] private string warehouseFilter = "كل المخازن";
    [ObservableProperty] private bool isLoading;

    /// <summary>
    /// أول تحميل خلص؟ قبل كده مفيش أرقام على الشاشة، فالهيكل الرمادي هو اللي بيتعرض؛ وبعديه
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

    /// <summary>
    /// التحميل نجح وطلع بيانات — من هنا ورايح أي تحميل تاني «تحديث». الفشل مش «تحديث»:
    /// شاشة من غير بيانات لازم تفضل على الهيكل الرمادي، لأن ستارة «الأرقام دي من آخر تحديث»
    /// على شاشة فاضية كذب.
    /// </summary>
    protected void MarkLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    [ObservableProperty] private string summaryItems = "0";
    [ObservableProperty] private string summaryValue = "0";
    [ObservableProperty] private string summaryLow = "0";

    /// <summary>أصناف من غير حد أدنى متسجل — بتتعرض جنب «تحت الحد» عشان الرقم مايبقاش مضلّل.</summary>
    [ObservableProperty] private string summaryNoMinimum = "—";
    [ObservableProperty] private string summaryUpdated = "—";
    [ObservableProperty] private string pageLabel = "1";
    [ObservableProperty] private string pageInfo = string.Empty;
    [ObservableProperty] private string pageCount = string.Empty;
    [ObservableProperty] private bool hasRows = true;
    [ObservableProperty] private string summarySubtitle = string.Empty;
    // ---- التصفية المتقدمة
    [ObservableProperty] private bool isAdvancedOpen;
    [ObservableProperty] private string minQtyText = string.Empty;
    [ObservableProperty] private string maxQtyText = string.Empty;
    [ObservableProperty] private bool belowMinimumOnly;
    [ObservableProperty] private string advancedSummary = string.Empty;
    [ObservableProperty] private bool hasAdvanced;

    [ObservableProperty] private string? exportMessage;
    [ObservableProperty] private bool hasExportMessage;

    private int _page = 1;
    private int _total;

    private readonly AllamErp.Wpf.Services.IItemEditorDialog _itemEditor;

    public InventoryViewModel(InventoryQueryService service, AllamErp.Wpf.Services.DocumentShareService share,
        AllamErp.Wpf.Services.IItemEditorDialog itemEditor)
    {
        _service = service;
        _share = share;
        _itemEditor = itemEditor;

        // أي تغيير في فلتر (أو في حالة التحميل) بيغيّر رسالة الحالة الفاضية وزرارها،
        // فبنبلّغ من مكان واحد بدل ما كل setter يفتكر.
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SearchText) or nameof(StatusFilter) or nameof(WarehouseFilter)
                or nameof(HasAdvanced) or nameof(IsLoading))
            {
                OnPropertyChanged(nameof(HasFilter));
                OnPropertyChanged(nameof(ClearFilterText));
                OnPropertyChanged(nameof(ShowEmpty));
            }
        };
    }

    public ObservableCollection<InventoryRowItem> Rows { get; } = new();
    // نفس أسماء الحالات اللي الشاشة بتعرضها — من التعريف الواحد، مش قايمة مكتوبة هنا.
    public ObservableCollection<string> StatusOptions { get; } = BuildStatusOptions();

    private static ObservableCollection<string> BuildStatusOptions()
    {
        var options = new ObservableCollection<string> { "الكل" };
        foreach (var label in ItemStockStatus.AllLabels) options.Add(label);
        return options;
    }
    public ObservableCollection<string> WarehouseOptions { get; } = new() { "كل المخازن" };

    /// <summary>معرّف المخزن لكل اسم في القائمة — الفلتر بيمشي على المعرّف مش على الاسم.</summary>
    private readonly Dictionary<string, int> _warehouseIds = new(StringComparer.Ordinal);

    /// <summary>زر المسح جوه مربع البحث بيبان لما يكون فيه كلام مكتوب.</summary>
    public bool HasSearch => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>
    /// فلتر شغال فعلاً (بحث/حالة/مخزن/تصفية متقدمة) — الحالة الفاضية بتفرّق بيه بين
    /// «مفيش أصناف لسه» و«فيه فلتر مخبي النتايج»، ومحمد لازم يعرف المشكلة في بياناته ولا في فلتر.
    /// </summary>
    public bool HasFilter => !string.IsNullOrWhiteSpace(SearchText)
        || StatusFilter != "الكل"
        || (WarehouseFilter is not null && WarehouseFilter != "كل المخازن")
        || HasAdvanced;

    /// <summary>نص زرار الحالة الفاضية — فاضي لما مفيش فلتر، فالزرار يختفي بدل ما يبان وهو مالوش لازمة.</summary>
    public string ClearFilterText => HasFilter ? "امسح الفلتر" : string.Empty;

    /// <summary>مفيش صفوف بعد ما التحميل خلص — أثناء التحميل الهيكل الرمادي هو اللي بيغطي الشاشة.</summary>
    public bool ShowEmpty => _hasLoadedOnce && !IsLoading && Rows.Count == 0;

    /// <summary>
    /// دخول الشاشة: بتبدأ من الصفحة الأولى. قبل كده كانت الشاشة بترجع للصفحة اللي المستخدم
    /// سابها — ولو البيانات قلت أو الفلتر ضاق، الصفحة دي بتبقى فاضية والعداد لسه بيقول فيه أصناف.
    /// (ما ينفعش نصفّر الصفحة جوه LoadAsync نفسها: الترقيم بينادي LoadAsync بعد ما يزوّد الصفحة.)
    /// </summary>
    public Task EnterAsync()
    {
        _page = 1;
        return LoadAsync();
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            await LoadWarehousesAsync();

            var page = await _service.LoadAsync(BuildFilter(_page, PageSize));

            Rows.Clear();
            foreach (var row in page.Rows) Rows.Add(new InventoryRowItem(row));

            _total = page.TotalCount;
            HasRows = Rows.Count > 0;

            SummaryItems = page.Summary.ItemCount.ToString("N0", CultureInfo.InvariantCulture);
            SummaryValue = MoneyFormat.Plain(page.Summary.TotalValue);
            SummaryLow = page.Summary.BelowMinimum.ToString("N0", CultureInfo.InvariantCulture);
            SummaryNoMinimum = page.Summary.NoMinimumCount is null
                ? "—"
                : page.Summary.ItemCount == 0
                    ? "—"
                    : page.Summary.NoMinimumCount == 0
                        ? "كل الأصناف لها حد أدنى"
                        : $"{page.Summary.NoMinimumCount.Value.ToString("N0", CultureInfo.InvariantCulture)} من غير حد أدنى متسجل";
            SummaryUpdated = page.Summary.LastUpdate?.ToString("dd/MM/yyyy") ?? "—";

            var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
            PageLabel = _page.ToString("N0", CultureInfo.InvariantCulture);
            PageInfo = $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {_total.ToString("N0", CultureInfo.InvariantCulture)}";
            PageCount = $"{pages.ToString("N0", CultureInfo.InvariantCulture)} صفحة";
            // رقمين مش رقم واحد: «أصناف» = أصناف مميزة، و«أرصدة» = صفوف (صنف × مخزن).
            // قبل كده كان المعروض صفوف الأرصدة باسم «أصناف»، فالصنف في مخزنين بيتعدّ مرتين.
            SummarySubtitle = $"{page.Summary.ItemCount.ToString("N0", CultureInfo.InvariantCulture)} صنف · " +
                              $"{page.TotalCount.ToString("N0", CultureInfo.InvariantCulture)} رصيد في المخازن — " +
                              $"القيمة الدفترية {page.Summary.TotalValue.ToString("N0", CultureInfo.InvariantCulture)} ج.م · آخر تحديث {SummaryUpdated}";
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
            // الحالة الفاضية بتتحسب بعد ما التحميل يخلص: قبل كده الهيكل الرمادي هو اللي بيغطي الشاشة.
            OnPropertyChanged(nameof(ShowEmpty));
        }
    }

    /// <summary>بيقرأ المخازن مرة واحدة ويملا القائمة بأسمائها الحقيقية.</summary>
    private async Task LoadWarehousesAsync()
    {
        if (_warehouseIds.Count > 0) return;

        try
        {
            foreach (var warehouse in await _service.WarehousesAsync())
            {
                _warehouseIds[warehouse.Name] = warehouse.Id;
                WarehouseOptions.Add(warehouse.Name);
            }
        }
        catch (Exception ex)
        {
            // الفلتر بيفضل «كل المخازن»، بس ده معناه إن الأرقام على مخازن أقل من غير ما يقول —
            // فبنكتبها في اللوج وبانر الشاشة بدل ما تفضل مخفية.
            Serilog.Log.Warning(ex, "InventoryViewModel: قراءة المخازن للفلتر فشلت");
            ExportMessage = $"فلتر المخازن مش متاح دلوقتي — الأرقام على كل المخازن ({AllamErp.Application.Services.FriendlyErrors.Message(ex)})";
            HasExportMessage = true;
        }
    }

    /// <summary>فلتر واحد بيتبني منه التحميل والتصدير والطباعة — نفس الشروط في كل حاجة.</summary>
    private InventoryFilter BuildFilter(int page, int pageSize)
    {
        var status = StatusFilter == "الكل" ? null : StatusFilter;
        var warehouseId = WarehouseFilter is not null && _warehouseIds.TryGetValue(WarehouseFilter, out var id) ? id : (int?)null;
        return new InventoryFilter(SearchText, warehouseId, status, page, pageSize,
            ParseQty(MinQtyText), ParseQty(MaxQtyText), BelowMinimumOnly);
    }

    /// <summary>
    /// خانة فلتر الرصيد: **الفاضية معناها مفيش فلتر، مش صفر.**
    /// قبل كده كانت بتستخدم TryNumber اللي بيرجّع true بقيمة ٠ للنص الفاضي، فالخانتين
    /// الفاضيتين كانوا بيحطّوا فلتر «الرصيد = ٠ بالظبط» — يعني كل صنف رصيده أكبر من صفر
    /// كان بيتشال من شاشة الأصناف، والشاشة تطلع فاضية والفلتر في الواجهة شكله فاضي.
    /// </summary>
    public static decimal? ParseQtyFilter(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? null
            : AllamErp.Shared.ArabicInput.TryNumber(text, out var value) ? value : null;

    private static decimal? ParseQty(string text) => ParseQtyFilter(text);

    /// <summary>«تصفية متقدمة»: بتفتح بانل فلتر الرصيد.</summary>
    [RelayCommand]
    private void ToggleAdvanced() => IsAdvancedOpen = !IsAdvancedOpen;

    [RelayCommand]
    private async Task ApplyAdvancedAsync()
    {
        var min = ParseQty(MinQtyText);
        var max = ParseQty(MaxQtyText);
        HasAdvanced = min is not null || max is not null || BelowMinimumOnly;
        AdvancedSummary = HasAdvanced
            ? $"مفلتر متقدم: {(min is decimal from ? $"رصيد من {(from).ToString("N0", CultureInfo.InvariantCulture)} " : string.Empty)}" +
              $"{(max is decimal to ? $"لـ {(to).ToString("N0", CultureInfo.InvariantCulture)} " : string.Empty)}" +
              $"{(BelowMinimumOnly ? "· تحت الحد الأدنى" : string.Empty)}"
            : string.Empty;

        _page = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ClearAdvancedAsync()
    {
        MinQtyText = string.Empty;
        MaxQtyText = string.Empty;
        BelowMinimumOnly = false;
        HasAdvanced = false;
        AdvancedSummary = string.Empty;
        _page = 1;
        await LoadAsync();
    }

    partial void OnWarehouseFilterChanged(string value) => AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), "ItemsView");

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

    /// <summary>«امسح الفلتر» في الحالة الفاضية: بيرجّع الشاشة لكل الأصناف مش البحث بس.</summary>
    [RelayCommand]
    private async Task ClearAllFiltersAsync()
    {
        SearchText = string.Empty;
        StatusFilter = "الكل";
        WarehouseFilter = "كل المخازن";
        MinQtyText = string.Empty;
        MaxQtyText = string.Empty;
        BelowMinimumOnly = false;
        HasAdvanced = false;
        AdvancedSummary = string.Empty;
        IsAdvancedOpen = false;
        _page = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ClearSearchAsync()
    {
        SearchText = string.Empty;
        await ReloadAsync();
    }

    partial void OnSearchTextChanged(string value)
    {
        UiState.Set(SearchKey, value);
        OnPropertyChanged(nameof(HasSearch));
        AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), "ItemsView");
    }

    partial void OnStatusFilterChanged(string value) => AllamErp.Wpf.Services.UiTask.Fire(() => ReloadAsync(), "ItemsView");

    private async Task ReloadAsync()
    {
        _page = 1;
        await LoadAsync();
    }

    /// <summary>تصدير كل الأصناف المفلترة (مش الصفحة المعروضة بس) بنفس أعمدة الشاشة.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        var page = await _service.LoadAsync(BuildFilter(1, 5000));

        var columns = new List<ExportColumn>
        {
            new("الكود", 1f),
            new("الصنف", 2.4f),
            new("المخزن", 1.4f),
            new("الوحدة", 0.9f),
            new("الرصيد", 1f, true),
            new("الحد الأدنى", 1f, true),
            new("متوسط التكلفة", 1.2f, true),
            new("القيمة", 1.2f, true),
            new("الحالة", 1f)
        };

        var rows = page.Rows.Select(row => (IReadOnlyList<string>)new[]
        {
            row.Sku, row.Name, row.Warehouse, row.Unit,
            QtyFormat.Value(row.Qty),
            QtyFormat.Value(row.MinQty),
            row.AvgCost.ToString("N2", CultureInfo.InvariantCulture),
            row.Value.ToString("N2", CultureInfo.InvariantCulture),
            row.Status
        }).ToList();

        var summary = new[]
        {
            $"أصناف: {page.Summary.ItemCount.ToString("N0", CultureInfo.InvariantCulture)}",
            $"قيمة المخزون: {ArFormat.Number(page.Summary.TotalValue, "N2")} ج.م",
            $"تحت الحد الأدنى: {page.Summary.BelowMinimum.ToString("N0", CultureInfo.InvariantCulture)}"
        };

        // عمود التكلفة وقيمة المخزون مش بيتصدروا لمستخدم مش عنده صلاحية «يشوف التكلفة».
        if (!AllamErp.Wpf.Services.ScreenExporter.CanSeeCost())
        {
            (columns, rows) = AllamErp.Wpf.Services.ScreenExporter.WithoutCostColumns(columns, rows,
                "متوسط التكلفة", "القيمة");
            summary = summary.Where(line => !line.StartsWith("قيمة المخزون", StringComparison.Ordinal)).ToArray();
        }

        var result = AllamErp.Wpf.Services.ScreenExporter.ExportAll("أصناف المخزون", columns, rows, summary);
        ExportMessage = (result.All(r => r.Ok) ? "اتحفظت 3 ملفات: Excel و PDF و Word" : result.First(r => !r.Ok).Message);
        HasExportMessage = true;
    }

    /// <summary>
    /// «طباعة الجرد»: ورقة PDF بنفس أعمدة الشاشة وبنفس الفلتر الحالي — للورشة أو للمراجعة الورقية.
    /// </summary>
    [RelayCommand]
    private async Task PrintInventoryAsync()
    {
        var page = await _service.LoadAsync(BuildFilter(1, 5000));

        var columns = new List<ExportColumn>
        {
            new("الكود", 1f),
            new("الصنف", 2.4f),
            new("المخزن", 1.4f),
            new("الوحدة", 0.9f),
            new("الرصيد", 1f, true),
            new("الحد الأدنى", 1f, true),
            new("متوسط التكلفة", 1.2f, true),
            new("القيمة", 1.2f, true),
            new("الحالة", 1f)
        };

        var rows = page.Rows.Select(row => (IReadOnlyList<string>)new[]
        {
            row.Sku, row.Name, row.Warehouse, row.Unit,
            QtyFormat.Value(row.Qty),
            QtyFormat.Value(row.MinQty),
            row.AvgCost.ToString("N2", CultureInfo.InvariantCulture),
            row.Value.ToString("N2", CultureInfo.InvariantCulture),
            row.Status
        }).ToList();

        var summary = new[]
        {
            $"أصناف: {page.Summary.ItemCount.ToString("N0", CultureInfo.InvariantCulture)}",
            $"قيمة المخزون: {ArFormat.Number(page.Summary.TotalValue, "N2")} ج.م",
            $"تحت الحد الأدنى: {page.Summary.BelowMinimum.ToString("N0", CultureInfo.InvariantCulture)}"
        };

        var section = new ExportSection("جرد المخزون", columns, rows, summary);
        var path = await _share.ExportPdfAsync("جرد المخزون",
            $"{SummarySubtitle} · {DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}",
            new[] { section }, true, AllamErp.Wpf.Services.DocumentShareService.PrintPathFor("جرد-المخزون"));

        ExportMessage = $"ورقة الجرد اتجهّزت: {path}";
        HasExportMessage = true;
        AllamErp.Wpf.Services.DocumentShareService.Open(path);
    }

    /// <summary>إضافة صنف جديد من الشاشة — كانت الأصناف بتتضاف بالاستيراد بس.</summary>
    [RelayCommand]
    private async Task NewItemAsync()
    {
        var saved = _itemEditor.Show(null);
        if (saved == true) await LoadAsync();
    }

    [RelayCommand]
    private void OpenItemCard() => AllamErp.Wpf.Navigation.ShellNavigation.Show("ItemCard");

    [RelayCommand]
    private void OpenStock() => AllamErp.Wpf.Navigation.ShellNavigation.Show("Stock");
}
