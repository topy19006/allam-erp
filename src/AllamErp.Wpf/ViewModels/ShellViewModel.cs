using System.Collections.ObjectModel;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed partial class ShellViewModel : ObservableObject
{
    private readonly NavigationService _navigation;
    private readonly SettingsService _settings;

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
    [ObservableProperty] private bool isDark;

    private bool _suppressNavigation;

    public ObservableCollection<NavItem> SidebarItems { get; } = new();

    public event EventHandler? LogoutRequested;
    public event EventHandler<string>? ToastRequested;

    public ShellViewModel(NavigationService navigation, ICurrentUser currentUser, SettingsService settings)
    {
        AllamErp.Wpf.Navigation.ShellNavigation.Register(ShowScreen);
        _navigation = navigation;
        _settings = settings;

        UserName = string.IsNullOrWhiteSpace(currentUser.FullName)
            ? currentUser.UserName ?? string.Empty
            : currentUser.FullName;
        RoleName = currentUser.RoleName ?? string.Empty;

        SidebarItems.Add(new NavItem("Dashboard", "الرئيسية", "\uE80F"));
        SidebarItems.Add(new NavItem("Items", "المخزون", "\uE7B8", "18"));
        SidebarItems.Add(new NavItem("Production", "الإنتاج", "\uE9F9", "24"));
        SidebarItems.Add(new NavItem("Silk", "السلك سكرين", "\uE9F9"));
        SidebarItems.Add(new NavItem("Sales", "المبيعات", "\uE8C7", "5"));
        SidebarItems.Add(new NavItem("Purchases", "المشتريات", "\uE7BF"));
        SidebarItems.Add(new NavItem("Accounting", "الحسابات", "\uE8EF"));
        SidebarItems.Add(new NavItem("Vouchers", "السندات", "\uE8EF"));
        SidebarItems.Add(new NavItem("CashBoxes", "الخزائن", "\uE8EF"));
        SidebarItems.Add(new NavItem("Cheques", "الشيكات", "\uE8EF"));
        SidebarItems.Add(new NavItem("Expenses", "المصروفات", "\uE8EF"));
        SidebarItems.Add(new NavItem("Assets", "الأصول الثابتة", "\uE8EF"));
        SidebarItems.Add(new NavItem("BankReconciliation", "مطابقة البنك", "\uE8EF"));
        SidebarItems.Add(new NavItem("Statements", "كشوف الحساب", "\uE8EF"));
        SidebarItems.Add(new NavItem("Reports", "التقارير", "\uE9D9"));
        SidebarItems.Add(new NavItem("Parties", "العملاء والموردون", "\uE716"));
        SidebarItems.Add(new NavItem("Employees", "الموظفون", "\uE716"));
        SidebarItems.Add(new NavItem("Settings", "الإعدادات", "\uE713"));
        SidebarItems.Add(new NavItem("Users", "المستخدمون", "\uE713"));
        SidebarItems.Add(new NavItem("Permissions", "الصلاحيات", "\uE713"));
        SidebarItems.Add(new NavItem("AuditLog", "سجل التغييرات", "\uE713"));
        SidebarItems.Add(new NavItem("Approvals", "الموافقات", "\uE713"));
        SidebarItems.Add(new NavItem("AdminSettings", "إعدادات متقدمة", "\uE713"));
        SidebarItems.Add(new NavItem("Tools", "أدوات", "\uE713"));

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
        }
        catch
        {
            CompanyName = "علام تكستايل";
        }
    }

    partial void OnSelectedNavChanged(NavItem? value)
    {
        if (value is null || _suppressNavigation) return;
        var view = _navigation.Create(value.Key);
        if (view is null) return;
        _currentScreenKey = value.Key;
        CurrentView = view;
    }

    /// <summary>شاشات مش في القائمة بتتعلّم على بند القائمة اللي بتنتمي له.</summary>
    private static readonly Dictionary<string, string> ParentMenuKey = new(StringComparer.Ordinal)
    {
        ["Invoice"] = "Sales",
        ["CustomerStatement"] = "Sales",
        ["ItemCard"] = "Items",
        ["StockCount"] = "Items",
        ["StockTransfer"] = "Items",
        ["WorkshopCustody"] = "Items",
        ["StockReports"] = "Items",
        ["SupplierReturn"] = "Purchases",
        ["PurchaseOrderEditor"] = "Purchases",
        ["GoodsReceiptEntry"] = "Purchases",
        ["SupplierInvoice"] = "Purchases",
        ["PurchaseRequest"] = "Purchases",
        ["PurchaseReports"] = "Purchases",
        ["PrintingMaterials"] = "Purchases",
        ["ProductionLog"] = "Production",
        ["StagePayments"] = "Production",
        ["Payroll"] = "Employees",
        ["SilkJob"] = "Silk",
        ["SilkTicket"] = "Silk",
        ["SilkReceipt"] = "Silk",
        ["FinancialReport"] = "Reports",
        ["ReportComparison"] = "Reports",
        ["ReportIdleStock"] = "Reports",
        ["ReportProductivity"] = "Reports",
        ["ReportProfitability"] = "Reports",
        ["ReportQuality"] = "Reports",
        ["ReportWaste"] = "Reports",
        ["HomeAlerts"] = "Dashboard",
        ["Stock"] = "Items",
        ["Printing"] = "Silk",
        ["ProductionOrderSheet"] = "Production",
        ["ProductionDailyEntry"] = "Production",
        ["ProductionDelivery"] = "Production",
        ["ProductionWaste"] = "Production",
        ["ProductionSchedule"] = "Production",
        ["ProductionVariance"] = "Production",
        ["ProductionReopen"] = "Production",
        ["ProductionDistribution"] = "Production",
        ["WorkerDues"] = "Employees",
        ["Attendance"] = "Employees",
        ["Loans"] = "Employees",
        ["Leaves"] = "Employees",
        ["Adjustments"] = "Employees",
        ["EmployeeFile"] = "Employees",
        ["Settlement"] = "Employees",
        ["LabourCost"] = "Employees",
        ["PieceRates"] = "Employees",
        ["SilkCalculator"] = "Silk",
        ["SilkTech"] = "Silk",
        ["SilkMaterials"] = "Silk",
        ["SilkQuality"] = "Silk",
        ["SilkProfit"] = "Silk",
        ["SilkChangeLog"] = "Silk",
        ["Quotes"] = "Sales",
        ["CreditNotes"] = "Sales",
        ["Collections"] = "Sales",
        ["InvoiceEditor"] = "Sales",
        ["SalesAnalysis"] = "Sales",
        ["PartyStatement"] = "Parties",
        ["PartyAging"] = "Parties",
        ["PartyProfile"] = "Parties",
        ["PartyMerge"] = "Parties",
        ["TopCustomers"] = "Parties",
    };

    /// <summary>الشاشة المعروضة فعلاً — مش بالضرورة بند القائمة المعلّم عليه.</summary>
    private string? _currentScreenKey;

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
        var menuKey = ParentMenuKey.TryGetValue(key, out var parent) ? parent : key;
        _suppressNavigation = true;
        try
        {
            var match = SidebarItems.FirstOrDefault(i => i.Key == menuKey);
            if (match is not null) SelectedNav = match;
        }
        finally
        {
            _suppressNavigation = false;
        }

        _currentScreenKey = key;
        CurrentView = view;
    }

    [RelayCommand]
    private void Navigate(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        var match = SidebarItems.FirstOrDefault(i => i.Key == key);
        if (match is not null) SelectedNav = match;
    }

    [RelayCommand]
    private void Logout() => LogoutRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ToggleTheme()
    {
        AllamErp.Wpf.Theme.ThemeService.Toggle();
        IsDark = AllamErp.Wpf.Theme.ThemeService.IsDark;
    }

    public void ShowToast(string message) => ToastRequested?.Invoke(this, message);
}

public sealed record NavItem(string Key, string Title, string Icon = "\uE8A5", string? Badge = null)
{
    public bool HasBadge => !string.IsNullOrWhiteSpace(Badge);
}
