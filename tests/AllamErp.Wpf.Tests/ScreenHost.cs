using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// مضيف اختبار زي اللي الشاشات بتشتغل جواه: نطاق DI على قاعدة SQLite مؤقتة مبذورة،
/// وثريد STA بمالك Dispatcher — عشان أي حاجة بتلمس ObservableCollection متربط بـCollectionView
/// تتحاكم بنفس قواعد الشاشة الحقيقية.
/// </summary>
public sealed class ScreenHost : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-wpf-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;

    public ScreenHost(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        services.AddAllamErpUi();
        configure?.Invoke(services);
        _provider = services.BuildServiceProvider();

        using var scope = _provider.CreateScope();
        var user = scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "محمد علام",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
    }

    public IServiceScope CreateScope() => _provider.CreateScope();

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }
}

/// <summary>ثريد واجهة حقيقي للاختبار: STA + Dispatcher، مع مضخة رسائل بنستخدمها لحد ما المهمة تخلص.</summary>
public static class UiTestThread
{
    public static void Run(Action action, int timeoutSeconds = 120)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                // أي XAML فيه {StaticResource AppFont} محتاج موارد الثيم قبل ما يتحمّل،
                // ومش مضمون إن اختبار تاني حمّلها قبله.
                WpfThemeResources.Ensure();
                action();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        if (!thread.Join(TimeSpan.FromSeconds(timeoutSeconds)))
            throw new TimeoutException("الشاشة ما خلصتش في الوقت المسموح");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>بتلف رسايل الـDispatcher لحد ما المهمة تخلص — زي لفة الواجهة في التطبيق.</summary>
    public static void PumpUntil(Dispatcher dispatcher, Task task, int timeoutSeconds = 60)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            var frame = new DispatcherFrame();
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }

        if (!task.IsCompleted) throw new TimeoutException("المهمة ما خلصتش في الوقت المسموح");
    }
}
