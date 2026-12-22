using System.Windows;

namespace AllamErp.Wpf.Navigation;

/// <summary>
/// One navigation service for the whole shell. Screens are resolved from DI by key.
/// الشاشات بتتجمّع أوتوماتيك من ملفات التسجيل (IScreenRegistration) —
/// إضافة شاشة جديدة = ملف جديد في Navigation/Registrations، من غير أي تعديل هنا.
/// </summary>
public sealed class NavigationService
{
    private readonly IServiceProvider _services;

    public NavigationService(IServiceProvider services) => _services = services;

    public static IReadOnlyList<IScreenRegistration> Registrations { get; } = Discover();

    public static IReadOnlyDictionary<string, Type> Screens { get; } =
        Registrations.ToDictionary(r => r.Key, r => r.ViewType, StringComparer.Ordinal);

    public FrameworkElement? Create(string key)
    {
        if (!Screens.TryGetValue(key, out var type)) return null;
        return _services.GetService(type) as FrameworkElement;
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
