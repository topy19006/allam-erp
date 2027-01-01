using System.Globalization;
using System.Collections.ObjectModel;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// بند ١٥٠: تنبيه الصباح — مين غايب النهاردة، مين متأخر، مين نسي يبصم انصراف،
/// مين عليه عهدة متأخرة، وعقود قربت تنتهي.
/// </summary>
public sealed partial class HrDailyAlertsViewModel : ObservableObject
{
    private readonly HrAlertsService _alerts;
    private readonly IClock _clock;

    public HrDailyAlertsViewModel(HrAlertsService alerts, IClock clock)
    {
        _alerts = alerts;
        _clock = clock;
    }

    public ObservableCollection<string> Absent { get; } = new();
    public ObservableCollection<string> Late { get; } = new();
    public ObservableCollection<string> MissingCheckout { get; } = new();
    public ObservableCollection<string> Custody { get; } = new();
    public ObservableCollection<string> Contracts { get; } = new();

    /// <summary>كل التنبيهات زي ما نزلت — البحث بيفلتر منها من غير رجوع للخدمة.</summary>
    private readonly List<string> _allAbsent = new();
    private readonly List<string> _allLate = new();
    private readonly List<string> _allMissingCheckout = new();
    private readonly List<string> _allCustody = new();
    private readonly List<string> _allContracts = new();

    /// <summary>فلتر بحث باسم الموظف أو نص التنبيه.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplySearchFilter();
    }

    /// <summary>زر «امسح البحث» في الحالة الفاضية.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void ApplySearchFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        FillFiltered(Absent, _allAbsent, term);
        FillFiltered(Late, _allLate, term);
        FillFiltered(MissingCheckout, _allMissingCheckout, term);
        FillFiltered(Custody, _allCustody, term);
        FillFiltered(Contracts, _allContracts, term);
    }

    private static void FillFiltered(ObservableCollection<string> target, List<string> source, string term)
    {
        target.Clear();
        foreach (var value in source)
        {
            if (term.Length == 0 || value.Contains(term, StringComparison.OrdinalIgnoreCase)) target.Add(value);
        }
    }

    [ObservableProperty] private string todayLabel = string.Empty;
    [ObservableProperty] private string absentCountLabel = "0";
    [ObservableProperty] private string lateCountLabel = "0";
    [ObservableProperty] private string custodyCountLabel = "0";
    /// <summary>رسالة الشاشة: خطأ تحميل التنبيهات.</summary>
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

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
        try
        {
            await LoadCoreAsync();
            Show(string.Empty);
        }
        catch (Exception ex)
        {
            Show($"تعذّر تحميل تنبيه الصباح: {ex.Message}");
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }

    private async Task LoadCoreAsync()
    {
        var alert = await _alerts.DailyAsync();
        TodayLabel = alert.Date.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        Fill(_allAbsent, alert.Absent);
        Fill(_allLate, alert.Late);
        Fill(_allMissingCheckout, alert.MissingCheckout);
        Fill(_allCustody, alert.CustodyOverdue);
        Fill(_allContracts, alert.ContractsExpiring);

        ApplySearchFilter();

        AbsentCountLabel = alert.Absent.Count.ToString();
        LateCountLabel = alert.Late.Count.ToString();
        CustodyCountLabel = alert.CustodyOverdue.Count.ToString();
    }

    private static void Fill(List<string> target, IReadOnlyList<string> values)
    {
        target.Clear();
        foreach (var value in values) target.Add(value);
    }
}
