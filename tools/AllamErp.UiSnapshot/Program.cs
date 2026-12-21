using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using AllamErp.Wpf;
using AllamErp.Wpf.ViewModels;
using AllamErp.Wpf.Views;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AllamErp.UiSnapshot;

/// <summary>
/// Renders a real application screen to a PNG for review. It is a separate tool, never shipped with the
/// desktop app, so the product keeps no auto-login path. It uses a throw-away database with demo data.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception ex)
        {
            File.AppendAllText("snapshot.log", $"FAILED: {ex}{Environment.NewLine}");
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        var screen = ValueOf(args, "--screen") ?? "Accounting";
        var outFile = ValueOf(args, "--out") ?? $"{screen.ToLowerInvariant()}.png";
        var width = int.TryParse(ValueOf(args, "--width"), out var w) ? w : 1440;
        var height = int.TryParse(ValueOf(args, "--height"), out var h) ? h : 900;

        var connectionString = Environment.GetEnvironmentVariable("ALLAM_ERP_CONNECTION")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=AllamErpSnapshot;Trusted_Connection=True;TrustServerCertificate=True";

        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddAllamErpInfrastructure(connectionString);
        builder.Services.AddAllamErpUi();
        using var host = builder.Build();
        host.Start();

        PrepareAsync(host.Services).GetAwaiter().GetResult();

        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AllamErp;component/Themes/Colors.xaml")
        });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AllamErp;component/Themes/Styles.xaml")
        });

        var window = host.Services.GetRequiredService<ShellWindow>();
        window.Width = width;
        window.Height = height;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = 0;
        window.Top = 0;

        var shell = (ShellViewModel)window.DataContext;
        shell.NavigateCommand.Execute(screen);

        // The WPF dispatcher must own the app loop, otherwise the view models resume on a thread pool
        // thread and updating bound collections throws a cross-thread exception.
        var saved = false;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                var root = (FrameworkElement)window.Content;
                root.Measure(new Size(width, height));
                root.Arrange(new Rect(0, 0, width, height));
                root.UpdateLayout();

                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = File.Create(outFile))
                    encoder.Save(stream);

                saved = true;
            }
            finally
            {
                app.Shutdown(saved ? 0 : 1);
            }
        };

        window.Loaded += (_, _) => timer.Start();
        app.Run(window);

        File.AppendAllText("snapshot.log", $"FAILED: {ex}{Environment.NewLine}");
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        var screen = ValueOf(args, "--screen") ?? "Accounting";
        var outFile = ValueOf(args, "--out") ?? $"{screen.ToLowerInvariant()}.png";
        var width = int.TryParse(ValueOf(args, "--width"), out var w) ? w : 1440;
        var height = int.TryParse(ValueOf(args, "--height"), out var h) ? h : 900;

        var connectionString = Environment.GetEnvironmentVariable("ALLAM_ERP_CONNECTION")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=AllamErpSnapshot;Trusted_Connection=True;TrustServerCertificate=True";

        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddAllamErpInfrastructure(connectionString);
        builder.Services.AddAllamErpUi();
        using var host = builder.Build();
        host.Start();

        PrepareAsync(host.Services).GetAwaiter().GetResult();

        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AllamErp;component/Themes/Colors.xaml")
        });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AllamErp;component/Themes/Styles.xaml")
        });

        var window = host.Services.GetRequiredService<ShellWindow>();
        window.Width = width;
        window.Height = height;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = 0;
        window.Top = 0;
        window.Show();

        var shell = (ShellViewModel)window.DataContext;
        shell.NavigateCommand.Execute(screen);

        // let the screen load its data from the database
        for (var i = 0; i < 30; i++)
        {
            app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            Thread.Sleep(100);
        }

        var root = (FrameworkElement)window.Content;
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(outFile))
            encoder.Save(stream);

        File.AppendAllText("snapshot.log",
            $"{(saved ? "saved" : "failed")} {Path.GetFullPath(outFile)} ({width}x{height}) screen={screen}{Environment.NewLine}");
        return saved ? 0 : 1;
    }

    private static string? ValueOf(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static async Task PrepareAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (db.Database.GetMigrations().Any())
            await db.Database.MigrateAsync();
        else
            await db.Database.EnsureCreatedAsync();

        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var currentUser = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        currentUser.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "مدير النظام",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = Modules.All.ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });

        if (await db.Customers.AnyAsync()) return;

        var customer = new Customer
        {
            Code = "C-0001", Name = "ورشة النور للملابس", Phone = "01000000000",
            PaymentTermsDays = 30, CreatedAt = DateTime.UtcNow
        };
        var customer2 = new Customer
        {
            Code = "C-0002", Name = "براند ستريت وير", PaymentTermsDays = 15, CreatedAt = DateTime.UtcNow
        };
        db.Customers.AddRange(customer, customer2);
        await db.SaveChangesAsync();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var quote = await sales.CreateQuoteAsync(new QuoteRequest(customer.Id, today.AddDays(-6), today.AddDays(10),
            new[]
            {
                new SalesLineRequest(1, null, "طباعة سلك سكرين 3 ألوان", 500m, 12.5m, 0m, 14m),
                new SalesLineRequest(2, null, "شبلونة إضافية", 2m, 150m, 0m, 14m)
            }, DiscountKind.None, 0m, 0m, null));

        if (quote.IsSuccess)
        {
            await sales.CreateInvoiceAsync(new InvoiceRequest(customer.Id, today.AddDays(-5), null,
                Array.Empty<SalesLineRequest>(), DiscountKind.None, 0m, 0m, null,
                SourceQuoteId: quote.Value.Id));
        }

        await sales.CreateInvoiceAsync(new InvoiceRequest(customer2.Id, today.AddDays(-3), null,
            new[]
            {
                new SalesLineRequest(1, null, "تشغيل خياطة 200 قطعة", 200m, 35m, 0m, 14m),
                new SalesLineRequest(2, null, "تغليف", 200m, 1.5m, 0m, 14m)
            }, DiscountKind.Percent, 5m, 100m, "شحن"));

        var accounting = scope.ServiceProvider.GetRequiredService<AccountingService>();
        _ = accounting;
    }
}
