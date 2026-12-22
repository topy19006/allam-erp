namespace AllamErp.Wpf.Navigation;

/// <summary>
/// بارامتر بسيط لشاشة بتتفتح من شاشة تانية (زي كشف حساب عميل معيّن من الرئيسية).
/// الشاشة بتقراه مرة واحدة عند التحميل، فمفيش أي حالة بتفضل ورا بعد ما تتفتح.
/// </summary>
public static class ScreenRequest
{
    private static readonly Dictionary<string, int> Pending = new(StringComparer.Ordinal);
    private static readonly object Gate = new();

    public static void Set(string screenKey, int id)
    {
        lock (Gate) Pending[screenKey] = id;
    }

    public static int? Take(string screenKey)
    {
        lock (Gate)
        {
            if (!Pending.TryGetValue(screenKey, out var value)) return null;
            Pending.Remove(screenKey);
            return value;
        }
    }

    public static int? Peek(string screenKey)
    {
        lock (Gate) return Pending.TryGetValue(screenKey, out var value) ? value : null;
    }
}
