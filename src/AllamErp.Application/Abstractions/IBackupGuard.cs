namespace AllamErp.Application.Abstractions;

/// <summary>
/// بند ٥٦: قبل أي عملية خطيرة (إقفال شهر) لازم نتأكد إن فيه نسخة احتياطية حديثة ناجحة.
/// الواجهة في Application والتنفيذ في Infrastructure عشان الخدمات ما تعرفش تفاصيل الملفات.
/// </summary>
public interface IBackupGuard
{
    Task<DateTime?> LastSuccessAtAsync(CancellationToken cancellationToken = default);

    Task<bool> HasFreshBackupAsync(int withinHours, CancellationToken cancellationToken = default);
}
