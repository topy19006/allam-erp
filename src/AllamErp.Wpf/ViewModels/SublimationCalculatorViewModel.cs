using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record SublimationCalcCustomerOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>سطر في جدول الهوامش: النسبة وسعر المتر المطلوب وإجمالي الطلب والربح.</summary>
public sealed record SubMarginRow(string MarginLabel, string PricePerMetre, string TotalRevenue, string Profit,
    bool IsTheoretical);

/// <summary>
/// حاسبة ربحية السبليميشن: المستخدم يدخل تكلفته بس، والبرنامج يطلّع **سعر المتر المطلوب**
/// لكل نسبة ربح من ١٠٪ لـ١٠٠٪ على سعر البيع: السعر = التكلفة ÷ (١ − الهامش).
/// التكلفة كلها من <see cref="SublimationCosting"/> — مفيش محرك تاني، والوحدة متر.
/// </summary>
public sealed partial class SublimationCalculatorViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "CreateOrderCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private static decimal Parse(string? value) =>
        AllamErp.Shared.ArabicInput.TryNumber(value, out var parsedNumber) ? parsedNumber : 0m;

    private static int ParseInt(string? value) =>
        AllamErp.Shared.ArabicInput.TryInt(value, out var parsedInt) ? parsedInt : 0;

    private static string N(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private readonly SublimationService _service;
    private readonly IAppDbContext? _db;

    public SublimationCalculatorViewModel(SublimationService service, IAppDbContext db)
    {
        _service = service;
        _db = db;
        Recalculate();
    }

    public ObservableCollection<SublimationCostLineItem> Lines { get; } = new();
    public ObservableCollection<SubMarginRow> Ladder { get; } = new();

    /// <summary>رسالة الجداول الفاضية: المستخدم لازم يعرف إنه محتاج يكتب المقاسات والتكلفة.</summary>
    [ObservableProperty] private string ladderHint = string.Empty;
    [ObservableProperty] private bool hasLadder;
    public ObservableCollection<SublimationCalcCustomerOption> Customers { get; } = new();

    // ── المقاس والكمية ─────────────────────────────────────────────────────
    [ObservableProperty] private string designWidthCm = "0";
    [ObservableProperty] private string designLengthCm = "0";
    [ObservableProperty] private string pieces = "0";

    // ── الورق والحبر والقماش ───────────────────────────────────────────────
    [ObservableProperty] private string rollWidthCm = "0";
    [ObservableProperty] private string paperWidthCm = "0";
    [ObservableProperty] private string paperPricePerSqm = "0";
    [ObservableProperty] private string inkMlPerSqm = "0";
    [ObservableProperty] private string inkPricePerLitre = "0";
    [ObservableProperty] private string protectivePaperPricePerSqm = "0";
    [ObservableProperty] private string fabricPricePerMetre = "0";
    [ObservableProperty] private bool fabricIsCustomerOwned;

    /// <summary>[7] نوع التشغيل هو اللي بيحدد ملكية القماش — مفيش checkbox ملكية.</summary>
    [ObservableProperty] private OperationMode selectedMode = OperationMode.PrintForOthers;

    public IReadOnlyList<string> ModeLabels { get; } =
        new[] { "لحسابي", "طباعة للغير", "تصنيع للغير" };

    /// <summary>ترتيب الأزرار بيطابق ترتيب <see cref="OperationMode"/> (٠ = لحسابي).</summary>
    public int ModeIndex
    {
        get => (int)SelectedMode;
        set
        {
            if (value < 0 || value > 2) return;
            SelectedMode = (OperationMode)value;
            OnPropertyChanged();
        }
    }

    // ── التشغيل ────────────────────────────────────────────────────────────
    [ObservableProperty] private string electricityCostPerMetre = "0";
    [ObservableProperty] private string labourCostPerMetre = "0";
    [ObservableProperty] private string cuttingPrepCostPerMetre = "0";
    [ObservableProperty] private string maintenanceCostPerMetre = "0";
    [ObservableProperty] private string rentCostPerMetre = "0";
    [ObservableProperty] private bool machineOwned = true;
    [ObservableProperty] private string depreciationCostPerMetre = "0";
    [ObservableProperty] private string outsourceCostPerMetre = "0";
    [ObservableProperty] private string wastePercent = "0";
    [ObservableProperty] private string setupCostPerOrder = "0";

    // ── الهامش اللي المستخدم بيلعب عليه ────────────────────────────────────
    [ObservableProperty] private double targetMarginPct = 30d;

    // ── النتيجة ────────────────────────────────────────────────────────────
    [ObservableProperty] private string metresPerPiece = "0.00";
    [ObservableProperty] private string totalMetres = "0.00";
    [ObservableProperty] private string costPerMetre = "0.00";
    [ObservableProperty] private string totalCost = "0.00";
    [ObservableProperty] private string requiredPricePerMetre = "0.00";
    [ObservableProperty] private string requiredPricePerPiece = "0.00";
    [ObservableProperty] private string orderRevenue = "0.00";
    [ObservableProperty] private string orderProfit = "0.00";
    [ObservableProperty] private string marginLabel = "30%";
    [ObservableProperty] private string marginNote = string.Empty;
    [ObservableProperty] private string comparisonNote = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";

    // ── إنشاء أمر من الحاسبة ───────────────────────────────────────────────
    [ObservableProperty] private SublimationCalcCustomerOption? selectedCustomer;
    [ObservableProperty] private string? lastOrderNumber;

    public string FabricLabel => FabricIsCustomerOwned
        ? "قماش العميل — مستبعد من التكلفة"
        : "قماش بتاعنا — محسوب في التكلفة";

    public string MachineLabel => MachineOwned ? "ماكينة بتاعتنا — إهلاك" : "تطبيع عند غيرنا";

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
        if (_db is null || Customers.Count > 0) return;

        var customers = await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted)
            .OrderBy(c => c.Name).Take(400).Select(c => new { c.Id, c.Name, c.Code }).ToListAsync();
        foreach (var customer in customers)
            Customers.Add(new SublimationCalcCustomerOption(customer.Id, $"{customer.Name} — {customer.Code}"));

        SelectedCustomer ??= Customers.FirstOrDefault();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private SublimationCostInput CostInput(decimal totalMetres, bool customerOwned) => new(
        totalMetres, Parse(RollWidthCm), Parse(WastePercent), customerOwned, Parse(FabricPricePerMetre),
        Parse(PaperPricePerSqm), Parse(PaperWidthCm), Parse(InkMlPerSqm), Parse(InkPricePerLitre),
        Parse(ProtectivePaperPricePerSqm), Parse(ElectricityCostPerMetre), Parse(LabourCostPerMetre),
        Parse(CuttingPrepCostPerMetre), Parse(MaintenanceCostPerMetre), Parse(RentCostPerMetre),
        MachineOwned, Parse(DepreciationCostPerMetre), Parse(OutsourceCostPerMetre), 0m);

    [RelayCommand]
    private void Recalculate()
    {
        try
        {
            var metresPerPieceValue = Parse(DesignLengthCm) / 100m;
            var totalMetresValue = RoundingPolicy.Quantity(metresPerPieceValue * ParseInt(Pieces));

            var cost = SublimationCosting.Calculate(CostInput(totalMetresValue, FabricIsCustomerOwned));
            var setup = RoundingPolicy.Money(Parse(SetupCostPerOrder));
            var costPerMetreValue = RoundingPolicy.Money((cost.TotalCost + setup) / cost.BillableMetres);

            MetresPerPiece = N(metresPerPieceValue);
            TotalMetres = N(cost.BillableMetres);
            CostPerMetre = MoneyFormat.Amount(costPerMetreValue);
            TotalCost = MoneyFormat.Amount(RoundingPolicy.Money(cost.TotalCost + setup));

            // جدول الهوامش ١٠٪ → ١٠٠٪ على سعر البيع.
            Ladder.Clear();
            var ladder = MarginLadderCalculator.Build(costPerMetreValue, cost.BillableMetres, PricingUnits.Metre);
            foreach (var step in ladder.Rows)
            {
                Ladder.Add(new SubMarginRow(
                    step.IsTheoreticalLimit ? "100% (حد نظري)" : ArFormat.Percent(step.MarginPct, "0.##"),
                    step.IsTheoreticalLimit ? "—" : MoneyFormat.Amount(step.PricePerUnit),
                    step.IsTheoreticalLimit ? "—" : MoneyFormat.Amount(step.TotalRevenue),
                    step.IsTheoreticalLimit ? "—" : MoneyFormat.Amount(step.TotalProfit),
                    step.IsTheoreticalLimit));
            }

            // السلايدر: نفس المعادلة عند النسبة اللي المستخدم واقف عليها.
            // ١٠٠٪ حد نظري: السلايدر بيقف عند أقصى نسبة آمنة بدل ما يطلع سعر صفر أو استثناء.
            HasLadder = Ladder.Count > 0;
            LadderHint = HasLadder
                ? string.Empty
                : "اكتب مقاس التصميم وعدد الأطباق وتكلفة الورق والحبر الأول — الجدول بيتحسب من المدخلات دي.";

            var margin = Math.Min((decimal)Math.Round(TargetMarginPct, 0), MarginLadderCalculator.MaxSafeMarginPct);
            var pricePerMetre = MarginLadderCalculator.PriceFor(costPerMetreValue, margin);
            RequiredPricePerMetre = MoneyFormat.Amount(pricePerMetre);
            RequiredPricePerPiece = MoneyFormat.Amount(RoundingPolicy.Money(pricePerMetre * metresPerPieceValue));
            MarginLabel = ArFormat.Percent(margin, "N0");

            var revenue = RoundingPolicy.Money(pricePerMetre * cost.BillableMetres);
            OrderRevenue = MoneyFormat.Amount(revenue);
            OrderProfit = MoneyFormat.Amount(RoundingPolicy.Money(revenue - cost.TotalCost - setup));
            MarginNote = margin >= 90m
                ? "قربت من الحد النظري — 100٪ مش سعر حقيقي."
                : string.Empty;

            Lines.Clear();
            foreach (var line in cost.Lines)
                Lines.Add(new SublimationCostLineItem(line.Label, line.Bucket.ToString(), N(line.PerMetre),
                    MoneyFormat.Amount(line.Total), line.Basis, line.IsExcluded));

            // مقارنة القماش: التكلفة بتتغير فالسعر المطلوب بيتغير.
            var other = SublimationCosting.Calculate(CostInput(totalMetresValue, !FabricIsCustomerOwned));
            var otherPerMetre = RoundingPolicy.Money((other.TotalCost + setup) / other.BillableMetres);
            var otherPrice = MarginLadderCalculator.PriceFor(otherPerMetre, margin);
            ComparisonNote = FabricIsCustomerOwned
                ? $"القماش بتاع العميل: التكلفة {CostPerMetre}/متر وسعر {MarginLabel} = {RequiredPricePerMetre}/متر. لو كان بتاعنا: التكلفة {MoneyFormat.Amount(otherPerMetre)}/متر وسعر {MoneyFormat.Amount(otherPrice)}/متر"
                : $"القماش بتاعنا: التكلفة {CostPerMetre}/متر وسعر {MarginLabel} = {RequiredPricePerMetre}/متر. لو كان بتاع العميل: التكلفة {MoneyFormat.Amount(otherPerMetre)}/متر وسعر {MoneyFormat.Amount(otherPrice)}/متر";

            Message = string.Empty;
            MessageTone = "neutral";
        }
        catch (DomainException ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "السبليميشن");
            MessageTone = "warning";
        }
    }

    partial void OnTargetMarginPctChanged(double value) => Recalculate();

    partial void OnFabricIsCustomerOwnedChanged(bool value)
    {
        OnPropertyChanged(nameof(FabricLabel));
        Recalculate();
    }

    partial void OnSelectedModeChanged(OperationMode value)
    {
        FabricIsCustomerOwned = !OperationModes.MaterialsInCost(value);
        OnPropertyChanged(nameof(ModeIndex));
        Recalculate();
    }

    partial void OnMachineOwnedChanged(bool value)
    {
        OnPropertyChanged(nameof(MachineLabel));
        Recalculate();
    }

    partial void OnDesignWidthCmChanged(string value) => Recalculate();
    partial void OnDesignLengthCmChanged(string value) => Recalculate();
    partial void OnPiecesChanged(string value) => Recalculate();
    partial void OnRollWidthCmChanged(string value) => Recalculate();
    partial void OnPaperWidthCmChanged(string value) => Recalculate();
    partial void OnPaperPricePerSqmChanged(string value) => Recalculate();
    partial void OnInkMlPerSqmChanged(string value) => Recalculate();
    partial void OnInkPricePerLitreChanged(string value) => Recalculate();
    partial void OnProtectivePaperPricePerSqmChanged(string value) => Recalculate();
    partial void OnFabricPricePerMetreChanged(string value) => Recalculate();
    partial void OnElectricityCostPerMetreChanged(string value) => Recalculate();
    partial void OnLabourCostPerMetreChanged(string value) => Recalculate();
    partial void OnCuttingPrepCostPerMetreChanged(string value) => Recalculate();
    partial void OnMaintenanceCostPerMetreChanged(string value) => Recalculate();
    partial void OnRentCostPerMetreChanged(string value) => Recalculate();
    partial void OnDepreciationCostPerMetreChanged(string value) => Recalculate();
    partial void OnOutsourceCostPerMetreChanged(string value) => Recalculate();
    partial void OnWastePercentChanged(string value) => Recalculate();
    partial void OnSetupCostPerOrderChanged(string value) => Recalculate();

    /// <summary>بينقل الأرقام لأمر سبليميشن حقيقي بالسعر المطلوب عند الهامش اللي المستخدم اختاره.</summary>
    [RelayCommand]
    private async Task CreateOrderAsync()
    {
        if (SelectedCustomer is null)
        {
            Message = "اختار العميل الأول";
            MessageTone = "danger";
            return;
        }

        try
        {
            var metresPerPieceValue = Parse(DesignLengthCm) / 100m;
            if (metresPerPieceValue <= 0m || ParseInt(Pieces) <= 0)
            {
                Message = "المقاس والكمية لازم يكونوا أكبر من صفر";
                MessageTone = "danger";
                return;
            }

            var totalMetresValue = RoundingPolicy.Quantity(metresPerPieceValue * ParseInt(Pieces));
            var pricePerMetre = Parse(RequiredPricePerMetre);
            if (pricePerMetre <= 0m)
            {
                Message = "سعر البيع لازم يكون أكبر من صفر — حرّك هامش الربح تاني";
                MessageTone = "danger";
                return;
            }

            var created = await _service.CreateAsync(new SublimationOrderRequest(
                SelectedCustomer.Id,
                totalMetresValue,
                Parse(RollWidthCm),
                pricePerMetre,
                DateOnly.FromDateTime(DateTime.Today),
                DateOnly.FromDateTime(DateTime.Today.AddDays(7)),
                $"حاسبة — {(Parse(DesignWidthCm)).ToString("N0", CultureInfo.InvariantCulture)}×{(Parse(DesignLengthCm)).ToString("N0", CultureInfo.InvariantCulture)} سم · هامش {MarginLabel}",
                SelectedMode,
                MachineOwned,
                Parse(WastePercent),
                Parse(FabricPricePerMetre)));

            if (!created.IsSuccess)
            {
                Message = created.Error?.Message ?? "ماحصلش إنشاء الأمر";
                MessageTone = "danger";
                return;
            }

            await _service.SaveCostAsync(created.Value.Id, new SublimationCostRequest(
                Parse(PaperPricePerSqm), Parse(PaperWidthCm), Parse(InkMlPerSqm), Parse(InkPricePerLitre),
                Parse(ProtectivePaperPricePerSqm), Parse(ElectricityCostPerMetre), Parse(LabourCostPerMetre),
                Parse(CuttingPrepCostPerMetre), Parse(MaintenanceCostPerMetre), Parse(RentCostPerMetre),
                Parse(DepreciationCostPerMetre), Parse(OutsourceCostPerMetre)));

            LastOrderNumber = created.Value.OrderNumber;
            Message = $"اتعمل أمر {created.Value.OrderNumber} — {ArFormat.Number((totalMetresValue), "N2")} متر بسعر {ArFormat.Number((pricePerMetre), "N2")} للمتر (هامش {MarginLabel})";
            MessageTone = "success";
        }
        catch (DomainException ex)
        {
            Message = AllamErp.Application.Services.FriendlyErrors.Message(ex, "السبليميشن");
            MessageTone = "danger";
        }
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("SublimationBoard");
}
