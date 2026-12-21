using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views;
using AllamErp.Wpf.Views.Screens;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf;

/// <summary>Registers every window, screen and view model of the desktop app.</summary>
public static class UiRegistration
{
    public static IServiceCollection AddAllamErpUi(this IServiceCollection services)
    {
        services.AddSingleton<NavigationService>();

        services.AddTransient<LoginViewModel>();
        services.AddTransient<LoginWindow>();
        services.AddTransient<ActivationViewModel>();
        services.AddTransient<ActivationWindow>();
        services.AddTransient<ChangePasswordViewModel>();
        services.AddTransient<ChangePasswordWindow>();
        services.AddTransient<ShellViewModel>();
        services.AddTransient<ShellWindow>();

        services.AddTransient<DashboardViewModel>();
        services.AddTransient<InventoryViewModel>();
        services.AddTransient<AccountingViewModel>();
        services.AddTransient<SalesViewModel>();
        services.AddTransient<InvoiceViewModel>();
        services.AddTransient<SilkScreenViewModel>();
        services.AddTransient<SilkJobFormViewModel>();
        services.AddTransient<SilkTicketViewModel>();
        services.AddTransient<SilkReceiptViewModel>();
        services.AddTransient<FinancialReportViewModel>();
        services.AddTransient<ProductionLogViewModel>();
        services.AddTransient<PayrollViewModel>();
        services.AddTransient<StagePaymentsViewModel>();
        services.AddTransient<StockViewModel>();
        services.AddTransient<PrintingViewModel>();
        services.AddTransient<ProductionViewModel>();
        services.AddTransient<PurchasesViewModel>();
        services.AddTransient<ReportsViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<PartiesViewModel>();
        services.AddTransient<EmployeesViewModel>();

        services.AddTransient<DashboardView>();
        services.AddTransient<PartiesView>();
        services.AddTransient<ItemsView>();
        services.AddTransient<StockView>();
        services.AddTransient<PurchasesView>();
        services.AddTransient<ProductionView>();
        services.AddTransient<ProductionLogView>();
        services.AddTransient<PrintingView>();
        services.AddTransient<SalesView>();
        services.AddTransient<InvoiceView>();
        services.AddTransient<SilkScreenView>();
        services.AddTransient<SilkJobFormView>();
        services.AddTransient<SilkTicketView>();
        services.AddTransient<SilkReceiptView>();
        services.AddTransient<FinancialReportView>();
        services.AddTransient<EmployeesView>();
        services.AddTransient<PayrollView>();
        services.AddTransient<StagePaymentsView>();
        services.AddTransient<AccountingView>();
        services.AddTransient<ReportsView>();
        services.AddTransient<SettingsView>();

        return services;
    }
}
