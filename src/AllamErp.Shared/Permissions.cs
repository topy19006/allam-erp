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
    Delete = 4
}

public static class SettingKeys
{
    public const string DefaultVatRatePct = "Vat.DefaultRatePct";
    public const string MinPrintingOrderQty = "Printing.MinOrderQty";
    public const string AllowNegativeStock = "Stock.AllowNegative";
    public const string DeductDefectsFromWage = "Production.DeductDefectsFromWage";
    public const string CompanyName = "Company.Name";
    public const string CompanyTaxNo = "Company.TaxRegNo";
    public const string BackupFolder = "Backup.Folder";
    public const string DesignFolder = "Files.DesignFolder";
    public const string CurrencySymbol = "Company.Currency";
}
