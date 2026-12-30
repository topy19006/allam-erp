namespace AllamErp.Shared;

/// <summary>Module keys used by RolePermissions and by the Application layer checks.</summary>
public static class Modules
{
    public const string Dashboard = "Dashboard";
    public const string Parties = "Parties";
    public const string Items = "Items";
    public const string Stock = "Stock";
    public const string Purchases = "Purchases";
    public const string Production = "Production";
    public const string ProductionLog = "ProductionLog";
    public const string Printing = "Printing";
    public const string Sales = "Sales";
    public const string Employees = "Employees";
    public const string Payroll = "Payroll";
    public const string Accounting = "Accounting";
    public const string Reports = "Reports";
    public const string Settings = "Settings";

    public static readonly string[] All =
    {
        Dashboard, Parties, Items, Stock, Purchases, Production, ProductionLog,
        Printing, Sales, Employees, Payroll, Accounting, Reports, Settings
    };
}

public enum PermissionAction
{
    View = 1,
    Create = 2,
    Edit = 3,
    Delete = 4,
    /// <summary>تصدير وطباعة: صلاحية مستقلة، اللي بيشوف الشاشة مش بالضرورة بيطلّع منها ملف.</summary>
    Export = 5
}

public static class SettingKeys
{
    public const string DefaultVatRatePct = "Vat.DefaultRatePct";
    public const string MinPrintingOrderQty = "Printing.MinOrderQty";
    /// <summary>جرامات الحبر للسم٢ عند التغطية الكاملة — مفتاح واحد للسلك سكرين وقسم فصل الألوان.</summary>
    public const string InkGramsPerCm2 = "Printing.InkGramsPerCm2";

    // ===== أسعار تجهيز الأفلام والشبلونات =====
    /// <summary>سعر الفيلم للشبلونة الواحدة — مشترك بين قسم الفصل وقسم السلك سكرين.</summary>
    public const string SeparationFilmCostPerScreen = "Separation.FilmCostPerScreen";
    /// <summary>سعر الإيمولشن للشبلونة الواحدة — مشترك بين قسم الفصل وقسم السلك سكرين.</summary>
    public const string SeparationEmulsionCostPerScreen = "Separation.EmulsionCostPerScreen";
    public const string AllowNegativeStock = "Stock.AllowNegative";
    public const string DeductDefectsFromWage = "Production.DeductDefectsFromWage";
    public const string CompanyName = "Company.Name";
    public const string CompanyTaxNo = "Company.TaxRegNo";
    public const string CompanyCommercialRegNo = "Company.CommercialRegNo";
    public const string CompanyPhone = "Company.Phone";
    public const string CompanyEmail = "Company.Email";
    public const string CompanyAddress = "Company.Address";
    public const string CompanyWebsite = "Company.Website";
    public const string CompanyManager = "Company.Manager";
    public const string InventoryValuationMethod = "Stock.ValuationMethod";
    public const string BackupFolder = "Backup.Folder";
    public const string DesignFolder = "Files.DesignFolder";
    public const string CurrencySymbol = "Company.Currency";
    public const string CurrencyDecimals = "Company.CurrencyDecimals";
    public const string InvoiceHeader = "Company.InvoiceHeader";
    public const string FiscalYearStartMonth = "Fiscal.StartMonth";
    public const string WeekendDay = "HR.WeekendDay";
    public const string OvertimeFactor = "HR.OvertimeFactor";
    public const string MaxAbsenceDays = "HR.MaxAbsenceDays";
    public const string MinMarginPct = "Sales.MinMarginPct";
    /// <summary>حد الخصم الافتراضي لأي دور مالهوش قاعدة خصم خاصة (نسبة من إجمالي البنود قبل الخصم).</summary>
    public const string DefaultDiscountLimitPct = "Sales.DefaultDiscountLimitPct";
    /// <summary>قاعدة توزيع التكلفة المشتركة على الأقسام: revenue أو hours.</summary>
    public const string DepartmentCostBasis = "Reports.DepartmentCostBasis";
    public const string PaperSize = "Print.PaperSize";
    public const string BackupFrequency = "Backup.Frequency";
    public const string BackupKeepCount = "Backup.KeepCount";

    // ===== المبيعات والعملاء =====
    /// <summary>أيام سماح افتراضية بعد الاستحقاق قبل اعتبار العميل متأخر.</summary>
    public const string CreditGraceDays = "Sales.CreditGraceDays";
    /// <summary>منع البيع للعميل المتأخر أوتوماتيك.</summary>
    public const string BlockOverdueCustomers = "Sales.BlockOverdueCustomers";
    /// <summary>فاتورة فوق المبلغ ده تحتاج موافقة قبل الترحيل (٠ = مقفول).</summary>
    public const string InvoiceApprovalThreshold = "Sales.InvoiceApprovalThreshold";
    /// <summary>أقل قيمة فاتورة مسموحة (٠ = بدون حد).</summary>
    public const string MinInvoiceTotal = "Sales.MinInvoiceTotal";
    /// <summary>يوم الشهر اللي بتتبعت فيه كشوف الحساب.</summary>
    public const string StatementDayOfMonth = "Sales.StatementDayOfMonth";
    /// <summary>أيام التذكير قبل التحصيل — مفصولة بفاصلة (٣٠،٦٠،٩٠).</summary>
    public const string CollectionReminderDays = "Sales.CollectionReminderDays";

    // ===== الموظفون والرواتب =====
    public const string AnnualLeaveDays = "HR.AnnualLeaveDays";
    /// <summary>سقف الإجازة المرضية في السنة (٠ = مفيش سقف مسجل).</summary>
    public const string SickLeaveDays = "HR.SickLeaveDays";
    public const string MaxCarryForwardDays = "HR.MaxCarryForwardDays";
    public const string OvertimeRoundingMinutes = "HR.OvertimeRoundingMinutes";
    public const string ContractAlertDays = "HR.ContractAlertDays";
    /// <summary>تشغيل ضريبة كسب العمل في المسير.</summary>
    public const string IncomeTaxEnabled = "Payroll.IncomeTaxEnabled";
    /// <summary>الإعفاء الشخصي السنوي بالجنيه.</summary>
    public const string PersonalExemptionAnnual = "Payroll.PersonalExemptionAnnual";
    public const string SocialInsuranceEnabled = "Payroll.SocialInsuranceEnabled";
    public const string EmployeeInsurancePct = "Payroll.EmployeeInsurancePct";
    public const string EmployerInsurancePct = "Payroll.EmployerInsurancePct";
    public const string InsurableMinWage = "Payroll.InsurableMinWage";
    public const string InsurableMaxWage = "Payroll.InsurableMaxWage";
    /// <summary>معامل مكافأة نهاية الخدمة: شهور عن كل سنة في أول ٥ سنين وبعدها.</summary>
    public const string EndOfServiceFirst5Months = "Payroll.EndOfServiceFirst5Months";
    public const string EndOfServiceAfter5Months = "Payroll.EndOfServiceAfter5Months";
    /// <summary>عدد ساعات الشهر لحساب ساعة الإضافي.</summary>
    public const string MonthlyWorkHours = "Payroll.MonthlyWorkHours";
    /// <summary>القسم اللي تكلفة عمالته تتغذى منها حاسبة التكلفة.</summary>
    public const string LabourDepartment = "Costing.LabourDepartment";
    /// <summary>الأسود آخر لون في البرس (قاعدة المصنع) — اقفلها لو الشغلانة عايزة ترتيب تاني.</summary>
    public const string SilkBlackLast = "Printing.SilkBlackLast";
}
