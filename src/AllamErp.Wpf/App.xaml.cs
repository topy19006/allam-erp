using System.IO;
using System.Windows;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views;
using AllamErp.Wpf.Views.Screens;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace AllamErp.Wpf;

public partial class App : System.Windows.Application
{
    private IHost? _host;

    public static IServiceProvider Services =>
        ((App)Current)._host?.Services ?? throw new InvalidOperationException("host is not started");

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            var builder = Host.CreateApplicationBuilder();

            var logFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP", "logs");
            Directory.CreateDirectory(logFolder);
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                .WriteTo.File(Path.Combine(logFolder, "allam-erp-.log"), rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 14, shared: true)
                .CreateLogger();
            builder.Logging.ClearProviders();
            builder.Logging.AddSerilog(Log.Logger, dispose: true);
            builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"),
                optional: false, reloadOnChange: false);

            // A machine or a CI runner can override the connection without editing the shipped file.
            var connectionString = Environment.GetEnvironmentVariable("ALLAM_ERP_CONNECTION")
                                   ?? builder.Configuration.GetConnectionString("Default")
                                   ?? throw new InvalidOperationException("connection string 'Default' is missing");

            builder.Services.AddAllamErpInfrastructure(connectionString);
            RegisterUiServices(builder.Services);

            _host = builder.Build();
            await _host.StartAsync();

            await EnsureDatabaseAsync();

            var login = _host.Services.GetRequiredService<LoginWindow>();
            MainWindow = login;
            login.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"تعذر تشغيل البرنامج:\n{ex.Message}", "علام للطباعة", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private static void RegisterUiServices(IServiceCollection services)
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

        services.AddTransient<AccountingViewModel>();
        services.AddTransient<SalesViewModel>();
        services.AddTransient<DashboardView>();
        services.AddTransient<PartiesView>();
        services.AddTransient<ItemsView>();
        services.AddTransient<StockView>();
        services.AddTransient<PurchasesView>();
        services.AddTransient<ProductionView>();
        services.AddTransient<ProductionLogView>();
        services.AddTransient<PrintingView>();
        services.AddTransient<SalesView>();
        services.AddTransient<EmployeesView>();
        services.AddTransient<PayrollView>();
        services.AddTransient<AccountingView>();
        services.AddTransient<ReportsView>();
        services.AddTransient<SettingsView>();
    }

    private async Task EnsureDatabaseAsync()
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (db.Database.GetMigrations().Any())
            await db.Database.MigrateAsync();
        else
            await db.Database.EnsureCreatedAsync();

        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            await _host.StopAsync(TimeSpan.FromSeconds(3));
            _host.Dispose();
        }

        base.OnExit(e);
    }
}
