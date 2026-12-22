using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class SilkProfitRowItem
{
    public SilkProfitRowItem(SilkProfitRow row)
    {
        JobNumber = row.JobNumber;
        JobTitle = row.JobTitle;
        CustomerName = row.CustomerName;
        Qty = row.EffectiveQty.ToString("N0", CultureInfo.InvariantCulture);
        Revenue = row.Revenue.ToString("N2", CultureInfo.InvariantCulture);
        Materials = row.Materials.ToString("N2", CultureInfo.InvariantCulture);
        Labor = row.Labor.ToString("N2", CultureInfo.InvariantCulture);
        Waste = row.Waste.ToString("N2", CultureInfo.InvariantCulture);
        Profit = row.Profit.ToString("N2", CultureInfo.InvariantCulture);
        ProfitPct = row.ProfitPct.ToString("N1", CultureInfo.InvariantCulture) + "%";
        ProfitTone = row.IsLoss ? "#A84A32" : "#0B4A38";
        Status = row.IsLoss ? "خسران" : row.ProfitPct < 20m ? "هامش ضعيف" : "مربح";
        PillBackground = row.IsLoss ? "#F7E3DC" : row.ProfitPct < 20m ? "#F7EDD6" : "#EAF2ED";
        PillForeground = row.IsLoss ? "#A84A32" : row.ProfitPct < 20m ? "#8C6420" : "#0B4A38";
    }

    public string JobNumber { get; }
    public string JobTitle { get; }
    public string CustomerName { get; }
    public string Qty { get; }
    public string Revenue { get; }
    public string Materials { get; }
    public string Labor { get; }
    public string Waste { get; }
    public string Profit { get; }
    public string ProfitPct { get; }
    public string ProfitTone { get; }
    public string Status { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

/// <summary>ربحية أوامر الطباعة وإنتاجية الفترة — من تقارير SilkScreenService.</summary>
public sealed partial class SilkProfitViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string totalRevenue = "0.00";
    [ObservableProperty] private string totalProfit = "0.00";
    [ObservableProperty] private string totalMaterials = "0.00";
    [ObservableProperty] private string totalLabor = "0.00";
    [ObservableProperty] private string totalWaste = "0.00";
    [ObservableProperty] private string piecesPerHour = "0";
    [ObservableProperty] private string defectPct = "0";
    [ObservableProperty] private string reprintRate = "0";
    [ObservableProperty] private string periodLabel = "—";
    [ObservableProperty] private string previousLabel = "—";
    [ObservableProperty] private string previousPiecesPerHour = "0";
    [ObservableProperty] private string previousDefectPct = "0";

    public SilkProfitViewModel(SilkScreenService silk)
    {
        _silk = silk;
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddDays(-30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ToDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<SilkProfitRowItem> Rows { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var from = ParseDate(FromDate, DateOnly.FromDateTime(DateTime.Today).AddDays(-30));
            var to = ParseDate(ToDate, DateOnly.FromDateTime(DateTime.Today));

            var rows = await _silk.ProfitabilityReportAsync(from, to);
            Rows.Clear();
            foreach (var row in rows) Rows.Add(new SilkProfitRowItem(row));
            IsEmpty = Rows.Count == 0;

            TotalRevenue = rows.Sum(r => r.Revenue).ToString("N2", CultureInfo.InvariantCulture);
            TotalProfit = rows.Sum(r => r.Profit).ToString("N2", CultureInfo.InvariantCulture);
            TotalMaterials = rows.Sum(r => r.Materials).ToString("N2", CultureInfo.InvariantCulture);
            TotalLabor = rows.Sum(r => r.Labor).ToString("N2", CultureInfo.InvariantCulture);
            TotalWaste = rows.Sum(r => r.Waste).ToString("N2", CultureInfo.InvariantCulture);

            var productivity = await _silk.ProductivityAsync(from, to);
            PiecesPerHour = productivity.Current.PiecesPerHour.ToString("N1", CultureInfo.InvariantCulture);
            DefectPct = productivity.Current.DefectPct.ToString("N1", CultureInfo.InvariantCulture);
            ReprintRate = productivity.Current.ReprintRate.ToString("N1", CultureInfo.InvariantCulture);
            PeriodLabel = productivity.PeriodLabel;
            PreviousLabel = productivity.PreviousLabel;
            PreviousPiecesPerHour = productivity.Previous.PiecesPerHour.ToString("N1", CultureInfo.InvariantCulture);
            PreviousDefectPct = productivity.Previous.DefectPct.ToString("N1", CultureInfo.InvariantCulture);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static DateOnly ParseDate(string value, DateOnly fallback) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : fallback;

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
