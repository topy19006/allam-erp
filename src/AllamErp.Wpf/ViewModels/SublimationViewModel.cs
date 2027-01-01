using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// لوحة قسم السبليميشن: المراحل الأربعة (تصميم معكوس ← طباعة على الورق ← كبس حراري ← تشطيب وفحص)،
/// الأوامر الشغالة في كل مرحلة، وكارت المكبس للأمر المختار. الأمر الجديد بيتعمل من هنا.
/// </summary>
public sealed partial class SublimationViewModel : ObservableObject
{
    private static string N(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private readonly SublimationService _service;

    public SublimationViewModel(SublimationService service) => _service = service;

    public ObservableCollection<SublimationOrderRow> InDesign { get; } = new();
    public ObservableCollection<SublimationOrderRow> InPrinting { get; } = new();
    public ObservableCollection<SublimationOrderRow> InPressing { get; } = new();
    public ObservableCollection<SublimationOrderRow> InFinishing { get; } = new();
    public ObservableCollection<SublimationOrderRow> Recent { get; } = new();

    private readonly List<SublimationOrderRow> _allDesign = new();
    private readonly List<SublimationOrderRow> _allPrinting = new();
    private readonly List<SublimationOrderRow> _allPressing = new();
    private readonly List<SublimationOrderRow> _allFinishing = new();
    private readonly List<SublimationOrderRow> _allRecent = new();

    /// <summary>بحث محلي في أوامر اللوحة — مش بيروح للداتابيز ولا بيعيد التحميل.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش داتا».</summary>
    [ObservableProperty] private bool isSearching;

    /// <summary>المراحل الأربعة كلها فاضية — بعد البحث أو أصلًا.</summary>
    [ObservableProperty] private bool hasNoBoardResults;

    [ObservableProperty] private string designCount = "0";
    [ObservableProperty] private string printingCount = "0";
    [ObservableProperty] private string pressingCount = "0";
    [ObservableProperty] private string finishingCount = "0";
    [ObservableProperty] private string metresRunning = "0.00";
    [ObservableProperty] private string revenue = "0.00";
    [ObservableProperty] private string profit = "0.00";
    [ObservableProperty] private string profitTone = "success";

    // كارت المكبس: حرارة / زمن / ضغط / بروفايل
    [ObservableProperty] private string pressCardOrder = "اختار أمر من اللوحة";
    [ObservableProperty] private string pressTemperature = "—";
    [ObservableProperty] private string pressSeconds = "—";
    [ObservableProperty] private string pressPressure = "—";
    [ObservableProperty] private string pressProfile = "—";
    [ObservableProperty] private string pressMetres = "—";

    // [8] فلتر فترة اللوحة — الأرقام والمؤشرات على أوامر الفترة بس.
    [ObservableProperty] private DateTime fromDate = DateTime.Today.AddDays(-30);
    [ObservableProperty] private DateTime toDate = DateTime.Today;

    // [16] المتر الخارج والهالك بيتكتبوا قبل نقل المرحلة بدل ما يتسجلوا صفر.
    [ObservableProperty] private string advanceMetres = string.Empty;
    [ObservableProperty] private string advanceWaste = "0";

    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";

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
        var completed = false;
        BeginLoadVisual();
    try
    {
        var board = await _service.LoadBoardAsync(DateOnly.FromDateTime(FromDate), DateOnly.FromDateTime(ToDate));

        Fill(_allDesign, board.Running, SublimationStatus.Design);
        Fill(_allPrinting, board.Running, SublimationStatus.Printing);
        Fill(_allPressing, board.Running, SublimationStatus.Pressing);
        Fill(_allFinishing, board.Running, SublimationStatus.Finishing);

        _allRecent.Clear();
        foreach (var row in board.Recent) _allRecent.Add(row);

        ApplySearch();

        DesignCount = board.InDesign.ToString("N0", CultureInfo.InvariantCulture);
        PrintingCount = board.InPrinting.ToString("N0", CultureInfo.InvariantCulture);
        PressingCount = board.InPressing.ToString("N0", CultureInfo.InvariantCulture);
        FinishingCount = board.InFinishing.ToString("N0", CultureInfo.InvariantCulture);
        MetresRunning = N(board.MetresRunning);
        Revenue = MoneyFormat.Amount(board.Revenue);
        Profit = MoneyFormat.Amount(board.Profit);
        ProfitTone = board.Profit < 0m ? "danger" : "success";

        if (InPressing.Count > 0)
            await ShowPressCardAsync(InPressing[0].Id);
        else if (InPrinting.Count > 0)
            await ShowPressCardAsync(InPrinting[0].Id);

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private static void Fill(List<SublimationOrderRow> target, IReadOnlyList<SublimationOrderRow> rows,
        string status)
    {
        target.Clear();
        foreach (var row in rows.Where(r => r.Status == status)) target.Add(row);
    }

    partial void OnSearchTextChanged(string value) => ApplySearch();

    /// <summary>بحث محلي برقم الأمر أو العميل أو التصميم على المراحل الأربعة والمنتهية — من غير إعادة تحميل.</summary>
    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        IsSearching = term.Length > 0;
        FilterInto(InDesign, _allDesign, term);
        FilterInto(InPrinting, _allPrinting, term);
        FilterInto(InPressing, _allPressing, term);
        FilterInto(InFinishing, _allFinishing, term);
        FilterInto(Recent, _allRecent, term);
        HasNoBoardResults = InDesign.Count == 0 && InPrinting.Count == 0 && InPressing.Count == 0 && InFinishing.Count == 0;
    }

    private static void FilterInto(ObservableCollection<SublimationOrderRow> target, List<SublimationOrderRow> source,
        string term)
    {
        target.Clear();
        foreach (var row in source)
        {
            if (term.Length == 0
                || row.OrderNumber.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.CustomerName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.DesignName.Contains(term, StringComparison.OrdinalIgnoreCase))
                target.Add(row);
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>كارت المكبس بيتقرا من الأمر نفسه — حرارة وزمن وضغط وبروفايل.</summary>
    public async Task ShowPressCardAsync(int orderId)
    {
        var detail = await _service.LoadAsync(orderId);
        if (detail is null) return;

        PressCardOrder = $"{detail.OrderNumber} — {detail.CustomerName}";
        PressTemperature = detail.PressTemperatureC > 0m ? $"{(detail.PressTemperatureC).ToString("N0", CultureInfo.InvariantCulture)} °م" : "—";
        PressSeconds = detail.PressSeconds > 0 ? $"{(detail.PressSeconds).ToString("N0", CultureInfo.InvariantCulture)} ثانية" : "—";
        PressPressure = detail.PressPressure > 0m ? $"{ArFormat.Number((detail.PressPressure), "N2")} بار" : "—";
        PressProfile = string.IsNullOrWhiteSpace(detail.PressProfile) ? "—" : detail.PressProfile!;
        PressMetres = $"{ArFormat.Number((detail.FabricMetres), "N2")} متر · عرض {(detail.RollWidthCm).ToString("N0", CultureInfo.InvariantCulture)} سم";
    }

    [RelayCommand]
    private void NewOrder()
    {
        ScreenRequest.Set("SublimationOrder", 0);
        ShellNavigation.Show("SublimationOrder");
    }

    [RelayCommand]
    private void OpenOrder(SublimationOrderRow? row)
    {
        if (row is null) return;
        ScreenRequest.Set("SublimationOrder", row.Id);
        ShellNavigation.Show("SublimationOrder");
    }

    [RelayCommand]
    private void Select(SublimationOrderRow? row)
    {
        if (row is null) return;
        _ = ShowPressCardAsync(row.Id);
    }

    /// <summary>نقل الأمر للمرحلة اللي بعدها من اللوحة مباشرة.</summary>
    [RelayCommand]
    private async Task AdvanceAsync(SublimationOrderRow? row)
    {
        if (row is null) return;

        // المتر الخارج افتراضيًا = طول القماش، والهالك من الخانة (فاضية = صفر).
        var metresOut = AllamErp.Shared.ArabicInput.TryNumber(AdvanceMetres, out var m)
            ? m
            : row.FabricMetres;
        var waste = AllamErp.Shared.ArabicInput.TryNumber(AdvanceWaste, out var w)
            ? w
            : 0m;

        var result = await _service.MoveStageAsync(row.Id, null, metresOut, waste, null, 0m, 0m);
        if (result.IsSuccess)
        {
            Message = $"{row.OrderNumber}: اتنقل لمرحلة {SublimationStatus.Label(SublimationStatus.Next(row.Status))}";
            MessageTone = "success";
            await LoadAsync();
        }
        else
        {
            Message = result.Error?.Message ?? "ماحصلش نقل المرحلة";
            MessageTone = "danger";
        }
    }

    [RelayCommand]
    private void OpenRolls() => ShellNavigation.Show("SublimationRolls");

    /// <summary>حاسبة الربحية — حساب قبل ما الأمر يتعمل.</summary>
    [RelayCommand]
    private void OpenCalculator() => ShellNavigation.Show("SublimationCalculator");

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    /// <summary>فلتر الفترة: آخر ٣٠ يوم / الشهر الحالي / كل الفترات.</summary>
    [RelayCommand]
    private async Task ThisMonthAsync()
    {
        FromDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        ToDate = DateTime.Today;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AllPeriodsAsync()
    {
        FromDate = new DateTime(2000, 1, 1);
        ToDate = DateTime.Today;
        await LoadAsync();
    }
}
