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
}
