using System.Text.Json;
using AllamErp.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace AllamErp.Infrastructure.Drafts;

/// <summary>
/// مسودات على القرص (بند ١٩٥): ملف لكل مستند تحت LocalAppData،
/// عشان المسودة تفضل موجودة حتى لو القاعدة اتقفلت أو الكهرباء قطعت.
/// </summary>
public sealed class FileDraftStore : IDraftStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly string _root;
    private readonly ILogger<FileDraftStore>? _logger;

    public FileDraftStore() : this(DefaultRoot()) { }

    public FileDraftStore(string root) : this(root, null) { }

    /// <summary>
    /// اللوجر اختياري عشان الاختبارات والأدوات تنشئ المخزن بمسار بس. في البرنامج بيتحقن
    /// من الـDI، وأي فشل قراءة بيتسجل بالاستثناء نفسه — مسودة بتختفي من غير أثر أسوأ من رسالة.
    /// </summary>
    public FileDraftStore(string root, ILogger<FileDraftStore>? logger)
    {
        _root = root;
        _logger = logger;
        Directory.CreateDirectory(_root);
    }

    public static string DefaultRoot() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP", "drafts");

    public async Task SaveAsync(DocumentDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        Directory.CreateDirectory(_root);

        var path = PathFor(draft.Key);
        var json = JsonSerializer.Serialize(draft, Json);
        // الكتابة في ملف مؤقت ثم النقل: لو البرنامج اتقفل في نص الكتابة، المسودة القديمة تفضل سليمة.
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, json, cancellationToken);
        File.Move(temp, path, overwrite: true);
    }

    public async Task<DocumentDraft?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = PathFor(key);
        if (!File.Exists(path)) return null;

        try
        {
            var json = await File.ReadAllTextAsync(path, cancellationToken);
            return JsonSerializer.Deserialize<DocumentDraft>(json, Json);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // المسودة موجودة على القرص بس مش مقروءة. قبل كده كانت بتترجع null في صمت،
            // والمستخدم يشوف «مفيش مسودة» ويبدأ من الأول. الملف مابيتحذفش، والسبب بيتسجل.
            _logger?.LogWarning(ex, "draft.read_failed key={Key} path={Path}", key, path);
            return null;
        }
    }

    public async Task<IReadOnlyList<DocumentDraft>> ListAsync(string? screen = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_root)) return Array.Empty<DocumentDraft>();

        var drafts = new List<DocumentDraft>();
        foreach (var path in Directory.EnumerateFiles(_root, "*.draft.json"))
        {
            try
            {
                var json = await File.ReadAllTextAsync(path, cancellationToken);
                var draft = JsonSerializer.Deserialize<DocumentDraft>(json, Json);
                if (draft is null) continue;
                if (screen is not null && !string.Equals(draft.Screen, screen, StringComparison.Ordinal)) continue;
                drafts.Add(draft);
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                // ملف تالف بيتساب — مش هيوقف قائمة المسودات
            }
        }

        return drafts.OrderByDescending(d => d.UpdatedAt).ToList();
    }

    public Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        var path = PathFor(key);
        if (!File.Exists(path)) return Task.FromResult(false);
        File.Delete(path);
        return Task.FromResult(true);
    }

    public Task<int> PruneAsync(TimeSpan maxAge, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_root)) return Task.FromResult(0);

        var removed = 0;
        var cutoff = DateTime.UtcNow - maxAge;
        foreach (var path in Directory.EnumerateFiles(_root, "*.draft.json").ToList())
        {
            try
            {
                if (File.GetLastWriteTimeUtc(path) >= cutoff) continue;
                File.Delete(path);
                removed++;
            }
            catch (IOException)
            {
                // ملف مقفول: بيتجرب المرة الجاية
            }
        }

        return Task.FromResult(removed);
    }

    private string PathFor(string key)
    {
        // اسم الملف من هاش المفتاح + جزء مقروء، عشان أي مفتاح فيه رموز يبقى آمن على الملفات.
        var safe = new string(key.Where(char.IsLetterOrDigit).Take(40).ToArray());
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(key)))[..16];
        return Path.Combine(_root, $"{safe}-{hash}.draft.json");
    }
}
