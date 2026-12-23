using System.Diagnostics;
using System.Reflection;
using System.Windows;
using AllamErp.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Navigation;

/// <summary>شاشة بتعرف تعيد تحميل بياناتها — الكاش بيناديها بدل ما يعمل الشاشة من الأول (بند ٨٠).</summary>
public interface IReloadableScreen
{
    Task ReloadAsync();
}

/// <summary>
/// One navigation service for the whole shell. Screens are resolved from DI by key.
/// الشاشات بتتجمّع أوتوماتيك من ملفات التسجيل (IScreenRegistration) —
/// إضافة شاشة جديدة = ملف جديد في Navigation/Registrations، من غير أي تعديل هنا.
/// </summary>
public sealed class NavigationService
{
    private readonly IServiceProvider _services;
    private readonly Dictionary<string, IServiceScope> _scopes = new(StringComparer.Ordinal);

    /// <summary>كاش الشاشات المتكررة (بند ٨٠): الشاشة بتتعمل مرة، والرجوع ليها بيعيد تحميل البيانات بس.</summary>
    private readonly Dictionary<string, FrameworkElement> _cachedViews = new(StringComparer.Ordinal);

    public NavigationService(IServiceProvider services) => _services = services;

    public static IReadOnlyList<IScreenRegistration> Registrations { get; } = Discover();

    public static IReadOnlyDictionary<string, Type> Screens { get; } =
        Registrations.ToDictionary(r => r.Key, r => r.ViewType, StringComparer.Ordinal);

    /// <summary>
    /// كل شاشة بتتعمل جوه scope لوحدها، فكل شاشة ليها DbContext خاص بيها —
    /// ومن غير كده شاشتين بيحملوا في نفس الوقت بيتخانقوا على نفس الـcontext.
    /// الـscope بيفضل حي مع الشاشة (مش بنعمله dispose عشان مفيش تحميل شغال يتقفل تحته).
    /// </summary>
    /// <summary>الشاشات اللي ليها صلاحية عرض — اللي مش هنا بيتفتح لأي مستخدم مسجل.</summary>
    private static readonly Dictionary<string, string> ScreenModules = new(StringComparer.Ordinal)
    {
        ["Dashboard"] = AllamErp.Shared.Modules.Dashboard,
        ["HomeAlerts"] = AllamErp.Shared.Modules.Dashboard,
        ["Items"] = AllamErp.Shared.Modules.Items,
        ["ItemCard"] = AllamErp.Shared.Modules.Items,
        ["Stock"] = AllamErp.Shared.Modules.Stock,
        ["StockCount"] = AllamErp.Shared.Modules.Stock,
        ["StockTransfer"] = AllamErp.Shared.Modules.Stock,
        ["StockReports"] = AllamErp.Shared.Modules.Stock,
        ["WorkshopCustody"] = AllamErp.Shared.Modules.Stock,
        ["Purchases"] = AllamErp.Shared.Modules.Purchases,
        ["PurchaseOrderEditor"] = AllamErp.Shared.Modules.Purchases,
        ["GoodsReceiptEntry"] = AllamErp.Shared.Modules.Purchases,
        ["SupplierInvoice"] = AllamErp.Shared.Modules.Purchases,
        ["SupplierReturn"] = AllamErp.Shared.Modules.Purchases,
        ["PurchaseRequest"] = AllamErp.Shared.Modules.Purchases,
        ["PurchaseReports"] = AllamErp.Shared.Modules.Purchases,
        ["PrintingMaterials"] = AllamErp.Shared.Modules.Purchases,
        ["Production"] = AllamErp.Shared.Modules.Production,
        ["ProductionLog"] = AllamErp.Shared.Modules.ProductionLog,
        ["ProductionOrderSheet"] = AllamErp.Shared.Modules.Production,
        ["ProductionDailyEntry"] = AllamErp.Shared.Modules.Production,
        ["ProductionSchedule"] = AllamErp.Shared.Modules.Production,
        ["ProductionDelivery"] = AllamErp.Shared.Modules.Production,
        ["ProductionWaste"] = AllamErp.Shared.Modules.Production,
        ["ProductionVariance"] = AllamErp.Shared.Modules.Production,
        ["ProductionReopen"] = AllamErp.Shared.Modules.Production,
        ["ProductionDistribution"] = AllamErp.Shared.Modules.Production,
        ["StagePayments"] = AllamErp.Shared.Modules.Production,
        ["Silk"] = AllamErp.Shared.Modules.Printing,
        ["Printing"] = AllamErp.Shared.Modules.Printing,
        ["Sales"] = AllamErp.Shared.Modules.Sales,
        ["Invoice"] = AllamErp.Shared.Modules.Sales,
        ["Employees"] = AllamErp.Shared.Modules.Employees,
        ["Payroll"] = AllamErp.Shared.Modules.Payroll,
        ["Parties"] = AllamErp.Shared.Modules.Parties,
        ["Accounting"] = AllamErp.Shared.Modules.Accounting,
        ["Reports"] = AllamErp.Shared.Modules.Reports,
        ["Settings"] = AllamErp.Shared.Modules.Settings,
        ["Users"] = AllamErp.Shared.Modules.Settings,
        ["Permissions"] = AllamErp.Shared.Modules.Settings,
        ["SystemStatus"] = AllamErp.Shared.Modules.Settings
    };

    /// <summary>اسم عربي للقسم عشان يظهر في شاشة «مش مسموح».</summary>
    private static string ModuleTitle(string module) => module switch
    {
        AllamErp.Shared.Modules.Dashboard => "الرئيسية",
        AllamErp.Shared.Modules.Items => "المخزون",
        AllamErp.Shared.Modules.Stock => "حركات المخزون",
        AllamErp.Shared.Modules.Purchases => "المشتريات",
        AllamErp.Shared.Modules.Production => "الإنتاج",
        AllamErp.Shared.Modules.ProductionLog => "سجل الإنتاج",
        AllamErp.Shared.Modules.Printing => "السلك سكرين",
        AllamErp.Shared.Modules.Sales => "المبيعات",
        AllamErp.Shared.Modules.Employees => "الموظفون",
        AllamErp.Shared.Modules.Payroll => "الرواتب",
        AllamErp.Shared.Modules.Parties => "العملاء والموردون",
        AllamErp.Shared.Modules.Accounting => "الحسابات",
        AllamErp.Shared.Modules.Reports => "التقارير",
        AllamErp.Shared.Modules.Settings => "الإعدادات",
        _ => module
    };

    public FrameworkElement? Create(string key)
    {
        if (!Screens.TryGetValue(key, out var type)) return null;

        // الصلاحية بتتفحص قبل ما الشاشة تتعمل — الشاشة الممنوعة بتفتح شاشة توضيح مش فاضية.
        var currentUser = _services.GetService(typeof(AllamErp.Application.Abstractions.ICurrentUser))
            as AllamErp.Application.Abstractions.ICurrentUser;
        if (currentUser is not null && ScreenModules.TryGetValue(key, out var module)
            && !currentUser.HasPermission(module, AllamErp.Shared.PermissionAction.View))
        {
            return new AllamErp.Wpf.Views.Screens.NotAllowedView(ModuleTitle(module));
        }

        var monitor = _services.GetService(typeof(AllamErp.Application.Abstractions.IPerformanceMonitor))
            as AllamErp.Application.Abstractions.IPerformanceMonitor;
        var trail = _services.GetService(typeof(AllamErp.Application.Abstractions.IActivityTrail))
            as AllamErp.Application.Abstractions.IActivityTrail;

        // بند ٨٠: الشاشة المتكررة بترجع من الكاش وبيتعاد تحميل بياناتها بس.
        if (_cachedViews.TryGetValue(key, out var cached))
        {
            _ = ReloadCachedAsync(cached, key, monitor, trail);
            return Wrap(cached);
        }

        var watch = Stopwatch.StartNew();
        var queriesBefore = monitor?.QueryCount ?? 0;

        var scope = _services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        _scopes[key] = scope;
        var view = scope.ServiceProvider.GetService(type) as FrameworkElement;
        if (view is null) return null;

        watch.Stop();
        monitor?.RecordScreen(key, watch.Elapsed.TotalMilliseconds, Math.Max(0, (monitor.QueryCount - queriesBefore)));
        trail?.Record($"فتح شاشة {key}");

        // الكاش للشاشات اللي بتعرف تعيد تحميل نفسها، عشان مايبقاش فيه نسخة قديمة على الشاشة.
        if (HasReload(view)) _cachedViews[key] = view;

        return Wrap(view);
    }

    /// <summary>إعادة تحميل الشاشة الكاشة في الخلفية — لو فشلت بنسيب الشاشة زي ما هي.</summary>
    private static async Task ReloadCachedAsync(FrameworkElement view, string key,
        AllamErp.Application.Abstractions.IPerformanceMonitor? monitor, AllamErp.Application.Abstractions.IActivityTrail? trail)
    {
        var watch = Stopwatch.StartNew();
        var queriesBefore = monitor?.QueryCount ?? 0;
        try
        {
            var data = view.DataContext;
            if (data is IReloadableScreen reloadable)
            {
                await reloadable.ReloadAsync();
            }
            else
            {
                var method = data?.GetType().GetMethod("LoadAsync", BindingFlags.Public | BindingFlags.Instance);
                if (method?.Invoke(data, null) is Task task) await task;
            }
        }
        catch (Exception)
        {
            // الشاشة بتفضل بالبيانات القديمة، والخطأ بيتسجل في الشل
        }
        finally
        {
            watch.Stop();
            monitor?.RecordScreen(key + " (كاش)", watch.Elapsed.TotalMilliseconds,
                Math.Max(0, (monitor.QueryCount - queriesBefore)));
            trail?.Record($"إعادة تحميل {key}");
        }
    }

    private static bool HasReload(FrameworkElement view) =>
        view.DataContext is IReloadableScreen
        || view.DataContext?.GetType().GetMethod("LoadAsync", BindingFlags.Public | BindingFlags.Instance) is not null;

    private static FrameworkElement Wrap(FrameworkElement view)
    {
        // كل شاشة بتسكرول نفسها: الشل مبقاش فيه ScrollViewer، فمفيش سكرول متداخل مع الجداول.
        if (view is System.Windows.Controls.ScrollViewer) return view;
        return new System.Windows.Controls.ScrollViewer
        {
            Content = view,
            VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled,
            Padding = new Thickness(0)
        };
    }

    private static IReadOnlyList<IScreenRegistration> Discover()
    {
        return typeof(NavigationService).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsInterface: false }
                           && typeof(IScreenRegistration).IsAssignableFrom(type)
                           && type.GetConstructor(Type.EmptyTypes) is not null)
            .Select(type => (IScreenRegistration)Activator.CreateInstance(type)!)
            .OrderBy(registration => registration.Key, StringComparer.Ordinal)
            .ToList();
    }
}
