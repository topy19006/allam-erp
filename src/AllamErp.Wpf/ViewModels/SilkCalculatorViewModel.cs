using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر لون في حاسبة السلك سكرين — الحقول نصية لحد ما تتحول لمدخلات المحرك.</summary>
public sealed partial class SilkColorRow : ObservableObject
{
    [ObservableProperty] private string name = "لون";
    [ObservableProperty] private bool isUnderbase;
    [ObservableProperty] private string areaCm2 = "200";
    [ObservableProperty] private string coveragePct = "50";
    [ObservableProperty] private string depositGramsPerCm2 = "0.02";
    [ObservableProperty] private string inkPricePerKg = "200";
    [ObservableProperty] private string additivePct = "0";
    [ObservableProperty] private bool isSpecialInk;
    [ObservableProperty] private string meshCount = "110";
    [ObservableProperty] private bool reuseScreen;

    public SilkColorInput ToInput() => new(
        Name,
        IsUnderbase,
        Parse(AreaCm2, 0m),
        Parse(CoveragePct, 0m),
        Parse(DepositGramsPerCm2, 0m),
        Parse(InkPricePerKg, 0m),
        Parse(AdditivePct, 0m),
        IsSpecialInk,
        (int)Parse(MeshCount, 0m),
        ReuseScreen ? SilkScreenMode.Reuse : SilkScreenMode.New,
        Parse(ScreenPrepCost, 0m));

    /// <summary>تكلفة تجهيز الشبلونة الجديدة للون.</summary>
    [ObservableProperty] private string screenPrepCost = "120";

    internal static decimal Parse(string? text, decimal fallback) =>
        decimal.TryParse((text ?? string.Empty).Replace("٫", ".").Trim(), NumberStyles.Any,
            CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
}

/// <summary>حاسبة تكلفة وتسعير السلك سكرين — نفس مدخلات ومخرجات النظام القديم.</summary>
public sealed partial class SilkCalculatorViewModel : ObservableObject
{
    [ObservableProperty] private string goodQty = "1000";
    [ObservableProperty] private string sellingPrice = "12";
    [ObservableProperty] private string defectRatePct = "5";
    [ObservableProperty] private string inkLossPct = "10";
    [ObservableProperty] private string fixedInkPerScreenG = "50";
    [ObservableProperty] private string reclaimCostPerScreen = "15";
    [ObservableProperty] private string setupMinutesPerScreen = "20";
    [ObservableProperty] private string piecesPerHour = "120";
    [ObservableProperty] private string machineCostPerHour = "60";
    [ObservableProperty] private string crewSize = "2";
    [ObservableProperty] private string laborRatePerHour = "60";
    [ObservableProperty] private string finishingMinutesPerPiece = "0.5";
    [ObservableProperty] private string blankUnitCost = "0";
    [ObservableProperty] private string customerBlankTolerancePct = "2";
    [ObservableProperty] private string overheadRate = "0.5";
    [ObservableProperty] private string rushSurchargePct = "15";
    [ObservableProperty] private string specialInkSurchargePct = "10";
    [ObservableProperty] private string plannedReuses = "1";

    [ObservableProperty] private bool blanksAreOwn;
    [ObservableProperty] private bool isRush;
    [ObservableProperty] private bool overheadPercentOfLabor;
    [ObservableProperty] private bool plannedReuseAmortization;
    [ObservableProperty] private bool perPieceRounding;

    [ObservableProperty] private string errorMessage = string.Empty;
    [ObservableProperty] private bool hasError;

    [ObservableProperty] private string grossQty = "0";
    [ObservableProperty] private string spoiledQty = "0";
    [ObservableProperty] private string fixedCost = "0.00";
    [ObservableProperty] private string variableCost = "0.00";
    [ObservableProperty] private string totalCost = "0.00";
    [ObservableProperty] private string costPerPiece = "0.00";
    [ObservableProperty] private string setupPerPiece = "0.00";
    [ObservableProperty] private string sellingTotal = "0.00";
    [ObservableProperty] private string profit = "0.00";
    [ObservableProperty] private string marginPct = "0";
    [ObservableProperty] private string breakEven = "—";
    [ObservableProperty] private string totalInkGrams = "0";
    [ObservableProperty] private string customerClaim = "—";
    [ObservableProperty] private string suggestedPrice = "0.00";
    [ObservableProperty] private string profitTone = "#0B4A38";

    public ObservableCollection<SilkColorRow> Colors { get; } = new();
    public ObservableCollection<SilkCostLineItem> Lines { get; } = new();
    public ObservableCollection<SilkCurveItem> Curve { get; } = new();

    private bool _recalculating;

    public SilkCalculatorViewModel()
    {
        PropertyChanged += (_, _) => RecalculateFromUi();
        Colors.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is not null)
                foreach (SilkColorRow row in e.NewItems) row.PropertyChanged += (_, _) => RecalculateFromUi();
            if (e.OldItems is not null)
                foreach (SilkColorRow row in e.OldItems) row.PropertyChanged -= (_, _) => RecalculateFromUi();
        };
        Colors.Add(new SilkColorRow { Name = "أبيض أرضية", IsUnderbase = true, AreaCm2 = "240", CoveragePct = "65", DepositGramsPerCm2 = "0.022", InkPricePerKg = "210" });
        Colors.Add(new SilkColorRow { Name = "أحمر", AreaCm2 = "240", CoveragePct = "48", DepositGramsPerCm2 = "0.02", InkPricePerKg = "200" });
        Colors.Add(new SilkColorRow { Name = "كحلي", AreaCm2 = "180", CoveragePct = "42", DepositGramsPerCm2 = "0.019", InkPricePerKg = "215" });
        Recalculate();
    }

    private void RecalculateFromUi()
    {
        if (_recalculating) return;
        Recalculate();
    }

    [RelayCommand]
    private void AddColor()
    {
        Colors.Add(new SilkColorRow { Name = "لون " + (Colors.Count + 1).ToString(CultureInfo.InvariantCulture) });
        Recalculate();
    }

    [RelayCommand]
    private void RemoveColor(SilkColorRow? row)
    {
        if (row is null) return;
        Colors.Remove(row);
        Recalculate();
    }

    /// <summary>إعادة الحساب — كل الأرقام من محرك الـDomain، مفيش حساب هنا.</summary>
    public void Recalculate()
    {
        if (_recalculating) return;
        _recalculating = true;
        try
        {
            var input = BuildInput();
            var result = SilkScreenCostEngine.Calculate(input);

            GrossQty = result.GrossQty.ToString("N0", CultureInfo.InvariantCulture);
            SpoiledQty = result.SpoiledQty.ToString("N0", CultureInfo.InvariantCulture);
            FixedCost = result.FixedCost.ToString("N2", CultureInfo.InvariantCulture);
            VariableCost = result.VariableCost.ToString("N2", CultureInfo.InvariantCulture);
            TotalCost = result.TotalCost.ToString("N2", CultureInfo.InvariantCulture);
            CostPerPiece = result.CostPerGoodPiece.ToString("N2", CultureInfo.InvariantCulture);
            SetupPerPiece = result.SetupCostPerPiece.ToString("N2", CultureInfo.InvariantCulture);
            SellingTotal = result.SellingTotal.ToString("N2", CultureInfo.InvariantCulture);
            Profit = result.Profit.ToString("N2", CultureInfo.InvariantCulture);
            MarginPct = ArFormat.Percent(result.ProfitMarginPct, "N1");
            BreakEven = result.BreakEvenPiecesAtPrice is null
                ? "—"
                : result.BreakEvenPiecesAtPrice.Value.ToString("N0", CultureInfo.InvariantCulture);
            TotalInkGrams = result.TotalInkGrams.ToString("N1", CultureInfo.InvariantCulture);
            CustomerClaim = result.CustomerBlankClaimQty > 0
                ? result.CustomerBlankClaimQty.ToString("N0", CultureInfo.InvariantCulture)
                : "—";
            ProfitTone = result.Profit >= 0 ? "#0B4A38" : "#B42318";

            // السعر المقترح = التكلفة ÷ (١ − ٠٫٣٠) — هامش ٣٠٪ زي القديم
            SuggestedPrice = (result.CostPerGoodPiece / 0.7m).ToString("N2", CultureInfo.InvariantCulture);

            Lines.Clear();
            foreach (var line in result.Lines)
                Lines.Add(new SilkCostLineItem(line));

            Curve.Clear();
            foreach (var point in result.CostCurve)
                Curve.Add(new SilkCurveItem(point, result.CostPerGoodPiece));

            HasError = false;
            ErrorMessage = string.Empty;
        }
        catch (DomainException ex)
        {
            HasError = true;
            ErrorMessage = ex.Message;
        }
        finally
        {
            _recalculating = false;
        }
    }

    private SilkScreenEngineInput BuildInput()
    {
        var colors = Colors.Select(c => c.ToInput()).ToList();
        if (colors.Count == 0)
            throw new DomainException("يجب إضافة لون واحد على الأقل للتسعير");

        return new SilkScreenEngineInput(
            GoodQty: (int)SilkColorRow.Parse(GoodQty, 0m),
            DefectRatePct: SilkColorRow.Parse(DefectRatePct, 0m),
            InkLossPct: SilkColorRow.Parse(InkLossPct, 0m),
            FixedInkPerScreenG: SilkColorRow.Parse(FixedInkPerScreenG, 0m),
            ReclaimCostPerScreen: SilkColorRow.Parse(ReclaimCostPerScreen, 0m),
            SetupMinutesPerScreen: SilkColorRow.Parse(SetupMinutesPerScreen, 0m),
            PiecesPerHour: SilkColorRow.Parse(PiecesPerHour, 0m),
            MachineCostPerHour: SilkColorRow.Parse(MachineCostPerHour, 0m),
            CrewSize: (int)SilkColorRow.Parse(CrewSize, 0m),
            LaborRatePerHour: SilkColorRow.Parse(LaborRatePerHour, 0m),
            FinishingMinutesPerPiece: SilkColorRow.Parse(FinishingMinutesPerPiece, 0m),
            BlanksSource: BlanksAreOwn ? SilkBlanksSource.Own : SilkBlanksSource.Customer,
            BlankUnitCost: SilkColorRow.Parse(BlankUnitCost, 0m),
            CustomerBlankTolerancePct: SilkColorRow.Parse(CustomerBlankTolerancePct, 0m),
            OverheadMethod: OverheadPercentOfLabor ? SilkOverheadMethod.PercentOfLabor : SilkOverheadMethod.PerPiece,
            OverheadRate: SilkColorRow.Parse(OverheadRate, 0m),
            IsRush: IsRush,
            RushSurchargePct: SilkColorRow.Parse(RushSurchargePct, 0m),
            SpecialInkSurchargePct: SilkColorRow.Parse(SpecialInkSurchargePct, 0m),
            AmortizationMode: PlannedReuseAmortization ? SilkAmortizationMode.PlannedReuse : SilkAmortizationMode.PerJob,
            PlannedReuses: (int)SilkColorRow.Parse(PlannedReuses, 1m),
            RoundingMode: PerPieceRounding ? SilkRoundingMode.PerPieceFirst : SilkRoundingMode.JobTotalFirst,
            SellingPricePerPiece: SilkColorRow.Parse(SellingPrice, 0m),
            Colors: colors,
            Breakpoints: CurvePoints());
    }

    private IReadOnlyList<int> CurvePoints()
    {
        var qty = (int)SilkColorRow.Parse(GoodQty, 0m);
        if (qty <= 0) return Array.Empty<int>();
        return new[] { qty / 4, qty / 2, qty, qty * 2, qty * 4 }
            .Where(x => x > 0).Distinct().OrderBy(x => x).ToList();
    }
}

public sealed class SilkCostLineItem
{
    public SilkCostLineItem(SilkCostLine line)
    {
        Description = line.Description;
        Amount = line.Amount.ToString("N2", CultureInfo.InvariantCulture);
        Formula = line.Formula;
        Kind = line.IsFixed ? "ثابت" : "متغير";
    }

    public string Description { get; }
    public string Amount { get; }
    public string Formula { get; }
    public string Kind { get; }
}

public sealed class SilkCurveItem
{
    public SilkCurveItem(SilkCostCurvePoint point, decimal baseCost)
    {
        Qty = point.Qty.ToString("N0", CultureInfo.InvariantCulture);
        CostPerPiece = point.CostPerGoodPiece.ToString("N2", CultureInfo.InvariantCulture);
        TotalCost = point.TotalCost.ToString("N2", CultureInfo.InvariantCulture);
        var saving = baseCost - point.CostPerGoodPiece;
        Saving = saving == 0m ? "—" : saving.ToString("N2", CultureInfo.InvariantCulture);
    }

    public string Qty { get; }
    public string CostPerPiece { get; }
    public string TotalCost { get; }
    public string Saving { get; }
}
