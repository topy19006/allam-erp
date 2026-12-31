namespace AllamErp.Wpf.Navigation;

/// <summary>
/// Lets a screen ask the running shell to open another screen without every view model holding the
/// shell itself. The shell registers its handler once, when it is created.
/// </summary>
public static class ShellNavigation
{
    private static Action<string>? _handler;
    private static Action<string, Action?>? _toast;

    public static void Register(Action<string> handler) => _handler = handler;

    public static void Show(string key) => _handler?.Invoke(key);

    /// <summary>بند ٢٥: توست من أي شاشة، ومعه «تراجع» اختياري.</summary>
    public static void RegisterToast(Action<string, Action?> handler) => _toast = handler;

    public static void Toast(string message, Action? undo = null) => _toast?.Invoke(message, undo);

    private static Action<Services.SessionAlert>? _notify;

    /// <summary>
    /// إشعار من حدث حقيقي (متأخرات، أصناف تحت الحد، فشل عملية) — الشل بيسجّل الهاندلر
    /// وهو اللي بيحوّله لكارت في مركز التنبيهات مع زرار يفتح الشاشة المعنية.
    /// </summary>
    public static void RegisterNotify(Action<Services.SessionAlert> handler) => _notify = handler;

    /// <summary>فيه شل بيعرض إشعارات دلوقتي؟ (الاختبارات والأدوات لأ)</summary>
    public static bool HasNotifyHandler => _notify is not null;

    public static void Notify(Services.SessionAlert alert) => _notify?.Invoke(alert);
}
