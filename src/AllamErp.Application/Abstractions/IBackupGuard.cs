using AllamErp.Shared;

namespace AllamErp.Application.Abstractions;

/// <summary>
/// بند ٥٦: قبل أي عملية خطيرة (إقفال شهر) لازم نتأكد إن فيه نسخة احتياطية حديثة ناجحة.
/// الواجهة في Application والتنفيذ في Infrastructure عشان الخدمات ما تعرفش تفاصيل الملفات.
/// </summary>
public interface IBackupGuard
{
    Task<DateTime?> LastSuccessAtAsync(CancellationToken cancellationToken = default);

    Task<bool> HasFreshBackupAsync(int withinHours, CancellationToken cancellationToken = default);

    /// <summary>
    /// نسخة احتياطية إجبارية قبل عملية مالهاش رجوع (زي إعادة فتح سنة مقفولة).
    /// الفحص إن فيه نسخة حديثة مش كفاية: لازم نسخة جديدة تتعمل دلوقتي، ولو فشلت العملية تتوقف.
    /// </summary>
    Task<Result<string>> CreateAsync(string triggerType, CancellationToken cancellationToken = default);
}
