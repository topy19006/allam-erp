using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>صف في جدول الهامش: نسبة → سعر الوحدة المطلوب → إجمالي الطلب والربح.</summary>
public sealed class MarginLadderRowItem
{
    public MarginLadderRowItem(MarginLadderRow row, string unitTitle)
    {
        var isLimit = row.IsTheoreticalLimit;
        MarginLabel = ArFormat.Percent(row.MarginPct, "0.#");

        // صف الحد النظري (١٠٠٪) مالوش سعر — «—» مش ٠٫٠٠، عشان محدش يقراها سعر بيع.
        Price = isLimit ? "—" : MoneyFormat.Amount(row.PricePerUnit);
        ProfitPerUnit = isLimit ? "—" : MoneyFormat.Amount(row.ProfitPerUnit);
        TotalRevenue = isLimit ? "—" : MoneyFormat.Amount(row.TotalRevenue);
        TotalProfit = isLimit ? "—" : MoneyFormat.Amount(row.TotalProfit);
        IsLimit = isLimit;
        Tone = row.IsTheoreticalLimit ? "warning" : "normal";
        Tooltip = row.IsTheoreticalLimit
            ? $"100٪ حد أقصى نظري — السعر بيقرب من المالانهاية، فالحساب بيقف عند {row.MarginPct:0.#}٪"
            : $"{row.MarginPct:0.#}٪ هامش على سعر {unitTitle}";
    }

    public string MarginLabel { get; }
    public string Price { get; }
    public string ProfitPerUnit { get; }
    public string TotalRevenue { get; }
    public string TotalProfit { get; }
    public bool IsLimit { get; }
    public string Tone { get; }
    public string Tooltip { get; }
}

public sealed record PricingUnitOption(string Code, string Title)
{
    public override string ToString() => Title;
}

/// <summary>
/// حاسبة الهامش: المستخدم بيدخل **التكلفة** بس، والبرنامج بيطلّع السعر المطلوب لكل نسبة ربح.
/// السعر = التكلفة ÷ (١ − الهامش) — هامش على سعر البيع مش markup على التكلفة.
/// المكوّن ده مشترك: أي قسم بيستخدمه بـ<see cref="Configure"/>.
/// </summary>
public sealed partial class MarginLadderViewModel : ObservableObject
{
    private readonly IPricingCalculator _pricing;

    [ObservableProperty] private string title = "حاسبة الهامش";
    [ObservableProperty] private string unitTitle = "قطعة";
    [ObservableProperty] private string priceHeading = "سعر القطعة المطلوب";
    [ObservableProperty] private string costPerUnitText = "0";
    [ObservableProperty] private string quantityText = "1";
    [ObservableProperty] private string extraMarginText = string.Empty;
    [ObservableProperty] private PricingUnitOption? selectedUnit;
    [ObservableProperty] private double marginPercent = 30;
    [ObservableProperty] private string currentPrice = "0.00";
    [ObservableProperty] private string currentProfit = "0.00";
    [ObservableProperty] private string currentTotal = "0.00";
    [ObservableProperty] private string costLabel = "التكلفة للوحدة";
    [ObservableProperty] private string quantityLabel = "عدد الوحدات";
    [ObservableProperty] private string? note;
    [ObservableProperty] private bool hasNote;
    [ObservableProperty] private string? error;

    public MarginLadderViewModel(IPricingCalculator pricing)
    {
        _pricing = pricing;
        foreach (var unit in PricingUnits.All)
            UnitOptions.Add(new PricingUnitOption(unit, PricingUnits.Title(unit)));
        SelectedUnit = UnitOptions.FirstOrDefault(u => u.Code == PricingUnits.Piece);
        Recalculate();
    }

    public ObservableCollection<MarginLadderRowItem> Rows { get; } = new();
    public ObservableCollection<PricingUnitOption> UnitOptions { get; } = new();

    /// <summary>الأقسام بتنادي دي عشان تحط تكلفتها ووحدتها — الوحدة: الخياطة والسلك بالقطعة، DTF والسبليميشن بالمتر.</summary>
    public void Configure(decimal costPerUnit, decimal quantity, string? unit, string? title = null,
        string? unitTitle = null)
    {
        CostPerUnitText = costPerUnit.ToString("0.##", CultureInfo.InvariantCulture);
        QuantityText = (quantity <= 0m ? 1m : quantity).ToString("0.###", CultureInfo.InvariantCulture);
        var unitCode = string.IsNullOrWhiteSpace(unit) ? PricingUnits.Piece : unit;
        SelectedUnit = UnitOptions.FirstOrDefault(u => u.Code == unitCode) ?? UnitOptions.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(title)) Title = title;
        if (!string.IsNullOrWhiteSpace(unitTitle)) UnitTitle = unitTitle;
        Recalculate();
    }

    /// <summary>اختصار: تحط تكلفة قسم على طول بوحدته الطبيعية.</summary>
    public void ConfigureForDepartment(string department, decimal costPerUnit, decimal quantity,
        string? title = null) =>
        Configure(costPerUnit, quantity, PricingUnits.ForDepartment(department), title);

    partial void OnCostPerUnitTextChanged(string value) => Recalculate();
    partial void OnQuantityTextChanged(string value) => Recalculate();
    partial void OnExtraMarginTextChanged(string value) => Recalculate();
    partial void OnSelectedUnitChanged(PricingUnitOption? value) => Recalculate();
    partial void OnMarginPercentChanged(double value) => UpdateLivePrice();

    [RelayCommand]
    private void Refresh() => Recalculate();

    private void Recalculate()
    {
        Error = null;
        var cost = Parse(CostPerUnitText, 0m);
        var quantity = Parse(QuantityText, 1m);
        var unit = SelectedUnit?.Code ?? PricingUnits.Piece;

        UnitTitle = PricingUnits.Title(unit);
        PriceHeading = PricingUnits.PriceHeading(unit);
        CostLabel = $"التكلفة لكل {UnitTitle}";
        QuantityLabel = $"الكمية ({UnitTitle})";

        // تكلفة صفر = مفيش تسعير، مش تسعير بهامش ١٠٠٪. الشاشة كانت بتعرض عشرة صفوف
        // بأسعار صفر من غير أي رسالة، والمستخدم يفكر إن الأرقام دي تسعير.
        if (cost <= 0m)
        {
            Note = "ادخل التكلفة لكل وحدة — من غيرها الأسعار والهوامش مش تسعير، هي أصفار.";
            HasNote = true;
            Rows.Clear();
            CurrentPrice = AllamErp.Domain.Calculators.CostTruth.Placeholder;
            CurrentProfit = AllamErp.Domain.Calculators.CostTruth.Placeholder;
            CurrentTotal = AllamErp.Domain.Calculators.CostTruth.Placeholder;
            return;
        }

        var extras = ParseExtras(ExtraMarginText);
        var result = _pricing.Build(new MarginLadderRequest(cost, quantity <= 0m ? 1m : quantity, unit,
            ExtraMarginsPct: extras));

        if (result.IsFailure)
        {
            Error = result.Error.Message;
            Rows.Clear();
            return;
        }

        var ladder = result.Value;
        Rows.Clear();
        foreach (var row in ladder.Rows) Rows.Add(new MarginLadderRowItem(row, ladder.Unit));

        Note = ladder.Note;
        HasNote = !string.IsNullOrWhiteSpace(ladder.Note);
        UpdateLivePrice();
    }

    /// <summary>السعر اللحظي للسلايدر — نفس معادلة الجدول.</summary>
    private void UpdateLivePrice()
    {
        var cost = Parse(CostPerUnitText, 0m);
        var quantity = Parse(QuantityText, 1m);
        if (quantity <= 0m) quantity = 1m;

        var margin = (decimal)Math.Clamp(MarginPercent, 0d, (double)MarginLadderCalculator.MaxSafeMarginPct);
        var row = MarginLadderCalculator.Row(cost, quantity, margin, MarginLadderCalculator.MaxSafeMarginPct);

        CurrentPrice = MoneyFormat.Amount(row.PricePerUnit);
        CurrentProfit = MoneyFormat.Amount(row.ProfitPerUnit);
        CurrentTotal = MoneyFormat.Amount(row.TotalRevenue);
    }

    private static decimal Parse(string? text, decimal fallback) =>
        AllamErp.Shared.ArabicInput.TryNumber(text, out var value)
            ? value
            : decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var local) ? local : fallback;

    private static IReadOnlyList<decimal>? ParseExtras(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var values = new List<decimal>();
        foreach (var part in text.Split(',', '،', ' '))
        {
            if (AllamErp.Shared.ArabicInput.TryNumber(part, out var value) && value > 0m)
                values.Add(value);
        }

        return values.Count == 0 ? null : values;
    }
}
