using System.IO;
using System.Windows;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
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
    private SingleInstanceLock? _instanceLock;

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

            // بند ٩: كلمة سر قاعدة البيانات قبل أي تشغيل — وبتتضاف لنص الاتصال.
            string? databasePassphrase = null;
            if (AllamErp.Infrastructure.ServiceCollectionExtensions.IsSqlite(connectionString))
            {
                var databasePath = SqliteDatabasePath(connectionString);
                var passwordWindow = new AllamErp.Wpf.Views.DatabasePasswordWindow(databasePath);
                if (passwordWindow.ShowDialog() != true)
                {
                    Shutdown(1);
                    return;
                }

                databasePassphrase = passwordWindow.Passphrase;
                // النسخ الاحتياطية بتتشفّر بنفس سر القاعدة، فالاستعادة محتاجة نفس الكلمة.
                AllamErp.Infrastructure.Backup.BackupCrypto.ExtraSecret = databasePassphrase;
                connectionString = AllamErp.Infrastructure.Security.DatabaseEncryption
                    .WithPassword(connectionString, databasePassphrase);
            }

            // بند ٢٣: نسخة واحدة بس على نفس قاعدة البيانات — رسالة عربية واضحة بدل تعارض SQLite.
            if (AllamErp.Infrastructure.ServiceCollectionExtensions.IsSqlite(connectionString))
            {
                var databasePath = SqliteDatabasePath(connectionString);
                var instance = SingleInstanceLock.Acquire(databasePath);
                if (instance.IsFailure)
                {
                    MessageBox.Show(instance.Error.Message, "علام للطباعة", MessageBoxButton.OK, MessageBoxImage.Warning);
                    Shutdown(1);
                    return;
                }

                _instanceLock = instance.Value;
            }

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

    /// <summary>مسار ملف قاعدة SQLite من نص الاتصال — ملف القفل بيتحط جنبه.</summary>
    private static string SqliteDatabasePath(string connectionString)
    {
        foreach (var part in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split('=', 2);
            if (pieces.Length != 2) continue;
            if (!pieces[0].Trim().Equals("Data Source", StringComparison.OrdinalIgnoreCase)) continue;
            return Environment.ExpandEnvironmentVariables(pieces[1].Trim());
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP", "allam.db");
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

        // SQLite has no SQL Server migrations: the file database is created from the model on first run.
        if (db.Database.IsSqlite() || !db.Database.GetMigrations().Any())
            await db.Database.EnsureCreatedAsync();
        else
            await db.Database.MigrateAsync();

        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _instanceLock?.Dispose();
        if (_host is not null)
        {
            await _host.StopAsync(TimeSpan.FromSeconds(3));
            _host.Dispose();
        }

        base.OnExit(e);
    }
}
