using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Wpf.Formatting;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

/// <summary>خلية مرحلة في الشاشة: المنجز والمتاح والمتبقي والنسبة والتواريخ.</summary>
public sealed record StageCellVm(int OrderId, int StageId, string StageName, string StatusLabel,
    string CompletedLabel, string AvailableLabel, string RemainingLabel, string PercentLabel,
    double Percent, string DatesLabel, bool IsBottleneck, bool IsComplete, bool IsPending)
{
    public bool IsOpen => !IsComplete;
}

/// <summary>أمر واحد في جدول المراحل: رأسه بالإجماليات ومراحله بالترتيب.</summary>
public sealed record OrderStagesVm(int OrderId, string OrderNumber, string Customer, string ProductLabel,
    string QtyLabel, string DueLabel, string OverallLabel, double OverallPercent, string CurrentStageLabel,
    string BottleneckLabel, bool HasBottleneck, bool IsLate, string LateLabel, string StatusLabel,
    IReadOnlyList<StageCellVm> Stages);

/// <summary>
/// جدول المراحل (زي المشروع القديم): كل أمر ومراحله الخمسة في جدول واحد،
/// المتاح لكل مرحلة، نسب الإنجاز، عنق الزجاجة، والتواريخ — مع فلاتر وتسجيل إنتاج من نفس السطر.
/// </summary>
public sealed partial class ProductionStagesViewModel : ObservableObject
{
    private readonly ProductionService _production;
    private readonly IClock _clock;
    private bool _loading;

    public ProductionStagesViewModel(ProductionService production, IClock clock)
    {
        _production = production;
        _clock = clock;
    }

    public ObservableCollection<OrderStagesVm> Orders { get; } = new();
    public ObservableCollection<string> Departments { get; } = new() { "كل الأقسام", "خياطة", "طباعة" };
    public ObservableCollection<string> StageOptions { get; } = new() { "كل المراحل" };
    public ObservableCollection<string> Periods { get; } = new() { "الشهر الحالي", "كل الفترات", "متأخر", "الأسبوع" };

    [ObservableProperty] private string selectedDepartment = "كل الأقسام";
    [ObservableProperty] private string selectedStage = "كل المراحل";
    [ObservableProperty] private string selectedPeriod = "الشهر الحالي";
    [ObservableProperty] private string searchText = string.Empty;

    [ObservableProperty] private string activeOrdersLabel = "0";
    [ObservableProperty] private string activePiecesLabel = "0";
    [ObservableProperty] private string lateOrdersLabel = "0";
    [ObservableProperty] private string bottleneckLabel = "—";
    [ObservableProperty] private string averageLabel = "0%";
    [ObservableProperty] private string todayLabel = string.Empty;
    [ObservableProperty] private bool hasOrders;
    [ObservableProperty] private bool noOrders;
    [ObservableProperty] private string? message;
    /// <summary>سطر الترقيم: «صفحة ٢ من ١٢٠ — ٥٩٬٨٩٠ أمر».</summary>
    [ObservableProperty] private string pageNote = string.Empty;
    [ObservableProperty] private bool hasNext;
    [ObservableProperty] private bool hasPrevious;
    private int _page = 1;

    private IReadOnlyList<OrderStagesVm> _all = Array.Empty<OrderStagesVm>();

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
        _loading = true;
        try
        {
            TodayLabel = _clock.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

            // «الشهر الحالي» = فلتر تاريخ في القاعدة؛ «كل الفترات» بيسيب اللوحة على كل الأوامر.
            DateOnly? month = SelectedPeriod == "الشهر الحالي" ? _clock.Today : null;
            var period = SelectedPeriod switch
            {
                "متأخر" => "متأخر",
                "الأسبوع" => "الأسبوع",
                _ => null
            };

            // الصفوف بتيجي صفحة واحدة من القاعدة (٥٠٠)، والرأس بيتحسب في SQL على كل النطاق.
            var pageResult = await _production.StagesBoardPageAsync(
                department: DepartmentKey(SelectedDepartment),
                stageId: SelectedStage == "كل المراحل" ? null : await StageIdAsync(SelectedStage),
                period: period,
                month: month,
                search: SearchText,
                page: _page,
                pageSize: ListCap.DefaultLimit);
            var board = pageResult.Board;

            HasNext = pageResult.HasNext;
            HasPrevious = pageResult.HasPrevious;
            var searching = !string.IsNullOrWhiteSpace(SearchText);
            PageNote = pageResult.TotalOrders == 0
                ? string.Empty
                : (searching ? pageResult.TotalOrders.ToString("N0", CultureInfo.InvariantCulture) + " نتيجة بحث · "
                             : string.Empty)
                  + "صفحة " + pageResult.Page.ToString("N0", CultureInfo.InvariantCulture) + " من " +
                  pageResult.PageCount.ToString("N0", CultureInfo.InvariantCulture) +
                  (searching ? string.Empty
                             : " — " + pageResult.TotalOrders.ToString("N0", CultureInfo.InvariantCulture) + " أمر");

            if (StageOptions.Count == 1)
            {
                foreach (var stage in await _production.ActiveStageNamesAsync()) StageOptions.Add(stage);
            }

            _all = board.Orders.Select(ToRow).ToList();
            _page = pageResult.Page;
            ActiveOrdersLabel = board.ActiveOrders.ToString("N0", CultureInfo.InvariantCulture);
            ActivePiecesLabel = board.ActivePieces.ToString("N0", CultureInfo.InvariantCulture);
            LateOrdersLabel = board.LateOrders.ToString("N0", CultureInfo.InvariantCulture);
            BottleneckLabel = string.IsNullOrEmpty(board.TopBottleneck) ? "مفيش" : board.TopBottleneck!;
            AverageLabel = ArFormat.Percent(board.AverageCompletionPct, "0.#");
            ApplySearch();
        }
        finally
        {
            _loading = false;
        }

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private async Task<int?> StageIdAsync(string name) => await _production.StageIdByNameAsync(name);

    private static string? DepartmentKey(string label) => label switch
    {
        "خياطة" => "sewing",
        "طباعة" => "printing",
        _ => null
    };

    partial void OnSelectedDepartmentChanged(string value)
    {
        _page = 1;
        if (!_loading) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    partial void OnSelectedStageChanged(string value)
    {
        _page = 1;
        if (!_loading) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    partial void OnSelectedPeriodChanged(string value)
    {
        _page = 1;
        if (!_loading) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
    }

    private CancellationTokenSource? _searchCts;

    /// <summary>البحث بيروح للقاعدة (بنفس نطاق الشاشة) — مش فلتر على الصفحة المعروضة.</summary>
    partial void OnSearchTextChanged(string value)
    {
        _page = 1;
        if (_loading) return;

        // ٢٥٠ مللي بعد آخر حرف: الكتابة السريعة مش بتعمل استعلام لكل حرف.
        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;
        _ = Task.Delay(250, token).ContinueWith(task =>
        {
            if (!task.IsCanceled) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>الصفحة اللي بعدها — بتقرأ من القاعدة، مش من ليستة محمّلة.</summary>
    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (!HasNext) return;
        _page++;
        await LoadAsync();
    }

    /// <summary>الصفحة اللي قبلها.</summary>
    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (!HasPrevious) return;
        _page = Math.Max(1, _page - 1);
        await LoadAsync();
    }

    /// <summary>الصفحة اللي رجعت من القاعدة هي المعروضة — مفيش فلترة في الذاكرة.</summary>
    private void ApplySearch()
    {
        Orders.Clear();
        foreach (var row in _all) Orders.Add(row);

        HasOrders = Orders.Count > 0;
        NoOrders = !HasOrders;
        Message = HasOrders ? null : "مفيش أوامر بالفلتر ده — جرّب قسم تاني أو شيل فلتر المرحلة.";
    }

    private static OrderStagesVm ToRow(OrderStagesRow row)
    {
        var cells = row.Stages.Select(stage => new StageCellVm(row.OrderId, stage.StageId, stage.StageName,
            StatusLabel(stage.Status, stage.IsComplete), Number(stage.QtyCompleted), Number(stage.QtyAvailable),
            Number(stage.QtyRemaining), Percent(stage.CompletionPct), (double)stage.CompletionPct,
            Dates(stage.StartDate, stage.EndDate), stage.IsBottleneck, stage.IsComplete,
            !stage.IsComplete && stage.QtyCompleted == 0)).ToList();

        return new OrderStagesVm(row.OrderId, row.OrderNumber, row.CustomerName,
            string.IsNullOrWhiteSpace(row.ProductName) ? "—" : row.ProductName!,
            Number(row.Qty), row.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            Percent(row.OverallCompletionPct), (double)row.OverallCompletionPct,
            row.CurrentStageName,
            row.BottleneckStage ?? string.Empty, !string.IsNullOrEmpty(row.BottleneckStage),
            row.IsLate, row.IsLate ? $"متأخر {Number(row.DaysLate)} يوم" : string.Empty,
            StatusLabel(row.Status, row.RemainingQty == 0), cells);
    }

    private static string StatusLabel(string status, bool complete) => complete || status == "completed"
        ? "خلصت"
        : status switch
        {
            "in_progress" or "inprogress" => "شغالة",
            "delivered" => "اتسلّمت",
            _ => "مستنية"
        };

    private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Percent(decimal value) => ArFormat.Percent(value, "0.#");

    private static string Dates(DateOnly? start, DateOnly? end)
    {
        var from = start?.ToString("dd/MM", CultureInfo.InvariantCulture) ?? "—";
        var to = end?.ToString("dd/MM", CultureInfo.InvariantCulture) ?? "—";
        return $"{from} ← {to}";
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    /// <summary>تسجيل إنتاج للمرحلة دي: بيفتح التسجيل اليومي على نفس الأمر ونفس المرحلة.</summary>
    [RelayCommand]
    private void LogStage(StageCellVm? cell)
    {
        if (cell is null) return;
        ScreenRequest.Set("ProductionDailyEntry", cell.OrderId);
        ScreenRequest.Set("ProductionDailyEntry.Stage", cell.StageId);
        ShellNavigation.Show("ProductionDailyEntry");
    }

    /// <summary>ورقة التشغيل الكاملة للأمر (مراحل وصرف وتسليم وتكلفة في صفحة واحدة).</summary>
    [RelayCommand]
    private void OpenOrderSheet(OrderStagesVm? row)
    {
        if (row is null) return;
        ScreenRequest.Set("ProductionOrderSheet", row.OrderId);
        ShellNavigation.Show("ProductionOrderSheet");
    }
}
