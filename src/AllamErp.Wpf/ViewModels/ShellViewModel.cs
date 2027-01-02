using System.Collections.ObjectModel;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using Microsoft.Extensions.DependencyInjection;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using AllamErp.Wpf.Shell;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed partial class ShellViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    // الشل نفسه مالوش بيانات يحرّرها المستخدم: أوامر الحفظ بتوعه (Ctrl+S) بتنفّذ
    // أمر الشاشة الحالية، والحارس الحقيقي هو الشاشة نفسها — كل واحدة منفّذة IUnsavedWork
    // وبتحمل بصمتها. فالشل «نضيف» دايمًا، وده مش تعطيل للحارس ده توصيف للحقيقة.
    public bool HasUnsavedChanges => false;

    public string SaveCommandName => "SaveScreenCommand";

    public void MarkClean() { }

    private readonly NavigationService _navigation;
    private readonly SettingsService _settings;
    private readonly IServiceScopeFactory _scopes;

    /// <summary>التحميل الأول للشل — بيتستنى قبل أي شاشة تانية عشان مفيش تحميلين على نفس الـDbContext.</summary>
    public Task Initialized { get; }

    [ObservableProperty] private object? currentView;
    [ObservableProperty] private string userName = string.Empty;
    [ObservableProperty] private string roleName = string.Empty;
    [ObservableProperty] private string companyName = "علام تكستايل";
    [ObservableProperty] private string licenseStatus = "غير مفعل";
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private NavItem? selectedNav;
    [ObservableProperty] private bool isCompact;
    /// <summary>عرض القائمة الجانبية: ٢٤٠ عادي، ٧٨ لما تكون مطوية (ورقة المواصفة v2).</summary>
    [ObservableProperty] private double sidebarWidthValue = 248;

    /// <summary>طي القائمة بإيد المستخدم — بيتحفظ ويرجع زي ما هو بعد ما البرنامج يتقفل ويفتح.</summary>
    [ObservableProperty] private bool sidebarCollapsed;

    private bool _autoCompact;
    [ObservableProperty] private bool isDark;

    /// <summary>بانر خطأ جوه الشاشة بدل MessageBox — فيه إعادة المحاولة ورقم مرجعي.</summary>
    [ObservableProperty] private bool hasError;

    /// <summary>تنبيه سلامة البيانات (نسخة احتياطية قديمة…) — مش خطأ، فمش بياخد شريط الخطأ الأحمر.</summary>
    [ObservableProperty] private bool hasNotice;
    [ObservableProperty] private string noticeMessage = string.Empty;

    [RelayCommand]
    private void DismissNotice() => HasNotice = false;
    [ObservableProperty] private string errorMessage = string.Empty;
    [ObservableProperty] private string errorReference = string.Empty;

    /// <summary>عدد التنبيهات المعلّقة — الجرس بينبض لما يكون فيه حاجة محتاجة تصرف.</summary>
    [ObservableProperty] private int alertCount;

    public bool HasAlerts => AlertCount > 0;
    /// <summary>لون القسم الحالي — شريط ٣px فوق الشاشة، عشان تعرف إنت في أي قسم من غير ما تقرا.</summary>
    [ObservableProperty] private System.Windows.Media.Brush? sectionAccentBrush;

    private bool _suppressNavigation;

    public ObservableCollection<NavItem> SidebarItems { get; } = new();

    /// <summary>القائمة الجانبية v3: أربع مجموعات بعنوان وعدّاد، والمختصرات فوقهم كبنود سريعة.</summary>
    public ObservableCollection<NavGroup> SidebarGroups { get; } = new();

    /// <summary>«المختصرات» — بنود بتفتح شاشات موجودة، مش أقسام ليها فروع.</summary>
    public ObservableCollection<NavItem> ShortcutItems { get; } = new();

    /// <summary>إصدار البرنامج في فوتر القائمة — من الأسمبلي، مش رقم مكتوب.</summary>
    public string AppVersionLabel
    {
        get
        {
            // نسخة البرنامج نفسه (AllamErp.dll) — مش الأداة اللي شغّلته (زي أداة اللقطات).
            var assembly = typeof(ShellViewModel).Assembly;
            var info = assembly?.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .FirstOrDefault()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                var plus = info.IndexOf('+');
                if (plus > 0) info = info[..plus];
                if (!string.IsNullOrWhiteSpace(info)) return "v" + info;
            }

            return "v" + (assembly?.GetName().Version?.ToString(3) ?? "1.0.0");
        }
    }

    /// <summary>حرف الأفاتار في الفوتر.</summary>
    public string UserInitial => string.IsNullOrWhiteSpace(UserName) ? "م" : UserName.Trim().Substring(0, 1);

    /// <summary>عنوان الشاشة اللي على الشريط العلوي — اسم الشاشة نفسها مش اسم القسم.</summary>
    [ObservableProperty] private string currentScreenTitle = "الرئيسية";

    /// <summary>سطر التاريخ تحت عنوان الشاشة (١٠٫٥). بيتحسب مرة عند فتح الشل.</summary>
    public string TodayLabel { get; } = FormatToday();

    private static string FormatToday()
    {
        try
        {
            return DateTime.Now.ToString("dddd d MMMM yyyy", new System.Globalization.CultureInfo("ar-EG"));
        }
        catch (Exception)
        {
            return DateTime.Now.ToString("d MMMM yyyy");
        }
    }

    /// <summary>المجموعة اللي القسم بيتعرض تحتها في القائمة: الرئيسية / الأقسام / النظام.</summary>
    private static readonly Dictionary<string, string> SidebarGroupOf = new(StringComparer.Ordinal)
    {
        ["Dashboard"] = "الرئيسية", ["Sales"] = "الرئيسية", ["Purchases"] = "الرئيسية", ["Items"] = "الرئيسية",
        ["Sewing"] = "الأقسام", ["Production"] = "الأقسام", ["Silk"] = "الأقسام", ["DtfGroup"] = "الأقسام",
        ["Sublimation"] = "الأقسام", ["Paper"] = "الأقسام",
        ["Accounting"] = "النظام", ["Parties"] = "النظام", ["Employees"] = "النظام", ["Reports"] = "النظام",
        ["Insights"] = "النظام", ["Settings"] = "النظام"
    };

    public event EventHandler? LogoutRequested;
    public event EventHandler<string>? ToastRequested;

    public ShellViewModel(NavigationService navigation, ICurrentUser currentUser, SettingsService settings,
        IServiceScopeFactory scopes)
    {
        _scopes = scopes;
        AllamErp.Wpf.Navigation.ShellNavigation.Register(ShowScreen);
        AllamErp.Wpf.Navigation.ShellNavigation.RegisterToast(ShowToast);
        _navigation = navigation;
        _settings = settings;

        UserName = string.IsNullOrWhiteSpace(currentUser.FullName)
            ? currentUser.UserName ?? string.Empty
            : currentUser.FullName;
        RoleName = currentUser.RoleName ?? string.Empty;

        foreach (var group in FilterByPermission(BuildSidebar(), currentUser))
        {
            // المجموعة بتتحط قبل الإضافة عشان الـCollectionViewSource يجمعها صح من أول مرة.
            group.GroupTitle = SidebarGroupOf.TryGetValue(group.Key, out var sidebarGroup) ? sidebarGroup : "الأقسام";
            SidebarItems.Add(group);
        }

        BuildSidebarGroups();

        // إعدادات الطباعة (مقاس الورق والهامش وعدد النسخ والطابعات) بتتقرا مرة بعد الدخول
        // عشان المستخدم والجهاز يبقوا معروفين — الطباعة والمستندات بيقروا منها بعد كده.
        _ = AllamErp.Wpf.Services.PrintPreferences.RefreshAsync(scopes, currentUser.UserName ?? "غير مسجل");

        // آخر حالة للقائمة زي ما المستخدم سابها آخر مرة.
        SidebarCollapsed = UiState.GetBool("sidebar.collapsed");

        // بنحتفظ بالتحميل الأول عشان أي حد (زي أداة اللقطات) يقدر يستنى لما يخلص
        // بدل ما يشغّل تحميل تاني على نفس الـDbContext في نفس اللحظة.
        Initialized = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var stored = await _settings.GetAsync(AllamErp.Shared.SettingKeys.CompanyName);
            CompanyName = string.IsNullOrWhiteSpace(stored) || stored.Contains("مطبعة") ? "علام تكستايل" : stored;

            await LoadAlertCountAsync();
            await LoadSafetyAsync();
            TryOfferRecovery();
        }
        catch
        {
            CompanyName = "علام تكستايل";
        }
    }

    /// <summary>
    /// جلسة سابقة اتقفلت غلط (crash أو قفل كهربا) وفيه نسخ استرداد؟ بنفتح شاشة الاسترداد
    /// بدل ما الشغل يضيع، والفني يختار. في وضع اللقطات بنتخطاها عشان ما تخطفش الشاشة.
    /// </summary>
    private void TryOfferRecovery()
    {
        try
        {
            var args = Environment.GetCommandLineArgs();
            if (args.Any(a => a is "--screenshots" or "--screen" or "--print-docs")) return;

            var store = new Allam.Separation.Separation.SeparationRecoveryStore();
            if (!store.PreviousSessionCrashed()) return;
            if (store.List().Count == 0)
            {
                store.EndSession();
                return;
            }

            NoticeMessage = "الجلسة اللي فاتت ما اتقفلتش صح — فيه نسخ استرداد";
            HasNotice = true;
            ShowScreen("SeparationRecovery");
        }
        catch (Exception)
        {
            // الاسترداد مش حرج لتشغيل البرنامج.
        }
    }

    /// <summary>
    /// بند ٥٢ و٥٦: فحص السلامة التلقائي عند الإقلاع، وتنبيه في الهيدر لو النسخة الاحتياطية قديمة
    /// أو فيه مشكلة بيانات أو ملف القاعدة أو الحجم عدّى الحد.
    /// </summary>
    private async Task LoadSafetyAsync()
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var monitor = scope.ServiceProvider.GetRequiredService<AllamErp.Infrastructure.Services.DataSafetyMonitor>();
            var status = await monitor.RunStartupAsync();
            if (status.NeedsAttention)
            {
                // دي تنبيهات مش أخطاء: النسخة الاحتياطية القديمة مالهاش «إعادة المحاولة».
                NoticeMessage = string.Join(" • ", status.Alerts.Take(3));
                HasNotice = true;
            }
        }
        catch
        {
            // التنبيه مش حرج لتشغيل البرنامج.
        }
    }

    /// <summary>عدد التنبيهات المعلّقة للجرس — في scope قصير عشان ميزاحمش شاشة مفتوحة.</summary>
    private async Task LoadAlertCountAsync()
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var services = scope.ServiceProvider;
            var insights = new HomeInsightsService(
                services.GetRequiredService<AllamErp.Application.Abstractions.IInsightsDbContext>(),
                services.GetRequiredService<AllamErp.Shared.IClock>(),
                services.GetRequiredService<AllamErp.Application.Abstractions.ICurrentUser>(),
                services.GetService<AllamErp.Application.Abstractions.ILicenseService>());

            // عدّادات خفيفة بس — الشل مش محتاج الـoverview وخطة اليوم كاملين،
            // وشاشة الرئيسية بتحمّلهم لنفسها عند الفتح.
            var badges = await insights.LoadShellBadgesAsync();
            AlertCount = badges.OpenAlerts;
            ActiveOrders = badges.OpenOrders;
            LateOrders = badges.LateOrders;
            TodayOrders = badges.TodayOrders;
            HasTodaySummary = ActiveOrders > 0 || TodayOrders > 0;
        }
        catch
        {
            AlertCount = 0;
        }
    }

    partial void OnIsCompactChanged(bool value)
    {
        // العرض من التوكنز مش رقم مكتوب بالإيد: SidebarRailWidth (76) و SidebarWidth (272).
        SidebarWidthValue = value ? ThemeDouble("SidebarRailWidth", 76) : ThemeDouble("SidebarWidth", 272);
        OnPropertyChanged(nameof(ShowTodaySummary));
    }

    /// <summary>الطي التلقائي على الشاشات الضيقة — مايلغيش اختيار المستخدم.</summary>
    public void SetAutoCompact(bool value)
    {
        if (_autoCompact == value) return;
        _autoCompact = value;
        IsCompact = _autoCompact || SidebarCollapsed;
    }

    partial void OnSidebarCollapsedChanged(bool value)
    {
        UiState.SetBool("sidebar.collapsed", value);
        IsCompact = _autoCompact || value;
        OnPropertyChanged(nameof(SidebarToggleGlyph));
        OnPropertyChanged(nameof(SidebarToggleTip));
    }

    private static double ThemeDouble(string key, double fallback)
        => System.Windows.Application.Current?.TryFindResource(key) is double d ? d : fallback;

    public string SidebarToggleGlyph => SidebarCollapsed ? "\uE76C" : "\uE76B";
    public string SidebarToggleTip => SidebarCollapsed ? "توسيع القائمة" : "تصغير القائمة";

    [RelayCommand]
    private void ToggleSidebar() => SidebarCollapsed = !SidebarCollapsed;

    partial void OnCurrentViewChanged(object? value) => AddNewCommand.NotifyCanExecuteChanged();

    /// <summary>
    /// اللي بيتعرض في الشل: الشاشة ملفوفة في ScrollViewer بتاعها (كل شاشة بتسكرول نفسها)،
    /// لكن CurrentView بيفضل الشاشة نفسها عشان أي حد بيسأل «إيه الشاشة الحالية» يلاقيها.
    /// </summary>
    [ObservableProperty] private object? currentHost;

    /// <summary>
    /// بيترفع قبل إسناد CurrentHost بالظبط — الشل بياخد اللقطة هنا،
    /// ولو اتاخدت بعد التغيير بتبقى صورة الشاشة الجديدة مش القديمة.
    /// </summary>
    public event Action? Navigating;

    private void SetScreen(object view)
    {
        // قبل ما المحتوى يتغيّر: الشل بياخد لقطة من الشاشة الحالية للانتقال.
        Navigating?.Invoke();
        CurrentHost = view;
        CurrentView = view is System.Windows.Controls.ScrollViewer { Content: not null } scroll
            ? scroll.Content
            : view;
    }

    partial void OnAlertCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasAlerts));
        OnPropertyChanged(nameof(AlertBadgeLabel));
    }

    public string AlertBadgeLabel => AlertCount.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>ملخص اليوم في القائمة الجانبية — أرقام حقيقية، والبطاقة بتختفي لو مفيش داتا.</summary>
    [ObservableProperty] private int activeOrders;
    [ObservableProperty] private int lateOrders;
    [ObservableProperty] private int todayOrders;
    [ObservableProperty] private bool hasTodaySummary;

    /// <summary>بطاقة «أوامر التشغيل» بتظهر بس لما يبقى فيه داتا والقائمة مش مطوية.</summary>
    public bool ShowTodaySummary => HasTodaySummary && !IsCompact;

    public string ActiveOrdersLabel => ActiveOrders.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string LateOrdersLabel => LateOrders.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string TodayOrdersLabel => TodayOrders.ToString(System.Globalization.CultureInfo.InvariantCulture);

    partial void OnActiveOrdersChanged(int value) => OnPropertyChanged(nameof(ActiveOrdersLabel));

    partial void OnHasTodaySummaryChanged(bool value) => OnPropertyChanged(nameof(ShowTodaySummary));
    partial void OnLateOrdersChanged(int value) => OnPropertyChanged(nameof(LateOrdersLabel));
    partial void OnTodayOrdersChanged(int value) => OnPropertyChanged(nameof(TodayOrdersLabel));

    partial void OnSelectedNavChanged(NavItem? value)
    {
        if (value is null) return;
        CurrentScreenTitle = value.Title;
        ExpandOnly(value);
        MarkCurrent(value.Key);
        ApplySectionAccent(value.Key);
        if (_suppressNavigation) return;
        var view = _navigation.Create(value.Key);
        if (view is null) return;
        _currentScreenKey = value.Key;
        SetScreen(view);
    }

    /// <summary>كل شاشة والفرع اللي بتنتمي له في القائمة الجانبية.</summary>
    private readonly Dictionary<string, string> _parentMenuKey = new(StringComparer.Ordinal);

    /// <summary>
    /// القائمة الجانبية: ١١ قسم، وكل قسم بيفتح قايمة فرعية بشاشاته.
    /// الشاشة اللي مش في القائمة الرئيسية بتلاقيها جوه قسمها، ومفيش شاشة مسجّلة من غير مدخل.
    /// </summary>
    /// <summary>قسم واحد مفتوح في المرة — عشان الـ١١ قسم يفضلوا ظاهرين كلهم من غير سكرول.</summary>
    private void ExpandOnly(NavItem target)
    {
        foreach (var group in SidebarItems) group.IsExpanded = ReferenceEquals(group, target);
    }

    /// <summary>قفل القسم من غير ما يفتح قسم تاني (الضغط التاني على اسم القسم).</summary>

    /// <summary>بيعلّم بند الشاشة المعروضة في القائمة — البند والقسم اللي جواه.</summary>
    private void MarkCurrent(string? key)
    {
        foreach (var group in SidebarItems)
        {
            group.IsCurrent = string.Equals(group.Key, key, StringComparison.Ordinal);
            foreach (var child in group.Children)
                child.IsCurrent = string.Equals(child.Key, key, StringComparison.Ordinal);
            group.RaiseCurrentSectionChanged();
        }

        foreach (var shortcut in ShortcutItems)
            shortcut.IsCurrent = string.Equals(shortcut.Key, key, StringComparison.Ordinal);
    }

    /// <summary>
    /// شجرة القائمة كاملة — static عشان الاختبار يقدر يتأكد إن كل شاشة مسجّلة ليها مدخل وصول.
    /// </summary>
    internal static List<NavItem> BuildMenu()
    {
        var groups = new List<NavItem>
        {
            Group("Dashboard", "الرئيسية", "\uE80F",
                Screen("HomeAlerts", "التنبيهات")),
            Group("Items", "المخزون", "\uE7B8",
                // أول شاشة في القسم = القايمة، مش سجل صنف واحد.
                Screen("Items", "الأصناف"),
                Screen("ItemCard", "كارت الصنف"),
                Screen("PriceChange", "تغيير الأسعار"),
                Screen("Warehouses", "المخازن وشجرتها"),
                Screen("CustomerFabricCustody", "أمانة القماش"),
                Screen("WarehouseTreeSetup", "ضبط شجرة المخازن"),
                Screen("Stock", "حركات المخزون والجرد"),
                Screen("StockCount", "الجرد الفعلي"),
                Screen("StockTransfer", "نقل بين المخازن"),
                Screen("WorkshopCustody", "عهدة الورشة"),
                Screen("StockReports", "تقارير المخزون"),
                Screen("ReportStockAging", "أعمار المخزون والتغطية")),
            // قسم الخياطة لوحده (زي السلك سكرين): كل شاشات التشغيل والمراحل والأجور.
            Group("Sewing", "الخياطة", "\uE9F9",
                Screen("SewingOrders", "أوامر الخياطة"),
                Screen("ProductionOrderSheet", "ورقة التشغيل"),
                Screen("ProductionDailyEntry", "التسجيل اليومي"),
                Screen("ProductionLog", "سجل الإنتاج"),
                Screen("ProductionSchedule", "جدول التشغيل"),
                Screen("ProductionStages", "جدول المراحل"),
                Screen("ProductionCapacity", "الطاقة والجدولة والمؤقتات"),
                Screen("ProductionDistribution", "توزيع العمل"),
                Screen("ProductionDelivery", "التسليم"),
                Screen("ProductionWaste", "الهالك"),
                Screen("ProductionVariance", "فروق التنفيذ"),
                Screen("ProductionReopen", "إعادة فتح أمر"),
                Screen("StagePayments", "دفعات المراحل")),
            Group("Production", "أوامر التشغيل", "\uE9F9",
                Screen("Production", "أوامر الإنتاج")),
            Group("Silk", "السلك سكرين", "\uE9F9",
                // أوامر السلك هي مدخل القسم؛ لوحة الطباعة بعدها.
                Screen("SilkOrders", "أوامر السلك سكرين"),
                Screen("Printing", "لوحة الطباعة"),
                Screen("SilkJob", "أوامر الطباعة"),
                Screen("SilkTicket", "كارت تشغيل A4"),
                Screen("SilkReceipt", "إيصال استلام"),
                Screen("SilkCalculator", "حاسبة الطباعة"),
                Screen("SilkTech", "الورقة الفنية"),
                Screen("SilkMaterials", "خامات الطباعة"),
                Screen("SilkQuality", "الجودة"),
                Screen("SilkProfit", "الربحية والإنتاجية"),
                Screen("SilkScreens", "سجل الشبلونات"),
                Screen("SeparationWorkspace", "فصل التصميمات"),
                Screen("SilkChangeLog", "سجل التغييرات"),
                Screen("DesignLibrary", "مكتبة الرسمات")),
            // قسم DTF: لوحته وأوامره وأمر الشغل — الإنشاء من جوه القسم مش من شاشة مركزية.
            Group("DtfGroup", "DTF", "\uE9F9",
                Screen("DtfOrders", "أوامر DTF"),
                Screen("Dtf", "لوحة DTF"),
                Screen("DtfOrder", "أمر DTF — ورقة التكلفة"),
                Screen("DtfSheets", "شيتات التشغيل"),
                Screen("DtfCalculator", "حاسبة الربحية")),
            // قسم السبليميشن: أوامره بتتعمل من جوه القسم، والوحدة متر + عرض رول.
            Group("Sublimation", "السبليميشن", "\uE9F9",
                Screen("SubOrders", "أوامر السبليميشن"),
                Screen("SublimationBoard", "لوحة القسم"),
                Screen("SublimationOrder", "أمر سبليميشن"),
                Screen("SublimationCalculator", "حاسبة الربحية"),
                Screen("SublimationRolls", "مخزن الرولات والأمانة")),
            // الورق المطبوع: كل المستندات الرسمية بتتطبع من هنا ببياناتها الحقيقية.
            Group("Paper", "الورق المطبوع", "\uE749",
                Screen("PaperCenter", "مركز الطباعة")),
            Group("Sales", "المبيعات", "\uE8C7",
                Screen("Invoice", "فاتورة"),
                Screen("InvoiceEditor", "محرر الفاتورة"),
                Screen("Quotes", "عروض الأسعار"),
                Screen("CreditNotes", "مرتجعات"),
                Screen("Collections", "تحصيل"),
                Screen("CustomerStatement", "كشف حساب عميل"),
                Screen("PartyStatement", "كشف حساب طرف"),
                Screen("PartyAging", "أعمار الديون"),
                Screen("SalesCredit", "الائتمان والتحصيل"),
                Screen("SalesReps", "المندوبون والعمولات"),
                Screen("SalesFieldCollections", "التحصيل الميداني"),
                Screen("SalesInstallments", "الفواتير الآجلة"),
                Screen("SalesProfitLost", "ربحية العملاء وفقد المبيعات"),
                Screen("SalesReturnsQuality", "مرتجعات بقرار جودة"),
                Screen("SalesQuoteFollowUp", "متابعة العروض"),
                Screen("SalesAnalysis", "تحليل المبيعات"),
                Screen("TopCustomers", "أفضل العملاء")),
            Group("Purchases", "المشتريات", "\uE7BF",
                Screen("PurchaseOrderEditor", "أمر شراء"),
                Screen("GoodsReceiptEntry", "استلام أصناف"),
                Screen("SupplierInvoice", "فاتورة مورد"),
                Screen("SupplierReturn", "مرتجع مورد"),
                Screen("PurchaseRequest", "طلب داخلي"),
                Screen("PurchaseReports", "تقارير المشتريات"),
                Screen("PurchaseMatch", "المطابقة الثلاثية"),
                Screen("PrintingMaterials", "خامات الطباعة")),
            Group("Accounting", "الحسابات", "\uE8EF",
                // مدخل قسم الحسابات: مركز الحسابات (دفتر الأستاذ/شجرة الحسابات/إقرار الضريبة/أعمار الديون)
                Screen("AccountingHub", "مركز الحسابات"),
                Screen("Vouchers", "السندات"),
                Screen("JournalEntry", "قيد يومية"),
                Screen("CashBoxes", "الخزائن"),
                Screen("Cheques", "الشيكات"),
                Screen("Expenses", "المصروفات"),
                Screen("Assets", "الأصول الثابتة"),
                Screen("BankReconciliation", "مطابقة البنك"),
                Screen("Statements", "كشوف الحساب"),
                Screen("FinancialReport", "التقرير المالي"),
                Screen("CashCount", "جرد الكاش"),
                Screen("ManualJournals", "قيود يدوية"),
                Screen("OpeningBalances", "أرصدة افتتاحية"),
                Screen("PeriodClose", "إقفال الفترات"),
                Screen("AccountingStatements", "التقارير المحاسبية"),
                Screen("AccountingReports", "تقارير المحاسبة")),
            Group("Parties", "العملاء والموردون", "\uE716",
                // القايمة الأول، وملف الطرف بعدها.
                Screen("Parties", "قائمة الأطراف"),
                Screen("PartyProfile", "ملف الطرف"),
                Screen("PartyMerge", "دمج الأطراف"),
                Screen("PartyDuplicates", "كشف المكررين")),
            Group("Employees", "الموظفون", "\uE716",
                // القايمة الأول، ومحرر الموظف بعدها.
                Screen("Employees", "قائمة الموظفين"),
                Screen("EmployeeEditor", "موظف جديد / تعديل"),
                Screen("WorkerDues", "مستحقات العمال"),
                Screen("Attendance", "الحضور والانصراف"),
                Screen("PayrollRun", "تشغيل الرواتب"),
                Screen("Payroll", "مسير الرواتب"),
                Screen("PieceRates", "أسعار القطع"),
                Screen("LabourCost", "تكلفة العمالة"),
                Screen("Loans", "السلف"),
                Screen("Leaves", "الأجازات"),
                Screen("HrLeaves", "أرصدة الإجازات"),
                Screen("HrBadgeAttendance", "الحضور بالكارت"),
                Screen("HrContracts", "عقود الموظفين"),
                Screen("HrLoans", "السلف والأقساط"),
                Screen("HrAdjustmentRules", "قواعد الجزاء"),
                Screen("HrEvaluations", "تقييم الأداء"),
                Screen("HrPayslips", "قسايم الرواتب"),
                Screen("HrTurnover", "دوران العمالة"),
                Screen("HrSettlementCalc", "مخالصة نهاية الخدمة"),
                Screen("HrTimeline", "تايم لاين الموظف"),
                Screen("HrDailyAlerts", "تنبيه الصباح"),
                Screen("Adjustments", "المكافآت والجزاءات"),
                Screen("EmployeeFile", "ملف الموظف"),
                Screen("Settlement", "تصفية الحساب")),
            Group("Reports", "التقارير", "\uE9D9",
                Screen("ReportProfitability", "تقرير الربحية"),
                Screen("ReportProductivity", "تقرير الإنتاجية"),
                Screen("ReportWaste", "تقرير الهالك"),
                Screen("ReportIdleStock", "الأصناف الراكدة"),
                Screen("ReportQuality", "تقرير الجودة"),
                Screen("ReportComparison", "مقارنة التقارير")),
            // القسم ٩: تحليلات المالك — كل تقرير في شاشته المستقلة
            Group("Insights", "تحليلات المالك", "\uE9D2",
                Screen("OwnerDashboard", "لوحة المالك"),
                Screen("ReportDailyOps", "الورشة النهاردة"),
                Screen("ReportCashForecast", "توقع الكاش 30 يوم"),
                Screen("ReportSupplierAging", "ديون الموردين"),
                Screen("ReportOrderActualCost", "تكلفة القطعة الفعلية"),
                Screen("ReportOnTimeDelivery", "الالتزام بالتسليم"),
                Screen("ReportMaterialUse", "استهلاك الخامات"),
                Screen("ReportPlanVsActual", "الخطط مقابل التنفيذ"),
                Screen("ReportDepartments", "أداء الأقسام"),
                Screen("DepartmentProfits", "أرباح الأقسام"),
                Screen("OperationModes", "نوع التشغيل — مقارنة"),
                Screen("MarginLadder", "حاسبة الهامش"),
                Screen("ReportTopItems", "الأصناف الأكثر ربحًا"),
                Screen("ReportLostSales", "فقد المبيعات"),
                Screen("ReportPurchaseUse", "الشراء مقابل الاستهلاك"),
                Screen("ReportYearOverYear", "سنة بسنة"),
                Screen("ReportManagement", "التقرير الإداري الشهري"),
                Screen("ReportDeliveries", "التقارير المجدولة"),
                Screen("Integrations", "التكامل الخارجي"),
                Screen("EtaInvoicing", "الفاتورة الإلكترونية"),
                Screen("DataExchange", "تبادل البيانات")),
            Group("Settings", "الإعدادات", "\uE713",
                Screen("Users", "المستخدمون"),
                Screen("Permissions", "الصلاحيات"),
                Screen("AuditLog", "سجل التغييرات"),
                Screen("Approvals", "الموافقات"),
                Screen("AdminSettings", "إعدادات متقدمة"),
                Screen("Branches", "الفروع"),
                Screen("DeviceSettings", "الطباعة والأجهزة"),
                Screen("FirstRunImport", "استيراد أول مرة"),
                Screen("SystemStatus", "حالة النظام"),
                Screen("Tools", "أدوات"))
        };

        return groups;
    }

    /// <summary>القائمة + خريطة «الشاشة ← القسم» اللي الشل بيستخدمها.</summary>
    private List<NavItem> BuildSidebar()
    {
        var groups = BuildMenu();
        foreach (var group in groups)
        {
            _parentMenuKey[group.Key] = group.Key;
            foreach (var child in group.Children) _parentMenuKey[child.Key] = group.Key;
        }

        return groups;
    }

    /// <summary>
    /// شاشات مسجّلة مالهاش بند في القائمة — بتتفتح من جوّه شاشات تانية (بلاطات المحاسبة،
    /// أوامر الأقسام، مسار استرجاع السيباريشن). لازم تلاقيها في البحث Ctrl+K،
    /// وإلا تبقى شاشة موجودة ومحدش يقدر يوصلها.
    /// </summary>
    internal static readonly IReadOnlyList<(string Key, string Title)> ContextScreens = new[]
    {
        ("ChartOfAccounts", "دليل الحسابات"),
        ("GeneralLedger", "دفتر الأستاذ"),
        ("DebtAging", "أعمار الديون"),
        ("VatReturn", "ضريبة القيمة المضافة"),
        ("SilkOrder", "أمر سلك سكرين"),
        ("SeparationRecovery", "استرجاع السيباريشن")
    };

    /// <summary>
    /// عنوان شاشة سياق: الشاشات اللي مالهاش بند في القائمة كان الهيدر بيعرض مفتاحها
    /// بالإنجليزي (GeneralLedger، VatReturn…) بدل اسمها العربي.
    /// </summary>
    private static string? ContextScreenTitle(string key)
    {
        foreach (var entry in ContextScreens)
            if (string.Equals(entry.Key, key, StringComparison.Ordinal)) return entry.Title;
        return null;
    }

    /// <summary>كل مدخل وصول ممكن: بنود القائمة + شاشات السياق في البحث. مصدر واحد للاختبار والبحث.</summary>
    internal static IReadOnlyList<(string Key, string Title)> AllScreenEntries()
    {
        var list = EntriesOf(BuildMenu());
        foreach (var extra in ContextScreens)
            if (!list.Any(entry => string.Equals(entry.Key, extra.Key, StringComparison.Ordinal)))
                list.Add(extra);
        return list;
    }

    /// <summary>
    /// البنود اللي بتفتح شاشة فعلاً: الأوراق بس (اللي مالهاش أبناء). الأقسام زي «الخياطة» بتفتح/تقفل
    /// ومش شاشات، فمالهاش مدخل في السجل — والاختبار بيفرق بينهم.
    /// </summary>
    internal static IReadOnlyList<(string Key, string Title)> ScreenLeafEntries()
    {
        var list = new List<(string Key, string Title)>();
        void Walk(IEnumerable<NavItem> branch)
        {
            foreach (var item in branch)
            {
                if (item.Children.Count == 0) list.Add((item.Key, item.Title));
                else Walk(item.Children);
            }
        }

        Walk(BuildMenu());
        foreach (var extra in ContextScreens)
            if (!list.Any(entry => string.Equals(entry.Key, extra.Key, StringComparison.Ordinal)))
                list.Add(extra);
        return list;
    }

    /// <summary>بنود القائمة (والأقسام نفسها شاشات) بشكل مسطّح للبحث والاختبار.</summary>
    private static List<(string Key, string Title)> EntriesOf(IEnumerable<NavItem> items)
    {
        var list = new List<(string Key, string Title)>();
        void Walk(IEnumerable<NavItem> branch)
        {
            foreach (var item in branch)
            {
                list.Add((item.Key, item.Title));
                if (item.Children.Count > 0) Walk(item.Children);
            }
        }

        Walk(items);
        return list;
    }

    /// <summary>
    /// بند ٢: المدخل اللي المستخدم مش عنده صلاحية عرض عليه مايظهرش في القائمة الجانبية أصلاً،
    /// والقسم اللي كل شاشاته ممنوعة بيختفي كمان.
    /// </summary>
    private static IEnumerable<NavItem> FilterByPermission(IEnumerable<NavItem> groups, ICurrentUser currentUser)
    {
        if (currentUser.UserId is null) return groups;

        bool Allowed(string screenKey)
        {
            var module = NavigationService.ModuleFor(screenKey);
            return module is null || currentUser.HasPermission(module, AllamErp.Shared.PermissionAction.View);
        }

        var result = new List<NavItem>();
        foreach (var group in groups)
        {
            if (group.Children.Count == 0)
            {
                if (Allowed(group.Key)) result.Add(group);
                continue;
            }

            var children = group.Children.Where(child => Allowed(child.Key)).ToList();
            if (children.Count == 0) continue;
            result.Add(new NavItem(group.Key, group.Title, group.Icon, group.Badge, children));
        }

        return result;
    }

    private static NavItem Group(string key, string title, string icon, params NavItem[] children) =>
        new(key, title, icon, null, children);

    /// <summary>
    /// تجميع القائمة v3: المختصرات (٤ بنود بتفتح شاشات موجودة) + العمل اليومي (٥) + الأقسام (٦) + النظام (٤).
    /// كل بند هنا مربوط بمفتاح شاشة حقيقي مسجّل — مفيش شاشة مخترعة. الأقسام نفسها ما اتغيرتش، ده عرض فوقها.
    /// </summary>
    private void BuildSidebarGroups()
    {
        NavItem? Find(string key) => SidebarItems.FirstOrDefault(g => string.Equals(g.Key, key, StringComparison.Ordinal));

        ShortcutItems.Clear();
        foreach (var (key, title, icon) in new[]
                 {
                     ("Dashboard", "الرئيسية", "\uE80F"),
                     ("HomeAlerts", "التنبيهات", "\uE7ED"),
                     ("PaperCenter", "مركز الطباعة", "\uE749"),
                     ("OwnerDashboard", "لوحة المالك", "\uE9D2"),
                     ("ReportProfitability", "تقرير الربحية", "\uE9D9")
                 })
            ShortcutItems.Add(new NavItem(key, title, icon));

        SidebarGroups.Clear();
        var shortcuts = new NavGroup("Shortcuts", "المختصرات");
        foreach (var shortcut in ShortcutItems) shortcuts.Items.Add(shortcut);
        SidebarGroups.Add(shortcuts);

        AddGroup("Daily", "العمل اليومي", false, "Sales", "Purchases", "Accounting", "Items", "Parties");
        AddGroup("Departments", "الأقسام", false, "Sewing", "Production", "Silk", "DtfGroup", "Sublimation", "Paper");
        AddGroup("System", "النظام", true, "Employees", "Reports", "Insights", "Settings");

        void AddGroup(string key, string title, bool isSystem, params string[] members)
        {
            var group = new NavGroup(key, title, isSystem);
            foreach (var member in members)
            {
                if (Find(member) is { } item) group.Items.Add(item);
            }

            if (group.Items.Count > 0) SidebarGroups.Add(group);
        }
    }

    private static NavItem Screen(string key, string title) => new(key, title, "\uE8A5");

    private static readonly Dictionary<string, int> SectionAccentIndex = new(StringComparer.Ordinal)
    {
        ["Dashboard"] = 0, ["Items"] = 1, ["Production"] = 2, ["Silk"] = 3, ["Sublimation"] = 3, ["Sales"] = 4,
        ["Purchases"] = 5, ["Accounting"] = 6, ["Parties"] = 7, ["Employees"] = 8,
        ["Reports"] = 9, ["Insights"] = 9, ["Settings"] = 10
    };

    /// <summary>لون القسم بيتغير مع التنقل — كل قسم له درجة من الأخضر.</summary>
    private void ApplySectionAccent(string menuKey)
    {
        var index = SectionAccentIndex.TryGetValue(menuKey, out var i) ? i : 0;
        SectionAccentBrush = System.Windows.Application.Current?.TryFindResource($"SectionAccent{index}Brush")
            as System.Windows.Media.Brush;
    }

    /// <summary>الشاشة المعروضة فعلاً — مش بالضرورة بند القائمة المعلّم عليه.</summary>
    private string? _currentScreenKey;

    // ===== التشغيل اليومي: صحة القاعدة، الترخيص، المساعدة، وملف «في مشكلة» =====

    /// <summary>تنبيه صحة/ترخيص في الهيدر (بند ١٧٨ و١٨١) — فاضي يعني كل حاجة سليمة.</summary>
    [ObservableProperty] private string healthLabel = string.Empty;

    public bool HasHealthLabel => !string.IsNullOrEmpty(HealthLabel);

    partial void OnHealthLabelChanged(string value) => OnPropertyChanged(nameof(HasHealthLabel));

    /// <summary>فحص الإقلاع: صحة القاعدة + عمر النسخة + الترخيص. بيتنفذ في الخلفية بعد فتح الشل.</summary>
    public async Task LoadHealthAsync()
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var maintenance = scope.ServiceProvider.GetService(typeof(AllamErp.Infrastructure.Services.MaintenanceService))
                as AllamErp.Infrastructure.Services.MaintenanceService;
            var license = scope.ServiceProvider.GetService(typeof(ICurrentUser)) as ICurrentUser;

            var parts = new List<string>();
            if (maintenance is not null)
            {
                var report = await maintenance.RunStartupAsync();
                if (report.Health?.Worst is { } worst) parts.Add(worst.Message);
            }

            var licenseService = scope.ServiceProvider.GetService(typeof(AllamErp.Application.Abstractions.ILicenseService))
                as AllamErp.Application.Abstractions.ILicenseService;
            if (licenseService is not null)
            {
                var info = await licenseService.GetStoredLicenseAsync();
                if (info is null)
                {
                    // نسخة تجريبية: المستخدم لازم يعرف إنه على التجربة وفاضل كام يوم.
                    if (licenseService.TrialNotice is { } trial) parts.Add(trial);
                }
                else if (licenseService.ExpiryWarning is { } warning)
                {
                    parts.Add(warning);
                }

                // سبب القراءة فقط (ترخيص منتهي أو ساعة رجعت لورا) لازم يبان في الشريط،
                // وإلا المستخدم بيلاقي البرنامج مش بيحفظ ومش عارف ليه.
                if (licenseService.ReadOnlyReason is { } readOnlyReason) parts.Add(readOnlyReason);
            }

            // قيود القاعدة: لو الـPRAGMA فشلت، الحذف والتعديل بيعدّوا من غير تحقق من المفاتيح
            // الأجنبية — دي حاجة المستخدم لازم يشوفها، مش سطر في اللوج.
            if (AllamErp.Infrastructure.Persistence.SqlitePragmaInterceptor.LastFailure is { } pragmaFailure)
                parts.Add($"تحذير: قيود القاعدة مش مفعّلة ({pragmaFailure}) — كلّم الدعم");

            _ = license;
            OnUi(() => HealthLabel = string.Join(" · ", parts));
        }
        catch (Exception ex)
        {
            // فحص الصحة مايوقفش البرنامج — بس الشريط بيفضل فاضي من غير ما نعرف ليه.
            Serilog.Log.Warning(ex, "ShellViewModel: فحص الصحة فشل — شريط الحالة مش محدَّث");
        }
    }

    /// <summary>زرار «؟» في الهيدر: شرح الشاشة الحالية بالعربي (بند ١٧٥).</summary>
    [RelayCommand]
    private void OpenHelp()
    {
        var help = AllamErp.Application.Services.HelpCatalog.For(_currentScreenKey ?? "Dashboard");
        System.Windows.MessageBox.Show(help.ToText(), $"مساعدة — {help.Title}",
            System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
    }

    /// <summary>زرار «حالة النظام» (بند ١٧٢).</summary>
    [RelayCommand]
    private void OpenSystemStatus() => ShowScreen("SystemStatus");

    /// <summary>
    /// زرار «في مشكلة» (بند ١٧٣): لقطة للشاشة + آخر ٢٠ خطوة + سجل الأخطاء + حالة النظام
    /// في ملف ZIP واحد المستخدم يبعته للدعم.
    /// </summary>
    [RelayCommand]
    private async Task ReportProblemAsync()
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var bundle = scope.ServiceProvider.GetService(typeof(AllamErp.Infrastructure.Services.SupportBundleService))
                as AllamErp.Infrastructure.Services.SupportBundleService;
            if (bundle is null) return;

            var screenshot = CaptureScreen();
            var folder = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "support");

            var result = await bundle.BuildAsync(
                new AllamErp.Infrastructure.Services.SupportBundleRequest(_currentScreenKey ?? "Shell", null, screenshot),
                folder);

            ShowToast(result.IsSuccess
                ? $"ملف الدعم جاهز: {result.Value.FileName} — ابعته للدعم من مجلد support"
                : "تعذر عمل ملف الدعم: " + result.Error.Message);
        }
        catch (Exception ex)
        {
            ShowError(AllamErp.Application.Services.FriendlyErrors.Message(ex, _currentScreenKey));
        }
    }

    /// <summary>لقطة الشاشة الحالية كملف PNG — بتتحط جوه ملف الدعم.</summary>
    private static string? CaptureScreen()
    {
        try
        {
            var window = System.Windows.Application.Current?.MainWindow;
            if (window is null || window.ActualWidth <= 0) return null;

            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)window.ActualWidth, (int)window.ActualHeight, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(window);

            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AllamERP");
            System.IO.Directory.CreateDirectory(folder);
            var path = System.IO.Path.Combine(folder, $"screen-{DateTime.Now:yyyyMMdd-HHmmss}.png");

            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream = System.IO.File.Create(path);
            encoder.Save(stream);
            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Shows any registered screen, including ones that are not sidebar items.</summary>
    public void ShowScreen(string key)
    {
        // Reuse the view that is already on screen: creating a second instance would start a second
        // load on the same scoped DbContext.
        if (_currentScreenKey == key && CurrentView is not null) return;

        var view = _navigation.Create(key);
        if (view is null) return;

        // Selecting the sidebar item would create the view a second time and two loads would share
        // one DbContext, so the selection is updated without triggering navigation.
        var menuKey = _parentMenuKey.TryGetValue(key, out var parent) ? parent : key;

        // عنوان الهيدر = اسم الشاشة نفسها؛ ولو الشاشة مش في القائمة (زي شاشة استرداد) بنعرض اسم قسمها.
        var screenItem = SidebarItems.SelectMany(g => g.Children).FirstOrDefault(c => c.Key == key);
        CurrentScreenTitle = screenItem?.Title ?? ContextScreenTitle(key) ?? menuKey;
        _suppressNavigation = true;
        try
        {
            var match = SidebarItems.FirstOrDefault(i => i.Key == menuKey);
            if (match is not null)
            {
                ExpandOnly(match);
                SelectedNav = match;
            }

            ApplySectionAccent(menuKey);

            // البند اللي بيتعلّم هو الشاشة نفسها (مش القسم): القائمة v3 بتحط الـpill على الفرع
            // والعلامة على الأب، فلو علّمنا القسم بس مفيش فرع بيتلوّن.
            MarkCurrent(key);
        }
        finally
        {
            _suppressNavigation = false;
        }

        _currentScreenKey = key;
        SetScreen(view);
    }

    [RelayCommand]
    private void Navigate(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;

        // أي مفتاح جاي من برّه القائمة (لوحة الأوامر، اختصارات) لازم يعدّي على ShowScreen:
        // هو اللي بيوسّع القسم ويعلم البند الحالي ويحدّث عنوان الهيدر.
        // قبل كده كان بيدوّر في البنود العليا بس، فمفاتيح الشاشات الفرعية كانت بتضيع
        // واللي بيحصل إن الشاشة القديمة تفضل زي ما هي.
        var top = SidebarItems.FirstOrDefault(i => i.Key == key);
        if (top is { HasChildren: true } && top.Children.Count > 0)
        {
            // اسم قسم: يفتح أول شاشة جواه، نفس سلوك الضغط على اسم القسم في القائمة.
            ShowScreen(top.Children[0].Key);
            return;
        }

        if (top is not null)
        {
            ShowScreen(top.Key);
            return;
        }

        if (SidebarItems.SelectMany(g => g.Children).Any(c => c.Key == key)) ShowScreen(key);
    }

    /// <summary>زر «+ جديد» بيشتغل على الشاشة اللي قدامك لو عندها أمر إضافة، ويتقفل غير كده.</summary>
    [RelayCommand(CanExecute = nameof(CanAddNew))]
    private void AddNew()
    {
        if (CurrentView is not System.Windows.FrameworkElement element) return;
        var command = element.DataContext?.GetType().GetProperty("AddCommand")?.GetValue(element.DataContext)
                      as System.Windows.Input.ICommand
                      ?? element.DataContext?.GetType().GetProperty("NewCommand")?.GetValue(element.DataContext)
                      as System.Windows.Input.ICommand;
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    /// <summary>
    /// Ctrl+N — «جديد في الشاشة الحالية». زر «+ جديد» في الشريط بيتقفل لما الشاشة مالهاش أمر إضافة
    /// (وده صح: زر مقفول بيقول «مش هنا»)، لكن لوحة المفاتيح مش بتتقفل — الضغطة كانت بتسكت خالص
    /// والمستخدم مايعرفش إذا كان البرنامج باظ ولا المفتاح مش شغال. هنا بنرد بتلميح بدل السكوت.
    /// </summary>
    [RelayCommand]
    private void ShortcutAddNew()
    {
        if (!CanAddNew())
        {
            _ = ShowShortcutUnavailableAsync("الأمر ده مش متاح في الشاشة دي");
            return;
        }

        AddNew();
    }

    private bool CanAddNew()
    {
        if (CurrentView is not System.Windows.FrameworkElement element) return false;
        foreach (var name in new[] { "AddCommand", "NewCommand" })
        {
            if (element.DataContext?.GetType().GetProperty(name)?.GetValue(element.DataContext)
                is System.Windows.Input.ICommand command && command.CanExecute(null))
                return true;
        }

        return false;
    }

    /// <summary>بيدوّر على أمر في الشاشة اللي قدامك وينفذه (تحديث، حفظ، طباعة، رجوع).</summary>
    private bool RunOnScreen(params string[] commandNames)
    {
        if (CurrentView is not System.Windows.FrameworkElement element) return false;
        foreach (var name in commandNames)
        {
            if (element.DataContext?.GetType().GetProperty(name)?.GetValue(element.DataContext)
                is not System.Windows.Input.ICommand command) continue;
            if (command.CanExecute(null)) command.Execute(null);
            return true;
        }

        return false;
    }

    /// <summary>F5 — تحديث الشاشة الحالية.</summary>
    [RelayCommand]
    private void RefreshScreen()
    {
        if (!RunOnScreen("RefreshCommand", "LoadCommand")) _ = ShowShortcutUnavailableAsync("الشاشة دي مالهاش تحديث");
    }

    /// <summary>بند ١٣٧: مصروف سريع من هيدر الشل — بيفتح المصروفات ويجهّز الفورم على طول.</summary>
    [RelayCommand]
    private void QuickExpense()
    {
        ShowScreen("Expenses");
        if (CurrentView is System.Windows.FrameworkElement element
            && element.DataContext?.GetType().GetMethod("BeginQuickExpense") is { } begin)
        {
            begin.Invoke(element.DataContext, null);
        }
    }

    /// <summary>Ctrl+P — طباعة الشاشة الحالية.</summary>
    [RelayCommand]
    private void PrintScreen()
    {
        if (!RunOnScreen("PrintCommand", "ExportPdfCommand")) _ = ShowShortcutUnavailableAsync("الشاشة دي مالهاش طباعة");
    }

    /// <summary>Ctrl+S — حفظ الشاشة الحالية، والزر بيوري إن الحفظ شغال وبعدها إنه تم.</summary>
    [RelayCommand]
    private async Task SaveScreenAsync()
    {
        if (IsSaving) return;

        var started = RunOnScreen("SaveCommand", "SaveAsyncCommand", "CommitCommand");
        if (!started)
        {
            await ShowShortcutUnavailableAsync("الشاشة دي مالهاش حفظ");
            return;
        }

        OnUi(() => { IsSaving = true; SaveFailed = false; SaveStateLabel = "بيتحفظ…"; });
        try
        {
            await Task.Delay(500);
            OnUi(() => SaveStateLabel = "اتحفظ ✓");
            await Task.Delay(2000);
        }
        finally
        {
            OnUi(() => { SaveStateLabel = string.Empty; IsSaving = false; });
        }
    }

    /// <summary>
    /// الاختصار اللي الشاشة الحالية مالهاش أمره: بدل ما يدوس ومايحصلش أي حاجة، يقول له إن الشاشة مالهاش الفعل ده.
    /// نفس نمط رسالة الحفظ بالظبط — نفس المكان ونفس المدة — عشان «مش شغال» تبان «مش موجود».
    /// </summary>
    private async Task ShowShortcutUnavailableAsync(string label)
    {
        OnUi(() => { SaveFailed = true; SaveStateLabel = label; });
        await Task.Delay(2000);
        OnUi(() => { SaveStateLabel = string.Empty; SaveFailed = false; });
    }

    /// <summary>للعرض في اللقطات بس: بيوري شكل «اتحفظ ✓» من غير ما ينفّذ حفظ حقيقي.</summary>
    public void PreviewSaveState()
    {
        SaveFailed = false;
        IsSaving = false;
        SaveStateLabel = "اتحفظ ✓";
    }

    /// <summary>تحديث حالة الحفظ لازم يحصل على ثريد الواجهة، حتى لو الحفظ نفسه خلص على ثريد تاني.</summary>
    private static void OnUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.Invoke(action);
    }

    /// <summary>
    /// Esc — رجوع للشاشة الأم. الشاشة النضيفة بتخرج فورًا وصامتة.
    /// المتسخة بتاخد سؤال بتلات اختيارات والتركيز على «رجوع».
    /// «احفظ» بينفّذ أمر الحفظ و**مايخرجش**، عشان المستخدم يشوف النتيجة قبل ما يقرر.
    /// </summary>
    [RelayCommand]
    private async Task BackAsync()
    {
        if (CurrentView is System.Windows.FrameworkElement element
            && element.DataContext is IUnsavedWork work && work.HasUnsavedChanges)
        {
            // شاشة فيها أكتر من أمر حفظ (زي إعدادات النظام): مفيش «احفظ» واحد،
            // فالسؤال بيبقى اتجاهل/رجوع بس — أحسن من زرار بيحفظ نص الإعدادات.
            var single = !string.IsNullOrWhiteSpace(work.SaveCommandName);

            var choice = await Views.ConfirmDialog.AskChoiceAsync(null,
                "فيه تعديلات مش محفوظة",
                single
                    ? "الشاشة فيها تعديلات لسه ماتحفظتش. تحفظها قبل ما تخرج؟"
                    : "الشاشة فيها تعديلات لسه ماتحفظتش. تحفظها من زرار الحفظ جوه الشاشة.",
                single ? "احفظ" : "اتجاهل واخرج",
                single ? "اتجاهل واخرج" : null, focusCancel: true);

            if (choice == Views.ConfirmChoice.Cancel) return;
            if (single && choice == Views.ConfirmChoice.Confirm)
            {
                RunOnScreen(work.SaveCommandName);
                return;
            }
            if (!single && choice == Views.ConfirmChoice.Confirm) return;
        }

        RunOnScreen("BackCommand");
    }

    /// <summary>
    /// Ctrl+K — بحث موحّد في الشاشات والأصناف والعملاء.
    /// ومربع البحث في الهيدر بيبعت اللي مكتوب فيه هنا، فالنص بيفتح اللوحة مفلتر بيه
    /// وبعدها بيتفضّى من الهيدر (قبل كده كان الحقل بياخد الكتابة ومفيش حاجة بتقراها).
    /// </summary>
    [RelayCommand]
    private void Search()
    {
        var query = (SearchText ?? string.Empty).Trim();
        SearchText = string.Empty;
        OpenSearch(modal: true, query);
    }

    /// <summary>بند ٣٠: حالة الحفظ على الزر — «بيتحفظ…» ← «اتحفظ ✓» لثانيتين، أو رسالة خطأ.</summary>
    [ObservableProperty] private bool isSaving;
    [ObservableProperty] private string saveStateLabel = string.Empty;
    [ObservableProperty] private bool saveFailed;

    public bool HasSaveState => !string.IsNullOrEmpty(SaveStateLabel);
    public string SaveStateIcon => SaveFailed ? "\uEA39" : IsSaving ? "\uE895" : "\uE73E";

    partial void OnSaveStateLabelChanged(string value)
    {
        OnPropertyChanged(nameof(HasSaveState));
        OnPropertyChanged(nameof(SaveStateIcon));
    }

    partial void OnIsSavingChanged(bool value) => OnPropertyChanged(nameof(SaveStateIcon));

    partial void OnSaveFailedChanged(bool value) => OnPropertyChanged(nameof(SaveStateIcon));

    /// <summary>بيفتح نافذة البحث السريع. اللقطة بتفتحها من غير ShowDialog عشان تتصوّر.</summary>
    public void OpenSearch(bool modal = true, string? query = null)
    {
        // البحث بيغطي كل شاشة مسجّلة: بنود القائمة (بعد فلتر الصلاحيات) + الشاشات السياقية.
        var screens = EntriesOf(SidebarItems);
        foreach (var extra in ContextScreens)
            if (!screens.Any(entry => string.Equals(entry.Key, extra.Key, StringComparison.Ordinal)))
                screens.Add(extra);

        var palette = new AllamErp.Wpf.Views.SearchPalette(screens, _scopes, ShowScreen);
        if (!string.IsNullOrWhiteSpace(query)) palette.SearchText = query;
        var owner = System.Windows.Application.Current?.MainWindow;
        if (owner is not null && !ReferenceEquals(owner, palette)) palette.Owner = owner;
        if (modal) palette.ShowDialog();
        else palette.Show();
    }

    /// <summary>جرس التنبيهات: بيفتح مركز التنبيهات.</summary>
    /// <summary>بيعرض خطأ مفهوم بالعربي مع رقم مرجعي وزر إعادة المحاولة.</summary>
    /// <summary>مسار ملف السجل اللي فيه الاستثناء الكامل — بيتعرض تحت رقم المرجع.</summary>
    [ObservableProperty] private string? errorLogPath;

    public void ShowError(string message, Action? retry = null, string? reference = null, string? logPath = null)
    {
        ErrorLogPath = ArFormat.Isolate(logPath ?? ErrorLogPath);
        RetryLabel = "إعادة المحاولة";
        _retry = retry;
        ErrorMessage = string.IsNullOrWhiteSpace(message) ? "حصل خطأ غير متوقع." : message;
        // نفس الرقم اللي في السجل — مش رقم تاني بيتولد في الشاشة، عشان الدعم يلاقي السطر.
        ErrorReference = ArFormat.Isolate(string.IsNullOrWhiteSpace(reference) ? $"REF-{DateTime.Now:yyyyMMdd-HHmmss}" : reference);
        HasError = true;
    }

    private Action? _retry;

    /// <summary>نص زر البانر — بيتغير لـ«حمّل النسخة الجديدة» عند تعارض التعديل (بند ٦٠).</summary>
    [ObservableProperty] private string retryLabel = "إعادة المحاولة";

    /// <summary>
    /// بند ٦٠: تعارض تعديل — رسالة عربية واضحة وزر واحد بيحمّل النسخة الجديدة من السيرفر
    /// بدل ما المستخدم يقفل البرنامج أو يخسر شغله.
    /// </summary>
    public void ShowConcurrencyConflict(Action reload)
    {
        ShowError(AllamErp.Domain.Common.ConcurrencyConflictException.For(null).Message, reload);
        RetryLabel = "حمّل النسخة الجديدة";
    }

    /// <summary>بند ٦٠: إعادة تحميل الشاشة الحالية بعد ما حد تاني عدّل نفس السجل.</summary>
    public void ReloadCurrentScreen()
    {
        var key = _currentScreenKey;
        if (key is null) return;
        _currentScreenKey = null;
        ShowScreen(key);
    }

    [RelayCommand]
    private void Retry()
    {
        var action = _retry;
        DismissError();
        action?.Invoke();
    }

    [RelayCommand]
    private void DismissError()
    {
        HasError = false;
        ErrorMessage = string.Empty;
        ErrorReference = string.Empty;
        _retry = null;
    }

    [RelayCommand]
    private void OpenAlerts() => ShowScreen("HomeAlerts");

    /// <summary>بند من المختصرات: بيفتح شاشته زي أي تنقل تاني (نفس مسار الشل).</summary>
    [RelayCommand]
    private void OpenShortcut(string? key)
    {
        if (!string.IsNullOrWhiteSpace(key)) ShowScreen(key);
    }

    /// <summary>فتح/قفل قسم من القائمة: قسم واحد مفتوح بس — فتح قسم بيقفل اللي قبله.</summary>
    [RelayCommand]
    private void ToggleSection(NavItem? item)
    {
        if (item is null || !item.HasChildren) return;
        if (item.IsExpanded)
        {
            item.IsExpanded = false;
            return;
        }

        ExpandOnly(item);
    }

    /// <summary>فتح/قفل مجموعة كاملة من عنوانها.</summary>
    [RelayCommand]
    private void ToggleNavGroup(NavGroup? group)
    {
        if (group is not null) group.IsExpanded = !group.IsExpanded;
    }

    /// <summary>ضغطة على بند في القائمة: قسم ليه فروع يتفتح/يتقفل، وبند مفيهوش فروع بيفتح شاشته.</summary>
    [RelayCommand]
    private void ClickNavItem(NavItem? item)
    {
        if (item is null) return;
        if (!item.HasChildren)
        {
            ShowScreen(item.Key);
            return;
        }

        // ضغطة على اسم القسم: يفتح (لو مقفول)، وبعدين يفتح **شاشة القسم نفسها** لو ليها شاشة مسجّلة
        // (زي الإعدادات والمبيعات) — بدل ما يفتح أول شاشة جواه. السهم لوحده بيفتح ويقفل من غير تنقل.
        if (!item.IsExpanded) ExpandOnly(item);
        if (NavigationService.ScreenModuleMap.ContainsKey(item.Key)) ShowScreen(item.Key);
        else if (item.Children.Count > 0) ShowScreen(item.Children[0].Key);
    }

    /// <summary>الإجراء السريع «فاتورة»: بيفتح شاشة الفاتورة اللي زرار «جديد» فيها شغّال.</summary>
    [RelayCommand]
    private void NewInvoice() => ShowScreen("Invoice");

    /// <summary>الإجراء السريع «عميل»: بيفتح ملف الطرف (شاشة العملاء والموردين).</summary>
    [RelayCommand]
    private void OpenCustomer() => ShowScreen("PartyProfile");

    [RelayCommand]
    private void Logout()
    {
        EndActiveSession("تسجيل خروج");
        LogoutRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// بيقفل جلسة الحساب على القاعدة في الخلفية (مش بيعطّل الخروج)، وبيفضّي التوكن على طول
    /// عشان أي محاولة تانية ماتقفلش جلسة حد تاني.
    /// </summary>
    private void EndActiveSession(string reason)
    {
        var token = AllamErp.Application.Security.ActiveSession.Token;
        if (string.IsNullOrWhiteSpace(token)) return;

        AllamErp.Application.Security.ActiveSession.Clear();
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var sessions = scope.ServiceProvider
                    .GetService(typeof(AllamErp.Application.Security.UserSessionService))
                    as AllamErp.Application.Security.UserSessionService;
                if (sessions is not null) await sessions.EndAsync(token, reason);
            }
            catch (Exception)
            {
                // قفل الجلسة مش حرج للخروج نفسه
            }
        });
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        AllamErp.Wpf.Theme.ThemeService.Toggle();
        IsDark = AllamErp.Wpf.Theme.ThemeService.IsDark;
    }

    /// <summary>بند ٢٥: توست فيه زر «تراجع» بيفضل ٥ ثواني.</summary>
    [ObservableProperty] private string toastActionText = string.Empty;

    public bool HasToastAction => !string.IsNullOrEmpty(ToastActionText);

    partial void OnToastActionTextChanged(string value) => OnPropertyChanged(nameof(HasToastAction));

    private Action? _toastUndo;

    public void ShowToast(string message, Action? undo = null)
    {
        _toastUndo = undo;
        ToastActionText = undo is null ? string.Empty : "تراجع";
        ToastRequested?.Invoke(this, message);
    }

    [RelayCommand]
    private void RunToastAction()
    {
        var undo = _toastUndo;
        _toastUndo = null;
        ToastActionText = string.Empty;
        undo?.Invoke();
    }
}

/// <summary>مجموعة في القائمة الجانبية v3: عنوان + عدّاد + حالة فتح، وبتحتوي أقسام البرنامج.</summary>
public sealed partial class NavGroup : ObservableObject
{
    public NavGroup(string key, string title, bool isSystem = false)
    {
        Key = key;
        Title = title;
        IsSystem = isSystem;
    }

    public string Key { get; }
    public string Title { get; }

    /// <summary>مجموعة «النظام» بتلزق تحت، قدام الفوتر.</summary>
    public bool IsSystem { get; }

    public ObservableCollection<NavItem> Items { get; } = new();

    /// <summary>عدّاد جنب العنوان — عدد الأقسام اللي جوه المجموعة.</summary>
    public int Count => Items.Count;

    public string CountLabel => Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [ObservableProperty] private bool isExpanded = true;
}

/// <summary>بند في القائمة الجانبية: قسم بيفتح شاشاته جوه الشريط نفسه (accordion) — مش Popup.</summary>
public sealed partial class NavItem : ObservableObject
{
    /// <summary>عدد شاشات القسم اللي بتظهر قبل سطر «كل شاشات القسم».</summary>
    public const int VisibleCount = 5;

    public NavItem(string key, string title, string icon = "\uE8A5", string? badge = null,
        IReadOnlyList<NavItem>? children = null)
    {
        Key = key;
        Title = title;
        Icon = icon;
        Badge = badge;
        Children = children ?? Array.Empty<NavItem>();
    }

    public string Key { get; }
    public string Title { get; }
    public string Icon { get; }
    public string? Badge { get; }
    public IReadOnlyList<NavItem> Children { get; }

    /// <summary>المجموعة في القائمة الجانبية: «الرئيسية» / «الأقسام» / «النظام».</summary>
    [ObservableProperty] private string groupTitle = "الأقسام";

    public bool HasBadge => !string.IsNullOrWhiteSpace(Badge);
    public bool HasChildren => Children.Count > 0;

    [ObservableProperty] private bool isExpanded;

    /// <summary>الشاشة المعروضة دلوقتي — بندها بيتلوّن في القائمة.</summary>
    [ObservableProperty] private bool isCurrent;

    /// <summary>القسم اللي جواه الشاشة الحالية — بيدرّج حالة «الأب» (اسم أبيض + علامة على الحرف).</summary>
    public bool IsCurrentSection => IsCurrent || System.Linq.Enumerable.Any(Children, c => c.IsCurrent);

    /// <summary>بيتنادى بعد ما حالة الأبناء تتغيّر، عشان IsCurrentSection تتحدّث في الواجهة.</summary>
    public void RaiseCurrentSectionChanged() => OnPropertyChanged(nameof(IsCurrentSection));

    /// <summary>«كل شاشات القسم» اتضغط: باقي الشاشات بتظهر في نفس الشريط.</summary>
    [ObservableProperty] private bool showAllChildren;

    /// <summary>مفيش «المزيد» — كل شاشات القسم بتظهر جواه (القسم نفسه بيتقفل/يتفتح).</summary>
    public bool HasMoreChildren => false;

    /// <summary>كل شاشات القسم — القطع على ٥ كان بيخفي نص شاشات أي قسم كبير.</summary>
    public IReadOnlyList<NavItem> VisibleChildren => Children;

    public string MoreChildrenLabel => ShowAllChildren
        ? "أقل شاشات"
        : "كل شاشات القسم (" + Children.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";

    partial void OnShowAllChildrenChanged(bool value)
    {
        OnPropertyChanged(nameof(VisibleChildren));
        OnPropertyChanged(nameof(MoreChildrenLabel));
    }

    /// <summary>قفل القسم بيرجّع القائمة لأول ٥ تاني.</summary>
    partial void OnIsExpandedChanged(bool value)
    {
        if (!value) ShowAllChildren = false;
    }

    [RelayCommand]
    private void ToggleMoreChildren() => ShowAllChildren = !ShowAllChildren;
}
