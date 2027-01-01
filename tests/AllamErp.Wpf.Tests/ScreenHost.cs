using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Windows.Threading;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Licensing;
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
    private readonly string _licensePath = Path.Combine(Path.GetTempPath(), $"allam-wpf-{Guid.NewGuid():N}-license.dat");
    private readonly ServiceProvider _provider;

    public ScreenHost(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        services.AddAllamErpUi();

        // عزل الترخيص عن الجهاز: المخزن الافتراضي بيقرا علامة «الجهاز ده اتفعّل قبل كده» من
        // ريجستري ويندوز (HKLM ثم HKCU) — وده حالة على مستوى الجهاز مش العملية. مشروع
        // الاختبارات التاني (تكامل) بيفعّل ترخيص بمخزن العلامات الحقيقي، فبيسيب العلامة دي،
        // وبعدها أي مضيف شاشات بيقراها وملف الترخيص بتاعه مش موجود → «متفعّل قبل كده وملفه
        // اتمسح» → بوابة الترخيص في AppDbContext تقفل الكتابة، وأي تست بيحفظ (زي ترتيب كروت
        // الرئيسية) يقع بـLicenseWriteBlockedException من غير أي علاقة بالترخيص.
        // كمان المسار الافتراضي للملف بيبقى مجلد الـtemp المشترك بين كل المضيفين.
        // الحل: مخزن خاص بالمضيف — مسار فريد + علامات في الذاكرة، زي ما مضيف التكامل بيعمل.
        services.AddSingleton(_ =>
        {
            var store = new LicenseRecordStore(_licensePath,
                new AesGcmLicenseRecordProtector(RandomNumberGenerator.GetBytes(32)));
            store.MarkerStore = new InMemoryMarkerStore();
            return store;
        });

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
        foreach (var path in new[]
                 {
                     _path, _licensePath, _licensePath + ".marker", _licensePath + ".trial",
                     _licensePath + ".trialmarker"
                 })
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
        }
    }

    /// <summary>علامات الجهاز في الذاكرة: كل مضيف بيبقى مستقل، ومفيش حالة بتتسرب للريجستري.</summary>
    private sealed class InMemoryMarkerStore : ILicenseMarkerStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public string? Get(string name) => _values.TryGetValue(name, out var value) ? value : null;

        public void Set(string name, string value) => _values[name] = value;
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
                // أي XAML فيه {StaticResource AppFont} محتاج موارد الثيم قبل ما يتحمل،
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
