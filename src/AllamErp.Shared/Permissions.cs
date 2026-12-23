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
    public const string PaperSize = "Print.PaperSize";
    public const string BackupFrequency = "Backup.Frequency";
    public const string BackupKeepCount = "Backup.KeepCount";
}
