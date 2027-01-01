using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record SilkPickOption(int Id, string Label) { public override string ToString() => Label; }

public sealed class SilkMaterialRowItem
{
    public SilkMaterialRowItem(SilkMaterialRow row)
    {
        Id = row.Id;
        IssueNumber = row.IssueNumber;
        KindLabel = row.KindLabel;
        DateLabel = row.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        IssueDate = row.IssueDate;
        LinesLabel = row.LinesCount.ToString(CultureInfo.InvariantCulture);
        TotalLabel = MoneyFormat.Amount(row.TotalCost);
        Notes = row.Notes ?? "—";
        WarehouseName = row.WarehouseName;
        JournalNumber = row.JournalNumber ?? "—";
        // اللون في الـXAML من التوكنز حسب النوع، فبيبان صح في الوضع الليلي.
        Tone = row.Kind == "return" ? "warning" : "success";
    }

    public int Id { get; }
    public string IssueNumber { get; }
    public string KindLabel { get; }
    public string DateLabel { get; }
    public DateOnly IssueDate { get; }
    public string LinesLabel { get; }
    public string TotalLabel { get; }
    public string Notes { get; }
    public string WarehouseName { get; }
    public string JournalNumber { get; }
    public string Tone { get; }
}

/// <summary>
/// صرف وإرجاع خامات الطباعة: كل سند مربوط بأمر طباعة، بيخرج من المخزن بالتكلفة المتوسطة
/// ويعمل قيد، والتكلفة الفعلية للأمر بتتحدث لوحدها.
/// </summary>
public sealed partial class SilkMaterialsViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;
    private readonly IAppDbContext _db;

    [ObservableProperty] private SilkPickOption? selectedJob;
    [ObservableProperty] private SilkPickOption? selectedWarehouse;
    [ObservableProperty] private SilkPickOption? selectedItem;
    [ObservableProperty] private string quantity = string.Empty;
    [ObservableProperty] private string date = string.Empty;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";
    [ObservableProperty] private string jobCostLabel = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;

    // فلتر سجل الصرف: الفترة ونوع الحركة (صرف/إرجاع)
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string kindFilter = "الكل";
    [ObservableProperty] private string filteredCountLabel = string.Empty;

    // رصيد الخامة قبل الصرف — «المتاح ٣ كجم من ٥» بالأحمر لو ناقص
    [ObservableProperty] private string availabilityLabel = string.Empty;
    [ObservableProperty] private string availabilityTone = "neutral";
    [ObservableProperty] private bool isShortOfStock;

    public SilkMaterialsViewModel(SilkScreenService silk, IAppDbContext db)
    {
        _silk = silk;
        _db = db;
        Date = DateOnly.FromDateTime(DateTime.Today).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddMonths(-1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<SilkPickOption> Jobs { get; } = new();
    public ObservableCollection<SilkPickOption> Warehouses { get; } = new();
    public ObservableCollection<SilkPickOption> Items { get; } = new();
    public ObservableCollection<SilkMaterialRowItem> Rows { get; } = new();

    /// <summary>كل السندات للفلترة من غير رجوع للداتابيز.</summary>
    private readonly List<SilkMaterialRowItem> _all = new();

    public string[] KindFilters { get; } = { "الكل", "صرف", "إرجاع" };

    /// <summary>
    /// قفل واحد لكل قراءة من الـDbContext في الشاشة دي.
    /// قبل كده كان فيه قفلين منفصلين (واحد للسجل وواحد للرصيد) والتحميل الأول مكانش تحت
    /// أي قفل، فقراءة الرصيد اللي بتتولّد من اختيار الصنف/المخزن أو الكتابة في الكمية كانت
    /// بتشتغل في نفس وقت تحميل السجل على نفس الـcontext، وEF بيرمي
    /// «A second operation was started on this context instance» — وده البانر اللي كان
    /// بيطلع على شاشة صرف خامات الطباعة (REF-20270101-061326-2A00).
    /// </summary>
    private readonly System.Threading.SemaphoreSlim _dbGate = new(1, 1);
    private bool _loading;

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
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        await _dbGate.WaitAsync();
        try
        {
            _loading = true;
            try
            {
                await LoadCoreAsync();
            }
            finally
            {
                _loading = false;
            }
        }
        finally
        {
            _dbGate.Release();
        }

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private async Task LoadCoreAsync()
    {
        Jobs.Clear();
        // القايمة من الخدمة، والسقف بيبان في آخرها بدل ما يفضل مخفي.
        var jobPicks = await _silk.ListJobOptionsAsync();
        foreach (var job in jobPicks.Rows)
            Jobs.Add(new SilkPickOption(job.Id, $"{job.JobNumber} — {job.DesignName}"));
        if (jobPicks.Total > jobPicks.Rows.Count)
            Jobs.Add(new SilkPickOption(0, $"فيه {jobPicks.Total - jobPicks.Rows.Count} أمر تاني مش في القايمة — استخدم البحث"));

        Warehouses.Clear();
        foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted).OrderBy(w => w.Id)
                     .Select(w => new { w.Id, w.NameAr }).ToListAsync())
            Warehouses.Add(new SilkPickOption(warehouse.Id, warehouse.NameAr));

        Items.Clear();
        foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted).OrderBy(i => i.Name).Take(400)
                     .Select(i => new { i.Id, i.Name, i.Sku }).ToListAsync())
            Items.Add(new SilkPickOption(item.Id, $"{item.Sku} — {item.Name}"));

        SelectedJob ??= Jobs.FirstOrDefault();
        SelectedWarehouse ??= Warehouses.FirstOrDefault();
        SelectedItem ??= Items.FirstOrDefault();
        // إحنا جوه القفل — نداء النواة مباشرة، ونداء RefreshAsync هنا كان بيعمل deadlock على نفس القفل.
        await RefreshAsyncCoreAsync();
    }

    partial void OnSelectedJobChanged(SilkPickOption? value)
    {
        if (!_loading) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, RefreshAsync);
    }

    private async Task RefreshAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        await _dbGate.WaitAsync();
        try
        {
            await RefreshAsyncCoreAsync();
        }
        finally
        {
            _dbGate.Release();
        }

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private async Task RefreshAsyncCoreAsync()
    {
        _all.Clear();
        if (SelectedJob is not null)
        {
            foreach (var row in await _silk.ListMaterialIssuesAsync(SelectedJob.Id))
                _all.Add(new SilkMaterialRowItem(row));
        }

        ApplyFilter();

        var job = SelectedJob is null
            ? null
            : await _db.PrintingJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == SelectedJob.Id);
        // مفيش أمر مختار (أو الأمر مش موجود) = مفيش رقم. مش صفر تكلفة.
        JobCostLabel = job?.MaterialActualCost is { } cost
            ? cost.ToString("N2", CultureInfo.InvariantCulture)
            : Formatting.HonestNumber.None;

        await UpdateAvailabilityCoreAsync(); // جوه القفل أصلاً
    }

    /// <summary>فلتر السجل: الفترة ونوع الحركة — بيتطبق على اللي اتحمّل من غير رجوع للداتابيز.</summary>
    private void ApplyFilter()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = DateOnly.TryParseExact(FromDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsedFrom) ? parsedFrom : today.AddMonths(-1);
        var to = DateOnly.TryParseExact(ToDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsedTo) ? parsedTo : today;

        var wanted = KindFilter switch
        {
            "صرف" => "صرف",
            "إرجاع" => "إرجاع",
            _ => null
        };

        Rows.Clear();
        foreach (var row in _all.Where(r => r.IssueDate >= from && r.IssueDate <= to
                                            && (wanted is null || r.KindLabel == wanted)
                                            && AllamErp.Wpf.Services.LocalSearch.Contains(r, SearchText)))
            Rows.Add(row);

        FilteredCountLabel = _all.Count == Rows.Count
            ? $"{Rows.Count} سند"
            : $"{Rows.Count} من {_all.Count} سند في الفترة";
    }

    partial void OnFromDateChanged(string value) => ApplyFilter();
    partial void OnToDateChanged(string value) => ApplyFilter();
    partial void OnKindFilterChanged(string value) => ApplyFilter();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    /// <summary>رصيد الخامة في المخزن المختار مقابل الكمية المطلوبة — تحذير قبل الصرف.</summary>
    /// <summary>
    /// قراءة الرصيد بتمشي على نفس قفل الشاشة: الخانة بتنادي الدالة دي مع كل حرف، وكان ليها
    /// قفل لوحدها فكانت بتشتغل بالتوازي مع تحميل السجل على نفس الـDbContext.
    /// </summary>
    private async Task UpdateAvailabilityAsync()
    {
        await _dbGate.WaitAsync();
        try
        {
            await UpdateAvailabilityCoreAsync();
        }
        finally
        {
            _dbGate.Release();
        }
    }

    /// <summary>كتابة على نفس الـDbContext بتستنى أي قراءة شغّالة بدل ما تتزاحم معاها.</summary>
    private async Task<T> WriteAsync<T>(Func<Task<T>> work)
    {
        await _dbGate.WaitAsync();
        try
        {
            return await work();
        }
        finally
        {
            _dbGate.Release();
        }
    }

    private async Task UpdateAvailabilityCoreAsync()
    {
        if (SelectedItem is null || SelectedWarehouse is null)
        {
            AvailabilityLabel = string.Empty;
            AvailabilityTone = "neutral";
            IsShortOfStock = false;
            return;
        }

        var balance = await _db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == SelectedItem.Id && b.WarehouseId == SelectedWarehouse.Id)
            .Select(b => (decimal?)b.Qty)
            .FirstOrDefaultAsync() ?? 0m;

        var requested = ParseQty();
        var shortOfStock = requested > balance;
        IsShortOfStock = shortOfStock;
        AvailabilityTone = shortOfStock ? "danger" : "success";
        AvailabilityLabel = shortOfStock
            ? $"المتاح {ArFormat.Number((balance), "N2")} من {ArFormat.Number((requested), "N2")} — ناقص {ArFormat.Number((requested - balance), "N2")}"
            : $"المتاح في المخزن {ArFormat.Number((balance), "N2")}";
    }

    partial void OnSelectedItemChanged(SilkPickOption? value) =>
        AllamErp.Wpf.Services.UiTask.Fire(UpdateAvailabilityAsync, nameof(SilkMaterialsViewModel));
    partial void OnSelectedWarehouseChanged(SilkPickOption? value) =>
        AllamErp.Wpf.Services.UiTask.Fire(UpdateAvailabilityAsync, nameof(SilkMaterialsViewModel));
    partial void OnQuantityChanged(string value) =>
        AllamErp.Wpf.Services.UiTask.Fire(UpdateAvailabilityAsync, nameof(SilkMaterialsViewModel));

    private decimal ParseQty() =>
        AllamErp.Shared.ArabicInput.TryNumber(Quantity, out var value) ? value : 0m;

    private DateOnly ParseDate() =>
        DateOnly.TryParseExact(Date, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value
            : DateOnly.FromDateTime(DateTime.Today);

    [RelayCommand]
    private async Task IssueAsync()
    {
        if (SelectedJob is null || SelectedWarehouse is null || SelectedItem is null)
        {
            Message = "اختار الأمر والمخزن والصنف";
            MessageTone = "danger";
            return;
        }

        if (IsShortOfStock)
        {
            Message = $"الرصيد مش كفاية — {AvailabilityLabel}";
            MessageTone = "danger";
            return;
        }

        // قبل كده أي نص في الكمية كان بيتحوّل صفر ويتصرف سند بكمية صفر، وأي تاريخ غلط
        // كان بيتحوّل لتاريخ النهاردة بهدوء. الاتنين بقوا بيوقفوا الصرف برسالة واضحة.
        if (!AllamErp.Shared.ArabicInput.TryNumber(Quantity, out var quantity))
        {
            Message = "الكمية مش رقم — اكتبها بالأرقام";
            MessageTone = "danger";
            return;
        }

        if (quantity <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر";
            MessageTone = "danger";
            return;
        }

        if (!string.IsNullOrWhiteSpace(Date) &&
            !DateOnly.TryParseExact(Date, AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _))
        {
            Message = "التاريخ مش تاريخ صحيح — اكتبه 2026-12-31 أو 31/12/2026.";
            MessageTone = "danger";
            return;
        }

        var result = await WriteAsync(() => _silk.IssueMaterialsAsync(SelectedJob.Id, SelectedWarehouse.Id, ParseDate(),
            new[] { (SelectedItem.Id, ParseQty()) }, Notes));
        Message = result.IsSuccess ? $"اتصرف — إجمالي {ArFormat.Number((result.Value.TotalCost), "N2")}" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "success" : "danger";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ReturnAsync()
    {
        if (SelectedJob is null || SelectedWarehouse is null || SelectedItem is null)
        {
            Message = "اختار الأمر والمخزن والصنف";
            MessageTone = "danger";
            return;
        }

        var result = await WriteAsync(() => _silk.ReturnMaterialsAsync(SelectedJob.Id, SelectedWarehouse.Id, ParseDate(),
            new[] { (SelectedItem.Id, ParseQty()) }, Notes));
        Message = result.IsSuccess ? $"اترجّع — إجمالي {ArFormat.Number((result.Value.TotalCost), "N2")}" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "success" : "danger";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshListAsync() => await RefreshAsync();

    /// <summary>زر «امسح الفلتر» لما مفيش سندات في الفترة المختارة.</summary>
    [RelayCommand]
    private void ClearFilter()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddMonths(-1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        KindFilter = "الكل";
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
