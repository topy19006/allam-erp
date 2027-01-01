using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class AgingRowItem
{
    public AgingRowItem(AgingRow row)
    {
        Name = row.Name;
        Code = row.Code;
        Phone = row.Phone;
        BalanceLabel = MoneyFormat.Amount(row.Balance);
        CurrentLabel = row.Buckets.Current.ToString("N2", CultureInfo.InvariantCulture);
        Days30Label = row.Buckets.Days1To30.ToString("N2", CultureInfo.InvariantCulture);
        Days60Label = row.Buckets.Days31To60.ToString("N2", CultureInfo.InvariantCulture);
        Days90Label = row.Buckets.Days61To90.ToString("N2", CultureInfo.InvariantCulture);
        Over90Label = row.Buckets.Over90.ToString("N2", CultureInfo.InvariantCulture);
        Worst = row.WorstBucket;
        OldestLabel = row.OldestDays.ToString(CultureInfo.InvariantCulture) + " يوم";
        Tone = row.Buckets.Over90 > 0m ? "danger" : row.Buckets.Days61To90 > 0m ? "warning" : "success";

        // تدرّج الخانات من الأصفر للأحمر: كل ما الفلوس أقدم، اللون بيغمق
        CurrentTone = row.Buckets.Current > 0m ? "success" : "neutral";
        Days30Tone = row.Buckets.Days1To30 > 0m ? "warning" : "neutral";
        Days60Tone = row.Buckets.Days31To60 > 0m ? "warning" : "neutral";
        Days90Tone = row.Buckets.Days61To90 > 0m ? "danger" : "neutral";
        Over90Tone = row.Buckets.Over90 > 0m ? "danger" : "neutral";
    }

    public string Name { get; }
    public string Code { get; }
    public string Phone { get; }
    public string BalanceLabel { get; }
    public string CurrentLabel { get; }
    public string Days30Label { get; }
    public string Days60Label { get; }
    public string Days90Label { get; }
    public string Over90Label { get; }
    public string Worst { get; }
    public string OldestLabel { get; }
    public string Tone { get; }
    public string CurrentTone { get; }
    public string Days30Tone { get; }
    public string Days60Tone { get; }
    public string Days90Tone { get; }
    public string Over90Tone { get; }
}

/// <summary>أعمار الديون لكل طرف: عملاء وموردين، ٠-٣٠ / ٣١-٦٠ / ٦١-٩٠ / أكتر من ٩٠ يوم.</summary>
public sealed partial class PartyAgingViewModel : ObservableObject
{
    private readonly SalesService _sales;

    [ObservableProperty] private string kind = "customer";
    [ObservableProperty] private string asOf = string.Empty;

    /// <summary>أعمار الموردين بالرصيد الجاري (مفيش دفعات بتاريخ) — فالتاريخ مش بيدخل في الحساب.</summary>
    [ObservableProperty] private string asOfLabel = "في تاريخ";

    [ObservableProperty] private bool showAsOfDate = true;
    [ObservableProperty] private string totalLabel = "0.00";

    /// <summary>أرصدة افتتاحية مش مرتبطة بفواتير — سطر منفصل، مش مدموج في الأعمار.</summary>
    [ObservableProperty] private string openingOnlyLabel = "0.00";
    [ObservableProperty] private string currentLabel = "0.00";
    [ObservableProperty] private string days30Label = "0.00";
    [ObservableProperty] private string days60Label = "0.00";
    [ObservableProperty] private string days90Label = "0.00";
    [ObservableProperty] private string over90Label = "0.00";

    public PartyAgingViewModel(SalesService sales)
    {
        _sales = sales;
        AsOf = DateOnly.FromDateTime(DateTime.Today).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        UpdateKindLabels();
    }

    public ObservableCollection<AgingRowItem> Rows { get; } = new();

    private readonly List<AgingRowItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في أعمار الديون (اسم الطرف أو الكود) — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter() => LocalSearch.Apply(Rows, _allRows, SearchText);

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
        var today = DateOnly.FromDateTime(DateTime.Today);
        var asOf = DateOnly.TryParseExact(AsOf, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsed) ? parsed : today;

        var result = await _sales.AgingAsync(Kind, asOf);
        _allRows.Clear();
        foreach (var row in result.Rows) _allRows.Add(new AgingRowItem(row));
        ApplyRowFilter();

        TotalLabel = MoneyFormat.Amount(result.Total.Total);
        OpeningOnlyLabel = MoneyFormat.Amount(result.OpeningOnlyTotal);
        CurrentLabel = result.Total.Current.ToString("N2", CultureInfo.InvariantCulture);
        Days30Label = result.Total.Days1To30.ToString("N2", CultureInfo.InvariantCulture);
        Days60Label = result.Total.Days31To60.ToString("N2", CultureInfo.InvariantCulture);
        Days90Label = result.Total.Days61To90.ToString("N2", CultureInfo.InvariantCulture);
        Over90Label = result.Total.Over90.ToString("N2", CultureInfo.InvariantCulture);

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task SwitchKindAsync(string value)
    {
        Kind = value;
        UpdateKindLabels();
        await LoadAsync();
    }

    /// <summary>الموردين: «حتى الآن» ومن غير خانة تاريخ، لأن الأعمار بتتحسب بالرصيد الجاري.</summary>
    private void UpdateKindLabels()
    {
        var supplier = Kind == "supplier";
        AsOfLabel = supplier ? "حتى الآن" : "في تاريخ";
        ShowAsOfDate = !supplier;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Parties");
}
