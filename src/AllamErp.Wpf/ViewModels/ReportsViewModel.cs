using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Services;
using AllamErp.Shared;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر في فهرس التقارير.</summary>
public sealed class ReportIndexRowItem
{
    public ReportIndexRowItem(ReportIndexItem item, string lastRunLabel)
    {
        Key = item.Key;
        Title = item.Title;
        Group = item.Group;
        Format = item.Format;
        Description = item.Description;
        ScreenKey = item.ScreenKey;
        Records = item.RecordsLabel;
        LastData = item.LastDataLabel;
        Icon = IconFor(item.Group);
        LastRun = string.IsNullOrWhiteSpace(lastRunLabel) ? "لسه متعملش" : lastRunLabel;
        FormatTone = item.Format == "PDF" ? "#FBEFEC" : item.Format == "Excel" ? "#EDF3F0" : "#FBF3E4";
        FormatInk = item.Format == "PDF" ? "#B4433A" : item.Format == "Excel" ? "#226755" : "#B07B2E";
    }

    public string Key { get; }
    public string Title { get; }
    public string Group { get; }
    public string Format { get; }
    public string Description { get; }
    public string ScreenKey { get; }
    public string Records { get; }
    public string LastData { get; }
    public string FormatTone { get; }
    public string FormatInk { get; }

    /// <summary>بند ١٧٦: أيقونة الكارت وآخر مرة التقرير اتعمل.</summary>
    public string Icon { get; }
    public string LastRun { get; }

    private static string IconFor(string group) => group switch
    {
        var g when g.Contains("بيع", StringComparison.Ordinal) => "\uE9D2",
        var g when g.Contains("شراء", StringComparison.Ordinal) || g.Contains("مشتري", StringComparison.Ordinal) => "\uE7B8",
        var g when g.Contains("إنتاج", StringComparison.Ordinal) || g.Contains("ورشة", StringComparison.Ordinal) => "\uE787",
        var g when g.Contains("مخزون", StringComparison.Ordinal) => "\uE7B8",
        var g when g.Contains("حساب", StringComparison.Ordinal) || g.Contains("مالي", StringComparison.Ordinal) => "\uE9D9",
        var g when g.Contains("موظف", StringComparison.Ordinal) || g.Contains("رواتب", StringComparison.Ordinal) => "\uE716",
        var g when g.Contains("جودة", StringComparison.Ordinal) => "\uE9D5",
        _ => "\uE8A5"
    };
}

public sealed class ReportGroupItem
{
    public ReportGroupItem(string name, IReadOnlyList<ReportIndexRowItem> items)
    {
        Name = name;
        Items = items;
        CountLabel = $"{(items.Count).ToString("N0", CultureInfo.InvariantCulture)} تقرير";
    }

    public string Name { get; }
    public IReadOnlyList<ReportIndexRowItem> Items { get; }
    public string CountLabel { get; }
}

/// <summary>سطر تقرير مجدول.</summary>
public sealed class ScheduleRowItem
{
    public ScheduleRowItem(ScheduledReportRow row)
    {
        Id = row.Id;
        Title = row.Title;
        Frequency = row.Frequency;
        Format = row.Format;
        NextRun = row.NextRunLabel;
        LastRun = ArFormat.Isolate(row.LastRunLabel);
        IsActive = row.IsActive;
        ToggleLabel = row.IsActive ? "إيقاف" : "تشغيل";
    }

    public int Id { get; }
    public string Title { get; }
    public string Frequency { get; }
    public string Format { get; }
    public string NextRun { get; }
    public string LastRun { get; }
    public bool IsActive { get; }
    public string ToggleLabel { get; }
}

/// <summary>تكرار الجدولة: مفتاح الخدمة + اللافتة العربي المعروضة.</summary>
public sealed record ReportFrequency(string Key, string Label);

/// <summary>سطر في «أحدث التقارير».</summary>
public sealed class ReportRunItem
{
    public ReportRunItem(ReportRunRow row)
    {
        Title = row.Title;
        Format = string.IsNullOrWhiteSpace(row.Format) ? "—" : row.Format.ToUpperInvariant();
        Period = row.PeriodLabel;
        Generated = row.GeneratedLabel;
        Trigger = TriggerLabel(row.Trigger);
        FilePath = row.FilePath ?? "—";
    }

    private static string TriggerLabel(string? trigger) => (trigger ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "manual" => "يدوي",
        "scheduled" or "auto" or "schedule" => "مجدول",
        "" => "—",
        _ => trigger!
    };

    public string Title { get; }
    public string Format { get; }
    public string Period { get; }
    public string Generated { get; }
    public string Trigger { get; }
    public string FilePath { get; }
}

/// <summary>
/// التقارير: فهرس كامل مقسّم ببحث وصيغة معروفة لكل تقرير، تصدير موحد PDF/Excel/Word من نفس الشاشة،
/// جدولة أسبوعية أو شهرية بتطلع PDF لوحدها، حزمة الشهر في ملف واحد، وأحدث التقارير اللي اتولدت فعلاً.
/// </summary>
public sealed partial class ReportsViewModel : ObservableObject
{
    private readonly ReportCatalogService _catalog;
    private readonly ReportFavoritesService _favorites;
    private readonly ReportBuilder _builder;
    private readonly SettingsService _settings;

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
            Services.LoadTrace.Begin(this);
            return;
        }

        _visualToken++;
        SetLoadingVisual(false);
        Services.LoadTrace.End(this);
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

    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool hasStatus;
    [ObservableProperty] private ReportIndexRowItem? selectedReport;
    [ObservableProperty] private string selectedScheduleKey = "sales";
    [ObservableProperty] private string selectedFrequency = "weekly";
    [ObservableProperty] private string monthLabel = string.Empty;

    // بند ٣٩: مفيش حذف من غير تأكيد — اسم العنصر بيظهر في الديالوج
    [ObservableProperty] private bool hasPendingDelete;
    [ObservableProperty] private string pendingDeleteLabel = string.Empty;
    private ScheduleRowItem? _pendingDelete;

    private IReadOnlyList<ReportGroupItem> _allGroups = Array.Empty<ReportGroupItem>();
    private IReadOnlyDictionary<string, string> _lastRuns = new Dictionary<string, string>();

    public ReportsViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
    {
        _catalog = new ReportCatalogService(db, clock, user);
        _favorites = new ReportFavoritesService(db, user);
        _builder = new ReportBuilder(db, clock);
        _settings = settings;
    }

    public ObservableCollection<ReportGroupItem> Groups { get; } = new();

    // ترقيم الكروت: الشاشة بتعرض ١٢ كارت الأول والباقي بدفعات. السبب مقاس: ٣٥ كارت
    // = ١٥٧٧ عنصر مرئي عند أول إطار، وكل كارت ~٤٥ عنصر. الشكل ما بيتغيّرش — اللي
    // بيتغيّر عدد الكروت اللي بتتبني.
    public const int PageSize = 12;
    private int _cardBudget = PageSize;

    /// <summary>كام تقرير لسه متعرضش — بيظهر في نص الزرار عشان المستخدم يعرف بيدوس على إيه.</summary>
    public int RemainingCards { get; private set; }
    public bool HasMoreCards => RemainingCards > 0;
    public string MoreCardsLabel => $"عرض الـ{RemainingCards} الباقيين";

    [RelayCommand]
    private void ShowMoreCards()
    {
        _cardBudget += PageSize;
        ApplyFilter();
    }
    public ObservableCollection<ScheduleRowItem> Schedules { get; } = new();
    public ObservableCollection<ReportRunItem> Recent { get; } = new();

    public IReadOnlyList<string> ReportKeys { get; } =
        ReportCatalogService.Catalog.Select(c => c.Key).ToList();

    public IReadOnlyList<ReportFrequency> Frequencies { get; } = new[]
    {
        new ReportFrequency("weekly", "كل أسبوع"),
        new ReportFrequency("monthly", "كل شهر")
    };

    /// <summary>بند ١٧٠: «تقريري المفضل» — كل مستخدم بيثبّت التقارير اللي بيفتحها كل يوم.</summary>
    public ObservableCollection<FavoriteNavRow> Favorites { get; } = new();

    [ObservableProperty] private string favoriteToAdd = "owner";

    /// <summary>مفاتيح كل التقارير: الفهرس القديم + تقارير القسم ٩ — بالمفتاح والاسم العربي.</summary>
    public IReadOnlyList<ReportPickOption> FavoriteKeys { get; } = ReportCatalogService.Catalog
        .Select(c => new ReportPickOption(c.Key, c.Title))
        .Concat(new[]
        {
            "owner", "cash", "supplierAging", "orderCost", "onTime", "materialUse", "plan", "departments",
            "topItems", "lostSales", "purchaseUse", "management", "yearOverYear", "dailyOps"
        }.Select(key => new ReportPickOption(key, ReportFavoritesService.TitleFor(key))))
        .ToList();

    /// <summary>اسم الشهر بالعربي مع سنة بأرقام لاتينية — "December 2026" مكانهش في واجهة عربية.</summary>
    private static readonly string[] ArabicMonths =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    private static string ArabicMonth(int month) =>
        month is >= 1 and <= 12 ? ArabicMonths[month - 1] : month.ToString(CultureInfo.InvariantCulture);

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        await _favorites.ToggleAsync(FavoriteToAdd);
        await LoadFavoritesAsync();
        StatusMessage = "المفضلة اتحدّثت.";
        HasStatus = true;
    }

    [RelayCommand]
    private void OpenFavorite(FavoriteNavRow? row)
    {
        if (row is not null) ShellNavigation.Show(row.ScreenKey);
    }

    private async Task LoadFavoritesAsync()
    {
        var rows = await _favorites.ListAsync();
        Favorites.Clear();
        foreach (var row in rows) Favorites.Add(new FavoriteNavRow(row.ReportKey, row.Title, ScreenFor(row.ReportKey)));
    }

    /// <summary>مفتاح التقرير ← مفتاح الشاشة اللي بتفتحه.</summary>
    public static string ScreenFor(string reportKey)
    {
        var catalog = ReportCatalogService.Catalog.FirstOrDefault(c => c.Key == reportKey);
        if (catalog.Key is not null) return catalog.ScreenKey;
        return reportKey switch
        {
            "owner" => "OwnerDashboard",
            "cash" => "ReportCashForecast",
            "supplierAging" => "ReportSupplierAging",
            "orderCost" => "ReportOrderActualCost",
            "onTime" => "ReportOnTimeDelivery",
            "materialUse" => "ReportMaterialUse",
            "plan" => "ReportPlanVsActual",
            "departments" => "ReportDepartments",
            "topItems" => "ReportTopItems",
            "lostSales" => "ReportLostSales",
            "purchaseUse" => "ReportPurchaseUse",
            "management" => "ReportManagement",
            "yearOverYear" => "ReportYearOverYear",
            "dailyOps" => "ReportDailyOps",
            _ => "Reports"
        };
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        await LoadFavoritesAsync();
        try
        {
            var today = DateTime.Today;
            MonthLabel = ArabicMonth(today.Month) + " " + ArFormat.Isolate(today.Year.ToString(CultureInfo.InvariantCulture));

            var schedules = await _catalog.LoadSchedulesAsync();
            Schedules.Clear();
            foreach (var row in schedules) Schedules.Add(new ScheduleRowItem(row));

            await RunDueSchedulesAsync();

            var runs = await _catalog.RecentRunsAsync();
            Recent.Clear();
            foreach (var row in runs) Recent.Add(new ReportRunItem(row));

            _lastRuns = runs
                .GroupBy(r => r.ReportKey)
                .ToDictionary(g => g.Key, g => $"{g.First().GeneratedLabel} · {g.First().Format}");

            var groups = await _catalog.LoadIndexAsync();
            _allGroups = groups.Select(g => new ReportGroupItem(g.Group,
                g.Items.Select(i => new ReportIndexRowItem(i, LastRunFor(i.Key))).ToList())).ToList();
            ApplyFilter();

            var total = _allGroups.Sum(g => g.Items.Count);
            Subtitle = $"{(total).ToString("N0", CultureInfo.InvariantCulture)} تقرير في {(_allGroups.Count).ToString("N0", CultureInfo.InvariantCulture)} أقسام · صيغة معروفة لكل تقرير";
            SetStatus(string.Empty);
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private string LastRunFor(string key) => _lastRuns.TryGetValue(key, out var label) ? label : string.Empty;

    private void ApplyFilter()
    {
        Groups.Clear();
        var term = SearchText?.Trim() ?? string.Empty;
        var filtered = new List<ReportGroupItem>();
        foreach (var group in _allGroups)
        {
            var items = string.IsNullOrWhiteSpace(term)
                ? group.Items
                : group.Items.Where(i => i.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                                         || i.Description.Contains(term, StringComparison.OrdinalIgnoreCase)
                                         || i.Group.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            if (items.Count > 0) filtered.Add(new ReportGroupItem(group.Name, items));
        }

        // نفس الترتيب ونفس المجموعات — بس أول (_cardBudget) كارت بس. البحث بيرجّع الميزانية
        // لأولها عشان نتيجة البحث متبقاش مقصوصة على ترقيم قديم.
        var budget = _cardBudget;
        foreach (var group in filtered)
        {
            if (budget <= 0) break;
            var take = Math.Min(budget, group.Items.Count);
            Groups.Add(new ReportGroupItem(group.Name, group.Items.Take(take).ToList()));
            budget -= take;
        }

        RemainingCards = filtered.Sum(g => g.Items.Count) - Groups.Sum(g => g.Items.Count);
        OnPropertyChanged(nameof(RemainingCards));
        OnPropertyChanged(nameof(HasMoreCards));
        OnPropertyChanged(nameof(MoreCardsLabel));
    }

    partial void OnSearchTextChanged(string value)
    {
        _cardBudget = PageSize;
        ApplyFilter();
    }

    private void SetStatus(string message)
    {
        StatusMessage = message;
        HasStatus = !string.IsNullOrWhiteSpace(message);
    }

    private DateOnly MonthStart => DateOnly.FromDateTime(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1));

    private DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private string PeriodLabel => $"{MonthStart:dd/MM/yyyy} — {Today:dd/MM/yyyy}";

    private async Task<ExportHeader> BuildHeaderAsync()
    {
        var name = "علام تكستايل";
        var address = "بلبيس - الشرقية";
        string? tax = null;
        string? phone = null;
        var storedName = await _settings.GetAsync(SettingKeys.CompanyName);
        var storedAddress = await _settings.GetAsync(SettingKeys.CompanyAddress);
        tax = await _settings.GetAsync(SettingKeys.CompanyTaxNo);
        phone = await _settings.GetAsync(SettingKeys.CompanyPhone);
        if (!string.IsNullOrWhiteSpace(storedName)) name = storedName!;
        if (!string.IsNullOrWhiteSpace(storedAddress)) address = storedAddress!;
        return new ExportHeader(name, address, tax, phone);
    }

    [RelayCommand]
    private void Open(ReportIndexRowItem? row)
    {
        if (row is null) return;
        ShellNavigation.Show(row.ScreenKey);
    }

    [RelayCommand]
    private Task ExportRowPdfAsync(ReportIndexRowItem? row)
    {
        if (row is not null) SelectedReport = row;
        return ExportSelectedAsync("pdf");
    }

    [RelayCommand]
    private Task ExportRowExcelAsync(ReportIndexRowItem? row)
    {
        if (row is not null) SelectedReport = row;
        return ExportSelectedAsync("xlsx");
    }

    [RelayCommand]
    private Task ExportPdfAsync() => ExportSelectedAsync("pdf");

    [RelayCommand]
    private Task ExportExcelAsync() => ExportSelectedAsync("xlsx");

    [RelayCommand]
    private Task ExportWordAsync() => ExportSelectedAsync("docx");

    private async Task ExportSelectedAsync(string format)
    {
        var row = SelectedReport ?? Groups.SelectMany(g => g.Items).FirstOrDefault();
        if (row is null)
        {
            SetStatus("اختر تقرير من الفهرس الأول.");
            return;
        }

        try
        {
            var sections = await _builder.BuildAsync(row.Key, MonthStart, Today);

            // سقف الطباعة: تقرير كبير بيتطبع ملخص، والمستخدم بيختار ملخص ولا Excel قبلها.
            if (format == "pdf")
            {
                var choice = await PrintSizePrompt.AskAsync(row.Title, sections);
                if (choice == PrintSizeChoice.Cancel) return;
                if (choice == PrintSizeChoice.Excel) format = "xlsx";
            }

            var header = await BuildHeaderAsync();
            var subtitle = $"{PeriodLabel} · {row.Group}";
            var path = format switch
            {
                "xlsx" => ReportExporter.Excel(row.Title, subtitle, sections, header),
                "docx" => ReportExporter.Word(row.Title, subtitle, sections, header),
                _ => ReportExporter.Pdf(row.Title, subtitle, sections, header)
            };

            await _catalog.RecordRunAsync(row.Key, row.Title, format, path, PeriodLabel, "manual");
            SetStatus($"اتحفظ: {path}");
            OpenFile(path);

            var runs = await _catalog.RecentRunsAsync();
            Recent.Clear();
            foreach (var run in runs) Recent.Add(new ReportRunItem(run));
        }
        catch (Exception ex)
        {
            SetStatus($"التصدير فشل: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}");
        }
    }

    /// <summary>حزمة الشهر: أهم ست تقارير في ملف PDF واحد للطباعة أو الأرشيف.</summary>
    [RelayCommand]
    private async Task MonthBundleAsync()
    {
        try
        {
            var keys = new[] { "sales", "profit", "productivity", "waste", "idle", "quality" };
            var sections = new List<ExportSection>();
            foreach (var key in keys)
                sections.AddRange(await _builder.BuildAsync(key, MonthStart, Today));

            // الحزمة بتجمع ست تقارير — ممكن تعدّي سقف الطباعة، فبنسأل قبل ما تطلع PDF كبير.
            var choice = await PrintSizePrompt.AskAsync($"حزمة الشهر {MonthLabel}", sections);
            if (choice == PrintSizeChoice.Cancel) return;

            var header = await BuildHeaderAsync();
            var path = choice == PrintSizeChoice.Excel
                ? ReportExporter.Excel($"حزمة الشهر {MonthLabel}", PeriodLabel, sections, header)
                : ReportExporter.Pdf($"حزمة الشهر {MonthLabel}", PeriodLabel, sections, header);
            await _catalog.RecordRunAsync("bundle", $"حزمة الشهر {MonthLabel}", "pdf", path, PeriodLabel, "manual");
            SetStatus($"حزمة الشهر اتحفظت: {path}");
            OpenFile(path);

            var runs = await _catalog.RecentRunsAsync();
            Recent.Clear();
            foreach (var run in runs) Recent.Add(new ReportRunItem(run));
        }
        catch (Exception ex)
        {
            SetStatus($"حزمة الشهر فشلت: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}");
        }
    }

    [RelayCommand]
    private async Task AddScheduleAsync()
    {
        var result = await _catalog.ScheduleAsync(SelectedScheduleKey, SelectedFrequency);
        SetStatus(result.IsSuccess ? "اتضاف التقرير للجدولة." : result.Error.Message);
        var schedules = await _catalog.LoadSchedulesAsync();
        Schedules.Clear();
        foreach (var row in schedules) Schedules.Add(new ScheduleRowItem(row));
    }

    [RelayCommand]
    private async Task ToggleScheduleAsync(ScheduleRowItem? row)
    {
        if (row is null) return;
        await _catalog.ToggleAsync(row.Id);
        var schedules = await _catalog.LoadSchedulesAsync();
        Schedules.Clear();
        foreach (var item in schedules) Schedules.Add(new ScheduleRowItem(item));
    }

    [RelayCommand]
    private void RequestDelete(ScheduleRowItem? row)
    {
        if (row is null) return;
        _pendingDelete = row;
        PendingDeleteLabel = row.Title;
        HasPendingDelete = true;
    }

    [RelayCommand]
    private void CancelDelete()
    {
        _pendingDelete = null;
        HasPendingDelete = false;
        PendingDeleteLabel = string.Empty;
    }

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        var row = _pendingDelete;
        CancelDelete();
        if (row is null) return;
        await DeleteScheduleAsync(row);
    }

    [RelayCommand]
    private async Task DeleteScheduleAsync(ScheduleRowItem? row)
    {
        if (row is null) return;
        await _catalog.DeleteScheduleAsync(row.Id);
        var schedules = await _catalog.LoadSchedulesAsync();
        Schedules.Clear();
        foreach (var item in schedules) Schedules.Add(new ScheduleRowItem(item));
    }

    /// <summary>التقارير اللي ميعادها جه بتتولد PDF لوحدها وبتتسجل في «أحدث التقارير».</summary>
    private async Task RunDueSchedulesAsync()
    {
        try
        {
            var runs = await _catalog.RunDueAsync(async schedule =>
            {
                var sections = await _builder.BuildAsync(schedule.ReportKey, MonthStart, Today);
                var header = await BuildHeaderAsync();
                return ReportExporter.Pdf(schedule.Title, PeriodLabel, sections, header);
            });

            if (runs.Count > 0) SetStatus($"اتولد {(runs.Count).ToString("N0", CultureInfo.InvariantCulture)} تقرير مجدول لوحده.");
        }
        catch (Exception ex)
        {
            SetStatus($"تشغيل التقارير المجدولة: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}");
        }
    }

    private static void OpenFile(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // the path is shown on the screen either way
        }
    }
}

/// <summary>سطر في «تقريري المفضل»: عنوان التقرير والشاشة اللي بيفتحها.</summary>
public sealed record FavoriteNavRow(string ReportKey, string Title, string ScreenKey);

/// <summary>اختيار تقرير في قايمة المفضلة: المفتاح للتنفيذ والاسم العربي للعرض.</summary>
public sealed record ReportPickOption(string Key, string Title) { public override string ToString() => Title; }
