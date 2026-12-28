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
public sealed partial class AssetsViewModel : ObservableObject
{
    private readonly FixedAssetService _assets;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading = true;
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

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var rows = await _assets.ListAsync();
            Rows.Clear();
            foreach (var row in rows) Rows.Add(new AssetItem(row));
            TotalAssets = rows.Sum(r => r.Cost).ToString("N2", CultureInfo.InvariantCulture);
            TotalBookValue = rows.Sum(r => r.BookValue).ToString("N2", CultureInfo.InvariantCulture);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (!decimal.TryParse(CostText, NumberStyles.Number, CultureInfo.InvariantCulture, out var cost)
            || !decimal.TryParse(ResidualText, NumberStyles.Number, CultureInfo.InvariantCulture, out var residual)
            || !int.TryParse(LifeMonths, out var life)
            || !DateOnly.TryParseExact(PurchaseDate, AppDate.AcceptedFormats, out var purchased))
        {
            StatusMessage = "راجع التكلفة والقيمة التخريدية والعمر والتاريخ";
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
            ? (result.Value == 0m ? "الشهر ده اتعمل خلاص" : $"اترحّل إهلاك {result.Value:N2} للشهر {Month}")
            : result.Error.Message;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
