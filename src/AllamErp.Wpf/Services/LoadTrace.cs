using System.Diagnostics;

namespace AllamErp.Wpf.Services;

/// <summary>
/// تشخيص «الشاشة فضلت بتحمّل»: بيتفعّل بمتغيّر البيئة <c>ALLAM_LOAD_TRACE</c> ومالوش أي أثر
/// لما يكون مقفول. بيسجّل **مين** اللي فتح التحميل (الستاك) وامتى، وبعد ١٠ ثواني لو الشاشة
/// لسه مشغولة بيطبع الستاك في اللوج — عشان المسار المسؤول يتعرف من اللوج بدل التخمين.
/// </summary>
public static class LoadTrace
{
    public static bool Enabled { get; } =
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALLAM_LOAD_TRACE"));

    private static readonly object Sync = new();
    private static readonly Dictionary<object, Entry> Live = new(ReferenceEqualityComparer.Instance);

    private sealed class Entry
    {
        public required DateTime StartedAt { get; init; }
        public required string Stack { get; init; }
    }

    /// <summary>الشاشة دخلت «بتحمّل» — بنحفظ المسار اللي فتحها.</summary>
    public static void Begin(object screen)
    {
        if (!Enabled) return;

        var entry = new Entry { StartedAt = DateTime.UtcNow, Stack = Environment.StackTrace };
        lock (Sync) Live[screen] = entry;
        Console.WriteLine($"LOAD-BEGIN|{screen.GetType().Name}|{DateTime.Now:HH:mm:ss.fff}");
        _ = WatchAsync(screen, entry);
    }

    /// <summary>التحميل قفل حاله — بنطبع كام مللي قعد مفتوح.</summary>
    public static void End(object screen)
    {
        if (!Enabled) return;

        Entry? entry;
        lock (Sync) Live.Remove(screen, out entry);
        var held = entry is null ? -1 : (int)(DateTime.UtcNow - entry.StartedAt).TotalMilliseconds;
        Console.WriteLine($"LOAD-END|{screen.GetType().Name}|held={held}ms|{DateTime.Now:HH:mm:ss.fff}");
    }

    /// <summary>بعد ١٠ ثواني: لسه مفتوح؟ اطبع الستاك اللي فتحه.</summary>
    private static async Task WatchAsync(object screen, Entry entry)
    {
        await Task.Delay(TimeSpan.FromSeconds(10));

        bool stillBusy;
        lock (Sync) stillBusy = Live.TryGetValue(screen, out var current) && ReferenceEquals(current, entry);
        if (!stillBusy) return;

        Console.WriteLine($"LOAD-STUCK|{screen.GetType().Name}|لسه مفتوح بعد 10 ثواني|since {entry.StartedAt:HH:mm:ss}");
        Console.WriteLine(entry.Stack);
    }

    /// <summary>سطر واحد لبواية التحميل — بيتنادى من ScreenLoadGate لما التشخيص شغال.</summary>
    public static void Gate(string what, object key) =>
        Console.WriteLine($"GATE|{what}|{key.GetType().Name}#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key)}");
}
