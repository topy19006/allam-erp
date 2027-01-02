using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>One indicator card on the dashboard: icon, value, sparkline or helper pill.</summary>
public sealed class KpiCardItem
{
    public KpiCardItem(string title, string value, string unit, string helper, string tone, string icon,
        IReadOnlyList<double>? spark)
    {
        Title = title;
        Value = value;
        Unit = unit;
        Helper = helper;
        Icon = icon;
        Spark = spark;
        ToneKey = tone;
        HasSpark = spark is { Count: > 1 };
        (IconBackground, IconForeground) = tone switch
        {
            "danger" => (Tone("#FBEFEC"), Tone("#B4433A")),
            "info" => (Tone("#EDF3F0"), Tone("#226755")),
            "warning" => (Tone("#FBF3E4"), Tone("#B07B2E")),
            _ => (Tone("#EDF3F0"), Tone("#0F604B"))
        };
        SparkBrush = tone switch
        {
            "danger" => Tone("#B4433A"),
            "warning" => Tone("#B07B2E"),
            "info" => Tone("#0E5A46"),
            _ => Tone("#0F604B")
        };
        (HelperBackground, HelperForeground) = tone switch
        {
            "danger" => (Tone("#FBEFEC"), Tone("#B4433A")),
            "warning" => (Tone("#FBF3E4"), Tone("#B07B2E")),
            "info" => (Tone("#EDF3F0"), Tone("#226755")),
            _ => (Tone("#EDF3F0"), Tone("#0F604B"))
        };
        IsHelperPill = true;

        // شريط ٣px بلون الحالة على جنب الكارت + خلفية بدرجة ٨٪ من نفس اللون.
        (StatusBrush, StatusTint) = tone switch
        {
            "danger" => (Tone("#A84A32"), Tone("#14A84A32")),
            "warning" => (Tone("#B07A1E"), Tone("#14B07A1E")),
            "info" => (Tone("#146B51"), Tone("#14146B51")),
            _ => (Tone("#0B4A38"), Tone("#140B4A38"))
        };
    }

    public string Title { get; }
    public string Value { get; }

    /// <summary>نفس الرقم كقيمة رقمية — العدّاد بيرسمها من صفر.</summary>
    public double NumericValue =>
        double.TryParse(Value.Replace(",", string.Empty), System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : 0d;
    public string Unit { get; }
    public string Helper { get; }
    public string Icon { get; }
    public IReadOnlyList<double>? Spark { get; }
    public bool HasSpark { get; }
    public bool IsHelperPill { get; }

    /// <summary>مفتاح الحالة (success/danger/warning/info) — الشاشة بتختار اللون من مفاتيح الثيم.</summary>
    public string ToneKey { get; }
    public Brush IconBackground { get; }
    public Brush IconForeground { get; }
    public Brush SparkBrush { get; }
    public Brush HelperBackground { get; }
    public Brush HelperForeground { get; }
    /// <summary>لون الحالة: أحمر للمتأخر، أخضر للسليم، برتقالي للمعلّق.</summary>
    public Brush StatusBrush { get; }
    public Brush StatusTint { get; }

    private static Brush Tone(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
}

/// <summary>صف كارت «أحدث الفواتير»: رقم الفاتورة وعميلها ومبلغها وحالتها بلون.</summary>
public sealed class RecentInvoiceItem
{
    public RecentInvoiceItem(string number, string customer, string amount, string status, string tone)
    {
        Number = number;
        Customer = customer;
        Amount = amount;
        Status = status;
        (PillBackground, PillForeground) = tone switch
        {
            "danger" => ("#FBEFEC", "#B4433A"),
            "warning" => ("#FBF3E4", "#B07B2E"),
            "neutral" => ("#EFEDE6", "#6B6259"),
            "info" => ("#EAF1F7", "#2E6BA8"),
            _ => ("#EDF3F0", "#226755")
        };
    }

    public string Number { get; }
    public string Customer { get; }
    public string Amount { get; }
    public string Status { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

public sealed class ActiveOrderItem
{
    public ActiveOrderItem(string document, string customer, string product, int qty, string stage, string due, string status, string tone)
    {
        Document = document;
        Customer = customer;
        Product = product;
        Qty = qty.ToString("N0", CultureInfo.InvariantCulture);
        Stage = stage;
        Due = due;
        Status = status;
        (PillBackground, PillForeground) = tone switch
        {
            "danger" => ("#FBEFEC", "#B4433A"),
            "warning" => ("#FBF3E4", "#B07B2E"),
            _ => ("#EDF3F0", "#226755")
        };
    }

    public string Document { get; }
    public string Customer { get; }
    public string Product { get; }
    public string Qty { get; }
    public string Stage { get; }
    public string Due { get; }
    public string Status { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

public sealed class DecisionItem
{
    public DecisionItem(string title, string subtitle, string pill, string tone, string amount)
    {
        Title = title;
        Subtitle = subtitle;
        Pill = pill;
        Amount = amount;
        ToneKey = tone;
        (PillBackground, PillForeground) = tone switch
        {
            "danger" => ("#F7E3DC", "#A84A32"),
            "warning" => ("#F7EDD6", "#8C6420"),
            _ => ("#EAF2ED", "#0B4A38")
        };
    }

    public string Title { get; }
    public string Subtitle { get; }
    public string Pill { get; }
    public string Amount { get; }

    /// <summary>مفتاح الحالة — شريط التنبيهات بياخد اللون من الثيم مش من كود.</summary>
    public string ToneKey { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

/// <summary>مرحلة إنتاج في لوحة التحكم — شريط تقدم بنسبة القطع المتبقية على أكبر مرحلة.</summary>
public sealed class StageBarItem
{
    public StageBarItem(string stage, int orders, int qtyRemaining, double percent)
    {
        Stage = stage;
        Orders = orders.ToString("N0", CultureInfo.InvariantCulture);
        Qty = qtyRemaining.ToString("N0", CultureInfo.InvariantCulture);
        Percent = percent;
    }

    public string Stage { get; }
    public string Orders { get; }
    public string Qty { get; }
    public double Percent { get; }
}

/// <summary>عميل متأخر في كارت «أكبر ٥ متأخرات».</summary>
public sealed class OverdueItem
{
    public OverdueItem(OverdueCustomerRow row)
    {
        CustomerId = row.CustomerId;
        Customer = row.Customer;
        Due = MoneyFormat.Amount(row.Due);
        DaysLate = row.DaysLate.ToString("N0", CultureInfo.InvariantCulture);
        OldestInvoice = row.OldestInvoice;
    }

    public int CustomerId { get; }
    public string Customer { get; }
    public string Due { get; }
    public string DaysLate { get; }
    public string OldestInvoice { get; }
}

/// <summary>حركة في كارت الخزنة.</summary>
public sealed class TreasuryRowItem
{
    public TreasuryRowItem(TreasuryMovementRow row)
    {
        Date = row.Date.ToString("dd/MM", CultureInfo.InvariantCulture);
        Document = row.Document;
        Kind = row.Kind;
        Party = row.Party;
        Amount = (row.IsIn ? "+" : "−") + row.Amount.ToString("N2", CultureInfo.InvariantCulture);
        Tone = row.IsIn ? "#0B4A38" : "#B42318";
    }

    public string Date { get; }
    public string Document { get; }
    public string Kind { get; }
    public string Party { get; }
    public string Amount { get; }
    public string Tone { get; }
}

/// <summary>خامة حرجة في كارت التنبيه.</summary>
public sealed class MaterialRowItem
{
    public MaterialRowItem(MaterialAlertRow row)
    {
        ItemId = row.ItemId;
        SupplierId = row.SupplierId;
        SuggestedQty = row.SuggestedQty;
        Item = row.Item;
        OnHand = QtyFormat.Value(row.OnHand);
        DailyUse = QtyFormat.Value(row.DailyUse);
        DaysLeft = row.DaysLeft >= 999 ? "—" : row.DaysLeft.ToString("N0", CultureInfo.InvariantCulture);
        Supplier = row.Supplier;
        Tone = row.DaysLeft <= row.LeadTimeDays ? "#B42318" : "#B07B2E";
    }

    public int ItemId { get; }
    public int? SupplierId { get; }
    public decimal SuggestedQty { get; }
    public string Item { get; }
    public string OnHand { get; }
    public string DailyUse { get; }
    public string DaysLeft { get; }
    public string Supplier { get; }
    public string Tone { get; }
}

/// <summary>
/// كارت في «خطة اليوم» (بند ٤١): رقم + أيقونة + لون حالة — أحمر للمتأخر، أخضر للسليم، برتقالي للمعلّق.
/// اللون بيتحوّل لفرشاة من التوكنز في الشاشة نفسها عشان الوضع الليلي يشتغل.
/// </summary>
public sealed class PlanCardItem
{
    public PlanCardItem(string key, string title, string value, string hint, string tone, string icon)
    {
        Key = key;
        Title = title;
        Value = value;
        Hint = hint;
        Tone = tone;
        Icon = icon;
        Pill = tone switch
        {
            "danger" => "متأخر",
            "warning" => "معلّق",
            "info" => "شغّال",
            _ => "سليم"
        };
    }

    public string Key { get; }
    public string Title { get; }
    public string Value { get; }
    public string Hint { get; }
    public string Tone { get; }
    public string Icon { get; }
    public string Pill { get; }
}

/// <summary>خطوة في دليل أول تشغيل (بند ٤٨).</summary>
public sealed class QuickStartStep
{
    public QuickStartStep(int number, string title, string detail, string screenKey, string icon)
    {
        Number = number;
        Title = title;
        Detail = detail;
        ScreenKey = screenKey;
        Icon = icon;
    }

    public int Number { get; }
    public string Title { get; }
    public string Detail { get; }
    public string ScreenKey { get; }
    public string Icon { get; }
}

/// <summary>مكان الكارت في شاشة الرئيسية: رقم الصف وهل ظاهر.</summary>
public sealed record CardPlacement(int Row, bool IsVisible);

/// <summary>
/// الرئيسية: نظرة عامة على المصنع (أرقام ومقارنة بالفترة السابقة، أكبر المتأخرات، الخزنة، هدف الشهر،
/// آخر العمليات، الخامات الحرجة)، خطة اليوم للورشة، وتخصيص الكروت لكل مستخدم.
/// </summary>
public sealed partial class DashboardViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveGoalCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly DashboardService _service;
    private readonly HomeInsightsService _insights;
    private readonly SettingsService _settings;

    [ObservableProperty] private bool isLoading;

    /// <summary>
    /// أول تحميل خلص؟ قبل كده مفيش أرقام على الشاشة، فالهيكل الرمادي هو اللي بيتعرض؛ وبعديه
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

    /// <summary>
    /// التحميل نجح وطلع بيانات — من هنا ورايح أي تحميل تاني «تحديث». الفشل مش «تحديث»:
    /// شاشة من غير بيانات لازم تفضل على الهيكل الرمادي، لأن ستارة «الأرقام دي من آخر تحديث»
    /// على شاشة فاضية كذب.
    /// </summary>
    protected void MarkLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    [ObservableProperty] private string todayLabel = string.Empty;
    [ObservableProperty] private string productionTotal = string.Empty;
    [ObservableProperty] private string totalsCustomers = string.Empty;
    [ObservableProperty] private string totalsOrders = string.Empty;
    [ObservableProperty] private string totalsQty = string.Empty;
    [ObservableProperty] private string totalsValue = string.Empty;
    [ObservableProperty] private bool hasOrders;
    [ObservableProperty] private bool hasRecentInvoices;
    [ObservableProperty] private string recentInvoicesSummary = string.Empty;
    [ObservableProperty] private string recentInvoicesValue = string.Empty;

    // التابات
    /// <summary>عدد أعمدة كروت KPI: ٤ على العريض، ٢ في النص، ١ على الضيق.</summary>
    [ObservableProperty] private int kpiColumns = 4;

    // v3: البرنامج بيفتح على «نظرة عامة» — دي لوحة التحكم المعتمدة.
    [ObservableProperty] private bool isOverviewTab = true;
    [ObservableProperty] private bool isTodayTab;
    [ObservableProperty] private bool isCustomizeTab;

    // المقارنة بالفترة السابقة
    [ObservableProperty] private string ordersCompare = string.Empty;
    [ObservableProperty] private string lateCompare = string.Empty;
    [ObservableProperty] private string salesCompare = string.Empty;
    [ObservableProperty] private string stockCompare = string.Empty;
    [ObservableProperty] private string ordersCompareTone = "#0B4A38";
    [ObservableProperty] private string lateCompareTone = "#0B4A38";
    [ObservableProperty] private string salesCompareTone = "#0B4A38";
    [ObservableProperty] private string stockCompareTone = "#0B4A38";

    // الخزنة
    [ObservableProperty] private string treasuryIn = "0.00";
    [ObservableProperty] private string treasuryOut = "0.00";
    [ObservableProperty] private string treasuryBalance = "0.00";

    // هدف الشهر
    [ObservableProperty] private string goalSalesTarget = string.Empty;
    [ObservableProperty] private string goalProductionTarget = string.Empty;
    [ObservableProperty] private string goalSalesPct = "0٪";
    [ObservableProperty] private string goalProductionPct = "0٪";
    [ObservableProperty] private string goalSalesRemaining = "0";
    [ObservableProperty] private string goalProductionRemaining = "0";
    [ObservableProperty] private string goalDaysLeft = string.Empty;
    [ObservableProperty] private bool hasGoal;
    [ObservableProperty] private string goalStatus = string.Empty;
    [ObservableProperty] private bool hasGoalStatus;

    // مركز التنبيهات
    [ObservableProperty] private string openAlerts = "0";

    // خطة اليوم
    [ObservableProperty] private string todayPlanDate = string.Empty;
    [ObservableProperty] private string todayOrdersCount = "0";
    [ObservableProperty] private string todayStagesCount = "0";
    [ObservableProperty] private string todayWorkersCount = "0";

    [ObservableProperty] private string materialsStatus = string.Empty;
    [ObservableProperty] private bool hasMaterialsStatus;

    // بند ٤٨: أول تشغيل — مفيش داتا لسه، فبدل الجداول الفاضية بنعرض ٣ خطوات
    [ObservableProperty] private bool showQuickStart;

    // بند ٤٦: الكارت اللي بيتسحب دلوقتي في «تخصيص الكروت»
    [ObservableProperty] private string draggingCardKey = string.Empty;

    private HomeOverview? _overview;
    private readonly ICurrentUser _user;

    public DashboardViewModel(AppDbContext db, IClock clock, ICurrentUser user, ILicenseService license,
        IDocumentSequenceService sequences, SettingsService settings)
    {
        _service = new DashboardService(db, clock);
        _user = user;
        _insights = new HomeInsightsService(db, clock, user, license, sequences);
        _settings = settings;
        CardRows = DefaultPlacements();
    }

    public ObservableCollection<KpiCardItem> Kpis { get; } = new();
    public ObservableCollection<ActiveOrderItem> Orders { get; } = new();
    public ObservableCollection<RecentInvoiceItem> RecentInvoices { get; } = new();
    public ObservableCollection<DecisionItem> Decisions { get; } = new();
    [ObservableProperty] private string decisionsSummary = string.Empty;
    public ObservableCollection<double> ProductionSeries { get; } = new();
    public ObservableCollection<string> ProductionLabels { get; } = new();
    public ObservableCollection<string> ProductionTooltips { get; } = new();

    public ObservableCollection<OverdueItem> Overdue { get; } = new();
    public ObservableCollection<TreasuryRowItem> TreasuryMovements { get; } = new();
    public ObservableCollection<OperationRow> Operations { get; } = new();
    public ObservableCollection<MaterialRowItem> Materials { get; } = new();

    public ObservableCollection<TodayOrderRow> TodayOrders { get; } = new();
    public ObservableCollection<TodayStageRow> TodayStages { get; } = new();
    public ObservableCollection<NeededWorkerRow> TodayWorkers { get; } = new();

    public ObservableCollection<CardPreferenceRow> CardPreferences { get; } = new();

    /// <summary>كروت «خطة اليوم» بحالة كل واحد (بند ٤١).</summary>
    public ObservableCollection<PlanCardItem> PlanCards { get; } = new();

    /// <summary>خطوات أول تشغيل (بند ٤٨).</summary>
    public ObservableCollection<QuickStartStep> QuickStartSteps { get; } = new();

    // ---------- v3: بلوكات لوحة التحكم الجديدة ----------

    /// <summary>٣ مؤشرات فوق — المبيعات بقت في الكارت الغامق فمش متكررة هنا.</summary>
    public ObservableCollection<KpiCardItem> HeaderKpis { get; } = new();

    /// <summary>أول ٣ تنبيهات في شريط «محتاج انتباهك».</summary>
    public ObservableCollection<DecisionItem> HeaderAlerts { get; } = new();

    /// <summary>نقاط الـsparkline بتاع كارت المبيعات الغامق.</summary>
    public ObservableCollection<double> SalesSparkPoints { get; } = new();

    /// <summary>مراحل الإنتاج المفتوحة بأشرطة تقدم.</summary>
    public ObservableCollection<StageBarItem> StageBars { get; } = new();

    [ObservableProperty] private string greetingSubtitle = string.Empty;
    [ObservableProperty] private string greetingTitle = "أهلاً";
    [ObservableProperty] private bool hasStageBars;
    [ObservableProperty] private bool hasOverdue;
    [ObservableProperty] private string heroSalesValue = "0";
    [ObservableProperty] private string heroCompareChip = string.Empty;
    [ObservableProperty] private bool heroCompareUp;
    [ObservableProperty] private bool heroCompareFlat = true;
    [ObservableProperty] private string heroTargetPct = "0٪";
    /// فيه خارج خزنة النهاردة؟ الأحمر معناه فلوس خارجة، مش صفر.
    [ObservableProperty] private bool hasCashOut;
    [ObservableProperty] private double heroTargetPercent;
    [ObservableProperty] private string heroStockValue = "0";
    [ObservableProperty] private string heroCashIn = "0";
    [ObservableProperty] private string heroCashBalance = "0";
    [ObservableProperty] private bool hasHeroSpark;

    /// <summary>مكان كل كارت في الشاشة — الصف والظهور بيتحفظوا لحساب المستخدم.</summary>
    [ObservableProperty] private IReadOnlyDictionary<string, CardPlacement> cardRows;

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            await LoadOverviewAsync();
            MarkLoaded();
            try
            {
                // خطة اليوم مش حرجة: لو وقعت، الشاشة بتفضل بأرقام النظرة العامة.
                await LoadTodayPlanAsync();
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "dashboard today plan load failed");
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>النظرة العامة: الأرقام والكروت اللي فوق.</summary>
    private async Task LoadOverviewAsync()
    {
        // النظرة العامة الأول: بترجّع عدد الفواتير المفتوحة اللي «يحتاج قرارك» بيستخدمه،
        // فبنمرّره للـsnapshot بدل ما يتعاد حساب دفتر التحصيل كله تاني.
        var overview = await _insights.LoadOverviewAsync();
        var snapshot = await _service.LoadAsync(overview.OpenOverdueInvoices);
        _overview = overview;
        var k = snapshot.Kpis;

        Kpis.Clear();
        Kpis.Add(new KpiCardItem("أوامر شغالة", k.OpenOrders.ToString("N0", CultureInfo.InvariantCulture), "أمر",
            $"{(overview.Kpis.LateOrders).ToString("N0", CultureInfo.InvariantCulture)} متأخرة", "success", "\uE787", k.OrdersSpark));
        Kpis.Add(new KpiCardItem("أوامر متأخرة", k.LateOrders.ToString("N0", CultureInfo.InvariantCulture), "أمر",
            $"{(overview.OpenAlerts).ToString("N0", CultureInfo.InvariantCulture)} تنبيه معلّق", "danger", "\uE7BA", null));
        Kpis.Add(new KpiCardItem("صافي مبيعات الشهر", k.MonthSales.ToString("N0", CultureInfo.InvariantCulture), "ج.م",
            overview.Goal.HasGoal
                ? $"{ArFormat.Percent(overview.Goal.SalesPct, "0.#")} من الهدف"
                : "مفيش هدف متسجل", "info", "\uE9D2", k.SalesSpark));
        Kpis.Add(new KpiCardItem("قيمة المخزون", k.StockValue.ToString("N0", CultureInfo.InvariantCulture), "ج.م",
            $"{(k.ItemsBelowMinimum).ToString("N0", CultureInfo.InvariantCulture)} تحت الحد", "warning", "\uE7B8", null));

        // v3: ٣ مؤشرات فوق + كارت المبيعات الغامق
        // v3: مبيعات الشهر + أوامر شاغلة (وكارت «قطع على المراحل» بيتضاف بعد تحميل خطة اليوم)
        HeaderKpis.Clear();
        HeaderKpis.Add(Kpis[2]);
        HeaderKpis.Add(Kpis[0]);

        var displayName = string.IsNullOrWhiteSpace(_user.FullName) ? _user.UserName : _user.FullName;
        var firstName = displayName?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        GreetingTitle = string.IsNullOrWhiteSpace(firstName) ? "أهلاً" : $"أهلاً {firstName}";

        HeroSalesValue = k.MonthSales.ToString("N0", CultureInfo.InvariantCulture);
        HeroCompareChip = !overview.SalesComparison.HasPrevious
            ? "مفيش فترة سابقة للمقارنة"
            : overview.SalesComparison.IsFlat
                ? "= زي الفترة السابقة"
                : $"{(overview.SalesComparison.IsUp ? "▲" : "▼")} {ArFormat.Percent(Math.Abs(overview.SalesComparison.DeltaPct), "0.#")} عن الفترة السابقة";
        HeroCompareUp = overview.SalesComparison.IsUp && !overview.SalesComparison.IsFlat;
        HeroCompareFlat = overview.SalesComparison.IsFlat;
        HeroTargetPct = overview.Goal.HasGoal ? ArFormat.Percent(overview.Goal.SalesPct, "0.#") : "مفيش هدف";
        HeroTargetPercent = (double)Math.Clamp(overview.Goal.SalesPct, 0m, 100m);
        HeroStockValue = k.StockValue.ToString("N0", CultureInfo.InvariantCulture);
        HeroCashIn = overview.Treasury.TodayIn.ToString("N0", CultureInfo.InvariantCulture);
        HasCashOut = overview.Treasury.TodayOut > 0m;
        HasGoal = overview.Goal.HasGoal;
        HeroCashBalance = MoneyFormat.Plain(overview.Treasury.Balance);
        SalesSparkPoints.Clear();
        foreach (var point in k.SalesSpark) SalesSparkPoints.Add(point);
        HasHeroSpark = SalesSparkPoints.Count > 1;

        Orders.Clear();
        foreach (var row in snapshot.Orders)
        {
            Orders.Add(new ActiveOrderItem(row.Document, row.Customer, row.Product, row.Qty, row.Stage, row.Due,
                row.Status, row.Tone));
        }

        HasOrders = Orders.Count > 0;

        RecentInvoices.Clear();
        foreach (var row in snapshot.RecentInvoices)
        {
            RecentInvoices.Add(new RecentInvoiceItem(row.Number, row.Customer, row.Amount, row.Status, row.Tone));
        }

        HasRecentInvoices = RecentInvoices.Count > 0;
        RecentInvoicesSummary = $"{snapshot.InvoiceCount} فاتورة";
        RecentInvoicesValue = RecentInvoices.Count == 0
            ? "مفيش فواتير مسجّلة"
            : $"قيمة آخر {RecentInvoices.Count} فواتير: {ArFormat.Number(snapshot.InvoiceTotal, "N2")} ج.م";

        Decisions.Clear();
        foreach (var late in Orders.Where(o => o.Status == "متأخر").Take(2))
        {
            Decisions.Add(new DecisionItem($"أمر تشغيل {late.Document}", $"{late.Customer} — تسليم {late.Due}",
                "متأخر", "danger", late.Qty + " قطعة"));
        }

        foreach (var shortage in snapshot.Shortages.Take(2))
        {
            Decisions.Add(new DecisionItem(shortage.Item, shortage.Detail,
                shortage.Status, shortage.Tone, shortage.Coverage));
        }

        // العدّاد ده لازم يطابق بادج «تنبيه معلّق» فوق، وإلا الشاشة بتقول رقمين مختلفين
        // لنفس الحاجة (٣ في اللوحة و٥ في البادج). البادج بيعدّ كل التنبيهات المعلّقة،
        // والصفوف تحت معاينة، فالعنوان بياخد الإجمالي.
        DecisionsSummary = overview.OpenAlerts == 0
            ? "مفيش عناصر معلقة"
            : $"{(overview.OpenAlerts).ToString("N0", CultureInfo.InvariantCulture)} تنبيه معلّق";

        HeaderAlerts.Clear();
        foreach (var alert in Decisions.Take(3)) HeaderAlerts.Add(alert);

        var totals = snapshot.Totals;


        TotalsCustomers = $"{QtyFormat.Value((totals.Customers))} عملاء";
        TotalsOrders = $"{QtyFormat.Value((totals.Orders))} أوامر نشطة";
        TotalsQty = QtyFormat.Value(totals.Qty);
        TotalsValue = $"قطعة قيد التنفيذ — قيمة ج.م {MoneyFormat.Plain(totals.Value)}";

        ProductionSeries.Clear();
        ProductionLabels.Clear();
        ProductionTooltips.Clear();
        foreach (var day in snapshot.ProductionWeek)
        {
            ProductionSeries.Add(day.Qty);
            ProductionLabels.Add(day.Day);
            ProductionTooltips.Add($"{day.Day} {day.DateLabel}\n{(day.Qty).ToString("N0", CultureInfo.InvariantCulture)} قطعة");
        }

        ProductionTotal = $"إجمالي {(snapshot.ProductionWeek.Sum(d => d.Qty)).ToString("N0", CultureInfo.InvariantCulture)} قطعة";

        var culture = new CultureInfo("ar-EG");
        TodayLabel = DateTime.Today.ToString("dddd d MMMM yyyy", culture) + " — ملخص تشغيل المصنع";

        ApplyOverview(overview);
    }

    private void ApplyOverview(HomeOverview overview)
    {
        OrdersCompare = CompareText(overview.OrdersComparison);
        OrdersCompareTone = Tone(overview.OrdersComparison);
        LateCompare = CompareText(overview.LateComparison);
        LateCompareTone = Tone(overview.LateComparison, invert: true);
        SalesCompare = CompareText(overview.SalesComparison);
        SalesCompareTone = Tone(overview.SalesComparison);
        StockCompare = CompareText(overview.StockComparison);
        StockCompareTone = Tone(overview.StockComparison);

        Overdue.Clear();
        foreach (var row in overview.Overdue) Overdue.Add(new OverdueItem(row));
        HasOverdue = Overdue.Count > 0;

        TreasuryIn = overview.Treasury.TodayIn.ToString("N2", CultureInfo.InvariantCulture);
        TreasuryOut = overview.Treasury.TodayOut.ToString("N2", CultureInfo.InvariantCulture);
        TreasuryBalance = MoneyFormat.Amount(overview.Treasury.Balance);
        TreasuryMovements.Clear();
        foreach (var row in overview.Treasury.LastMovements) TreasuryMovements.Add(new TreasuryRowItem(row));

        var goal = overview.Goal;
        HasGoal = goal.HasGoal;
        GoalSalesTarget = goal.SalesTarget > 0m ? goal.SalesTarget.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
        GoalProductionTarget = goal.ProductionTarget > 0m ? goal.ProductionTarget.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
        GoalSalesPct = ArFormat.Percent(goal.SalesPct, "0.#");
        GoalProductionPct = ArFormat.Percent(goal.ProductionPct, "0.#");
        GoalSalesRemaining = ArFormat.Isolate(goal.SalesRemaining.ToString("N0", CultureInfo.InvariantCulture));
        GoalProductionRemaining = ArFormat.Isolate(goal.ProductionRemaining.ToString("N0", CultureInfo.InvariantCulture));
        GoalDaysLeft = goal.HasGoal
            ? $"باقي {(goal.DaysLeft).ToString("N0", CultureInfo.InvariantCulture)} يوم من {(goal.DaysInMonth).ToString("N0", CultureInfo.InvariantCulture)}"
            : "مفيش هدف متسجل للشهر ده — حدد الهدف";

        OpenAlerts = overview.OpenAlerts.ToString("N0", CultureInfo.InvariantCulture);

        Operations.Clear();
        foreach (var row in overview.Operations) Operations.Add(row);

        Materials.Clear();
        foreach (var row in overview.Materials) Materials.Add(new MaterialRowItem(row));

        CardPreferences.Clear();
        foreach (var card in overview.Cards) CardPreferences.Add(card);
        CardRows = BuildPlacements(overview.Cards);
    }

    private static string CompareText(KpiComparison comparison)
    {
        var arrow = comparison.IsFlat ? "=" : comparison.IsUp ? "▲" : "▼";
        var current = comparison.Current.ToString("N0", CultureInfo.InvariantCulture);
        var previous = comparison.Previous.ToString("N0", CultureInfo.InvariantCulture);
        // مفيش فترة سابقة: النسبة مش ٠٪ — مفيش أساس نقارن بيه.
        var delta = ArFormat.IsolateUnlessDash(HonestNumber.Percent(Math.Abs(comparison.DeltaPct), comparison.HasPrevious, "0.#"));
        return $"{arrow} {comparison.CurrentLabel} {current} مقابل {previous} {comparison.PreviousLabel} ({delta})";
    }

    private static string Tone(KpiComparison comparison, bool invert = false)
    {
        if (comparison.IsFlat) return "#6B6259";
        var up = comparison.IsUp;
        if (invert) up = !up;
        return up ? "#0B4A38" : "#B42318";
    }

    private static IReadOnlyDictionary<string, CardPlacement> DefaultPlacements()
    {
        var rows = new Dictionary<string, CardPlacement>(StringComparer.Ordinal);
        var index = 0;
        foreach (var card in HomeInsightsService.CardCatalog)
        {
            var row = card.Key == "production" && rows.TryGetValue("decisions", out var decision)
                ? decision.Row
                : index++;
            rows[card.Key] = new CardPlacement(row, true);
        }

        return rows;
    }

    private static IReadOnlyDictionary<string, CardPlacement> BuildPlacements(IReadOnlyList<CardPreferenceRow> cards)
    {
        var rows = new Dictionary<string, CardPlacement>(StringComparer.Ordinal);
        var index = 0;
        foreach (var card in cards.OrderBy(c => c.SortOrder))
        {
            if (card.Key == "production" && rows.TryGetValue("decisions", out var decision))
            {
                rows[card.Key] = new CardPlacement(decision.Row, !card.IsHidden);
                continue;
            }

            rows[card.Key] = new CardPlacement(index, !card.IsHidden);
            index++;
        }

        return rows;
    }

    [RelayCommand]
    private void SelectTab(string? key)
    {
        IsTodayTab = key is null or "today";
        IsOverviewTab = key == "overview";
        IsCustomizeTab = key == "customize";
    }

    [RelayCommand]
    private void ShowAlerts() => ShellNavigation.Show("HomeAlerts");

    /// <summary>زر «فاتورة بيع جديدة» في رأس لوحة التحكم.</summary>
    [RelayCommand]
    private void NewSaleInvoice() => ShellNavigation.Show("InvoiceEditor");

    [RelayCommand]
    private void OpenAuditLog() => ShellNavigation.Show("AuditLog");

    [RelayCommand]
    private void OpenStatement(string? customerId)
    {
        if ((string.IsNullOrWhiteSpace(customerId) || !AllamErp.Shared.ArabicInput.TryInt(customerId, out var id))) return;
        ScreenRequest.Set("CustomerStatement", id);
        ShellNavigation.Show("CustomerStatement");
    }

    [RelayCommand]
    private void OpenOverdue(OverdueItem? row)
    {
        if (row is null) return;
        ScreenRequest.Set("CustomerStatement", row.CustomerId);
        ShellNavigation.Show("CustomerStatement");
    }

    [RelayCommand]
    private async Task SaveGoalAsync()
    {
        if (!AllamErp.Shared.ArabicInput.TryNumber(GoalSalesTarget, out var salesTarget)
            || !AllamErp.Shared.ArabicInput.TryNumber(GoalProductionTarget, out var productionTarget))
        {
            GoalStatus = "هدف الشهر لازم يكون رقم — اكتبه بالأرقام.";
            HasGoalStatus = true;
            return;
        }

        if (salesTarget < 0m || productionTarget < 0m)
        {
            GoalStatus = "الهدف مايكونش بالسالب.";
            HasGoalStatus = true;
            return;
        }

        await _insights.SaveGoalAsync(salesTarget, productionTarget);
        GoalStatus = "اتحفظ هدف الشهر.";
        HasGoalStatus = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RequestMaterialAsync(MaterialRowItem? row)
    {
        if (row is null) return;
        var result = await _insights.CreateDraftPurchaseAsync(row.ItemId, row.SuggestedQty, row.SupplierId);
        MaterialsStatus = result.IsSuccess ? result.Value : result.Error.Message;
        HasMaterialsStatus = true;
    }

    [RelayCommand]
    private async Task MoveCardUpAsync(string? key) => await ReorderAsync(key, -1);

    [RelayCommand]
    private async Task MoveCardDownAsync(string? key) => await ReorderAsync(key, 1);

    private async Task ReorderAsync(string? key, int direction)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        var list = CardPreferences.OrderBy(c => c.SortOrder).ToList();
        var index = list.FindIndex(c => c.Key == key);
        var target = index + direction;
        if (index < 0 || target < 0 || target >= list.Count) return;

        (list[index], list[target]) = (list[target], list[index]);
        var ordered = list.Select((card, i) => (card.Key, i, card.IsHidden)).ToList();
        await _insights.SaveCardPreferencesAsync(ordered);

        CardPreferences.Clear();
        for (var i = 0; i < list.Count; i++)
            CardPreferences.Add(new CardPreferenceRow(list[i].Key, list[i].Title, i, list[i].IsHidden));
        CardRows = BuildPlacements(CardPreferences.ToList());
    }

    /// <summary>بند ٤٦: سحب وإفلات — الكارت بيتحط في المكان اللي إنت سحبته عليه ويتحفظ لحسابك.</summary>
    public async Task MoveCardToAsync(string? key, int targetIndex)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        var list = CardPreferences.OrderBy(c => c.SortOrder).ToList();
        var index = list.FindIndex(c => c.Key == key);
        if (index < 0) return;

        targetIndex = Math.Clamp(targetIndex, 0, list.Count - 1);
        if (index == targetIndex) return;

        var moved = list[index];
        list.RemoveAt(index);
        list.Insert(targetIndex, moved);

        var ordered = list.Select((card, i) => (card.Key, i, card.IsHidden)).ToList();
        await _insights.SaveCardPreferencesAsync(ordered);

        CardPreferences.Clear();
        for (var i = 0; i < list.Count; i++)
            CardPreferences.Add(new CardPreferenceRow(list[i].Key, list[i].Title, i, list[i].IsHidden));
        CardRows = BuildPlacements(CardPreferences.ToList());
    }

    [RelayCommand]
    private async Task SetCardVisibleAsync(CardPreferenceRow? card)
    {
        if (card is null) return;
        await SetCardHiddenAsync(card.Key, !card.IsHidden);
    }

    private async Task SetCardHiddenAsync(string key, bool hidden)
    {
        var list = CardPreferences.OrderBy(c => c.SortOrder).ToList();
        if (list.All(c => c.Key != key)) return;

        var ordered = list.Select(c => (c.Key, c.SortOrder, c.Key == key ? hidden : c.IsHidden)).ToList();
        await _insights.SaveCardPreferencesAsync(ordered);

        CardPreferences.Clear();
        foreach (var card in list)
            CardPreferences.Add(card.Key == key
                ? new CardPreferenceRow(card.Key, card.Title, card.SortOrder, hidden)
                : card);
        CardRows = BuildPlacements(CardPreferences.ToList());
    }

    [RelayCommand]
    private async Task ToggleCardAsync(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        var list = CardPreferences.OrderBy(c => c.SortOrder).ToList();
        var row = list.FirstOrDefault(c => c.Key == key);
        if (row is null) return;

        var ordered = list.Select(c => (c.Key, c.SortOrder, c.Key == key ? !c.IsHidden : c.IsHidden)).ToList();
        await _insights.SaveCardPreferencesAsync(ordered);

        CardPreferences.Clear();
        foreach (var card in list)
            CardPreferences.Add(card.Key == key
                ? new CardPreferenceRow(card.Key, card.Title, card.SortOrder, !card.IsHidden)
                : card);
        CardRows = BuildPlacements(CardPreferences.ToList());
    }

    /// <summary>ملخص الأسبوع PDF: صفحة واحدة بأهم الأرقام والمتأخرات للطباعة أو الواتساب.</summary>
    [RelayCommand]
    private async Task ExportWeeklySummaryAsync()
    {
        var overview = _overview ?? await _insights.LoadOverviewAsync();
        var plan = await _insights.LoadTodayPlanAsync();
        var header = await BuildHeaderAsync();

        var kpis = new ExportSection("أهم الأرقام",
            new[] { new ExportColumn("البند", 2f), new ExportColumn("القيمة", 1.4f) },
            new List<IReadOnlyList<string>>
            {
                new[] { "أوامر شغالة", overview.Kpis.OpenOrders.ToString("N0", CultureInfo.InvariantCulture) },
                new[] { "أوامر متأخرة", overview.Kpis.LateOrders.ToString("N0", CultureInfo.InvariantCulture) },
                new[] { "مبيعات الشهر", ArFormat.Number(overview.Kpis.MonthSales, "N2") },
                new[] { "قيمة المخزون", ArFormat.Number(overview.Kpis.StockValue, "N2") },
                new[] { "رصيد الخزنة", ArFormat.Number(overview.Treasury.Balance, "N2") },
                new[] { "إيراد النهاردة", ArFormat.Number(overview.Treasury.TodayIn, "N2") },
                new[] { "خارج النهاردة", ArFormat.Number(overview.Treasury.TodayOut, "N2") },
                new[] { "تنبيهات معلّقة", overview.OpenAlerts.ToString("N0", CultureInfo.InvariantCulture) }
            }, new[] { $"هدف الشهر: مبيعات {overview.Goal.SalesPct:0.#}٪ · إنتاج {overview.Goal.ProductionPct:0.#}٪" });

        var overdue = new ExportSection("أكبر 5 متأخرات",
            new[] { new ExportColumn("العميل", 2.4f), new ExportColumn("المستحق", 1.4f, true), new ExportColumn("أيام التأخير", 1.2f, true) },
            overview.Overdue.Select(o => (IReadOnlyList<string>)new[]
            {
                o.Customer, o.Due.ToString("N2", CultureInfo.InvariantCulture), o.DaysLate.ToString("N0", CultureInfo.InvariantCulture)
            }).ToList(),
            new[] { $"إجمالي المتأخرات {ArFormat.Number((overview.Overdue.Sum(o => o.Due)), "N2")} ج.م" });

        var materials = overview.Materials.Count == 0
            ? ExportSection.Empty("الخامات الحرجة")
            : new ExportSection("الخامات الحرجة",
                new[] { new ExportColumn("الخامة", 2.2f), new ExportColumn("المتاح", 1f, true), new ExportColumn("الاستهلاك اليومي", 1.2f, true), new ExportColumn("الأيام المتبقية", 1f, true), new ExportColumn("المورد", 1.6f) },
                overview.Materials.Select(m => (IReadOnlyList<string>)new[]
                {
                    m.Item, QtyFormat.Value(m.OnHand), QtyFormat.Value(m.DailyUse),
                    m.DaysLeft >= 999 ? "—" : m.DaysLeft.ToString("N0", CultureInfo.InvariantCulture), m.Supplier
                }).ToList(), Array.Empty<string>());

        var today = new ExportSection("خطة النهاردة",
            new[] { new ExportColumn("الأمر", 1.2f), new ExportColumn("العميل", 2f), new ExportColumn("الكمية", 0.9f, true), new ExportColumn("المرحلة", 1f) },
            plan.Orders.Select(o => (IReadOnlyList<string>)new[]
            {
                o.Document, o.Customer, o.Qty.ToString("N0", CultureInfo.InvariantCulture), o.Stage
            }).ToList(), new[] { $"{(plan.Stages.Count).ToString("N0", CultureInfo.InvariantCulture)} مرحلة مفتوحة · {(plan.Workers.Count).ToString("N0", CultureInfo.InvariantCulture)} عامل" });

        var path = ReportExporter.Pdf("ملخص الأسبوع", $"{DateTime.Today:dd/MM/yyyy} — ملخص تشغيل المصنع",
            new[] { kpis, overdue, materials, today }, header);
        MaterialsStatus = $"اتحفظ ملخص الأسبوع: {path}";
        HasMaterialsStatus = true;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // the file is saved and its path is shown on the screen
        }
        await Task.CompletedTask;
    }

    private async Task<ExportHeader> BuildHeaderAsync()
    {
        var name = "علام تكستايل";
        var address = "بلبيس - الشرقية";
        string? tax = null;
        string? phone = null;
        try
        {
            var storedName = await _settings.GetAsync(SettingKeys.CompanyName);
            var storedAddress = await _settings.GetAsync(SettingKeys.CompanyAddress);
            tax = await _settings.GetAsync(SettingKeys.CompanyTaxNo);
            phone = await _settings.GetAsync(SettingKeys.CompanyPhone);
            if (!string.IsNullOrWhiteSpace(storedName)) name = storedName!;
            if (!string.IsNullOrWhiteSpace(storedAddress)) address = storedAddress!;
        }
        catch
        {
            // the default header is used when settings cannot be read
        }

        return new ExportHeader(name, address, tax, phone);
    }

    public async Task LoadTodayPlanAsync()
    {
        var plan = await _insights.LoadTodayPlanAsync();
        TodayPlanDate = ArFormat.Isolate(plan.DateLabel);
        TodayOrders.Clear();
        foreach (var row in plan.Orders) TodayOrders.Add(row);
        TodayStages.Clear();
        foreach (var row in plan.Stages) TodayStages.Add(row);
        TodayWorkers.Clear();
        foreach (var row in plan.Workers) TodayWorkers.Add(row);

        StageBars.Clear();
        var maxRemaining = TodayStages.Count == 0 ? 0 : TodayStages.Max(s => s.QtyRemaining);
        foreach (var row in TodayStages.Take(4))
        {
            var percent = maxRemaining <= 0 ? 0d : Math.Round(row.QtyRemaining * 100d / maxRemaining, 0);
            StageBars.Add(new StageBarItem(row.Stage, row.Orders, row.QtyRemaining, percent));
        }

        HasStageBars = StageBars.Count > 0;

        // v3: الكارت الثالث — قطع على المراحل، بسباركلاين من سلسلة الإنتاج اليومية (داتا حقيقية)
        var remainingPieces = TodayStages.Sum(s => s.QtyRemaining);
        while (HeaderKpis.Count > 2) HeaderKpis.RemoveAt(HeaderKpis.Count - 1);
        HeaderKpis.Add(new KpiCardItem("قطع على المراحل", remainingPieces.ToString("N0", CultureInfo.InvariantCulture),
            "قطعة", $"{TodayStagesCount} مرحلة", "info", "\uE9D5", ProductionSeries.ToList()));

        TodayOrdersCount = TodayOrders.Count.ToString("N0", CultureInfo.InvariantCulture);
        TodayStagesCount = TodayStages.Count.ToString("N0", CultureInfo.InvariantCulture);
        TodayWorkersCount = TodayWorkers.Select(w => w.Worker).Distinct().Count().ToString("N0", CultureInfo.InvariantCulture);

        GreetingSubtitle = $"{TodayOrdersCount} أمر شغال · {TodayStagesCount} مرحلة مفتوحة · {(Decisions.Count).ToString("N0", CultureInfo.InvariantCulture)} محتاجين قرارك";

        BuildPlanCards();
        BuildQuickStart();
    }

    /// <summary>بند ٤١: كل كارت في خطة اليوم بياخد لونه وحالته من الأرقام الحقيقية.</summary>
    private void BuildPlanCards()
    {
        var late = TodayOrders.Count(o => o.Status.Contains("متأخر", StringComparison.Ordinal));
        var workers = TodayWorkers.Select(w => w.Worker).Distinct().Count();
        var remaining = TodayStages.Sum(s => s.QtyRemaining);

        PlanCards.Clear();
        PlanCards.Add(new PlanCardItem("orders", "أوامر مستحقة النهاردة", TodayOrdersCount,
            late > 0 ? $"{(late).ToString("N0", CultureInfo.InvariantCulture)} أمر متأخر محتاج تدخّل" : "مفيش تأخير النهاردة",
            late > 0 ? "danger" : "success", "\uE787"));
        PlanCards.Add(new PlanCardItem("stages", "مراحل مفتوحة", TodayStagesCount,
            remaining > 0 ? $"باقي {(remaining).ToString("N0", CultureInfo.InvariantCulture)} قطعة على المراحل" : "مفيش مراحل مفتوحة",
            TodayStages.Count > 0 ? "info" : "success", "\uE9D5"));
        PlanCards.Add(new PlanCardItem("workers", "عمال مطلوبين على مراحل مفتوحة", TodayWorkersCount,
            workers > 0 ? $"{(workers).ToString("N0", CultureInfo.InvariantCulture)} عامل على المراحل المفتوحة" : "مفيش عمال مطلوبين",
            workers > 0 ? "warning" : "success", "\uE716"));
    }

    /// <summary>بند ٤٨: أول تشغيل — ٣ خطوات بدل جداول فاضية لما مفيش أي داتا.</summary>
    private void BuildQuickStart()
    {
        var noCustomers = !int.TryParse(TotalsCustomers.Replace(",", string.Empty).Split(' ')[0], out var customers) || customers == 0;
        var noOrders = !int.TryParse(TotalsOrders.Replace(",", string.Empty).Split(' ')[0], out var orders) || orders == 0;
        ShowQuickStart = noCustomers && noOrders;

        if (!ShowQuickStart || QuickStartSteps.Count > 0) return;
        QuickStartSteps.Add(new QuickStartStep(1, "أضف أول صنف",
            "الصنف هو اللي بيتحرك في المخزون وبيتحسب في التكلفة — ابدأ بالأصناف اللي بتشغلها فعلاً.", "Items", "\uE7B8"));
        QuickStartSteps.Add(new QuickStartStep(2, "أضف أول عميل",
            "العميل بيربط الفواتير والأوامر والكشوف — من غير عميل مش هتعرف تحاسب حد.", "Parties", "\uE716"));
        QuickStartSteps.Add(new QuickStartStep(3, "اعمل أول أمر تشغيل",
            "الأمر هو اللي بيشغّل الورشة: مراحل، عمال، خامات، وتسليم للعميل.", "Production", "\uE787"));
    }

    [RelayCommand]
    private void OpenQuickStart(QuickStartStep? step)
    {
        if (step is null) return;
        ShellNavigation.Show(step.ScreenKey);
    }
}
