using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class AssetItem
{
    public AssetItem(AssetRow row)
    {
        Id = row.Id;
        Code = row.Code;
        Name = row.Name;
        Category = row.Category ?? "—";
        Cost = MoneyFormat.Amount(row.Cost);
        Monthly = row.MonthlyAmount.ToString("N2", CultureInfo.InvariantCulture);
        Accumulated = row.Accumulated.ToString("N2", CultureInfo.InvariantCulture);
        BookValue = MoneyFormat.Amount(row.BookValue);
        Purchase = row.PurchaseDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        Status = row.Status == "fully_depreciated" ? "مهلك بالكامل" : "نشط";
        Center = row.CostCenter ?? "—";
        var ratio = row.Cost == 0m ? 0d : (double)Math.Round(row.BookValue / row.Cost * 100m, 0);
        BookValueRatio = Math.Clamp(ratio, 0d, 100d);
    }

    /// <summary>بند ١٣٨: المتبقي من التكلفة كنسبة — بيتعرض كشريط تقدم مش رقم مجرّد.</summary>
    public double BookValueRatio { get; }

    public int Id { get; }
    public string Code { get; }
    public string Name { get; }
    public string Category { get; }
    public string Cost { get; }
    public string Monthly { get; }
    public string Accumulated { get; }
    public string BookValue { get; }
    public string Purchase { get; }
    public string Status { get; }
    public string Center { get; }
}

/// <summary>الأصول والإهلاك: سجل أصول، إهلاك شهري تلقائي بالقيد، وقيمة دفترية في أي تاريخ.</summary>
public sealed partial class AssetsViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly FixedAssetService _assets;
    private readonly IClock _clock;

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
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string code = string.Empty;
    [ObservableProperty] private string name = string.Empty;
    [ObservableProperty] private string category = "معدات";
    [ObservableProperty] private string costText = string.Empty;
    [ObservableProperty] private string residualText = "0";
    [ObservableProperty] private string lifeMonths = "60";
    [ObservableProperty] private string purchaseDate = string.Empty;
    [ObservableProperty] private string month = string.Empty;
    [ObservableProperty] private string totalAssets = "0";
    [ObservableProperty] private string totalBookValue = "0";

    public AssetsViewModel(FixedAssetService assets, IClock clock)
    {
        _assets = assets;
        _clock = clock;
        PurchaseDate = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        Month = _clock.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<AssetItem> Rows { get; } = new();

    /// <summary>كل الأصول المحمّلة — البحث بيفلتر منها من غير إعادة تحميل.</summary>
    private readonly List<AssetItem> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش أصول».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyFilter();
    }

    /// <summary>بحث محلي في الأصول بالكود أو الاسم أو التصنيف أو مركز التكلفة — من غير إعادة تحميل.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Category.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Center.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Status.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    /// <summary>زر «امسح البحث» جوه حالة «مفيش نتائج».</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var rows = await _assets.ListAsync();
            _allRows.Clear();
            foreach (var row in rows) _allRows.Add(new AssetItem(row));
            ApplyFilter();
            TotalAssets = rows.Sum(r => r.Cost).ToString("N2", CultureInfo.InvariantCulture);
            TotalBookValue = rows.Sum(r => r.BookValue).ToString("N2", CultureInfo.InvariantCulture);
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        if ((string.IsNullOrWhiteSpace(CostText) || !AllamErp.Shared.ArabicInput.TryNumber(CostText, out var cost))
            || (string.IsNullOrWhiteSpace(ResidualText) || !AllamErp.Shared.ArabicInput.TryNumber(ResidualText, out var residual))
            || (string.IsNullOrWhiteSpace(LifeMonths) || !AllamErp.Shared.ArabicInput.TryInt(LifeMonths, out var life))
            || !DateOnly.TryParseExact(PurchaseDate, AppDate.AcceptedFormats, out var purchased))
        {
            StatusMessage = "التكلفة والقيمة التخريدية والعمر لازم يكونوا أرقام، والتاريخ صح";
            return;
        }

        var result = await _assets.CreateAsync(Code, Name, Category, cost, residual, life, purchased, null);
        StatusMessage = result.IsSuccess ? $"اتسجل الأصل {Name}" : result.Error.Message;
        if (result.IsSuccess)
        {
            Code = string.Empty;
            Name = string.Empty;
            CostText = string.Empty;
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task DepreciateAsync()
    {
        var result = await _assets.DepreciateMonthAsync(Month);
        StatusMessage = result.IsSuccess
            ? (result.Value == 0m ? "الشهر ده اتعمل خلاص" : $"اترحّل إهلاك {ArFormat.Number((result.Value), "N2")} للشهر {Month}")
            : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
