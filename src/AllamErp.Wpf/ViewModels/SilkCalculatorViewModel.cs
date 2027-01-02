using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed record CalcCustomerOption(int Id, string Label) { public override string ToString() => Label; }

public sealed record CalcMarginOption(int Percent, string Label, decimal Price) { public override string ToString() => Label; }

/// <summary>
/// حاسبة سعر الطباعة: ١١ مدخل من نموذج القسم، وتطلع التكلفة الحقيقية للقطعة والأمر،
/// نقطة التعادل، وأربعة أسعار مقترحة حسب الكمية. كل الأرقام من SilkScreenCosting.
/// </summary>
public sealed partial class SilkCalculatorViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveAsQuoteCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private static string N(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private readonly SalesService? _sales;
    private readonly IAppDbContext? _db;

    [ObservableProperty] private string quantity = string.Empty;
    [ObservableProperty] private string colorsCount = string.Empty;
    [ObservableProperty] private string screensCount = string.Empty;
    [ObservableProperty] private string inkCostPerKg = string.Empty;
    [ObservableProperty] private string inkGramsPerPrint = string.Empty;
    [ObservableProperty] private string filmCostPerColor = string.Empty;
    [ObservableProperty] private string emulsionCostPerScreen = string.Empty;
    [ObservableProperty] private string laborCostPerPiece = string.Empty;
    [ObservableProperty] private string electricityCostPerPiece = string.Empty;
    [ObservableProperty] private string cleaningSolventsCostTotal = string.Empty;
    [ObservableProperty] private string sellingPricePerPiece = string.Empty;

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
    [ObservableProperty] private string verdictTone = "success";
    [ObservableProperty] private string summary = string.Empty;

    // عرض السعر من الحاسبة: العميل والهامش اللي بيتحوّل لسعر بيع.
    [ObservableProperty] private CalcCustomerOption? selectedCustomer;
    [ObservableProperty] private string quoteMargin = "30";
    [ObservableProperty] private string quoteMessage = string.Empty;
    [ObservableProperty] private string quoteMessageTone = "neutral";
    [ObservableProperty] private bool isSavingQuote;
    [ObservableProperty] private string? lastQuoteNumber;

    public SilkCalculatorViewModel() => Recalculate();

    public SilkCalculatorViewModel(SalesService sales, IAppDbContext db) : this()
    {
        _sales = sales;
        _db = db;
    }

    public ObservableCollection<CalcCustomerOption> Customers { get; } = new();

    public string[] QuoteMargins { get; } = { "20", "30", "40", "50" };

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

    /// <summary>بيحمّل العملاء مرة واحدة عشان تحفظ عرض سعر من غير ما تسيب الحاسبة.</summary>
    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        if (_db is null || Customers.Count > 0) return;
        foreach (var customer in await _db.Customers.AsNoTracking()
                     .Where(c => !c.IsDeleted)
                     .OrderBy(c => c.Name)
                     .Take(400)
                     .Select(c => new { c.Id, c.Name, c.Code })
                     .ToListAsync())
            Customers.Add(new CalcCustomerOption(customer.Id, $"{customer.Name} — {customer.Code}"));

        // الاختيار الافتراضي من غير ما يشغّل تحميل تاني من المعالج (LoadLastPriceAsync)
        // جوه التحميل الشغّال على نفس الـDbContext.
        _suppressCustomerReload = true;
        try
        {
            SelectedCustomer ??= Customers.FirstOrDefault();
        }
        finally
        {
            _suppressCustomerReload = false;
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>خانة فاضية = «لسه مفيش سعر» (null) مش صفر — عشان الحاسبة تشتغل من التكلفة لوحدها.</summary>
    private static decimal? ParseOptional(string value) =>
        AllamErp.Shared.ArabicInput.TryNumber(value, out var parsedNumber) && !string.IsNullOrWhiteSpace(value)
            ? parsedNumber
            : null;

    private static decimal Parse(string value) =>
        AllamErp.Shared.ArabicInput.TryNumber(value, out var parsedNumber) ? parsedNumber : 0m;

    private static int ParseInt(string value) =>
        AllamErp.Shared.ArabicInput.TryInt(value, out var parsedInt) ? parsedInt : 0;

    [RelayCommand]
    private void Recalculate()
    {
        var inputs = new SilkScreenCostingParams(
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
            SellingPricePerPiece: ParseOptional(SellingPricePerPiece));

        // مفيش أرقام مخترعة: بنقول للمستخدم يكتب الناقص بدل ما نطلع تكلفة وهمية.
        var missing = SilkScreenCosting.MissingInputs(inputs);
        if (missing.Count > 0)
        {
            InkCost = PrepCost = LaborCost = OverheadCost = UnitCost = JobCost = "0.00";
            Revenue = Profit = ProfitPerPiece = Margin = BreakEven = "0.00";
            Price20 = Price30 = Price40 = Price50 = "0.00";
            Verdict = "—";
            VerdictTone = "neutral";
            Summary = "اكتب: " + string.Join(" · ", missing);
            return;
        }

        var result = SilkScreenCosting.Calculate(inputs);

        InkCost = N(result.InkCostPerPiece);
        PrepCost = N(result.ScreensPrepCostPerPiece);
        LaborCost = N(result.LaborCostPerPiece);
        OverheadCost = N(result.OverheadCostPerPiece);
        UnitCost = N(result.TotalUnitCost);
        JobCost = N(result.TotalJobCost);
        // من غير سعر بيع: التكلفة والأسعار المقترحة بس، والربح والهامش «—» مش أصفار.
        Revenue = result.HasSellingPrice ? N(result.TotalRevenue) : "—";
        Profit = result.HasSellingPrice ? N(result.NetProfit) : "—";
        ProfitPerPiece = result.HasSellingPrice ? N(result.ProfitPerPiece) : "—";
        Margin = result.HasSellingPrice ? ArFormat.Percent(result.ProfitMarginPercent, "N2") : "—";
        BreakEven = N(result.BreakEvenPrice);
        Price20 = N(result.RecommendedPrice20);
        Price30 = N(result.RecommendedPrice30);
        Price40 = N(result.RecommendedPrice40);
        Price50 = N(result.RecommendedPrice50);

        // اللون جاي من التوكنز في الـXAML؛ الكود بيقول نوع الحالة بس.
        if (!result.HasSellingPrice)
        {
            Verdict = "اكتب سعر البيع";
            VerdictTone = "neutral";
        }
        else
        {
            Verdict = result.IsLoss ? "خسارة" : result.IsLowMargin ? "هامش ضعيف" : "مربح";
            VerdictTone = result.IsLoss ? "danger" : result.IsLowMargin ? "warning" : "success";
        }

        Summary = $"الكمية {ParseInt(Quantity).ToString("N0", CultureInfo.InvariantCulture)} قطعة · " +
                  $"{ParseInt(ColorsCount).ToString("N0", CultureInfo.InvariantCulture)} لون · " +
                  $"{ParseInt(ScreensCount).ToString("N0", CultureInfo.InvariantCulture)} شبلونة · " +
                  (result.HasSellingPrice ? $"الهامش {Margin}" : $"التكلفة للقطعة {UnitCost}");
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

    /// <summary>
    /// آخر سعر اتباع بيه للعميل: أول ما تختار العميل، سعر البيع بيتعبّى من آخر أمر طباعة ليه
    /// وانت تقدر تعدّله (بند ٩٨).
    /// </summary>
    /// <summary>الاختيار الافتراضي جوه LoadAsync — آخر سعر بيتحمّل لما المستخدم يختار.</summary>
    private bool _suppressCustomerReload;

    partial void OnSelectedCustomerChanged(CalcCustomerOption? value)
    {
        if (_suppressCustomerReload) return;
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadLastPriceAsync);
    }

    private async Task LoadLastPriceAsync()
    {
        if (_db is null || SelectedCustomer is null) return;

        var lastPrice = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.CustomerId == SelectedCustomer.Id && j.SalePricePerPiece > 0m)
            .OrderByDescending(j => j.Id)
            .Select(j => (decimal?)j.SalePricePerPiece)
            .FirstOrDefaultAsync();

        if (lastPrice is not > 0m) return;

        SellingPricePerPiece = lastPrice.Value.ToString("0.##", CultureInfo.InvariantCulture);
        LastPriceLabel = $"آخر سعر للعميل: {ArFormat.Number((lastPrice.Value), "N2")} ج/قطعة — تقدر تعدّله";
    }

    /// <summary>سطر صغير يقول منين السعر اتعبّى.</summary>
    [ObservableProperty] private string lastPriceLabel = string.Empty;

    /// <summary>سعر القطعة المقترح حسب الهامش المختار في شريط النتيجة.</summary>
    public decimal SelectedMarginPrice => Parse(QuoteMargin) switch
    {
        20 => Parse(Price20),
        40 => Parse(Price40),
        50 => Parse(Price50),
        _ => Parse(Price30)
    };

    /// <summary>بيحوّل نتيجة الحاسبة لعرض سعر حقيقي بالعميل والسعر المقترح — من غير ما تسيب الشاشة.</summary>
    [RelayCommand]
    private async Task SaveAsQuoteAsync()
    {
        if (_sales is null)
        {
            QuoteMessage = "تعذر الوصول لخدمة المبيعات";
            QuoteMessageTone = "danger";
            return;
        }

        if (SelectedCustomer is null)
        {
            QuoteMessage = "اختار العميل الأول";
            QuoteMessageTone = "danger";
            return;
        }

        var price = SelectedMarginPrice;
        if (price <= 0)
        {
            QuoteMessage = "سعر القطعة لازم يكون أكبر من صفر";
            QuoteMessageTone = "danger";
            return;
        }

        IsSavingQuote = true;
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var lines = new[]
            {
                new SalesLineRequest(1, null,
                    $"طباعة سلك سكرين — {ParseInt(ColorsCount)} لون / {ParseInt(ScreensCount)} شبلونة",
                    ParseInt(Quantity), price, 0m, 0m)
            };

            var result = await _sales.CreateQuoteAsync(new QuoteRequest(
                SelectedCustomer.Id, today, today.AddDays(15), lines,
                DiscountKind.None, 0m, 0m, "من حاسبة الطباعة"));

            if (result.IsSuccess)
            {
                LastQuoteNumber = result.Value.QuoteNumber;
                QuoteMessage = $"اتحفظ عرض سعر {result.Value.QuoteNumber} بسعر {ArFormat.Number((price), "N2")} للقطعة";
                QuoteMessageTone = "success";
            }
            else
            {
                QuoteMessage = result.Error?.Message ?? "ماحصلش حفظ";
                QuoteMessageTone = "danger";
            }
        }
        finally
        {
            IsSavingQuote = false;
        }
    }

    /// <summary>يفتح شاشة عروض الأسعار بعد الحفظ.</summary>
    [RelayCommand]
    private void OpenQuotes() => ShellNavigation.Show("Quotes");

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
