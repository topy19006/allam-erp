using System.Text.Json;
using System.Text.Json.Serialization;
using AllamErp.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// حالة أعمدة جدول واحد: ترتيب الأعمدة وعرض كل عمود.
/// بتتحفظ لكل مستخدم ولكل جدول زي ترتيب كروت الرئيسية، فالجدول بيرجع زي ما المستخدم سابه.
/// </summary>
public sealed class GridLayoutState
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>إصدار الشكل — أي تغيير في المعنى بيرفع الرقم.</summary>
    public int Version { get; set; } = 1;

    /// <summary>الأعمدة بترتيب العرض المطلوب.</summary>
    public List<GridColumnLayout> Columns { get; set; } = new();

    public bool IsEmpty => Columns.Count == 0;

    public GridLayoutState Copy() => new()
    {
        Version = Version,
        Columns = Columns.Select(column => column.Copy()).ToList()
    };

    /// <summary>بيقرا JSON محفوظ؛ أي نص تالف بيرجّع ترتيب فاضي بدل ما يوقع الشاشة.</summary>
    public static GridLayoutState Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new GridLayoutState();
        try
        {
            var parsed = JsonSerializer.Deserialize<GridLayoutState>(json, JsonOptions);
            if (parsed is null) return new GridLayoutState();
            parsed.Columns ??= new List<GridColumnLayout>();
            return parsed;
        }
        catch (JsonException)
        {
            return new GridLayoutState();
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}

/// <summary>عمود واحد: مفتاحه (عنوان العمود)، موضعه، وعرضه.</summary>
public sealed class GridColumnLayout
{
    public string Key { get; set; } = string.Empty;

    public int Index { get; set; }

    public double Width { get; set; }

    /// <summary>نوع العرض زي ما WPF بيسميه: Pixel أو Star أو Auto.</summary>
    public string Unit { get; set; } = "Pixel";

    public GridColumnLayout Copy() => new() { Key = Key, Index = Index, Width = Width, Unit = Unit };
}

/// <summary>مخزن حالة أعمدة الجداول.</summary>
public interface IGridLayoutStore
{
    Task<GridLayoutState?> LoadAsync(string gridKey, CancellationToken cancellationToken = default);

    Task SaveAsync(string gridKey, GridLayoutState state, CancellationToken cancellationToken = default);

    Task ClearAsync(string gridKey, CancellationToken cancellationToken = default);
}

/// <summary>مخزن في الذاكرة — للاختبارات.</summary>
public sealed class InMemoryGridLayoutStore : IGridLayoutStore
{
    private readonly Dictionary<string, string> _json = new(StringComparer.Ordinal);

    /// <summary>عدد مرات الحفظ — الاختبار بيتأكد إن الترتيب اتحفظ فعلًا.</summary>
    public int SaveCount { get; private set; }

    public Task<GridLayoutState?> LoadAsync(string gridKey, CancellationToken cancellationToken = default) =>
        Task.FromResult<GridLayoutState?>(_json.TryGetValue(gridKey, out var json) ? GridLayoutState.Parse(json) : null);

    public Task SaveAsync(string gridKey, GridLayoutState state, CancellationToken cancellationToken = default)
    {
        _json[gridKey] = state.ToJson();
        SaveCount++;
        return Task.CompletedTask;
    }

    public Task ClearAsync(string gridKey, CancellationToken cancellationToken = default)
    {
        _json.Remove(gridKey);
        return Task.CompletedTask;
    }

    /// <summary>النص المحفوظ زي ما هو — الاختبار بيقرا منه.</summary>
    public string? Raw(string gridKey) => _json.TryGetValue(gridKey, out var json) ? json : null;
}

/// <summary>
/// الحفظ في جدول الإعدادات بمفتاح لكل مستخدم: <c>ui.grids.&lt;screen.grid&gt;.&lt;userId&gt;</c> —
/// فكل مستخدم على نفس الجهاز له ترتيب أعمدة خاص بيه، وبيتنقل مع نسخة القاعدة زي أي إعداد تاني.
/// </summary>
public sealed class SettingsGridLayoutStore : IGridLayoutStore
{
    public const string KeyPrefix = "ui.grids.";

    private readonly IServiceProvider? _services;

    public SettingsGridLayoutStore()
    {
    }

    /// <summary>مضيف بديل (أداة اللقطات بتبني مضيفها بنفسها).</summary>
    public SettingsGridLayoutStore(IServiceProvider services) => _services = services;

    private IServiceProvider Services => _services ?? App.Services;

    public static string KeyFor(string gridKey, int userId) => $"{KeyPrefix}{gridKey}.{userId}";

    public async Task<GridLayoutState?> LoadAsync(string gridKey, CancellationToken cancellationToken = default)
    {
        try
        {
            using var scope = Services.CreateScope();
            var settings = scope.ServiceProvider.GetService<SettingsService>();
            if (settings is null) return null;

            var userId = scope.ServiceProvider.GetService<AllamErp.Application.Abstractions.ICurrentUser>()?.UserId ?? 0;
            var json = await settings.GetAsync(KeyFor(gridKey, userId), cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json)) return null;

            var parsed = GridLayoutState.Parse(json);
            return parsed.IsEmpty ? null : parsed;
        }
        catch (Exception error)
        {
            // إعدادات مش جاهزة مش سبب تكسر الجدول — بنكمل بالترتيب الأصلي.
            System.Diagnostics.Debug.WriteLine($"grid layout load: {error.Message}");
            return null;
        }
    }

    public async Task SaveAsync(string gridKey, GridLayoutState state, CancellationToken cancellationToken = default)
    {
        try
        {
            using var scope = Services.CreateScope();
            var settings = scope.ServiceProvider.GetService<SettingsService>();
            if (settings is null) return;

            var userId = scope.ServiceProvider.GetService<AllamErp.Application.Abstractions.ICurrentUser>()?.UserId ?? 0;
            await settings.SetAsync(KeyFor(gridKey, userId), state.ToJson(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"grid layout save: {error.Message}");
        }
    }

    public async Task ClearAsync(string gridKey, CancellationToken cancellationToken = default)
    {
        try
        {
            using var scope = Services.CreateScope();
            var settings = scope.ServiceProvider.GetService<SettingsService>();
            if (settings is null) return;

            var userId = scope.ServiceProvider.GetService<AllamErp.Application.Abstractions.ICurrentUser>()?.UserId ?? 0;
            await settings.SetAsync(KeyFor(gridKey, userId), string.Empty, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"grid layout clear: {error.Message}");
        }
    }
}

/// <summary>المخزن اللي الجداول بتستخدمه — الاختبار بيبدّله بمخزن في الذاكرة.</summary>
public static class GridLayouts
{
    public static IGridLayoutStore Store { get; set; } = new SettingsGridLayoutStore();
}
