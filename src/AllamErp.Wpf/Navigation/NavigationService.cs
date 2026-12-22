using System.Windows;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Navigation;

/// <summary>
/// One navigation service for the whole shell. Screens are resolved from DI by key.
/// الشاشات بتتجمّع أوتوماتيك من ملفات التسجيل (IScreenRegistration) —
/// إضافة شاشة جديدة = ملف جديد في Navigation/Registrations، من غير أي تعديل هنا.
/// </summary>
public sealed class NavigationService
{
    private readonly IServiceProvider _services;
    private readonly Dictionary<string, IServiceScope> _scopes = new(StringComparer.Ordinal);

    public NavigationService(IServiceProvider services) => _services = services;

    public static IReadOnlyList<IScreenRegistration> Registrations { get; } = Discover();

    public static IReadOnlyDictionary<string, Type> Screens { get; } =
        Registrations.ToDictionary(r => r.Key, r => r.ViewType, StringComparer.Ordinal);

    /// <summary>
    /// كل شاشة بتتعمل جوه scope لوحدها، فكل شاشة ليها DbContext خاص بيها —
    /// ومن غير كده شاشتين بيحملوا في نفس الوقت بيتخانقوا على نفس الـcontext.
    /// الـscope بيفضل حي مع الشاشة (مش بنعمله dispose عشان مفيش تحميل شغال يتقفل تحته).
    /// </summary>
    public FrameworkElement? Create(string key)
    {
        if (!Screens.TryGetValue(key, out var type)) return null;

        var scope = _services.GetRequiredService<IServiceScopeFactory>().CreateScope();
        _scopes[key] = scope;
        return scope.ServiceProvider.GetService(type) as FrameworkElement;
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
