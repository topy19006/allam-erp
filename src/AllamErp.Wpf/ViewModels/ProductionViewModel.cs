using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

/// <summary>One order card on the production board.</summary>
public sealed class KanbanCardItem
{
    private const double BarWidth = 132;

    public KanbanCardItem(KanbanCard card, DateOnly today)
    {
        OrderNumber = card.OrderNumber;
        ProductName = string.IsNullOrWhiteSpace(card.ProductName) ? "بدون اسم صنف" : card.ProductName!;
        CustomerName = card.CustomerName;
        DepartmentLabel = AllamErp.Domain.Entities.Departments.KeyFor(card.Department)
            == AllamErp.Domain.Entities.Departments.Silk ? "طباعة" : "خياطة";
        DateLabel = card.DueDate.ToString("dd/MM", CultureInfo.InvariantCulture);
        QtyLabel = card.Qty.ToString("N0", CultureInfo.InvariantCulture);
        var percent = card.Qty <= 0 ? 0 : (int)Math.Round(100.0 * card.CompletedAtStage / card.Qty);
        Percent = Math.Clamp(percent, 0, 100);
        PercentLabel = ArFormat.Percent(Percent);
        BarFill = Math.Max(4, Math.Round(BarWidth * Percent / 100.0));
        IsOverdue = card.IsOverdue;
        DaysLate = card.IsOverdue ? today.DayNumber - card.DueDate.DayNumber : 0;
        SearchBlob = $"{OrderNumber} {ProductName} {CustomerName}".ToLowerInvariant();
    }

    public string OrderNumber { get; }
    public string ProductName { get; }
    public string CustomerName { get; }
    public string DepartmentLabel { get; }
    public string DateLabel { get; }
    public string QtyLabel { get; }
    public string PercentLabel { get; }
    public int Percent { get; }
    public double BarFill { get; }
    public bool IsOverdue { get; }
    public int DaysLate { get; }
    public string SearchBlob { get; }
    public string ProgressText => $"{PercentLabel} · {QtyLabel}";
}

/// <summary>One column of the board.</summary>
public sealed class KanbanColumnItem
{
    public KanbanColumnItem(KanbanColumn column, DateOnly today)
        : this(column, column.Cards.Select(c => new KanbanCardItem(c, today)))
    {
    }

    public KanbanColumnItem(KanbanColumn column, IEnumerable<KanbanCardItem> cards)
    {
        Title = column.Title;
        IsReady = column.Key == "ready";
        Cards = new ObservableCollection<KanbanCardItem>(cards);
        CountLabel = Cards.Count.ToString("N0", CultureInfo.InvariantCulture);
    }

    public string Title { get; }
    public string CountLabel { get; }
    public bool IsReady { get; }
    public bool HasCards => Cards.Count > 0;
    public ObservableCollection<KanbanCardItem> Cards { get; }
}

/// <summary>Production board: active orders grouped by the stage they stand at.</summary>
public sealed partial class ProductionViewModel : ObservableObject
{
    private static readonly string[] ArabicMonths =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    private readonly ProductionService _production;
    private readonly AllamErp.Shared.IClock _clock;
    private readonly List<KanbanColumnItem> _allColumns = new();
    private KanbanBoard? _board;
    private CancellationTokenSource? _searchCts;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string activeCountLabel = "0";
    [ObservableProperty] private string activePiecesLabel = "0";
    [ObservableProperty] private string lateLabel = "0";
    [ObservableProperty] private string todayStagesLabel = "0";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string monthLabel = string.Empty;
    [ObservableProperty] private string departmentFilter = "all";
    /// <summary>فترة اللوحة: الشهر الحالي افتراضي، أو كل الفترات (قرار المستخدم ٣٠ ديسمبر).</summary>
    [ObservableProperty] private string selectedPeriod = "الشهر الحالي";
    /// <summary>سطر سقف العرض لكل مرحلة.</summary>
    [ObservableProperty] private string capNote = string.Empty;
    /// <summary>تحذير «كل الفترات»: اللوحة بتحمّل كل الأوامر النشطة.</summary>
    [ObservableProperty] private string? periodWarning;
    [ObservableProperty] private bool hasPeriodWarning;

    public ObservableCollection<string> Periods { get; } = new() { "الشهر الحالي", "كل الفترات" };
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool isEmpty;
    /// <summary>
    /// فيه فلتر شغّال دلوقتي؟ لو لأ، الحالة الفاضية معناها «مفيش أوامر في الفترة» مش «مفيش نتائج بحث».
    /// </summary>
    [ObservableProperty] private bool hasFilter;

    public ProductionViewModel(ProductionService production, AllamErp.Shared.IClock clock)
    {
        _production = production;
        _clock = clock;
        var today = _clock.Today;
        MonthLabel = $"{ArabicMonths[today.Month - 1]} {today.Year.ToString(CultureInfo.InvariantCulture)}";
        Subtitle = "أوامر التشغيل حسب مرحلة العمل — اسحب الأمر بين المراحل لمتابعة التقدم.";
    }

    public ObservableCollection<KanbanColumnItem> Columns { get; } = new();

    /// <summary>شاشات الإنتاج اللي مش في القائمة الجانبية — كلها بتتوصل من هنا.</summary>
    public IReadOnlyList<AllamErp.Wpf.Navigation.SectionShortcut> Shortcuts { get; } = new[]
    {
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionOrderSheet", "ورقة التشغيل"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionDailyEntry", "التسجيل اليومي"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionLog", "سجل الإنتاج"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionSchedule", "جدول التشغيل"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionDelivery", "التسليم"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionWaste", "الهالك"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionVariance", "فروق التنفيذ"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionReopen", "إعادة فتح أمر"),
        new AllamErp.Wpf.Navigation.SectionShortcut("ProductionDistribution", "توزيع العمل"),
        new AllamErp.Wpf.Navigation.SectionShortcut("StagePayments", "دفعات المراحل")
    };

    public AllamErp.Wpf.Navigation.SectionShortcut OrderSheetShortcut { get; } = new("ProductionOrderSheet", "ورقة التشغيل");
    public AllamErp.Wpf.Navigation.SectionShortcut PrintingShortcut { get; } = new("Printing", "لوحة الطباعات");

    [RelayCommand]
    private void OpenShortcut(AllamErp.Wpf.Navigation.SectionShortcut? shortcut)
    {
        if (shortcut is not null) AllamErp.Wpf.Navigation.ShellNavigation.Show(shortcut.Key);
    }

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

    [RelayCommand]
    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        IsLoading = true;
        try
        {
            DateOnly? month = SelectedPeriod == "الشهر الحالي" ? _clock.Today : null;
            HasPeriodWarning = month is null;
            PeriodWarning = month is null
                ? "كل الفترات: اللوحة بتحمّل كل الأوامر النشطة وبتعرض أول " +
                  QtyFormat.Value(ListCap.DefaultLimit) +
                  " كارت في كل مرحلة — اختر «الشهر الحالي» للأسرع."
                : null;
            var board = await _production.KanbanAsync(DepartmentFilter, month);
            _board = board;
            var today = _clock.Today;

            _allColumns.Clear();
            foreach (var column in board.Columns)
            {
                _allColumns.Add(new KanbanColumnItem(column, today));
            }

            ActiveCountLabel = board.ActiveOrders.ToString("N0", CultureInfo.InvariantCulture);
            ActivePiecesLabel = board.ActivePieces.ToString("N0", CultureInfo.InvariantCulture);
            LateLabel = board.LateOrders.ToString("N0", CultureInfo.InvariantCulture);

            // نفس نطاق اللوحة (حالة الأمر + القسم + الفترة) — الحساب في الخدمة مش هنا.
            TodayStagesLabel = (await _production.ActiveStagesTodayAsync(DepartmentFilter, month))
                .ToString("N0", CultureInfo.InvariantCulture);

            ApplySearch(board);
        }
        finally
        {
            IsLoading = false;
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>بحث فوري: بيبدأ يفلتر بعد ٢٠٠ms من آخر حرف، بالكود أو العميل أو التصميم.</summary>
    partial void OnSearchTextChanged(string value) => DebouncedSearch();

    private void DebouncedSearch()
    {
        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;
        _ = Task.Delay(200, token).ContinueWith(task =>
        {
            if (!task.IsCanceled) ApplySearch();
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void ApplySearch() => ApplySearch(_board);

    /// <summary>يبني الأعمدة من <c>_allColumns</c>. <paramref name="board"/> هو اللوحة اللي التحميل ده جابها.</summary>
    private void ApplySearch(KanbanBoard? board)
    {
        var term = (SearchText ?? string.Empty).Trim().ToLowerInvariant();
        Columns.Clear();
        var hiddenCards = 0;
        var shownCards = 0;
        foreach (var column in _allColumns)
        {
            var matched = term.Length == 0
                ? column.Cards
                : new ObservableCollection<KanbanCardItem>(column.Cards.Where(c => c.SearchBlob.Contains(term)));

            // سقف عرض لكل مرحلة (٥٠٠ كارت) — نفس سقف باقي الشاشات، عشان العمود يفضل قابل للاستخدام.
            var capped = CappedList<KanbanCardItem>.All(matched);
            hiddenCards += capped.Total - capped.Items.Count;
            shownCards += capped.Items.Count;
            Columns.Add(new KanbanColumnItem(new KanbanColumn(column.IsReady ? "ready" : "other", column.Title,
                Array.Empty<KanbanCard>()), capped.Items));
        }

        CapNote = hiddenCards > 0
            ? "عرض أول " + shownCards.ToString("N0", CultureInfo.InvariantCulture) + " كارت من " +
              (shownCards + hiddenCards).ToString("N0", CultureInfo.InvariantCulture) +
              " — ضيّق الفترة أو القسم تشوف الباقي"
            : string.Empty;

        HasFilter = !string.IsNullOrWhiteSpace(SearchText) || DepartmentFilter != "all";
        // IsEmpty بتخفي اللوحة كلها في الـXAML — فمصدرها بيانات اللوحة اللي التحميل ده جابها،
        // مش Columns اللي ممكن تكون وسط إعادة بناء (تحميل متداخل شال _allColumns)
        // فتختفي لوحة فيها أوامر والعدادات شغالة.
        // الاستثناء الوحيد: بحث/قسم شغّال مالوش نتايج فعلاً (_allColumns متبنية وكاملة) —
        // دي حالة «مفيش نتائج» مقصودة وEmptyState بيقولها.
        var filteredNoMatches = HasFilter && _allColumns.Count > 0 && Columns.All(c => c.Cards.Count == 0);
        IsEmpty = board is null || board.ActiveOrders == 0 || filteredNoMatches;
    }

    // على البوابة: تغيير الفترة بييجي من الكومبو وقت الفتح، ولو دخل مع تحميل الشاشة بيدوّر على _allColumns
    // وهي فاضية. البوابة بترتّبه ورا التحميل الشغّال.
    partial void OnSelectedPeriodChanged(string value) => _ = ScreenLoadGate.EnqueueAsync(this, LoadAsync);

    [RelayCommand]
    private async Task FilterAsync(string department)
    {
        DepartmentFilter = department;
        await LoadAsync();
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;
}
