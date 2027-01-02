using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر في جدول الهامش.</summary>
public sealed record DtfLadderRowVm(decimal MarginPct, string MarginLabel, string PricePerMetre,
    string TotalRevenue, string Profit, bool IsTheoretical);

/// <summary>
/// حاسبة ربحية DTF: المستخدم بيدخل التكلفة بس، والبرنامج بيطلّع سعر المتر المطلوب لكل نسبة ربح
/// من ١٠٪ لـ١٠٠٪، مع سلايدر يختار النسبة، وتكلفة القطعة كرقم إضافي.
/// قراءة بس — مفيش أي كتابة في القاعدة من الشاشة دي.
/// </summary>
public sealed partial class DtfCalculatorViewModel : ObservableObject, IReloadableScreen
{
    private readonly DtfCalculatorService _calculator;
    private readonly DtfService _dtf;
    private int _recalcToken;

    public DtfCalculatorViewModel(DtfCalculatorService calculator, DtfService dtf)
    {
        _calculator = calculator;
        _dtf = dtf;
        QualityOptions = new ObservableCollection<DtfOption>(DtfQualityMode.All
            .Select((q, index) => new DtfOption(index, DtfQualityMode.Label(q))));
        selectedQuality = QualityOptions.First(o => o.Id == 1);
    }

    public ObservableCollection<DtfOption> QualityOptions { get; }
    public ObservableCollection<DtfOption> Films { get; } = new();
    public ObservableCollection<DtfLadderRowVm> Ladder { get; } = new();

    [ObservableProperty] private DtfOption? selectedQuality;
    [ObservableProperty] private DtfOption? selectedFilm;

    [ObservableProperty] private string designWidth = string.Empty;
    [ObservableProperty] private string designHeight = string.Empty;
    [ObservableProperty] private string quantity = string.Empty;
    [ObservableProperty] private string whiteCoverage = string.Empty;
    [ObservableProperty] private string wastePercent = "0";
    [ObservableProperty] private bool whiteInkMode = true;
    [ObservableProperty] private bool machineOwned = true;
    [ObservableProperty] private bool blanksAreOurs;
    [ObservableProperty] private string blankUnitCost = "0";
    [ObservableProperty] private string sellingPricePerMetre = string.Empty;
    [ObservableProperty] private double marginSlider = 30;

    [ObservableProperty] private string metres = "0.00";
    [ObservableProperty] private string costPerMetre = "0.00";
    [ObservableProperty] private string costPerPiece = "0.00";
    [ObservableProperty] private string totalCost = "0.00";
    [ObservableProperty] private string materialsTotal = "0.00";
    [ObservableProperty] private string labourTotal = "0.00";
    [ObservableProperty] private string expensesTotal = "0.00";
    [ObservableProperty] private string wasteTotal = "0.00";
    [ObservableProperty] private string sheetsCount = "0";
    [ObservableProperty] private string efficiency = "0.0";
    [ObservableProperty] private string chosenMarginLabel = "30٪";
    [ObservableProperty] private string chosenPricePerMetre = "0.00";
    [ObservableProperty] private string chosenTotalRevenue = "0.00";
    [ObservableProperty] private string chosenProfit = "0.00";
    [ObservableProperty] private string actualMarginLabel = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";
    [ObservableProperty] private bool hasResult;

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
        try
        {
            Films.Clear();
            foreach (var film in await _dtf.ListFilmConsumablesAsync())
                Films.Add(new DtfOption(film.Id, $"{film.Name} — عرض {film.WidthCm:0.#} سم"));
            SelectedFilm ??= Films.FirstOrDefault();

            await RecalculateAsync();
        }
        catch (Exception ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "DTF");
            MessageTone = "danger";
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    public Task ReloadAsync() => LoadAsync();

    /// <summary>
    /// إعادة حساب واحدة في المرة: أي تغيير بيلغي الحساب القديم ويبدأ واحد جديد.
    /// القفل ضروري لأن كل تغيير في خانة بينادي الحساب، والحساب بيمر على الـDbContext —
    /// من غير القفل بيطلع للمستخدم بانر إنجليزي: A second operation was started on this context instance.
    /// </summary>
    private async Task RecalculateAsync()
    {
        var token = ++_recalcToken;
        await _recalcGate.WaitAsync();
        try
        {
            if (token != _recalcToken) return;
            await RecalculateCoreAsync(token);
        }
        finally
        {
            _recalcGate.Release();
        }
    }

    private readonly SemaphoreSlim _recalcGate = new(1, 1);

    private async Task RecalculateCoreAsync(int token)
    {
        var input = BuildInput();
        if (input is null)
        {
            // الرسالة اتظبطت في BuildInput — بس النتيجة القديمة لازم تختفي،
            // عشان المستخدم مايفضلش شايف أرقام مبنية على قيمة قديمة.
            HasResult = false;
            Ladder.Clear();
            return;
        }

        var result = await _calculator.CalculateAsync(input);
        if (token != _recalcToken) return;

        if (result.IsFailure)
        {
            HasResult = false;
            Message = result.Error.Message;
            MessageTone = "danger";
            Ladder.Clear();
            return;
        }

        var value = result.Value;

        // حماية: تكلفة صفر بتطلع سلّم فاضي، وApplyChosenMargin بيفترض صف واحد على الأقل.
        if (value.Ladder.Count == 0)
        {
            HasResult = false;
            Ladder.Clear();
            Message = "اكتب التصميم والكمية والتكلفة الأول عشان الحاسبة تطلع سلّم ربحية.";
            MessageTone = "warning";
            return;
        }

        HasResult = true;
        Metres = value.Metres.ToString("0.###", CultureInfo.InvariantCulture);
        CostPerMetre = MoneyFormat.Amount(value.CostPerMetre);
        CostPerPiece = MoneyFormat.Amount(value.CostPerPiece);
        TotalCost = MoneyFormat.Amount(value.TotalCost);
        MaterialsTotal = MoneyFormat.Amount(value.Preview.Cost.MaterialsCost);
        LabourTotal = MoneyFormat.Amount(value.Preview.Cost.LabourCost);
        ExpensesTotal = MoneyFormat.Amount(value.Preview.Cost.ExpensesCost);
        WasteTotal = MoneyFormat.Amount(value.Preview.Cost.WasteCost);
        SheetsCount = value.Preview.Nesting.Sheets.Count.ToString(CultureInfo.InvariantCulture);
        Efficiency = value.Preview.Nesting.OverallEfficiencyPct.ToString("0.#", CultureInfo.InvariantCulture);

        Ladder.Clear();
        foreach (var row in value.Ladder)
        {
            Ladder.Add(new DtfLadderRowVm(row.MarginPct, row.MarginPct >= 100 ? "100٪ (نظري)" : $"{ArFormat.Isolate(row.MarginPct.ToString() + "٪")}",
                row.IsTheoreticalLimit ? "—" : MoneyFormat.Amount(row.PricePerUnit),
                row.IsTheoreticalLimit ? "—" : MoneyFormat.Amount(row.TotalRevenue),
                row.IsTheoreticalLimit ? "—" : MoneyFormat.Amount(row.TotalProfit),
                row.IsTheoreticalLimit));
        }

        ApplyChosenMargin(value);

        ActualMarginLabel = value.ActualMarginPct is { } actual
            ? $"لو بعت بالمتر بـ {MoneyFormat.Amount(value.SellingPricePerMetre!.Value)} ← الهامش الفعلي {actual:0.##}٪"
            : "اكتب سعر بيع للمتر (اختياري) وشوف الهامش الفعلي.";

        Message = $"التكلفة {CostPerMetre} ج.م/متر · {value.Metres:0.###} متر · {(value.Quantity).ToString("N0", CultureInfo.InvariantCulture)} قطعة";
        MessageTone = "neutral";

        // العيوب لو مش صفر بقت مقولة برقمها: الهالك هو اللي في الخانة، ونسبة القسم بتزوّد الخامات
        // بمبلغ معروف ومكتوب — مفيش نسبة مستخبية في التكلفة.
        if (value.Preview.Cost.DefectRatePct > 0m)
        {
            Message += $" · نسبة العيوب من إعدادات القسم {value.Preview.Cost.DefectRatePct:0.##}٪ " +
                       $"زوّدت الخامات {MoneyFormat.Amount(value.Preview.Cost.DefectExtraCost)} ج.م فوق الهالك اللي في الخانة";
            MessageTone = "warning";
        }
    }

    private void ApplyChosenMargin(DtfCalculatorResult value)
    {
        var margin = (int)Math.Round(MarginSlider, 0);
        var row = value.Ladder.FirstOrDefault(r => r.MarginPct == margin) ?? value.Ladder.First();
        ChosenMarginLabel = row.MarginPct >= 100 ? "100٪ (نظري — السعر بلا نهاية)" : $"{ArFormat.Isolate(row.MarginPct.ToString() + "٪")}";
        ChosenPricePerMetre = row.IsTheoreticalLimit ? "—" : MoneyFormat.Amount(row.PricePerUnit);
        ChosenTotalRevenue = row.IsTheoreticalLimit ? "—" : MoneyFormat.Amount(row.TotalRevenue);
        ChosenProfit = row.IsTheoreticalLimit ? "—" : MoneyFormat.Amount(row.TotalProfit);
        ChosenMargin = (int)Math.Round(row.MarginPct);
        ChosenPriceValue = row.PricePerUnit;
        ChosenTotalValue = row.TotalRevenue;
        MetresValue = value.Metres;
    }

    public int ChosenMargin { get; private set; }
    public decimal ChosenPriceValue { get; private set; }
    public decimal ChosenTotalValue { get; private set; }
    public decimal MetresValue { get; private set; }

    /// <summary>رسالة موحّدة: بتسمّي الحقل والقيمة اللي اتكتبت.</summary>
    private void FailNumber(string field, string? text)
    {
        Message = $"{field} «{text}» مش رقم — صحّحه قبل الحساب.";
        MessageTone = "danger";
    }

    /// <summary>
    /// مدخلات الحاسبة أو null لو فيه حقل مش رقم. قبل كده النص الغلط كان بيتحوّل صفر
    /// والحاسبة تطلع تكلفة وسلّم ربحية مبنيين على صفر — رقم يبان حقيقي وهو مش كذلك.
    /// </summary>
    private DtfCalculatorInput? BuildInput()
    {
        if (!DtfInput.TryParse(DesignWidth, out var width)) { FailNumber("عرض التصميم", DesignWidth); return null; }
        if (!DtfInput.TryParse(DesignHeight, out var height)) { FailNumber("ارتفاع التصميم", DesignHeight); return null; }
        if (!DtfInput.TryParse(Quantity, out var quantity)) { FailNumber("الكمية", Quantity); return null; }
        if (!DtfInput.TryParse(WhiteCoverage, out var coverage)) { FailNumber("تغطية الأبيض", WhiteCoverage); return null; }
        if (!DtfInput.TryParse(WastePercent, out var waste)) { FailNumber("نسبة الهالك", WastePercent); return null; }
        if (!DtfInput.TryParse(BlankUnitCost, out var blankCost)) { FailNumber("تكلفة البلانكة", BlankUnitCost); return null; }
        decimal? pricePerMetre = null;
        if (!string.IsNullOrWhiteSpace(SellingPricePerMetre))
        {
            if (!DtfInput.TryParse(SellingPricePerMetre, out var parsedPrice)) { FailNumber("سعر البيع للمتر", SellingPricePerMetre); return null; }
            pricePerMetre = parsedPrice;
        }

        return new DtfCalculatorInput(
            width, height, (int)quantity, coverage,
            SelectedQuality?.Id switch { 0 => DtfQualityMode.Draft, 2 => DtfQualityMode.High, _ => DtfQualityMode.Normal },
            WhiteInkMode, SelectedFilm?.Id, MachineOwned, waste, BlanksAreOurs, blankCost, pricePerMetre);
    }

    partial void OnDesignWidthChanged(string value) => _ = RecalculateAsync();
    partial void OnDesignHeightChanged(string value) => _ = RecalculateAsync();
    partial void OnQuantityChanged(string value) => _ = RecalculateAsync();
    partial void OnWhiteCoverageChanged(string value) => _ = RecalculateAsync();
    partial void OnWastePercentChanged(string value) => _ = RecalculateAsync();
    partial void OnWhiteInkModeChanged(bool value) => _ = RecalculateAsync();
    partial void OnMachineOwnedChanged(bool value) => _ = RecalculateAsync();
    partial void OnBlanksAreOursChanged(bool value) => _ = RecalculateAsync();
    partial void OnBlankUnitCostChanged(string value) => _ = RecalculateAsync();
    partial void OnSellingPricePerMetreChanged(string value) => _ = RecalculateAsync();
    partial void OnSelectedQualityChanged(DtfOption? value) => _ = RecalculateAsync();
    partial void OnSelectedFilmChanged(DtfOption? value) => _ = RecalculateAsync();

    partial void OnMarginSliderChanged(double value) => _ = RecalculateAsync();

    /// <summary>بينقل الأرقام لشاشة أمر DTF — بس لما المستخدم يدوس الزرار.</summary>
    [RelayCommand]
    private void MakeOrder()
    {
        if (!HasResult || ChosenPriceValue <= 0m)
        {
            Message = "اختار نسبة ربح أقل من 100٪ الأول عشان يبقى فيه سعر تبيع بيه.";
            MessageTone = "warning";
            return;
        }

        var input = BuildInput();
        if (input is null) return;

        var qty = input.Quantity;
        var request = new DtfOrderRequest(
            CustomerId: 0,
            JobName: "أمر من الحاسبة",
            ProductionOrderId: null,
            Mode: OperationMode.PrintForOthers,
            MachineOwned: MachineOwned,
            WastePercent: input.WastePercent,
            PrinterId: null,
            PressProfileId: null,
            QualityMode: SelectedQuality?.Id switch
            {
                0 => DtfQualityMode.Draft, 2 => DtfQualityMode.High, _ => DtfQualityMode.Normal
            },
            WhiteInkMode: WhiteInkMode,
            WhiteCoveragePct: input.WhiteCoveragePct,
            IncludePressing: true,
            QtyRequired: qty,
            SellingPriceTotal: RoundMoney(ChosenPriceValue * MetresValue),
            DueDate: null,
            Notes: $"من حاسبة الربحية — هامش {ArFormat.Isolate(ChosenMargin.ToString() + "٪")} على {MetresValue:0.###} متر",
            Designs: new[]
            {
                new DtfDesignRequest("تصميم الحاسبة", input.DesignWidthCm, input.DesignHeightCm, qty, true, false)
            },
            BlanksAreOurs: BlanksAreOurs,
            BlankUnitCost: input.BlankUnitCost,
            FilmConsumableId: SelectedFilm?.Id);

        DtfCalculatorHandoff.Set(request);
        ShellNavigation.Show("DtfOrder");
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Dtf");

    private static decimal RoundMoney(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

}
