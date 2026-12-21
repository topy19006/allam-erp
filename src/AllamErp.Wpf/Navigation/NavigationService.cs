using System.Windows;
using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation;

/// <summary>One navigation service for the whole shell. Screens are resolved from DI by key.</summary>
public sealed class NavigationService
{
    private readonly IServiceProvider _services;

    public NavigationService(IServiceProvider services) => _services = services;

    public static IReadOnlyDictionary<string, Type> Screens { get; } = new Dictionary<string, Type>
    {
        ["Dashboard"] = typeof(DashboardView),
        ["Parties"] = typeof(PartiesView),
        ["Items"] = typeof(ItemsView),
        ["Stock"] = typeof(StockView),
        ["Purchases"] = typeof(PurchasesView),
        ["Production"] = typeof(ProductionView),
        ["ProductionLog"] = typeof(ProductionLogView),
        ["Printing"] = typeof(PrintingView),
        ["Sales"] = typeof(SalesView),
        ["Invoice"] = typeof(InvoiceView),
        ["Silk"] = typeof(SilkScreenView),
        ["SilkJob"] = typeof(SilkJobFormView),
        ["SilkTicket"] = typeof(SilkTicketView),
        ["SilkReceipt"] = typeof(SilkReceiptView),
        ["FinancialReport"] = typeof(FinancialReportView),
        ["StagePayments"] = typeof(StagePaymentsView),
        ["Employees"] = typeof(EmployeesView),
        ["Payroll"] = typeof(PayrollView),
        ["Accounting"] = typeof(AccountingView),
        ["Reports"] = typeof(ReportsView),
        ["Settings"] = typeof(SettingsView)
    };

    public FrameworkElement? Create(string key)
    {
        if (!Screens.TryGetValue(key, out var type)) return null;
        return _services.GetService(type) as FrameworkElement;
    }
}
