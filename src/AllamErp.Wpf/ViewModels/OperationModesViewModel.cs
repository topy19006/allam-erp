using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>بطاقة نوع تشغيل واحد في شاشة المقارنة.</summary>
public sealed class OperationModeCard
{
    public OperationModeCard(OperationModeCostResult result, decimal pricePerUnit, string unitLabel,
        string departmentTitle)
    {
        ModeTitle = OperationModes.TitleAr(result.Mode);
        RevenueLabel = OperationModes.RevenueLabelAr(result.Mode);
        CustomerGoods = result.CustomerGoodsPerUnit == 0m
            ? "بضاعة العميل — مستبعد"
            : MoneyFormat.Amount(result.CustomerGoodsPerUnit) + " داخل التكلفة";
        CustomerGoodsExcluded = result.CustomerGoodsPerUnit == 0m;
        Materials = MoneyFormat.Amount(result.MaterialsPerUnit);
        Machine = MoneyFormat.Amount(result.MachinePerUnit);
        Waste = QtyFormat.Value(result.WastePerUnit) + " (" + "هالك" + ")";
        Labour = MoneyFormat.Amount(result.LabourPerUnit);
        CostPerUnit = MoneyFormat.Amount(result.CostPerUnit);
        Price = MoneyFormat.Amount(pricePerUnit);
        Revenue = MoneyFormat.Amount(result.Revenue);
        Profit = MoneyFormat.Amount(result.Profit);
        ProfitTone = result.Profit < 0m ? "danger" : "success";
        InvoiceLine = $"{OperationModes.InvoiceLineAr(result.Mode, departmentTitle)} — " +
                      $"{result.Qty.ToString("N0", CultureInfo.InvariantCulture)} {unitLabel} × " +
                      $"{MoneyFormat.Amount(pricePerUnit)} = {MoneyFormat.Amount(result.Revenue)}";
        Mode = result.Mode;
    }

    public OperationMode Mode { get; }
    public string ModeTitle { get; }
    public string RevenueLabel { get; }
    public string CustomerGoods { get; }
    public bool CustomerGoodsExcluded { get; }
    public string Materials { get; }
    public string Machine { get; }
    public string Waste { get; }
    public string Labour { get; }
    public string CostPerUnit { get; }
    public string Price { get; }
    public string Revenue { get; }
    public string Profit { get; }
    public string ProfitTone { get; }
    public string InvoiceLine { get; }
}

/// <summary>سطر في جدول مفتاح المكن.</summary>
public sealed record MachineKeyRow(string ModeTitle, string Owned, string Outsourced, string Difference);

/// <summary>سطر نصي بسيط في لوحة «فين بيظهر».</summary>
public sealed record InfoLine(string Title, string Text);

/// <summary>
/// شاشة «نوع التشغيل»: نفس الأمر بالتلات أنواع جانب بعض — بضاعة العميل بتدخل التكلفة في «لحسابي» بس،
/// ومفتاح المكن بيبدّل بين إهلاك الملك وسعر التطبيع عند الغير، والهالك نسبة مدخلة مش ثابتة في الكود.
/// </summary>
public sealed partial class OperationModesViewModel : ObservableObject, IReloadableScreen
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private int? _orderId;

    [ObservableProperty] private string orderLabel = "أمر جديد — مدخلات المقارنة";
    [ObservableProperty] private string departmentTitle = "السبليميشن";
    [ObservableProperty] private string departmentKey = Departments.Sub;
    [ObservableProperty] private string unitLabel = "متر";

    // كل الأرقام دي مدخلات المستخدم — الشاشة بتفتح فاضية، مفيش أرقام مثال من الكود.
    [ObservableProperty] private string qtyText = "1";
    [ObservableProperty] private string priceOwnText = "0";
    [ObservableProperty] private string pricePrintText = "0";
    [ObservableProperty] private string priceCmtText = "0";
    [ObservableProperty] private string customerGoodsText = "0";
    [ObservableProperty] private string materialsText = "0";
    [ObservableProperty] private string labourText = "0";
    [ObservableProperty] private string expensesText = "0";
    [ObservableProperty] private string wastePercentText = "0";
    [ObservableProperty] private string machineOwnedText = "0";
    [ObservableProperty] private string machineOutsourceText = "0";
    [ObservableProperty] private bool machineOwned = true;

    public OperationModesViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
        Recalculate();
    }

    public ObservableCollection<OperationModeCard> Cards { get; } = new();
    public ObservableCollection<MachineKeyRow> MachineRows { get; } = new();
    public ObservableCollection<InfoLine> WhereItShows { get; } = new();

    public IReadOnlyList<DepartmentOption> DepartmentOptions { get; } = Departments.ProfitCenters
        .Select(key => new DepartmentOption(key, Departments.TitleAr(key)))
        .ToList();

    public Task ReloadAsync() => LoadAsync();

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
        var id = ScreenRequest.Take("OperationModes");
        if (id is not null) await LoadFromOrderAsync(id.Value);
        Recalculate();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>لو الشاشة اتفتحت من أمر، المدخلات بتيجي منه — والقسم بيتحدد من الأمر نفسه.</summary>
    private async Task LoadFromOrderAsync(int orderId)
    {
        var order = await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId);
        if (order is null) return;

        _orderId = order.Id;
        OrderLabel = order.OrderNumber;
        DepartmentKey = Departments.Normalize(order.Department);
        DepartmentTitle = Departments.TitleAr(order.Department);
        UnitLabel = (Departments.Normalize(order.Department) != Departments.Sewing) ? "متر" : "قطعة";
        QtyText = order.Qty.ToString(CultureInfo.InvariantCulture);
        CustomerGoodsText = order.CustomerGoodsPerUnit.ToString("0.##", CultureInfo.InvariantCulture);
        MachineOwnedText = order.MachineDepreciationPerUnit.ToString("0.##", CultureInfo.InvariantCulture);
        MachineOutsourceText = order.MachineOutsourcePerUnit.ToString("0.##", CultureInfo.InvariantCulture);
        WastePercentText = order.WastePercent.ToString("0.##", CultureInfo.InvariantCulture);
        MachineOwned = order.MachineOwned;

        var mode = order.Mode;
        PriceOwnText = order.SalePrice.ToString("0.##", CultureInfo.InvariantCulture);
        PricePrintText = order.SalePrice.ToString("0.##", CultureInfo.InvariantCulture);
        PriceCmtText = order.SalePrice.ToString("0.##", CultureInfo.InvariantCulture);

        var labour = await _db.OrderCostLines.AsNoTracking()
            .Where(l => l.ProductionOrderId == order.Id)
            .Select(l => new { l.Category, l.Estimated })
            .ToListAsync();
        if (labour.Count > 0)
        {
            var labourLine = labour.FirstOrDefault(l => l.Category == "labour");
            if (labourLine is not null && order.Qty > 0)
                LabourText = (labourLine.Estimated / order.Qty).ToString("0.##", CultureInfo.InvariantCulture);
        }

        MachineOwned = order.MachineOwned;
    }

    private void Recalculate()
    {
        var qty = Parse(QtyText, 0m);
        var goods = Parse(CustomerGoodsText, 0m);
        var materials = Parse(MaterialsText, 0m);
        var labour = Parse(LabourText, 0m);
        var expenses = Parse(ExpensesText, 0m);
        var waste = Parse(WastePercentText, 0m);
        var owned = Parse(MachineOwnedText, 0m);
        var outsourced = Parse(MachineOutsourceText, 0m);

        var baseInput = new OperationModeCostInput(OperationMode.OwnAccount, qty, 0m, goods, materials, labour,
            expenses, MachineOwned, owned, outsourced, waste);

        var prices = new Dictionary<OperationMode, decimal>
        {
            [OperationMode.OwnAccount] = Parse(PriceOwnText, 0m),
            [OperationMode.PrintForOthers] = Parse(PricePrintText, 0m),
            [OperationMode.CmtForOthers] = Parse(PriceCmtText, 0m)
        };

        Cards.Clear();
        MachineRows.Clear();
        foreach (var mode in OperationModes.All)
        {
            var result = OperationModeCosting.Calculate(baseInput with { Mode = mode, PricePerUnit = prices[mode] });
            Cards.Add(new OperationModeCard(result, prices[mode], UnitLabel, DepartmentTitle));

            var withOwned = OperationModeCosting.Calculate(baseInput with
            {
                Mode = mode, PricePerUnit = prices[mode], MachineOwned = true
            });
            var withOutsourced = OperationModeCosting.Calculate(baseInput with
            {
                Mode = mode, PricePerUnit = prices[mode], MachineOwned = false
            });
            MachineRows.Add(new MachineKeyRow(OperationModes.TitleAr(mode),
                MoneyFormat.Amount(withOwned.CostPerUnit), MoneyFormat.Amount(withOutsourced.CostPerUnit),
                MoneyFormat.Amount(withOutsourced.CostPerUnit - withOwned.CostPerUnit)));
        }

        WhereItShows.Clear();
        WhereItShows.Add(new InfoLine("على شاشة الأمر",
            "نوع التشغيل والمفتاح والهالك بيتحددوا على الأمر نفسه، والقسم بيدّي الافتراضي."));
        WhereItShows.Add(new InfoLine("على شاشة التكلفة",
            "التكلفة بتتعرض بالبنود: بضاعة العميل (مستبعدة في غير «لحسابي»)، موادنا، المكن، الهالك، العمالة، المصاريف."));
        WhereItShows.Add(new InfoLine("على الفاتورة",
            "بند الفاتورة بيتكتب بنوع التشغيل: سعر بيع، أو أجرة طباعة، أو أجرة تصنيع — وبضاعة العميل مش بتتحسب علينا."));
        WhereItShows.Add(new InfoLine("على تقرير القسم",
            "أرباح الأقسام بتقرا نوع كل أمر عشان تفصل إيراد البيع عن إيراد الأجرة."));
        WhereItShows.Add(new InfoLine("الافتراضي حسب القسم",
            "الخياطة → تصنيع للغير، وأقسام الطباعة (سلك سكرين · DTF · سبليميشن) → طباعة للغير. والاختيار على كل أمر."));
    }

    partial void OnQtyTextChanged(string value) => Recalculate();
    partial void OnPriceOwnTextChanged(string value) => Recalculate();
    partial void OnPricePrintTextChanged(string value) => Recalculate();
    partial void OnPriceCmtTextChanged(string value) => Recalculate();
    partial void OnCustomerGoodsTextChanged(string value) => Recalculate();
    partial void OnMaterialsTextChanged(string value) => Recalculate();
    partial void OnLabourTextChanged(string value) => Recalculate();
    partial void OnExpensesTextChanged(string value) => Recalculate();
    partial void OnWastePercentTextChanged(string value) => Recalculate();
    partial void OnMachineOwnedTextChanged(string value) => Recalculate();
    partial void OnMachineOutsourceTextChanged(string value) => Recalculate();

    partial void OnMachineOwnedChanged(bool value) => Recalculate();

    partial void OnDepartmentKeyChanged(string value)
    {
        DepartmentTitle = Departments.TitleAr(value);
        UnitLabel = (Departments.Normalize(value) != Departments.Sewing) ? "متر" : "قطعة";
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show((Departments.Normalize(DepartmentKey) != Departments.Sewing) ? "SilkOrders" : "SewingOrders");

    [RelayCommand]
    private void RecalculateCommand() => Recalculate();

    private static decimal Parse(string? text, decimal fallback) =>
        AllamErp.Shared.ArabicInput.TryNumber(text, out var value)
            ? value
            : decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var local) ? local : fallback;
}
