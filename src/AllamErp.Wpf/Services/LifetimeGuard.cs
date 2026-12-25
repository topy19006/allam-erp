using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Services;

/// <summary>
/// فحص ملكية العمر (captive dependency): Singleton بياخد خدمة Scoped.
/// الخدمة الـScoped بتمسك DbContext، فالـSingleton بيسجّله ويعيش معاه طول عمر البرنامج —
/// وبعدها أي عملية على الـcontext ده بتتصادم مع اللي بيقرأ منه في نفس اللحظة.
/// ده بيحصل قبل كده مع IdleSessionService، والفحص هنا بيمنع رجوعه.
/// </summary>
public static class LifetimeGuard
{
    /// <summary>بيرجع كل الحالات المخالفة كنص جاهز للطبع — فاضي يعني مفيش مشكلة.</summary>
    public static IReadOnlyList<string> FindCaptiveDependencies(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var scoped = services
            .Where(descriptor => descriptor.Lifetime == ServiceLifetime.Scoped)
            .Select(descriptor => descriptor.ServiceType)
            .ToHashSet();

        var offenders = new List<string>();
        foreach (var descriptor in services)
        {
            if (descriptor.Lifetime != ServiceLifetime.Singleton) continue;

            // المصنع (factory) مش بنقدر نشوف بارامتراته بالانعكاس، فبنسيبه —
            // الحالات اللي بنمسكها هي الحقن المباشر في الكونستراكتور.
            var implementation = descriptor.ImplementationType;
            if (implementation is null) continue;

            foreach (var parameter in implementation.GetConstructors().SelectMany(c => c.GetParameters()))
            {
                if (!scoped.Contains(parameter.ParameterType)) continue;
                offenders.Add($"{descriptor.ServiceType.Name} (Singleton) -> {parameter.ParameterType.Name} (Scoped)");
            }
        }

        return offenders;
    }
}
