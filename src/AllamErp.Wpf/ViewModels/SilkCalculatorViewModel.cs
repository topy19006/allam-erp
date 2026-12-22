using System.Globalization;
using AllamErp.Domain.Calculators;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// حاسبة سعر الطباعة: ١١ مدخل من نموذج القسم، وتطلع التكلفة الحقيقية للقطعة والأمر،
/// نقطة التعادل، وأربعة أسعار مقترحة حسب الكمية. كل الأرقام من SilkScreenCosting.
/// </summary>
public sealed partial class SilkCalculatorViewModel : ObservableObject
{
    private static string N(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    [ObservableProperty] private string quantity = "500";
    [ObservableProperty] private string colorsCount = "2";
    [ObservableProperty] private string screensCount = "2";
    [ObservableProperty] private string inkCostPerKg = "350";
    [ObservableProperty] private string inkGramsPerPrint = "8";
    [ObservableProperty] private string filmCostPerColor = "50";
    [ObservableProperty] private string emulsionCostPerScreen = "70";
    [ObservableProperty] private string laborCostPerPiece = "3.5";
    [ObservableProperty] private string electricityCostPerPiece = "0.5";
    [ObservableProperty] private string cleaningSolventsCostTotal = "150";
    [ObservableProperty] private string sellingPricePerPiece = "22";

    [ObservableProperty] private string inkCost = "0.00";
    [ObservableProperty] private string prepCost = "0.00";
    [ObservableProperty] private string laborCost = "0.00";
    [ObservableProperty] private string overheadCost = "0.00";
    [ObservableProperty] private string unitCost = "0.00";
    [ObservableProperty] private string jobCost = "0.00";
    [ObservableProperty] private string revenue = "0.00";
    [ObservableProperty] private string profit = "0.00";
    [ObservableProperty] private string profitPerPiece = "0.00";
    [ObservableProperty] private string margin = "0.00";
    [ObservableProperty] private string breakEven = "0.00";
    [ObservableProperty] private string price20 = "0.00";
    [ObservableProperty] private string price30 = "0.00";
    [ObservableProperty] private string price40 = "0.00";
    [ObservableProperty] private string price50 = "0.00";
    [ObservableProperty] private string verdict = "—";
    [ObservableProperty] private string verdictBackground = "#EAF2ED";
    [ObservableProperty] private string verdictForeground = "#0B4A38";
    [ObservableProperty] private string summary = string.Empty;

    public SilkCalculatorViewModel() => Recalculate();

    private static decimal Parse(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;

    private static int ParseInt(string value) =>
        int.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;

    [RelayCommand]
    private void Recalculate()
    {
        var result = SilkScreenCosting.Calculate(new SilkScreenCostingParams(
            Quantity: ParseInt(Quantity),
            ColorsCount: ParseInt(ColorsCount),
            ScreensCount: ParseInt(ScreensCount),
            InkCostPerKg: Parse(InkCostPerKg),
            InkGramsPerPrint: Parse(InkGramsPerPrint),
            FilmCostPerColor: Parse(FilmCostPerColor),
            EmulsionCostPerScreen: Parse(EmulsionCostPerScreen),
            LaborCostPerPiece: Parse(LaborCostPerPiece),
            ElectricityCostPerPiece: Parse(ElectricityCostPerPiece),
            CleaningSolventsCostTotal: Parse(CleaningSolventsCostTotal),
            SellingPricePerPiece: Parse(SellingPricePerPiece)));

        InkCost = N(result.InkCostPerPiece);
        PrepCost = N(result.ScreensPrepCostPerPiece);
        LaborCost = N(result.LaborCostPerPiece);
        OverheadCost = N(result.OverheadCostPerPiece);
        UnitCost = N(result.TotalUnitCost);
        JobCost = N(result.TotalJobCost);
        Revenue = N(result.TotalRevenue);
        Profit = N(result.NetProfit);
        ProfitPerPiece = N(result.ProfitPerPiece);
        Margin = N(result.ProfitMarginPercent);
        BreakEven = N(result.BreakEvenPrice);
        Price20 = N(result.RecommendedPrice20);
        Price30 = N(result.RecommendedPrice30);
        Price40 = N(result.RecommendedPrice40);
        Price50 = N(result.RecommendedPrice50);

        (Verdict, VerdictBackground, VerdictForeground) = result.IsLoss
            ? ("خسارة", "#F7E3DC", "#A84A32")
            : result.IsLowMargin ? ("هامش ضعيف", "#F7EDD6", "#8C6420")
            : ("مربح", "#EAF2ED", "#0B4A38");

        Summary = $"الكمية {ParseInt(Quantity).ToString("N0", CultureInfo.InvariantCulture)} قطعة · " +
                  $"{ParseInt(ColorsCount).ToString("N0", CultureInfo.InvariantCulture)} لون · " +
                  $"{ParseInt(ScreensCount).ToString("N0", CultureInfo.InvariantCulture)} شبلونة · " +
                  $"الهامش {Margin}%";
    }

    partial void OnQuantityChanged(string value) => Recalculate();
    partial void OnColorsCountChanged(string value) => Recalculate();
    partial void OnScreensCountChanged(string value) => Recalculate();
    partial void OnInkCostPerKgChanged(string value) => Recalculate();
    partial void OnInkGramsPerPrintChanged(string value) => Recalculate();
    partial void OnFilmCostPerColorChanged(string value) => Recalculate();
    partial void OnEmulsionCostPerScreenChanged(string value) => Recalculate();
    partial void OnLaborCostPerPieceChanged(string value) => Recalculate();
    partial void OnElectricityCostPerPieceChanged(string value) => Recalculate();
    partial void OnCleaningSolventsCostTotalChanged(string value) => Recalculate();
    partial void OnSellingPricePerPieceChanged(string value) => Recalculate();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
