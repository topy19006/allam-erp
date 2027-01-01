using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>تنبيه واحد على الشاشة.</summary>
public sealed class AlertRowItem
{
    public AlertRowItem(HomeAlert alert)
    {
        Key = alert.Key;
        Kind = alert.Kind;
        Title = alert.Title;
        Detail = alert.Detail;
        Severity = alert.Severity;
        ActionLabel = alert.ActionLabel;
        ScreenKey = alert.ScreenKey;
        TargetId = alert.TargetId;
        IsDone = alert.IsDone;
        DoneAt = alert.DoneAt ?? string.Empty;
        Pill = alert.Severity == "danger" ? "عاجل" : "متابعة";
        PillBackground = alert.Severity == "danger" ? "#FBEFEC" : "#FBF3E4";
        PillForeground = alert.Severity == "danger" ? "#B4433A" : "#B07B2E";
    }

    public string Key { get; }
    public string Kind { get; }
    public string Title { get; }
    public string Detail { get; }
    public string Severity { get; }
    public string ActionLabel { get; }
    public string? ScreenKey { get; }
    public int? TargetId { get; }
    public bool IsDone { get; }
    public string DoneAt { get; }
    public string Pill { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

/// <summary>
/// مجموعة تنبيهات بخطورة واحدة (بند ٤٧): متأخر / قريب / عادي، وكل مجموعة بعدّادها.
/// </summary>
public sealed class AlertGroupItem
{
    public AlertGroupItem(string key, string title, string detail, string tone)
    {
        Key = key;
        Title = title;
        Detail = detail;
        Tone = tone;
    }

    public string Key { get; }
    public string Title { get; }
    public string Detail { get; }
    public string Tone { get; }
    public ObservableCollection<AlertRowItem> Items { get; } = new();
    public string CountLabel => Items.Count.ToString("N0", CultureInfo.InvariantCulture);
    public bool IsEmpty => Items.Count == 0;
}

/// <summary>
/// مركز التنبيهات الكامل: كل اللي محتاج تصرف — أمر متأخر، صنف خلص، عميل متأخر، ترخيص قرب يخلص —
/// ومعاه زر «تم» لكل تنبيه وزر يفتح الشاشة المعنية.
/// </summary>
public sealed partial class HomeAlertsViewModel : ObservableObject
{
    private readonly HomeInsightsService _service;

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
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string openCount = "0";
    [ObservableProperty] private string doneCount = "0";
    [ObservableProperty] private bool hasOpen = true;
    [ObservableProperty] private string filter = "all";

    public HomeAlertsViewModel(AppDbContext db, IClock clock, ICurrentUser user, ILicenseService license)
    {
        _service = new HomeInsightsService(db, clock, user, license);
    }

    public ObservableCollection<AlertRowItem> Open { get; } = new();
    public ObservableCollection<AlertRowItem> Done { get; } = new();

    /// <summary>كل التنبيهات زي ما نزلت — البحث بيفلتر منها من غير رجوع للخدمة.</summary>
    private readonly List<AlertRowItem> _allOpen = new();
    private readonly List<AlertRowItem> _allDone = new();

    /// <summary>فلتر بحث في التنبيهات بالعنوان أو التفاصيل.</summary>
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
        Open.Clear();
        foreach (var row in _allOpen)
        {
            if (term.Length == 0 || Matches(row, term)) Open.Add(row);
        }

        Done.Clear();
        foreach (var row in _allDone)
        {
            if (term.Length == 0 || Matches(row, term)) Done.Add(row);
        }

        BuildGroups();
    }

    private static bool Matches(AlertRowItem row, string term) =>
        row.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
        || row.Detail.Contains(term, StringComparison.OrdinalIgnoreCase)
        || row.Kind.Contains(term, StringComparison.OrdinalIgnoreCase)
        || row.Pill.Contains(term, StringComparison.OrdinalIgnoreCase);

    /// <summary>بند ٤٧: التنبيهات مجمّعة بالخطورة — متأخر، قريب، عادي.</summary>
    public ObservableCollection<AlertGroupItem> Groups { get; } = new();

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var alerts = await _service.LoadAlertsAsync();

            Open.Clear();
            Done.Clear();
            _allOpen.Clear();
            _allDone.Clear();
            foreach (var alert in alerts)
            {
                var row = new AlertRowItem(alert);
                if (alert.IsDone) _allDone.Add(row);
                else _allOpen.Add(row);
            }

            OpenCount = _allOpen.Count.ToString("N0", CultureInfo.InvariantCulture);
            DoneCount = _allDone.Count.ToString("N0", CultureInfo.InvariantCulture);
            HasOpen = _allOpen.Count > 0;
            // نفس كلمات البلاطتين تحت (تنبيهات معلّقة / اتعملت): نفس الرقم بكلمتين مختلفتين
            // بيخلّي الشاشة تبان غلط حتى لما تكون صح.
            Subtitle = $"تنبيهات معلّقة: {OpenCount} · اتعملت: {DoneCount}";
            ApplySearchFilter();
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>بند ٤٧: ٣ مجموعات بالخطورة — المتأخر الأول، وبعده القريب، وبعده العادي.</summary>
    private void BuildGroups()
    {
        Groups.Clear();
        var critical = new AlertGroupItem("critical", "متأخر", "فات ميعاده ومحتاج تصرف النهاردة", "danger");
        var soon = new AlertGroupItem("soon", "قريب", "قرب ميعاده — بيتابع", "warning");
        var normal = new AlertGroupItem("normal", "عادي", "متابعة عادية", "normal");

        foreach (var row in Open)
        {
            var target = row.Severity switch
            {
                "danger" => critical,
                "warning" => soon,
                _ => normal
            };
            target.Items.Add(row);
        }

        Groups.Add(critical);
        Groups.Add(soon);
        Groups.Add(normal);
    }

    [RelayCommand]
    private async Task MarkDoneAsync(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        await _service.AcknowledgeAlertAsync(key);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task UndoAsync(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        await _service.UndoAcknowledgeAsync(key);
        await LoadAsync();
    }

    [RelayCommand]
    private void OpenTarget(AlertRowItem? row)
    {
        if (row?.ScreenKey is null) return;
        if (row.TargetId is { } id) ScreenRequest.Set(row.ScreenKey, id);
        ShellNavigation.Show(row.ScreenKey);
    }
}
