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
    /// <summary>مجلد السجل — بيتعرض في بانر الخطأ عشان المستخدم يلاقي التفاصيل بنفسه.</summary>
    public static string LogFolder { get; private set; } = string.Empty;

    private IHost? _host;
    private SingleInstanceLock? _instanceLock;

    /// <summary>
    /// أداة اللقطات بتبني الـhost بتاعها بنفسها (مش بتمر على <see cref="OnStartup"/>)، فبتقول
    /// للتطبيق يقرا من الـprovider بتاعها. داخلي ومتاح للأداة بـInternalsVisibleTo — مش سطح عام.
    /// </summary>
    private static IServiceProvider? _externalHost;

    internal static void UseExternalHost(IServiceProvider provider) => _externalHost = provider;

    public static IServiceProvider Services =>
        _externalHost
        ?? ((App)Current)._host?.Services
        ?? throw new InvalidOperationException("host is not started");

    protected override async void OnStartup(StartupEventArgs e)
    {
        // أول سطر: بداية قياس الإقلاع — من هنا لحد «الشاشة جاهزة» كل لحظة بتتسجل في السجل.
        AllamErp.Wpf.Services.StartupTrace.Start();

        base.OnStartup(e);

        // الوضع الفاتح/الغامق قبل ما أي نافذة تفتح: الاختيار المحفوظ، وإلا يتبع ويندوز.
        AllamErp.Wpf.Theme.ThemeManager.Initialize();
        AllamErp.Wpf.Services.StartupTrace.Mark("theme");

        // الكولتور هو اللي بيحدد ترتيب يوم/شهر/سنة في DatePicker (مش Language)،
        // فبنثبته قبل أي واجهة عشان التواريخ تطلع يوم/شهر/سنة على أي جهاز.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture =
            new System.Globalization.CultureInfo("ar-EG");
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture =
            new System.Globalization.CultureInfo("ar-EG");

        // كل نافذة بتفتح بحركة دخول خفيفة (تلاشي + تكبير من ٠.٩٦).
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) =>
            {
                if (s is Window w) Theme.MotionEngine.WindowIn(w);
            }));

        // حركة ضمنية على كل عنصر تفاعلي (أزرار/صفوف/عناصر قوائم) — نفس الفكرة،
        // من غير ما أي شاشة تتعدّل ومن غير ستايل ضمني يطير ستايلات Controls.xaml.
        Theme.ImplicitMotion.Install();

        // Enter على كومبو مقفول بيفتح القايمة (بدل ما يطلع للزر الافتراضي ويحفظ الفورم).
        Controls.ComboKeys.Install();

        // وضع لقطات الشاشات: بيرسم الشاشات على طول من غير قاعدة بيانات ولا تسجيل دخول.
        if (ScreenshotMode.TryRun(e.Args))
        {
            Shutdown();
            return;
        }

        try
        {
            var builder = Host.CreateApplicationBuilder();

            var logFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP", "logs");
            Directory.CreateDirectory(logFolder);
            LogFolder = logFolder;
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
            // بند ٢٠٠: وضع التدريب بيفتح على قاعدة تجريبية منفصلة، وقاعدة الشغل مش بتتلمس.
            var configured = AllamErp.Wpf.Services.TrainingMode.ConnectionOverride
                             ?? Environment.GetEnvironmentVariable("ALLAM_ERP_CONNECTION")
                             ?? builder.Configuration.GetConnectionString("Default");
            var connectionString = string.IsNullOrWhiteSpace(configured)
                ? DefaultSqliteConnection()
                : Environment.ExpandEnvironmentVariables(configured);

            // مكان القاعدة الفعلي بيتسجل للعرض في الإعدادات (قبل أي فتح للقاعدة).
            AllamErp.Infrastructure.Security.DatabaseLocation.Configure(connectionString);

            // بند ٩: كلمة سر قاعدة البيانات قبل أي تشغيل — وبتتضاف لنص الاتصال.
            string? databasePassphrase = null;
            if (AllamErp.Infrastructure.ServiceCollectionExtensions.IsSqlite(connectionString))
            {
                var databasePath = SqliteDatabasePath(connectionString);

                // قاعدة على فولدر مشترك (شبكة) = تلف بيانات مش رسالة خطأ. بنرفض قبل أي فتح،
                // وقبل شاشة كلمة السر، عشان المستخدم مايدخلش كلمة السر على مسار غلط.
                var placement = AllamErp.Infrastructure.Security.SqlitePlacement
                    .EnsureLocalOnly(AllamErp.Infrastructure.Security.SqlitePlacement.PathFrom(connectionString)
                                     ?? databasePath);
                if (placement.IsFailure)
                {
                    MessageBox.Show(placement.Error.Message, "علام تكستايل — مكان قاعدة البيانات",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    Shutdown(1);
                    return;
                }

                // المثبّت بيكتب firstrun.json فيه كلمة سر القاعدة اللي ولّدها. أول تشغيل على
                // قاعدة لسه مش موجودة: بنستخدمها ونروح على شاشة كود الاسترجاع بس.
                var firstRunSeed = AllamErp.Wpf.Services.FirstRunSeed.Load();
                var seededPassphrase = firstRunSeed is not null && !File.Exists(databasePath)
                    ? firstRunSeed.DatabasePassphrase
                    : null;

                var passwordWindow = new AllamErp.Wpf.Views.DatabasePasswordWindow(databasePath, seededPassphrase);
                // ملخص لحد شاشة كلمة السر: ده أول حاجة المستخدم بيشوفها بعد الدبل كليك،
                // وفي CI (من غير تفاعل) هو آخر رقم ممكن نقراه.
                AllamErp.Wpf.Services.StartupTrace.Complete("password");
                if (passwordWindow.ShowDialog() != true)
                {
                    Shutdown(1);
                    return;
                }

                databasePassphrase = passwordWindow.Passphrase;
                // كلمة سر القاعدة بتتسجل للحالات القديمة، وكلمة سر النسخ بقت مستقلة عنها
                // (بتتولد مرة وتتخزن مشفّرة) عشان النسخة تفتح على جهاز تاني أو بعد تغيير كلمة السر.
                AllamErp.Infrastructure.Backup.BackupCrypto.ExtraSecret = databasePassphrase;
                AllamErp.Infrastructure.Backup.BackupCrypto.Passphrase =
                    AllamErp.Infrastructure.Backup.BackupKeyStore.LoadOrCreate(
                        AllamErp.Infrastructure.Backup.BackupKeyStore.PathFor(databasePath));
                connectionString = AllamErp.Infrastructure.Security.DatabaseEncryption
                    .WithPassword(connectionString, databasePassphrase);
            }

            // بند ٢٣: نسخة واحدة بس على نفس قاعدة البيانات — رسالة عربية واضحة بدل تعارض SQLite.
            if (AllamErp.Infrastructure.ServiceCollectionExtensions.IsSqlite(connectionString))
            {
                var lockPath = SqliteDatabasePath(connectionString);
                var instance = SingleInstanceLock.Acquire(lockPath);
                if (instance.IsFailure)
                {
                    MessageBox.Show(instance.Error.Message, "علام تكستايل", MessageBoxButton.OK, MessageBoxImage.Warning);
                    Shutdown(1);
                    return;
                }

                _instanceLock = instance.Value;
            }

            builder.Services.AddAllamErpInfrastructure(connectionString);
            builder.Services.AddAllamErpUi();

            // فحص النطاقات وقت البناء: أي خدمة Scoped بتتحقن في Singleton (captive dependency)
            // بتفشّل التشغيل فورًا بدل ما تظهر كبانر خطأ عشوائي في شاشة بعد ساعة.
            builder.ConfigureContainer(new Microsoft.Extensions.DependencyInjection.DefaultServiceProviderFactory(
                new Microsoft.Extensions.DependencyInjection.ServiceProviderOptions
                {
                    ValidateScopes = true,
                    ValidateOnBuild = true
                }));
            // فحص ملكية العمر قبل بناء الـHost: Singleton بياخد Scoped = DbContext عايش للأبد
            // وبيتصادم مع كل قراءة تانية (ده اللي كان بيحصل مع IdleSessionService).
            var captives = AllamErp.Wpf.Services.LifetimeGuard.FindCaptiveDependencies(builder.Services);
            if (captives.Count > 0)
            {
                foreach (var captive in captives) Log.Error("captive dependency: {Detail}", captive);
#if DEBUG
                throw new InvalidOperationException("captive dependency: " + string.Join("; ", captives));
#endif
            }

            _host = builder.Build();

            // ترتيب مقصود: القاعدة تتوجد وتترقّى **قبل** ما الـhost يبدأ.
            // الخدمات الخلفية بتقرا إعدادات من الجدول في StartAsync (IdleSessionService بيقرا
            // دقايق الخمول)، فلو بدأنا الـhost الأول على قاعدة جديدة أو قديمة ناقصة، أول استعلام
            // بيرجع «no such table: AppSettings» — والخدمة كانت بتبلع الخطأ في صمت.
            await EnsureDatabaseAsync();
            AllamErp.Wpf.Services.StartupTrace.Mark("db");

            await _host.StartAsync();
            AllamErp.Wpf.Services.StartupTrace.Mark("host");

            // ترويسة التصدير (Excel/PDF/Word): نفس بيانات الشركة اللي الفواتير بتقراها من الإعدادات،
            // مش اسم وعنوان مكتوبين في الكود. الخانة اللي إعدادها فاضي بتفضل فاضية.
            var exportHeaderLogger = _host.Services.GetService<ILoggerFactory>()?.CreateLogger("ExportHeader");
            try
            {
                var settingsCache = _host.Services.GetService(typeof(AllamErp.Application.Abstractions.ISettingsCache))
                    as AllamErp.Application.Abstractions.ISettingsCache;
                var scopes = _host.Services.GetRequiredService<IServiceScopeFactory>();

                string? ReadCompanySetting(string key)
                {
                    if (settingsCache is not null && settingsCache.TryGet(key, out var cached)) return cached;
                    try
                    {
                        // قراءة متزامنة على الأقل مرة واحدة لكل مفتاح، وبعدها بتيجي من الكاش.
                        using var scope = scopes.CreateScope();
                        var settings = scope.ServiceProvider.GetRequiredService<AllamErp.Application.Services.SettingsService>();
                        var value = settings.GetAsync(key, CancellationToken.None).GetAwaiter().GetResult();
                        settingsCache?.Set(key, value);
                        return value;
                    }
                    catch (Exception ex)
                    {
                        // مفتاح واحد مش مقروء: الخانة بتفضل فاضية، والسبب بيتسجّل —
                        // عشان ترويسة ناقصة على مستند عميل تبقى معروفة المصدر مش لغز.
                        exportHeaderLogger?.LogWarning(ex,
                            "export.header_key_unreadable — تعذّرت قراءة إعداد {SettingKey} لترويسة التصدير", key);
                        return null;
                    }
                }

                AllamErp.Infrastructure.Reporting.ExportHeader.Resolver =
                    () => AllamErp.Infrastructure.Reporting.ExportHeader.FromSettings(ReadCompanySetting);
            }
            catch (Exception ex)
            {
                // مفيش إعدادات = الترويسة الافتراضية زي الأول، مش عطل يشيل البرنامج — بس مش صامت.
                exportHeaderLogger?.LogWarning(ex,
                    "export.header_unreadable — تعذّرت قراءة بيانات الشركة لترويسة التصدير؛ الترويسة الافتراضية مستخدمة");
            }

            // بند ١٩٤: واجهة التكامل المحلية (localhost) — بتفتح بس لو مفعّلة في الإعدادات.
            try
            {
                await _host.Services.GetRequiredService<AllamErp.Infrastructure.Integrations.LocalApiHostedService>()
                    .StartAsync(CancellationToken.None);
            }
            catch
            {
                // منفذ مشغول أو إعداد غلط مايمنعش تشغيل البرنامج
            }

            // احترام إعدادات ويندوز: لو الأنيميشن مقفول، البرنامج بيشتغل بمدد صفر.
            AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
            System.Windows.SystemParameters.StaticPropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(System.Windows.SystemParameters.ClientAreaAnimation))
                    AllamErp.Wpf.Theme.ThemeService.ApplyMotion();
            };

            // أي استثناء في الواجهة بيظهر بانر جوه الشاشة برسالة عربية + رقم مرجعي (بند ١٩٧)،
            // والتفاصيل التقنية بتتسجل في سجل الأخطاء بس.
            DispatcherUnhandledException += (_, e) =>
            {
                var friendly = AllamErp.Application.Services.FriendlyErrors.Describe(e.Exception, "Shell");
                Log.Error(e.Exception, "UI exception {Reference}", friendly.Reference);
                _ = LogErrorAsync(friendly);

                var shellWindow = MainWindow as AllamErp.Wpf.Views.ShellWindow;
                if (shellWindow?.DataContext is AllamErp.Wpf.ViewModels.ShellViewModel shell)
                {
                    // بند ٦٠: تعارض تعديل ليه رسالة وزر خاص بيه بدل الاستثناء الخام.
                    if (e.Exception is AllamErp.Domain.Common.ConcurrencyConflictException)
                        shell.ShowConcurrencyConflict(shell.ReloadCurrentScreen);
                    else
                    {
                        shell.ShowError(friendly.Display);
                        // البانر جوه الشاشة ممكن يتشاف لحظة ويروح؛ الإشعار بيفضل في المركز
                        // لحد ما المستخدم يقفله، ومعه المرجع اللي يتكلم بيه.
                        AllamErp.Wpf.Services.SessionAlerts.PublishFailure("العملية اللي كنت بتعملها", friendly.Reference);
                    }
                    e.Handled = true;
                }
            };

            // بوابة القفل: لو الاشتراك خلص، البرنامج كله بيقف — مفيش شاشة تانية بتفتح.
            // الشاشة دي مالهاش مخرج غير التفعيل الناجح (Esc و Alt+F4 مبلوعين، والإغلاق ملغي).
            using (var licenseScope = _host.Services.CreateScope())
            {
                var license = licenseScope.ServiceProvider.GetRequiredService<AllamErp.Application.Abstractions.ILicenseService>();
                if (license.IsReadOnly)
                {
                    var lockWindow = new AllamErp.Wpf.Views.LicenseLockWindow(
                        license, _host.Services.GetRequiredService<IServiceScopeFactory>());
                    lockWindow.ShowDialog();
                    if (license.IsReadOnly)
                    {
                        Shutdown(0);
                        return;
                    }
                }
            }

            var login = _host.Services.GetRequiredService<LoginWindow>();
            MainWindow = login;
            login.Show();
            AllamErp.Wpf.Services.StartupTrace.Complete("login");

            // حارس الترخيص: البرنامج بيفضل مفتوح بالساعات، فلو الاشتراك خلص وهو شغال
            // الشاشة لازم تطلع لوحدها. بيتأكد كل دقيقة، والشاشة بتفتح فوق الشغل من غير ما تقفله.
            AllamErp.Wpf.Services.LicenseLockWatcher.Start(_host.Services.GetRequiredService<IServiceScopeFactory>());

            // بند ٨٣: الفحوصات الثقيلة بتتنفذ في الخلفية بعد ما البرنامج يفتح، مش في وش المستخدم.
            StartMaintenance();

            // فحص السيريال السحابي في الخلفية (أول مرة بعد ٢٠ ثانية، وبعد كده كل ٦ ساعات).
            // فشل الشبكة مش بيأثر على الترخيص المحلي: «السيرفر مش موجود» مش «السيرفر رفض».
            if (_host.Services.GetService<ILoggerFactory>() is { } loggerFactory)
            {
                AllamErp.Wpf.Services.CloudLicenseMonitor.Start(
                    _host.Services.GetRequiredService<IServiceScopeFactory>(),
                    loggerFactory.CreateLogger("License"));
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"تعذر تشغيل البرنامج:\n{AllamErp.Application.Services.FriendlyErrors.Message(ex)}", "علام تكستايل", MessageBoxButton.OK, MessageBoxImage.Error);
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

    /// <summary>تسجيل خطأ الواجهة في قاعدة البيانات عشان يظهر في شاشة حالة النظام وملف الدعم.</summary>
    private async Task LogErrorAsync(AllamErp.Application.Services.FriendlyError friendly)
    {
        try
        {
            using var scope = _host!.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AppErrorLogs.Add(new AllamErp.Domain.Entities.AppErrorLog
            {
                At = DateTime.UtcNow,
                Screen = "Shell",
                Message = friendly.Message,
                Detail = friendly.Technical,
                MachineName = Environment.MachineName
            });
            await db.SaveChangesAsync();
        }
        catch (Exception)
        {
            // لو القاعدة نفسها هي المشكلة، السجل النصي (Serilog) فيه التفاصيل
        }
    }

    /// <summary>
    /// الصيانة في الخلفية: فحص الصحة والفهارس عند الإقلاع، والنسخة المجدولة كل نص ساعة،
    /// والتنظيف الأسبوعي مرة كل أسبوع — من غير ما تعطّل الشغل (بند ٨٣ و٩٠ و١٧٨).
    /// </summary>
    private void StartMaintenance()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = _host!.Services.CreateScope();
                var maintenance = scope.ServiceProvider
                    .GetRequiredService<AllamErp.Infrastructure.Services.MaintenanceService>();
                var report = await maintenance.RunStartupAsync();
                Log.Information("startup maintenance: {Summary}", report.Summary);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "startup maintenance failed");
            }
        });

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        timer.Tick += async (_, _) =>
        {
            try
            {
                using var scope = _host!.Services.CreateScope();
                var maintenance = scope.ServiceProvider
                    .GetRequiredService<AllamErp.Infrastructure.Services.MaintenanceService>();

                await maintenance.RunDueBackupAsync();
                if (DateTime.Now.Hour == 3) await maintenance.RunDailyAsync();
                if (DateTime.Now.DayOfWeek == DayOfWeek.Saturday && DateTime.Now.Hour == 4)
                    await maintenance.RunWeeklyAsync();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "scheduled maintenance failed");
            }
        };
        timer.Start();
    }

    /// <summary>Default local database: a SQLite file under the user's local app data.</summary>
    private static string DefaultSqliteConnection()
    {
        // مكان البيانات: مشترك للجهاز كله لو المثبّت عمله بصلاحية مدير، وإلا مجلد المستخدم.
        // الفرق مهم: قبل كده كان دايمًا مجلد المستخدم، فكل حساب ويندوز كان بيشوف قاعدة فاضية.
        var choice = AllamErp.Infrastructure.Security.DataFolderResolver.Resolve(
            AllamErp.Infrastructure.Security.DataFolderResolver.SharedFolder,
            AllamErp.Infrastructure.Security.DataFolderResolver.LocalFolder);

        Directory.CreateDirectory(choice.Folder);
        // بيانات في مجلد المستخدم (تثبيت غير مرفوع): بتتسجل في أثر التشغيل بدل تحذير على كل
        // فتح — التحذير الكامل بيظهر في الويزارد وقت التثبيت.
        if (!choice.IsShared) AllamErp.Wpf.Services.StartupTrace.Mark("data-folder:per-user");

        return $"Data Source={Path.Combine(choice.Folder, "allam.db")}";
    }

    private async Task EnsureDatabaseAsync()
    {
        using var scope = _host!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // بناء موديل EF بيحصل عند أول لمسة لـModel، وبياخد ~0.8-1 ثانية لـ188 كيان — يعني
        // حوالى نص الطريق لحد فتح القاعدة. بنقيسه لوحده عشان سطر startup summary يفرّق
        // بين «بناء الموديل» و«فتح/ترقية القاعدة»، بدل ما الاتنين يتلخموا في رقم db واحد.
        var modelWatch = System.Diagnostics.Stopwatch.StartNew();
        var modelEntities = db.Model.GetEntityTypes().Count();
        modelWatch.Stop();
        AllamErp.Wpf.Services.StartupTrace.Mark("model");
        Log.Information("startup model build {Milliseconds}ms entities={Entities}",
            modelWatch.ElapsedMilliseconds, modelEntities);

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

        // التحذيرات اللي المستخدم لازم يشوفها بنفسه بعد الترقية (مش في اللوج):
        // خلية مالية كانت نص مش رقم واتحوّلت لصفر — قيمة محاسبية اتغيّرت ولازم يعرف.
        if (upgrade.Value.Warnings is { Count: > 0 } warnings)
        {
            MessageBox.Show(
                "الترقية خلصت وقاعدتك شغالة زي ما هي، بس فيه حاجة محتاجة مراجعتك:\n\n" +
                string.Join("\n", warnings) +
                "\n\nالقيم دي كانت نص مش رقم في القاعدة القديمة، فاتسجلت صفر. راجع الكشوف اللي فوق قبل ما تعتمد أي أرقام.",
                "ترقية قاعدة البيانات — راجع القيم دي", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        // إغلاق البرنامج = الجلسة بتتقفل على القاعدة، مش تفضل «مفتوحة» لحد انتهاء الـheartbeat.
        try
        {
            var token = AllamErp.Application.Security.ActiveSession.Token;
            if (!string.IsNullOrWhiteSpace(token))
            {
                AllamErp.Application.Security.ActiveSession.Clear();
                using var sessionScope = Services.CreateScope();
                var sessions = sessionScope.ServiceProvider
                    .GetService(typeof(AllamErp.Application.Security.UserSessionService))
                    as AllamErp.Application.Security.UserSessionService;
                if (sessions is not null) await sessions.EndAsync(token, "إغلاق البرنامج");
            }
        }
        catch (Exception)
        {
            // قفل الجلسة مش حرج للإغلاق
        }

        // قفل صح = مفيش شاشة استرداد في الفتحة الجاية.
        try { new Allam.Separation.Separation.SeparationRecoveryStore().EndSession(); } catch (Exception) { }

        _instanceLock?.Dispose();
        if (_host is not null)
        {
            await _host.StopAsync(TimeSpan.FromSeconds(3));
            _host.Dispose();
        }

        base.OnExit(e);
    }
}
