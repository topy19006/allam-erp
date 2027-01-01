namespace AllamErp.Wpf.Controls;

/// <summary>نوع التنبيه — بيلوّن الشريط والأيقونة وبيمد مدة بقائه على الشاشة.</summary>
public enum NotificationKind
{
    Info,
    Success,
    Warning,
    Error
}

/// <summary>
/// تنبيه واحد في الركن. المفتاح (<see cref="Key"/>) بيخلّي نفس التنبيه يتحدّث بدل ما يتكرر،
/// و<see cref="Action"/> هو زر واحد اختياري (زي «تراجع») بيقفل التنبيه بعد ما ينفّذ.
/// </summary>
public sealed class NotificationItem
{
    public NotificationItem(string message, NotificationKind kind = NotificationKind.Info,
        string? title = null, string? key = null, string? actionLabel = null, Action? action = null,
        TimeSpan? lifetime = null)
    {
        Message = message ?? string.Empty;
        Kind = kind;
        Title = title;
        Key = key ?? string.Empty;
        ActionLabel = actionLabel;
        Action = action;
        Lifetime = lifetime ?? LifetimeFor(kind, action is not null);
        ExpiresAt = DateTimeOffset.Now + Lifetime;
    }

    public string Message { get; }

    public NotificationKind Kind { get; }

    public string? Title { get; }

    public string Key { get; }

    public string? ActionLabel { get; }

    public Action? Action { get; }

    public TimeSpan Lifetime { get; }

    /// <summary>وقت الاختفاء التلقائي — بيتظبط لو التنبيه اتأجّل ورجع.</summary>
    public DateTimeOffset ExpiresAt { get; internal set; }

    /// <summary>
    /// عمر جديد من دلوقتي. التنبيه اللي استنى في طابور العرض مايتحسبش عليه وقته من لحظة
    /// توليده — وإلا كان هيظهر ويختفي في نفس اللحظة.
    /// </summary>
    public void Restart() => ExpiresAt = DateTimeOffset.Now + Lifetime;

    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);

    public bool HasAction => !string.IsNullOrWhiteSpace(ActionLabel) && Action is not null;

    /// <summary>مفتاح اللون في القوالب: info / success / warning / error.</summary>
    public string Tone => Kind switch
    {
        NotificationKind.Success => "success",
        NotificationKind.Warning => "warning",
        NotificationKind.Error => "error",
        _ => "info"
    };

    /// <summary>أيقونة MDL2 حسب النوع — نفس عيلة الأيقونات المستخدمة في الشاشات.</summary>
    public string Glyph => Kind switch
    {
        NotificationKind.Success => "\uE73E",
        NotificationKind.Warning => "\uE7BA",
        NotificationKind.Error => "\uE783",
        _ => "\uE946"
    };

    /// <summary>نص يقراه قارئ الشاشة بدل ما يقرا الأيقونة والزراير.</summary>
    public string AutomationName =>
        (HasTitle ? Title + ": " : string.Empty) + Message;

    /// <summary>
    /// مدة البقاء: الخطأ بيقعد أطول عشان المستخدم يقراه، وأي تنبيه فيه زر بياخد وقت
    /// يكفي إن الإصبع يوصل للزر.
    /// </summary>
    public static TimeSpan LifetimeFor(NotificationKind kind, bool hasAction)
    {
        var seconds = kind switch
        {
            NotificationKind.Error => 12,
            NotificationKind.Warning => 9,
            NotificationKind.Success => 5,
            _ => 7
        };

        if (hasAction && seconds < 10) seconds = 10;
        return TimeSpan.FromSeconds(seconds);
    }
}
