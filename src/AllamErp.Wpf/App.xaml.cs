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
            var configured = Environment.GetEnvironmentVariable("ALLAM_ERP_CONNECTION")
                             ?? builder.Configuration.GetConnectionString("Default");
            var connectionString = string.IsNullOrWhiteSpace(configured)
                ? DefaultSqliteConnection()
                : Environment.ExpandEnvironmentVariables(configured);

            builder.Services.AddAllamErpInfrastructure(connectionString);
            builder.Services.AddAllamErpUi();

            _host = builder.Build();
            await _host.StartAsync();

            await EnsureDatabaseAsync();

            // احترام إعدادات ويندوز: لو الأنيميشن مقفول، البرنامج بيشتغل بمدد صفر.
            AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
            System.Windows.SystemParameters.StaticPropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(System.Windows.SystemParameters.ClientAreaAnimation))
                    AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
            };

            // أي استثناء في الواجهة بيظهر بانر جوه الشاشة بدل MessageBox.
            DispatcherUnhandledException += (_, e) =>
            {
                var shellWindow = MainWindow as AllamErp.Wpf.Views.ShellWindow;
                if (shellWindow?.DataContext is AllamErp.Wpf.ViewModels.ShellViewModel shell)
                {
                    // بند ٦٠: تعارض تعديل ليه رسالة وزر خاص بيه بدل الاستثناء الخام.
                    if (e.Exception is AllamErp.Domain.Common.ConcurrencyConflictException)
                        shell.ShowConcurrencyConflict(shell.ReloadCurrentScreen);
                    else
                        shell.ShowError(e.Exception.Message);
                    e.Handled = true;
                }
            };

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

    /// <summary>Default local database: a SQLite file under the user's local app data.</summary>
    private static string DefaultSqliteConnection()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP");
        Directory.CreateDirectory(folder);
        return $"Data Source={Path.Combine(folder, "allam.db")}";
    }

    private async Task EnsureDatabaseAsync()
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // بند ٦٣: فحص إصدار القاعدة ونسخة أمان قبل أي ترقية — والرسالة بتقول خطوات الرجوع لو فشلت.
        var upgrader = scope.ServiceProvider.GetRequiredService<DatabaseUpgradeService>();
        var databasePath = db.Database.GetDbConnection().DataSource;
        var backupFolder = db.Database.IsSqlite()
            ? DatabaseUpgradeService.DefaultBackupFolder(databasePath)
            : null;
        var upgrade = await upgrader.UpgradeAsync(backupFolder);
        if (upgrade.IsFailure)
        {
            MessageBox.Show(upgrade.Error.Message, "ترقية قاعدة البيانات", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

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
