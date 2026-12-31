using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Shell;

/// <summary>مخزن ترتيب الكروت: قراءة/كتابة <see cref="WidgetLayout"/> للوحة واحدة.</summary>
public interface IWidgetLayoutStore
{
    Task<WidgetLayout> LoadAsync(string boardKey, CancellationToken cancellationToken = default);

    Task SaveAsync(string boardKey, WidgetLayout layout, CancellationToken cancellationToken = default);
}

/// <summary>مخزن في الذاكرة — للاختبارات ولأي شاشة من غير إعدادات.</summary>
public sealed class InMemoryWidgetLayoutStore : IWidgetLayoutStore
{
    private readonly Dictionary<string, string> _json = new(StringComparer.Ordinal);

    /// <summary>عدد مرات الحفظ — الاختبار بيتأكد إن الترتيب اتحفظ فعلًا.</summary>
    public int SaveCount { get; private set; }

    public Task<WidgetLayout> LoadAsync(string boardKey, CancellationToken cancellationToken = default) =>
        Task.FromResult(WidgetLayout.Parse(Raw(boardKey)));

    public Task SaveAsync(string boardKey, WidgetLayout layout, CancellationToken cancellationToken = default)
    {
        _json[boardKey] = layout.ToJson();
        SaveCount++;
        return Task.CompletedTask;
    }

    /// <summary>النص المحفوظ زي ما هو — الاختبار بيقرا منه الافتراضي والمحفوظ.</summary>
    public string? Raw(string boardKey) => _json.TryGetValue(boardKey, out var json) ? json : null;
}

/// <summary>
/// الترتيب بيتحفظ في الإعدادات (جدول AppSettings) بمفتاح لكل مستخدم:
/// <c>ui.widgets.&lt;board&gt;.&lt;userId&gt;</c> — فكل مستخدم على نفس الجهاز له ترتيبه وقفله،
/// وبيتنقل مع نسخة الاحتياط زي أي إعداد تاني.
/// </summary>
public sealed class SettingsWidgetLayoutStore : IWidgetLayoutStore
{
    public const string KeyPrefix = "ui.widgets.";

    private readonly IServiceProvider? _services;

    public SettingsWidgetLayoutStore()
    {
    }

    /// <summary>
    /// مضيف بديل (أداة اللقطات بتبني مضيفها بنفسها): من غيره بنقرا من <see cref="App.Services"/>
    /// اللي موجود في البرنامج بس، والحفظ في الأداة كان بيتم تجاهله.
    /// </summary>
    public SettingsWidgetLayoutStore(IServiceProvider services) => _services = services;

    private IServiceProvider Services => _services ?? App.Services;

    public static string KeyFor(string boardKey, int userId) => $"{KeyPrefix}{boardKey}.{userId}";

    public async Task<WidgetLayout> LoadAsync(string boardKey, CancellationToken cancellationToken = default)
    {
        try
        {
            using var scope = Services.CreateScope();
            var settings = scope.ServiceProvider.GetService<SettingsService>();
            if (settings is null) return new WidgetLayout();

            var userId = scope.ServiceProvider.GetService<ICurrentUser>()?.UserId ?? 0;
            var json = await settings.GetAsync(KeyFor(boardKey, userId), cancellationToken).ConfigureAwait(false);
            return WidgetLayout.Parse(json);
        }
        catch (Exception error)
        {
            // إعدادات مش جاهزة (شاشة دخول/اختبار) مش سبب تكسر الشاشة — الترتيب الافتراضي.
            System.Diagnostics.Debug.WriteLine($"widget layout load: {error.Message}");
            return new WidgetLayout();
        }
    }

    public async Task SaveAsync(string boardKey, WidgetLayout layout, CancellationToken cancellationToken = default)
    {
        try
        {
            using var scope = Services.CreateScope();
            var settings = scope.ServiceProvider.GetService<SettingsService>();
            if (settings is null) return;

            var userId = scope.ServiceProvider.GetService<ICurrentUser>()?.UserId ?? 0;
            await settings.SetAsync(KeyFor(boardKey, userId), layout.ToJson(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"widget layout save: {error.Message}");
        }
    }
}

/// <summary>المخزن اللي الكروت بتستخدمه — الاختبار بيبدّله بمخزن في الذاكرة.</summary>
public static class WidgetLayouts
{
    public static IWidgetLayoutStore Store { get; set; } = new SettingsWidgetLayoutStore();
}
