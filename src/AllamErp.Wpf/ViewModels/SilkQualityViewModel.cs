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

public sealed class SilkQualityRowItem
{
    public SilkQualityRowItem(SilkQualityRow row)
    {
        DateLabel = row.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        IssueType = row.IssueType;
        QtyLabel = row.Qty.ToString(CultureInfo.InvariantCulture);
        ReprintLabel = row.ReprintQty.ToString(CultureInfo.InvariantCulture);
        CostLabel = MoneyFormat.Amount(row.Cost);
        ReprintCostLabel = MoneyFormat.Amount(row.ReprintCost);
        Reason = row.Reason ?? "—";
        Action = row.Action ?? "—";
    }

    public string DateLabel { get; }
    public string IssueType { get; }
    public string QtyLabel { get; }
    public string ReprintLabel { get; }
    public string CostLabel { get; }
    public string ReprintCostLabel { get; }
    public string Reason { get; }
    public string Action { get; }
}

public sealed class SilkQualityStatItem
{
    public SilkQualityStatItem(SilkQualityTypeStat stat)
    {
        IssueType = stat.IssueType;
        TimesLabel = stat.Times.ToString(CultureInfo.InvariantCulture);
        QtyLabel = stat.Qty.ToString(CultureInfo.InvariantCulture);
        ReprintLabel = stat.ReprintQty.ToString(CultureInfo.InvariantCulture);
        CostLabel = MoneyFormat.Amount(stat.Cost);
    }

    public string IssueType { get; }
    public string TimesLabel { get; }
    public string QtyLabel { get; }
    public string ReprintLabel { get; }
    public string CostLabel { get; }
}

/// <summary>أمر واحد ونسبة العيوب فيه — للدونات.</summary>
public sealed class SilkJobQualityItem
{
    public SilkJobQualityItem(SilkJobRow row)
    {
        JobNumber = row.JobNumber;
        JobTitle = row.JobTitle;
        QtyLabel = row.QtyPrinted.ToString("N0", CultureInfo.InvariantCulture);
        WasteLabel = row.DefectQty.ToString("N0", CultureInfo.InvariantCulture);
        var total = row.QtyPrinted + row.DefectQty;
        DefectPct = total <= 0 ? 0d : Math.Round(row.DefectQty * 100d / total, 1);
        GoodPct = Math.Round(100 - DefectPct, 1);
    }

    public string JobNumber { get; }
    public string JobTitle { get; }
    public string QtyLabel { get; }
    public string WasteLabel { get; }
    public double DefectPct { get; }
    public double GoodPct { get; }
}

/// <summary>
/// مشاكل الجودة وإعادة الطباعة: نوع المشكلة والكمية وتكلفة الهالك وتكلفة إعادة الطباعة،
/// وتقرير بأكتر مشكلة بتتكرر في الفترة.
/// </summary>
public sealed partial class SilkQualityViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;
    private readonly IAppDbContext _db;

    [ObservableProperty] private SilkPickOption? selectedJob;
    [ObservableProperty] private string issueType = "تسريب";
    [ObservableProperty] private string quantity = string.Empty;
    [ObservableProperty] private string reprintQty = string.Empty;
    [ObservableProperty] private string cost = string.Empty;
    [ObservableProperty] private string reprintCost = string.Empty;
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private string action = string.Empty;
    [ObservableProperty] private string date = string.Empty;
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";

    public SilkQualityViewModel(SilkScreenService silk, IAppDbContext db)
    {
        _silk = silk;
        _db = db;
        var today = DateOnly.FromDateTime(DateTime.Today);
        Date = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        FromDate = today.AddDays(-30).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<SilkPickOption> Jobs { get; } = new();
    public ObservableCollection<string> IssueTypes { get; } = new()
    {
        "تسريب", "عدم ثبات", "مقاس غلط", "لون مختلف", "تلوث", "نقص تغطية"
    };
    public ObservableCollection<SilkQualityRowItem> Rows { get; } = new();
    public ObservableCollection<SilkQualityStatItem> Stats { get; } = new();

    /// <summary>نسبة العيوب لكل أمر — دونات صغيرة جنب كل أمر.</summary>
    public ObservableCollection<SilkJobQualityItem> JobQuality { get; } = new();

    /// <summary>أسباب شائعة تتدوس بدل ما تتكتب كل مرة.</summary>
    public ObservableCollection<string> QuickReasons { get; } = new()
    {
        "تسجيل (Registration) مش مظبوط",
        "تغطية ناقصة",
        "لون مش مطابق",
        "تحميص زيادة",
        "شبلونة مسدودة",
        "حبر مش مخفف صح"
    };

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
        Jobs.Clear();
        var jobPicks = await _silk.ListJobOptionsAsync();
        // «كل الأوامر» أول القايمة: قبل كده الشاشة كانت بتختار أول أمر من غير ما تقول،
        // فالسجل والعدّاد يوروا صفر مشاكل الأمر ده، وكروت «أكثر مشكلة بتتكرر» تورّي ٤٦ عيب
        // على كل الأوامر — رقمين متناقضين على نفس الشاشة.
        Jobs.Add(new SilkPickOption(0, "كل الأوامر"));
        foreach (var job in jobPicks.Rows)
            Jobs.Add(new SilkPickOption(job.Id, $"{job.JobNumber} — {job.DesignName}"));
        if (jobPicks.Total > jobPicks.Rows.Count)
            Jobs.Add(new SilkPickOption(0, $"فيه {jobPicks.Total - jobPicks.Rows.Count} أمر تاني مش في القايمة — استخدم البحث"));

        SelectedJob ??= Jobs.FirstOrDefault();
        await RefreshAsync();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private static int ParseInt(string value) => AllamErp.Shared.ArabicInput.TryInt(value, out var parsedInt) ? parsedInt : 0;

    private static decimal ParseMoney(string value) =>
        AllamErp.Shared.ArabicInput.TryNumber(value, out var parsedNumber) ? parsedNumber : 0m;

    private static DateOnly ParseDate(string value, DateOnly fallback) =>
        DateOnly.TryParseExact(value, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : fallback;

    [RelayCommand]
    private async Task RecordAsync()
    {
        if (SelectedJob is null || SelectedJob.Id == 0)
        {
            Message = "اختار أمر الطباعة";
            MessageTone = "danger";
            return;
        }

        if (ParseInt(Quantity) <= 0)
        {
            Message = "اكتب الكمية اللي فيها العيب";
            MessageTone = "danger";
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var result = await _silk.RecordQualityIssueAsync(SelectedJob.Id, ParseDate(Date, today), IssueType,
            ParseInt(Quantity), ParseInt(ReprintQty), ParseMoney(Cost), ParseMoney(ReprintCost), Reason, Action);

        Message = result.IsSuccess ? "المشكلة اتسجلت" : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "success" : "danger";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshListAsync() => await RefreshAsync();

    /// <summary>سبب شائع: بيتكتب في خانة السبب بضغطة واحدة.</summary>
    [RelayCommand]
    private void UseReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return;
        Reason = string.IsNullOrWhiteSpace(Reason) ? reason : $"{Reason} — {reason}";
    }

    private readonly List<SilkQualityRowItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyQualityFilter();

    /// <summary>بحث في مشاكل الجودة بالنوع أو السبب أو الإجراء — من غير إعادة تحميل.</summary>
    private void ApplyQualityFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.IssueType.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Reason.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Action.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    private async Task RefreshAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = ParseDate(FromDate, today.AddDays(-30));
        var to = ParseDate(ToDate, today);

        _allRows.Clear();
        var jobFilter = SelectedJob is { Id: > 0 } picked ? picked.Id : (int?)null;
        foreach (var row in await _silk.ListQualityIssuesAsync(jobFilter, from, to))
            _allRows.Add(new SilkQualityRowItem(row));
        ApplyQualityFilter();

        Stats.Clear();
        foreach (var stat in await _silk.QualityReportAsync(from, to))
            Stats.Add(new SilkQualityStatItem(stat));

        JobQuality.Clear();
        var jobs = await _silk.ListAsync(new SilkFilter(null, null, null, null, "all", 1, 60));
        foreach (var job in jobs.Rows.Where(j => j.QtyPrinted + j.DefectQty > 0))
            JobQuality.Add(new SilkJobQualityItem(job));

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
