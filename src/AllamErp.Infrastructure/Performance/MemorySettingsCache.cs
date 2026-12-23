using System.Collections.Concurrent;
using AllamErp.Application.Abstractions;

namespace AllamErp.Infrastructure.Performance;

/// <summary>
/// كاش الإعدادات في الذاكرة (بند ٧٦): قراءة واحدة من القاعدة لكل مفتاح، وبعدها القراءة من الكاش،
/// وأي تعديل بيصفّره فورًا. فيه مدة صلاحية قصيرة احتياطية لو حد عدّل القاعدة من برة البرنامج.
/// </summary>
public sealed class MemorySettingsCache : ISettingsCache
{
    private sealed record Entry(string? Value, DateTime At);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeSpan _ttl;
    private int _hits;
    private int _misses;

    public MemorySettingsCache() : this(TimeSpan.FromMinutes(10)) { }

    public MemorySettingsCache(TimeSpan ttl) => _ttl = ttl;

    public int Hits => Volatile.Read(ref _hits);

    public int Misses => Volatile.Read(ref _misses);

    public int Count => _entries.Count;

    public bool TryGet(string key, out string? value)
    {
        if (_entries.TryGetValue(key, out var entry) && DateTime.UtcNow - entry.At <= _ttl)
        {
            Interlocked.Increment(ref _hits);
            value = entry.Value;
            return true;
        }

        if (entry is not null) _entries.TryRemove(key, out _);
        Interlocked.Increment(ref _misses);
        value = null;
        return false;
    }

    public void Set(string key, string? value) =>
        _entries[key] = new Entry(value, DateTime.UtcNow);

    public void Invalidate(string? key = null)
    {
        if (key is null) _entries.Clear();
        else _entries.TryRemove(key, out _);
    }
}
