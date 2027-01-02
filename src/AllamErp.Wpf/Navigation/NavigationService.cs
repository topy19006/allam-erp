using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows;
using AllamErp.Application.Abstractions;
using AllamErp.Wpf.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Navigation;

/// <summary>شاشة بتعرف تعيد تحميل بياناتها — الكاش بيناديها بدل ما يعمل الشاشة من الأول (بند ٨٠).</summary>
public interface IReloadableScreen
{
    Task ReloadAsync();
}

/// <summary>
/// One navigation service for the whole shell. Screens are resolved from DI by key.
/// الشاشات بتتجمّع أوتوماتيك من ملفات التسجيل (IScreenRegistration) —
/// إضافة شاشة جديدة = ملف جديد في Navigation/Registrations، من غير أي تعديل هنا.
/// </summary>
public sealed class NavigationService
{
    private readonly IServiceProvider _services;
    private readonly Dictionary<string, IServiceScope> _scopes = new(StringComparer.Ordinal);

    /// <summary>كاش الشاشات المتكررة (بند ٨٠): الشاشة بتتعمل مرة، والرجوع ليها بيعيد تحميل البيانات بس.</summary>
    private readonly Dictionary<string, FrameworkElement> _cachedViews = new(StringComparer.Ordinal);

    /// <summary>
    /// حد أقصى لشاشات الكاش: الأقل استخدامًا بتتخلى ويتعمل dispose للـscope بتاعها،
    /// وإلا كل شاشة اتفتحت مرة بتفضل عايشة ببياناتها وDbContext بتاعها طول الجلسة
    /// والبرنامج بيتقل مع الوقت. الشاشة اللي ليها تحميل شغّال مش بتتخلى.
    /// </summary>
    private const int MaxCachedScreens = 8;
    private readonly LinkedList<string> _cacheOrder = new();

    /// <summary>آخر شاشة اتعملت لكل مفتاح — عشان نعرف التحميل الشغّال قبل dispose الـscope المستبدل.</summary>
    private readonly Dictionary<string, FrameworkElement> _lastViews = new(StringComparer.Ordinal);

    public NavigationService(IServiceProvider services) => _services = services;

    public static IReadOnlyList<IScreenRegistration> Registrations { get; } = Discover();

    public static IReadOnlyDictionary<string, Type> Screens { get; } =
        Registrations.ToDictionary(r => r.Key, r => r.ViewType, StringComparer.Ordinal);

    /// <summary>خريطة الشاشة ← القسم، للاختبارات اللي بتمنع شاشة من غير صلاحية.</summary>
    public static IReadOnlyDictionary<string, string> ScreenModuleMap => ScreenModules;

    /// <summary>الشاشات اللي محتاجة «يشوف التكلفة» — للاختبارات.</summary>
    public static IReadOnlyCollection<string> CostOnlyScreenKeys => CostOnlyScreens;

    /// <summary>
    /// كل شاشة بتتعمل جوه scope لوحدها، فكل شاشة ليها DbContext خاص بيها —
    /// ومن غير كده شاشتين بيحملوا في نفس الوقت بيتخانقوا على نفس الـcontext.
    /// الـscope بيفضل حي مع الشاشة طول ما هي في الكاش، وبيتعمل له dispose عند
    /// الإخلاء من الكاش أو استبدال الشاشة — بشرط مفيش تحميل شغّال عليها.
    /// </summary>
    /// <summary>
    /// خريطة الشاشة ← القسم. الشاشة اللي مش هنا **ممنوعة** (fail-closed): مفيش شاشة
    /// بتفتح لدور مش معرّف لها قسم، واختبار ScreenPermissionCoverageTests بيمنع رجوع الفجوة.
    /// </summary>
    private static readonly Dictionary<string, string> ScreenModules = new(StringComparer.Ordinal)
    {
        ["Dashboard"] = AllamErp.Shared.Modules.Dashboard,
        ["HomeAlerts"] = AllamErp.Shared.Modules.Dashboard,
        ["Items"] = AllamErp.Shared.Modules.Items,
        ["ItemCard"] = AllamErp.Shared.Modules.Items,
        ["Stock"] = AllamErp.Shared.Modules.Stock,
        ["StockCount"] = AllamErp.Shared.Modules.Stock,
        ["StockTransfer"] = AllamErp.Shared.Modules.Stock,
        ["StockReports"] = AllamErp.Shared.Modules.Stock,
        ["ReportStockAging"] = AllamErp.Shared.Modules.Stock,
        ["WorkshopCustody"] = AllamErp.Shared.Modules.Stock,
        ["CustomerFabricCustody"] = AllamErp.Shared.Modules.Stock,
        ["WarehouseTreeSetup"] = AllamErp.Shared.Modules.Stock,
        ["Purchases"] = AllamErp.Shared.Modules.Purchases,
        ["PurchaseOrderEditor"] = AllamErp.Shared.Modules.Purchases,
        ["GoodsReceiptEntry"] = AllamErp.Shared.Modules.Purchases,
        ["SupplierInvoice"] = AllamErp.Shared.Modules.Purchases,
        ["SupplierReturn"] = AllamErp.Shared.Modules.Purchases,
        ["PurchaseRequest"] = AllamErp.Shared.Modules.Purchases,
        ["PurchaseReports"] = AllamErp.Shared.Modules.Purchases,
        ["PurchaseMatch"] = AllamErp.Shared.Modules.Purchases,
        ["PrintingMaterials"] = AllamErp.Shared.Modules.Purchases,
        ["Production"] = AllamErp.Shared.Modules.Production,
        ["ProductionLog"] = AllamErp.Shared.Modules.ProductionLog,
        ["ProductionOrderSheet"] = AllamErp.Shared.Modules.Production,
        ["ProductionDailyEntry"] = AllamErp.Shared.Modules.Production,
        ["ProductionSchedule"] = AllamErp.Shared.Modules.Production,
        ["ProductionStages"] = AllamErp.Shared.Modules.Production,
        ["ProductionCapacity"] = AllamErp.Shared.Modules.Production,
        ["ProductionDelivery"] = AllamErp.Shared.Modules.Production,
        ["ProductionWaste"] = AllamErp.Shared.Modules.Production,
        ["ProductionVariance"] = AllamErp.Shared.Modules.Production,
        ["ProductionReopen"] = AllamErp.Shared.Modules.Production,
        ["ProductionDistribution"] = AllamErp.Shared.Modules.Production,
        ["StagePayments"] = AllamErp.Shared.Modules.Production,
        ["SublimationBoard"] = AllamErp.Shared.Modules.Printing,
        ["SublimationOrder"] = AllamErp.Shared.Modules.Printing,
        ["SublimationRolls"] = AllamErp.Shared.Modules.Printing,
        ["SublimationCalculator"] = AllamErp.Shared.Modules.Printing,
        ["Silk"] = AllamErp.Shared.Modules.Printing,
        ["SilkScreens"] = AllamErp.Shared.Modules.Printing,
        ["SeparationWorkspace"] = AllamErp.Shared.Modules.Printing,
        ["Printing"] = AllamErp.Shared.Modules.Printing,
        ["Dtf"] = AllamErp.Shared.Modules.Printing,
        ["DtfOrder"] = AllamErp.Shared.Modules.Printing,
        ["DtfSheets"] = AllamErp.Shared.Modules.Printing,
        ["DtfCalculator"] = AllamErp.Shared.Modules.Printing,
        ["Sales"] = AllamErp.Shared.Modules.Sales,
        ["Invoice"] = AllamErp.Shared.Modules.Sales,
        ["Employees"] = AllamErp.Shared.Modules.Employees,
        ["Payroll"] = AllamErp.Shared.Modules.Payroll,
        ["PayrollRun"] = AllamErp.Shared.Modules.Payroll,
        ["Parties"] = AllamErp.Shared.Modules.Parties,
        ["Accounting"] = AllamErp.Shared.Modules.Accounting,
        ["CashCount"] = AllamErp.Shared.Modules.Accounting,
        ["ManualJournals"] = AllamErp.Shared.Modules.Accounting,
        ["OpeningBalances"] = AllamErp.Shared.Modules.Accounting,
        ["PeriodClose"] = AllamErp.Shared.Modules.Accounting,
        ["AccountingReports"] = AllamErp.Shared.Modules.Accounting,
        ["AccountingStatements"] = AllamErp.Shared.Modules.Accounting,
        ["Reports"] = AllamErp.Shared.Modules.Reports,
        ["OwnerDashboard"] = AllamErp.Shared.Modules.Reports,
        ["ReportDailyOps"] = AllamErp.Shared.Modules.Reports,
        ["ReportCashForecast"] = AllamErp.Shared.Modules.Reports,
        ["ReportSupplierAging"] = AllamErp.Shared.Modules.Reports,
        ["ReportOrderActualCost"] = AllamErp.Shared.Modules.Reports,
        ["ReportOnTimeDelivery"] = AllamErp.Shared.Modules.Reports,
        ["ReportMaterialUse"] = AllamErp.Shared.Modules.Reports,
        ["ReportPlanVsActual"] = AllamErp.Shared.Modules.Reports,
        ["ReportDepartments"] = AllamErp.Shared.Modules.Reports,
        ["ReportTopItems"] = AllamErp.Shared.Modules.Reports,
        ["ReportLostSales"] = AllamErp.Shared.Modules.Reports,
        ["ReportPurchaseUse"] = AllamErp.Shared.Modules.Reports,
        ["ReportYearOverYear"] = AllamErp.Shared.Modules.Reports,
        ["ReportManagement"] = AllamErp.Shared.Modules.Reports,
        // أرباح الأقسام ومقارنة نوع التشغيل (تكلفة وأرباح).
        ["DepartmentProfits"] = AllamErp.Shared.Modules.Reports,
        ["OperationModes"] = AllamErp.Shared.Modules.Reports,
        ["MarginLadder"] = AllamErp.Shared.Modules.Reports,
        ["SewingOrders"] = AllamErp.Shared.Modules.Production,
        ["SilkOrders"] = AllamErp.Shared.Modules.Printing,
        ["DtfOrders"] = AllamErp.Shared.Modules.Printing,
        ["SubOrders"] = AllamErp.Shared.Modules.Printing,
        ["ReportDeliveries"] = AllamErp.Shared.Modules.Reports,
        ["Integrations"] = AllamErp.Shared.Modules.Reports,
        ["DataExchange"] = AllamErp.Shared.Modules.Reports,
        ["PriceChange"] = AllamErp.Shared.Modules.Items,
        ["Settings"] = AllamErp.Shared.Modules.Settings,
        ["Users"] = AllamErp.Shared.Modules.Settings,
        ["Permissions"] = AllamErp.Shared.Modules.Settings,
        // بند ٢: كل شاشة مسجّلة ليها قسم — مفيش شاشة بتفتح لأي مستخدم لمجرد إنها مش في الجدول.
        ["Accounting"] = AllamErp.Shared.Modules.Accounting,
        // مركز الحسابات: مدخل الشاشات المحاسبية (دفتر الأستاذ/شجرة الحسابات/إقرار الضريبة/أعمار الديون).
        ["AccountingHub"] = AllamErp.Shared.Modules.Accounting,
        ["Vouchers"] = AllamErp.Shared.Modules.Accounting,
        ["CashBoxes"] = AllamErp.Shared.Modules.Accounting,
        ["Cheques"] = AllamErp.Shared.Modules.Accounting,
        ["Expenses"] = AllamErp.Shared.Modules.Accounting,
        ["Assets"] = AllamErp.Shared.Modules.Accounting,
        ["BankReconciliation"] = AllamErp.Shared.Modules.Accounting,
        ["Statements"] = AllamErp.Shared.Modules.Accounting,
        ["FinancialReport"] = AllamErp.Shared.Modules.Accounting,
        ["Collections"] = AllamErp.Shared.Modules.Sales,
        ["CreditNotes"] = AllamErp.Shared.Modules.Sales,
        ["Quotes"] = AllamErp.Shared.Modules.Sales,
        ["CustomerStatement"] = AllamErp.Shared.Modules.Sales,
        ["PartyStatement"] = AllamErp.Shared.Modules.Parties,
        ["PartyAging"] = AllamErp.Shared.Modules.Parties,
        ["PartyProfile"] = AllamErp.Shared.Modules.Parties,
        ["PartyMerge"] = AllamErp.Shared.Modules.Parties,
        ["SalesAnalysis"] = AllamErp.Shared.Modules.Sales,
        ["TopCustomers"] = AllamErp.Shared.Modules.Sales,
        ["WorkerDues"] = AllamErp.Shared.Modules.Employees,
        ["Attendance"] = AllamErp.Shared.Modules.Employees,
        ["PieceRates"] = AllamErp.Shared.Modules.Employees,
        ["LabourCost"] = AllamErp.Shared.Modules.Employees,
        ["Loans"] = AllamErp.Shared.Modules.Employees,
        ["Leaves"] = AllamErp.Shared.Modules.Employees,
        ["Adjustments"] = AllamErp.Shared.Modules.Employees,
        ["EmployeeFile"] = AllamErp.Shared.Modules.Employees,
        ["Settlement"] = AllamErp.Shared.Modules.Employees,
        ["AuditLog"] = AllamErp.Shared.Modules.Settings,
        ["Approvals"] = AllamErp.Shared.Modules.Settings,
        ["AdminSettings"] = AllamErp.Shared.Modules.Settings,
        ["Tools"] = AllamErp.Shared.Modules.Settings,
        ["ReportProfitability"] = AllamErp.Shared.Modules.Reports,
        ["ReportProductivity"] = AllamErp.Shared.Modules.Reports,
        ["ReportWaste"] = AllamErp.Shared.Modules.Reports,
        ["ReportIdleStock"] = AllamErp.Shared.Modules.Reports,
        ["ReportQuality"] = AllamErp.Shared.Modules.Reports,
        ["ReportComparison"] = AllamErp.Shared.Modules.Reports,
        ["SilkJob"] = AllamErp.Shared.Modules.Printing,
        ["SilkOrder"] = AllamErp.Shared.Modules.Printing,
        ["SilkTicket"] = AllamErp.Shared.Modules.Printing,
        ["SilkReceipt"] = AllamErp.Shared.Modules.Printing,
        ["SilkCalculator"] = AllamErp.Shared.Modules.Printing,
        ["SilkTech"] = AllamErp.Shared.Modules.Printing,
        ["SilkMaterials"] = AllamErp.Shared.Modules.Printing,
        ["SilkQuality"] = AllamErp.Shared.Modules.Printing,
        ["SilkProfit"] = AllamErp.Shared.Modules.Printing,
        ["SilkChangeLog"] = AllamErp.Shared.Modules.Printing,
        ["SystemStatus"] = AllamErp.Shared.Modules.Settings,

        // ===== الشاشات اللي كانت مسجّلة من غير قسم (كانت بتفتح لأي مستخدم) =====
        // أساسي/محاسبة
        ["ChartOfAccounts"] = AllamErp.Shared.Modules.Accounting,
        ["GeneralLedger"] = AllamErp.Shared.Modules.Accounting,
        ["DebtAging"] = AllamErp.Shared.Modules.Accounting,
        ["VatReturn"] = AllamErp.Shared.Modules.Accounting,
        ["JournalEntry"] = AllamErp.Shared.Modules.Accounting,
        ["EtaInvoicing"] = AllamErp.Shared.Modules.Accounting,
        // مبيعات
        ["SalesCredit"] = AllamErp.Shared.Modules.Sales,
        ["SalesFieldCollections"] = AllamErp.Shared.Modules.Sales,
        ["SalesInstallments"] = AllamErp.Shared.Modules.Sales,
        ["SalesProfitLost"] = AllamErp.Shared.Modules.Sales,
        ["SalesQuoteFollowUp"] = AllamErp.Shared.Modules.Sales,
        ["SalesReps"] = AllamErp.Shared.Modules.Sales,
        ["SalesReturnsQuality"] = AllamErp.Shared.Modules.Sales,
        ["InvoiceEditor"] = AllamErp.Shared.Modules.Sales,
        // موظفين ورواتب
        ["EmployeeEditor"] = AllamErp.Shared.Modules.Employees,
        ["HrAdjustmentRules"] = AllamErp.Shared.Modules.Employees,
        ["HrBadgeAttendance"] = AllamErp.Shared.Modules.Employees,
        ["HrContracts"] = AllamErp.Shared.Modules.Employees,
        ["HrDailyAlerts"] = AllamErp.Shared.Modules.Employees,
        ["HrEvaluations"] = AllamErp.Shared.Modules.Employees,
        ["HrLeaves"] = AllamErp.Shared.Modules.Employees,
        ["HrTimeline"] = AllamErp.Shared.Modules.Employees,
        ["HrTurnover"] = AllamErp.Shared.Modules.Employees,
        ["HrPayslips"] = AllamErp.Shared.Modules.Payroll,
        ["HrSettlementCalc"] = AllamErp.Shared.Modules.Payroll,
        ["HrLoans"] = AllamErp.Shared.Modules.Payroll,
        // مخزون
        ["Warehouses"] = AllamErp.Shared.Modules.Stock,
        // أطراف
        ["PartyDuplicates"] = AllamErp.Shared.Modules.Parties,
        // طباعة/فصل
        ["DesignLibrary"] = AllamErp.Shared.Modules.Printing,
        ["PaperCenter"] = AllamErp.Shared.Modules.Printing,
        ["SeparationRecovery"] = AllamErp.Shared.Modules.Printing,
        // إعدادات
        ["Branches"] = AllamErp.Shared.Modules.Settings,
        ["DeviceSettings"] = AllamErp.Shared.Modules.Settings,
        ["FirstRunImport"] = AllamErp.Shared.Modules.Settings
    };

    /// <summary>
    /// بند ١٦: شاشات التكلفة والربح والرواتب مش بتتفتح لدور من غير «يشوف التكلفة».
    /// الرقم بيتشال من الشاشة، مش بيتخفي باللون.
    /// </summary>
    private static readonly HashSet<string> CostOnlyScreens = new(StringComparer.Ordinal)
    {
        "Payroll", "PayrollRun", "LabourCost", "SilkProfit", "ReportProfitability", "FinancialReport", "Settlement",
        "ReportOrderActualCost",
        "DepartmentProfits", "OperationModes",
        // مرتبات ومخالصات وربحية عملاء: مش بتتفتح لدور من غير «يشوف التكلفة».
        "HrPayslips", "HrSettlementCalc", "HrLoans", "SalesProfitLost",
        // شاشات بتعرض تكلفة/ربح/هامش فعلي: لازم صلاحية «يشوف التكلفة».
        "SalesAnalysis", "TopCustomers", "SalesReturnsQuality", "ReportTopItems", "ReportQuality", "ReportIdleStock", "ProductionVariance", "ProductionWaste",
    };

    /// <summary>القسم اللي الشاشة المفتوحة دلوقتي بتتبعه — التصدير والطباعة بيتفحصوا عليه.</summary>
    public static string? CurrentModuleKey { get; private set; }

    /// <summary>
    /// مفتاح الشاشة اللي بتتعمل دلوقتي — شاشات الأقسام بتقراه عشان تعرف هي جوه أي قسم
    /// (شاشة أوامر واحدة لكل الأقسام، والقسم بيجي من المفتاح مش من قائمة منسدلة).
    /// </summary>
    public static string? CurrentScreenKey { get; private set; }

    /// <summary>اسم القسم بالعربي — للشاشة «مش مسموح» وللرسائل.</summary>
    public static string? ModuleFor(string screenKey) =>
        ScreenModules.TryGetValue(screenKey, out var module) ? module : null;

    /// <summary>اسم عربي للقسم عشان يظهر في شاشة «مش مسموح».</summary>
    private static string ModuleTitle(string module) => module switch
    {
        AllamErp.Shared.Modules.Dashboard => "الرئيسية",
        AllamErp.Shared.Modules.Items => "المخزون",
        AllamErp.Shared.Modules.Stock => "حركات المخزون",
        AllamErp.Shared.Modules.Purchases => "المشتريات",
        AllamErp.Shared.Modules.Production => "الإنتاج",
        AllamErp.Shared.Modules.ProductionLog => "سجل الإنتاج",
        AllamErp.Shared.Modules.Printing => "السلك سكرين",
        AllamErp.Shared.Modules.Sales => "المبيعات",
        AllamErp.Shared.Modules.Employees => "الموظفون",
        AllamErp.Shared.Modules.Payroll => "الرواتب",
        AllamErp.Shared.Modules.Parties => "العملاء والموردون",
        AllamErp.Shared.Modules.Accounting => "الحسابات",
        AllamErp.Shared.Modules.Reports => "التقارير",
        AllamErp.Shared.Modules.Settings => "الإعدادات",
        _ => module
    };

    /// <summary>
    /// سبب منع المستخدم من فتح الشاشة، أو null لو مسموح. الدالة دي هي نفس الحكم اللي
    /// <see cref="Create"/> بيستخدمه، بس من غير ما تنشئ أي شاشة — فالاختبارات بتفحص
    /// الصلاحية من غير ما تحتاج موارد ثيم أو خيط واجهة.
    /// </summary>
    public static string? DenialReason(string key, AllamErp.Application.Abstractions.ICurrentUser currentUser)
    {
        // الافتراضي الآمن: الشاشة اللي مش مربوطة بقسم ممنوعة، مش مفتوحة.
        if (!ScreenModules.TryGetValue(key, out var module)) return "شاشة غير مربوطة بقسم";

        if (!currentUser.HasPermission(module, AllamErp.Shared.PermissionAction.View)) return ModuleTitle(module);

        if (CostOnlyScreens.Contains(key) && !currentUser.CanViewCost) return "التكلفة والأرباح والرواتب";

        return null;
    }

    /// <summary>
    /// هل نرفض الشاشة بسبب فشل تحديث الصلاحيات؟
    /// فشل + مفيش مستخدم داخل = مسار إقلاع، والصلاحيات بتتحمّل أول ما يدخل — مش رفض.
    /// (ده فصل بين مسارين، مش حماية من حالة مستحيلة: الشرط اللي بيحدد «مستخدم داخل» ممكن يتغيّر.)
    /// فشل + مستخدم داخل = صلاحيات قديمة محتملة، والرفض أأمن من «مسموح» وهو مش مسموح.
    /// </summary>
    internal static bool BlocksBecausePermissionsStale(bool refreshFailed, bool signedIn) =>
        refreshFailed && signedIn;

    private void RefreshPermissions()
    {
        using var refreshScope = _services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        (refreshScope.ServiceProvider.GetService(typeof(AllamErp.Application.Security.IPermissionEnforcer))
            as AllamErp.Application.Security.IPermissionEnforcer)?.Refresh();
    }

    public FrameworkElement? Create(string key)
    {
        if (!Screens.TryGetValue(key, out var type)) return null;

        // الصلاحيات بتتحدّث مع كل تنقّل: المدير اللي شال صلاحية من مستخدم شغّال بتتطبق
        // على أول شاشة يفتحها، مش بعد ما يخرج ويدخل.
        var permissionsFresh = true;
        try
        {
            RefreshPermissions();
        }
        catch (Exception)
        {
            // أغلب فشل القراءة عارض (قفل لحظي على القاعدة) — محاولة تانية واحدة بتغطيه.
            // من غير تأخير: التنقل على الـUI thread، وأي انتظار هنا بيتحسّ كأن البرنامج بيتلخبط.
            try
            {
                RefreshPermissions();
            }
            catch (Exception second)
            {
                var signedIn = (_services.GetService(typeof(ICurrentUser)) as ICurrentUser)?.UserId is not null;
                // فشل التحديث ومفيش مستخدم داخل = مسار إقلاع: الصلاحيات بتتحمّل أول ما يدخل،
                // مش «صلاحيات قديمة». الحالتين دول مش حاجة واحدة ومينفعش يتعاملوا بنفس الرد.
                if (!BlocksBecausePermissionsStale(refreshFailed: true, signedIn))
                {
                    Serilog.Log.Warning(second, "NavigationService: تحديث الصلاحيات فشل قبل الدخول — الشاشة {Key} هتتفتح", key);
                }
                else
                {
                    permissionsFresh = false;
                    Serilog.Log.Warning(second, "NavigationService: تحديث الصلاحيات فشل بعد محاولتين — الشاشة {Key} اترفضت", key);
                }

            }
        }

        if (!permissionsFresh)
        {
            LogScreenOpen(key, null, allowed: false);
            return new AllamErp.Wpf.Views.Screens.NotAllowedView(
                "تعذّر تحديث صلاحياتك دلوقتي، فمش هنفتح الشاشة بصلاحيات قديمة. الأفضل تقفل البرنامج وتفتحه تاني.");
        }

        // الصلاحية بتتفحص قبل ما الشاشة تتعمل — الشاشة الممنوعة بتفتح شاشة توضيح مش فاضية.
        var currentUser = _services.GetService(typeof(AllamErp.Application.Abstractions.ICurrentUser))
            as AllamErp.Application.Abstractions.ICurrentUser;
        if (currentUser is not null)
        {
            var denial = DenialReason(key, currentUser);
            if (denial is not null)
            {
                var moduleForLog = ScreenModules.TryGetValue(key, out var mappedModule) ? mappedModule : null;
                var isCostDenial = moduleForLog is not null && CostOnlyScreens.Contains(key) && !currentUser.CanViewCost;
                LogScreenOpen(key, isCostDenial ? "Cost" : moduleForLog, allowed: false);
                return new AllamErp.Wpf.Views.Screens.NotAllowedView(denial);
            }
        }

        CurrentScreenKey = key;
        CurrentModuleKey = ScreenModules.TryGetValue(key, out var currentModule) ? currentModule : null;
        LogScreenOpen(key, CurrentModuleKey, allowed: true);

        var monitor = _services.GetService(typeof(AllamErp.Application.Abstractions.IPerformanceMonitor))
            as AllamErp.Application.Abstractions.IPerformanceMonitor;
        var trail = _services.GetService(typeof(AllamErp.Application.Abstractions.IActivityTrail))
            as AllamErp.Application.Abstractions.IActivityTrail;

        // بند ٨٠: الشاشة المتكررة بترجع من الكاش وبيتعاد تحميل بياناتها بس.
        if (_cachedViews.TryGetValue(key, out var cached))
        {
            TouchCache(key);
            _ = ReloadCachedAsync(cached, key, monitor, trail);
            return Wrap(cached);
        }

        var watch = Stopwatch.StartNew();
        var queriesBefore = monitor?.QueryCount ?? 0;

        var scope = _services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        if (_scopes.TryGetValue(key, out var replacedScope))
        {
            // شاشة مش في الكاش واتفتحت تاني: الـscope القديم مالوش لازمة بعد الاستبدال.
            DisposeScopeWhenIdle(key, replacedScope);
        }
        _scopes[key] = scope;
        var view = scope.ServiceProvider.GetService(type) as FrameworkElement;
        if (view is null)
        {
            scope.Dispose();
            _scopes.Remove(key);
            return null;
        }

        _lastViews[key] = view;
        watch.Stop();
        monitor?.RecordScreen(key, watch.Elapsed.TotalMilliseconds, Math.Max(0, (monitor.QueryCount - queriesBefore)));
        trail?.Record($"فتح شاشة {key}");

        // الكاش للشاشات اللي بتعرف تعيد تحميل نفسها، عشان مايبقاش فيه نسخة قديمة على الشاشة.
        if (HasReload(view))
        {
            _cachedViews[key] = view;
            TouchCache(key);
            EvictCache(keepKey: key);
        }

        return Wrap(view);
    }

    /// <summary>
    /// قفل واحد على مستوى الشل حوالين أي تحميل شاشة. الـDbContext واحد للشل كله، و«عملية
    /// تانية ابدأت على نفس الـcontext» كانت بتوقع شاشات (الحضور وأمانة القماش) لما الشاشة
    /// تتحمّل وإعادة تحميل شاشة كاشة تشتغل في نفس اللحظة.
    /// </summary>
    private static readonly SemaphoreSlim LoadGate = new(1, 1);

    /// <summary>إعادة تحميل الشاشة الكاشة في الخلفية — لو فشلت بنسيب الشاشة زي ما هي.</summary>
    private static async Task ReloadCachedAsync(FrameworkElement view, string key,
        AllamErp.Application.Abstractions.IPerformanceMonitor? monitor, AllamErp.Application.Abstractions.IActivityTrail? trail)
    {
        var watch = Stopwatch.StartNew();
        var queriesBefore = monitor?.QueryCount ?? 0;
        try
        {
            var data = view.DataContext;
            // إعادة التحميل في الخلفية بتمر بنفس بوابة الشاشة: لو الشاشة لسه بتتحمّل
            // (أو المستخدم فتحها تاني بسرعة) بنستنى التحميل الشغّال بدل ما نبدأ واحد تاني
            // على نفس الـDbContext.
            await ScreenLoadGate.RunAsync(ScreenLoadGate.KeyOf(view), async () =>
            {
                if (data is IReloadableScreen reloadable)
                {
                    await reloadable.ReloadAsync();
                }
                else
                {
                    var method = data?.GetType().GetMethod("LoadAsync", BindingFlags.Public | BindingFlags.Instance);
                    if (method?.Invoke(data, null) is Task task) await task;
                }
            });
        }
        catch (Exception ex)
        {
            // الشاشة بتفضل بالبيانات القديمة بالقصد (إعادة تحميل في الخلفية مش عملية المستخدم)،
            // لكن الخطأ لازم يتسجل: قبل كده كان التعليق بيقول «بيتسجل في الشل» ومفيش أي تسجيل،
            // فإعادة تحميل فاشلة كانت بتختفي من غير أثر — لا بانر ولا سطر في السجل.
            Serilog.Log.Warning(ex,
                "Navigation.reload_cache_failed: إعادة تحميل الشاشة {Key} في الخلفية فشلت — الشاشة فضلت بالبيانات القديمة",
                key);
        }
        finally
        {
            watch.Stop();
            // اللافتة كانت «(كاش)» على إعادة تحميل كاملة: ReloadAsync بيقرا الداتا من جديد
            // (٥٩ استعلام و~٣ ثواني للرئيسية في كل رجوع). الاسم لازم يقول اللي بيحصل فعلًا،
            // وإلا التقرير بيقول «كاش» والكود بيعمل شغل كامل — نفس عيب العدّاد اللي بيبلّغ أرضية.
            monitor?.RecordScreen(key + " (إعادة تحميل)", watch.Elapsed.TotalMilliseconds,
                Math.Max(0, (monitor.QueryCount - queriesBefore)));
            trail?.Record($"إعادة تحميل {key}");
        }
    }

    private static bool HasReload(FrameworkElement view) =>
        view.DataContext is IReloadableScreen
        || view.DataContext?.GetType().GetMethod("LoadAsync", BindingFlags.Public | BindingFlags.Instance) is not null;

    private void TouchCache(string key)
    {
        _cacheOrder.Remove(key);
        _cacheOrder.AddFirst(key);
    }

    /// <summary>إخلاء أقدم شاشات الكاش فوق الحد، مع dispose للـscope بتاع كل واحدة.</summary>
    private void EvictCache(string keepKey)
    {
        while (_cachedViews.Count > MaxCachedScreens)
        {
            var oldest = _cacheOrder.LastOrDefault(k => k != keepKey);
            if (oldest is null) return;

            if (_cachedViews.TryGetValue(oldest, out var view)
                && ScreenLoadGate.IsInFlight(ScreenLoadGate.KeyOf(view)))
            {
                // تحميل شغّال عليها: بنسيبها المرة دي بدل ما نقفل الـDbContext تحتها،
                // وبنحرّكها لقدام عشان الإخلاء الجاي يجرّب اللي بعدها.
                TouchCache(oldest);
                if (_cacheOrder.All(k => k == keepKey
                        || (_cachedViews.TryGetValue(k, out var v)
                            && ScreenLoadGate.IsInFlight(ScreenLoadGate.KeyOf(v)))))
                    return;
                continue;
            }

            _cacheOrder.Remove(oldest);
            _cachedViews.Remove(oldest);
            _lastViews.Remove(oldest);
            if (_scopes.Remove(oldest, out var scope)) scope.Dispose();
        }
    }

    /// <summary>dispose للـscope المستبدل، ولو فيه تحميل شغّال على الشاشة بيستنى لما يخلص.</summary>
    private void DisposeScopeWhenIdle(string key, IServiceScope scope)
    {
        if (_lastViews.TryGetValue(key, out var view)
            && ScreenLoadGate.IsInFlight(ScreenLoadGate.KeyOf(view)))
        {
            _ = Task.Run(async () =>
            {
                while (ScreenLoadGate.IsInFlight(ScreenLoadGate.KeyOf(view)))
                    await Task.Delay(250);
                scope.Dispose();
            });
            return;
        }

        scope.Dispose();
    }

    /// <summary>
    /// جرد الشل: بيتقفل افتراضيًا (متغير بيئة) عشان لوج المستخدم يفضل نضيف.
    /// شغّله في ران التشخيص بس: ALLAM_SHELL_DIAG=1.
    /// </summary>
    private static bool ShellDiag =>
        Environment.GetEnvironmentVariable("ALLAM_SHELL_DIAG") == "1";

    /// <summary>مسار ملف الشاشة من اسم النوع — الاصطلاح ثابت: Views/Screens/XView.xaml.</summary>
    private static string ScreenFile(FrameworkElement view)
    {
        var full = view.GetType().FullName ?? view.GetType().Name;
        const string prefix = "AllamErp.Wpf.";
        if (full.StartsWith(prefix, StringComparison.Ordinal)) full = full.Substring(prefix.Length);
        return "src/AllamErp.Wpf/" + full.Replace('.', '/') + ".xaml";
    }

    /// <summary>مسار اللف اللي الشاشة بتاخده — بيتقاس من تشغيل حقيقي مش من قراءة XAML.</summary>
    private static string WrapPathFor(FrameworkElement view) =>
        view is System.Windows.Controls.ScrollViewer ? "own"
        : HasStarConstrainedGrid(view) ? "star"
        : "scroll";

    private static FrameworkElement Wrap(FrameworkElement view)
    {
        var path = WrapPathFor(view);
        if (ShellDiag)
            Console.WriteLine($"SHELL|wrap|screen={view.GetType().Name}|file={ScreenFile(view)}|path={path}");

        // كل شاشة بتسكرول نفسها: الشل مبقاش فيه ScrollViewer، فمفيش سكرول متداخل مع الجداول.
        if (path == "own" && view is System.Windows.Controls.ScrollViewer ownScroll)
        {
            // شاشة بتيجي ومعاها ScrollViewer بتاعها (زي InvoiceEditor): كانت بتخرج من هنا
            // من غير MinHeight، فصفوف `*` جواها بتتقاس على المحتوى والشاشة بتسيب فراغ تحت.
            if (ownScroll.Content is FrameworkElement inner)
            {
                inner.SetBinding(FrameworkElement.MinHeightProperty, new System.Windows.Data.Binding
                {
                    Path = new PropertyPath(nameof(System.Windows.Controls.ScrollViewer.ViewportHeight)),
                    Source = ownScroll,
                    Mode = System.Windows.Data.BindingMode.OneWay
                });
            }

            return view;
        }

        // شاشة جدولها في صف نجمي (ارتفاعها محدود بتصميمها) بتتعرض من غير ScrollViewer خارجي،
        // فتاخد ارتفاع الشل والجدول يرسم الصفوف الظاهرة بس (virtualization) بدل كل الصفوف.
        if (path == "star") return view;

        // أي جدول في محتوى بيسكرول ومن غير حد ارتفاع بياخد MaxHeight، فيبقى ليه سكرول داخلي
        // وvirtualization بدل ما يرسم كل صفوفه مرة واحدة.
        CapUnboundedGrids(view);

        var scroll = new System.Windows.Controls.ScrollViewer
        {
            Content = view,
            VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled,
            Padding = new Thickness(0)
        };

        // السكرول بيدي المحتوى ارتفاع **غير محدود**، فصفوف `*` جوه الشاشة بتتقاس على محتواها
        // بدل ارتفاع الشباك وبتتقص تحت الحافة (الحاسبة في شاشة السلك كانت بتختفي).
        // ربط MinHeight بارتفاع الـviewport بيرجّع للشاشة ارتفاع محدود، ولو محتواها أطول
        // من الشباك بتفضل بتسكرول عادي.
        view.SetBinding(FrameworkElement.MinHeightProperty, new System.Windows.Data.Binding
        {
            Path = new PropertyPath(nameof(System.Windows.Controls.ScrollViewer.ViewportHeight)),
            Source = scroll,
            Mode = System.Windows.Data.BindingMode.OneWay
        });

        // المحتوى أطول من الشاشة؟ ده الرقم اللي بيحدد الشاشات اللي فعلًا محتاجة سكرول.
        if (ShellDiag)
        {
            scroll.Loaded += (_, _) => Console.WriteLine(
                $"SHELL|overflow|screen={view.GetType().Name}|file={ScreenFile(view)}"
                + $"|extent={scroll.ExtentHeight:0}|viewport={scroll.ViewportHeight:0}"
                + $"|overflow={(scroll.ExtentHeight > scroll.ViewportHeight + 1 ? "yes" : "no")}");
        }

        return scroll;
    }

    /// <summary>أقصى ارتفاع لجدول محطوط في محتوى بيسكرول: ~١٤ صف ظاهر والباقي سكرول داخلي.</summary>
    private const double UnboundedGridMaxHeight = 640;

    private static void CapUnboundedGrids(DependencyObject root)
    {
        foreach (var grid in Descendants<System.Windows.Controls.DataGrid>(root))
        {
            if (double.IsNaN(grid.Height) && double.IsPositiveInfinity(grid.MaxHeight)
                && !IsStarConstrained(grid, root))
            {
                grid.MaxHeight = UnboundedGridMaxHeight;
            }
        }
    }

    private static bool HasStarConstrainedGrid(FrameworkElement view) =>
        Descendants<System.Windows.Controls.DataGrid>(view).Any(grid => IsStarConstrained(grid, view));

    /// <summary>
    /// الجدول مقيد بارتفاع محدود لو كل أب ليه لحد جذر الشاشة بيمرر ارتفاع محدود:
    /// صف نجمي في Grid، أو DockPanel/Border. أي StackPanel أو ScrollViewer أو صف Auto
    /// في الطريق يعني الجدول بياخد ارتفاع محتواه كله.
    /// </summary>
    private static bool IsStarConstrained(FrameworkElement element, DependencyObject root)
    {
        DependencyObject current = element;
        while (!ReferenceEquals(current, root))
        {
            var parent = System.Windows.LogicalTreeHelper.GetParent(current);
            if (parent is null) return false;

            switch (parent)
            {
                case System.Windows.Controls.StackPanel:
                case System.Windows.Controls.ScrollViewer:
                case System.Windows.Controls.WrapPanel:
                case System.Windows.Controls.Canvas:
                    return false;
                case System.Windows.Controls.Grid grid:
                    if (current is FrameworkElement child && grid.RowDefinitions.Count > 0)
                    {
                        var row = System.Windows.Controls.Grid.GetRow(child);
                        if (row >= 0 && row < grid.RowDefinitions.Count
                            && grid.RowDefinitions[row].Height.IsAuto)
                            return false;
                    }
                    break;
            }

            current = parent;
        }

        return root is System.Windows.Controls.Grid
            or System.Windows.Controls.DockPanel
            or System.Windows.Controls.Border;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject node) continue;
            if (node is T match) yield return match;
            foreach (var nested in Descendants<T>(node)) yield return nested;
        }
    }


    /// <summary>بند ١٣: فتح الشاشة بيتسجل في سجل النشاط — حتى المحاولة الممنوعة.</summary>
    private void LogScreenOpen(string key, string? module, bool allowed)
    {
        try
        {
            // الـscope بيعيش لحد ما الكتابة تخلص — قبل كده كان بيتم التخلص منه فورًا
            // والعملية لسه شغّالة على DbContext مقفول.
            var scope = _services.GetRequiredService<IServiceScopeFactory>().CreateScope();
            var audit = scope.ServiceProvider
                .GetService(typeof(AllamErp.Application.Security.SecurityAuditService))
                as AllamErp.Application.Security.SecurityAuditService;
            if (audit is null)
            {
                scope.Dispose();
                return;
            }

            var title = allowed ? $"فتح {key}" : $"محاولة فتح {key} من غير صلاحية";
            _ = audit.LogScreenAsync(key, title + (module is null ? string.Empty : $" ({module})"))
                .ContinueWith(task =>
                {
                    // _ = task.Exception كان بيمرّر الاستثناء ويرميه: الكتابة تفشل والشاشة تفتح
                    // ومحدش يعرف إن سطر المراجعة مش موجود.
                    if (task.Exception is { } failure)
                    {
                        Serilog.Log.Warning(failure,
                            "Navigation.screen_open_audit_failed: تسجيل فتح الشاشة {Key} فشل", key);
                    }

                    scope.Dispose();
                }, TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            // السجل مش حرج: فشل التسجيل مايمنعش فتح الشاشة — بس لازم يبان في السجل العام.
            Serilog.Log.Warning(ex,
                "Navigation.screen_open_audit_failed: تسجيل فتح الشاشة {Key} فشل قبل ما يبدأ", key);
        }
    }

    private static IReadOnlyList<IScreenRegistration> Discover()
    {
        return typeof(NavigationService).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsInterface: false }
                           && typeof(IScreenRegistration).IsAssignableFrom(type)
                           && type.GetConstructor(Type.EmptyTypes) is not null)
            .Select(type => (IScreenRegistration)Activator.CreateInstance(type)!)
            .OrderBy(registration => registration.Key, StringComparer.Ordinal)
            .ToList();
    }
}
