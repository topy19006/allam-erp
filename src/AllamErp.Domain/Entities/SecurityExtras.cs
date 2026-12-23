namespace AllamErp.Domain.Entities;

/// <summary>
/// جلسة مفتوحة لمستخدم على جهاز: بتتسجل عند الدخول وبتتقفل عند الخروج.
/// منها بنعرف مين داخل دلوقتي (منع الاستعادة والبرنامج مفتوح)، ونمنع نفس الحساب على جهازين.
/// </summary>
public class UserSession
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string MachineName { get; set; } = string.Empty;

    /// <summary>توكن عشوائي بيميّز الجلسة دي عن أي جلسة تانية لنفس المستخدم.</summary>
    public string Token { get; set; } = string.Empty;

    public DateTime StartedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? EndedReason { get; set; }
}

/// <summary>
/// إشعار داخلي لمستخدم: تغيير كلمة سر بواسطة الإدارة، استعادة نسخة، إقفال فترة.
/// بيتعرض للمستخدم أول ما يدخل، ومحدش محتاج يبعت رسالة لحد.
/// </summary>
public class UserNotification
{
    public long Id { get; set; }
    public int? UserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string Kind { get; set; } = "info";
    public DateTime At { get; set; }
    public DateTime? ReadAt { get; set; }
    public int? CreatedByUserId { get; set; }
}
