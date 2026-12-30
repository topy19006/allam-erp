using AllamErp.Application.Abstractions;
using AllamErp.Shared;

namespace AllamErp.Infrastructure.Backup;

/// <summary>
/// فحص النسخ (من BackupHealthService) + عمل نسخة إجبارية دلوقتي (من BackupService).
/// العملية اللي مالهاش رجوع — زي إعادة فتح سنة مقفولة — محتاجة النسختين في واجهة واحدة.
/// </summary>
public sealed class BackupGuardAdapter : IBackupGuard
{
    private readonly BackupHealthService _health;
    private readonly BackupService _backups;

    public BackupGuardAdapter(BackupHealthService health, BackupService backups)
    {
        _health = health;
        _backups = backups;
    }

    public Task<DateTime?> LastSuccessAtAsync(CancellationToken cancellationToken = default) =>
        _health.LastSuccessAtAsync(cancellationToken);

    public Task<bool> HasFreshBackupAsync(int withinHours, CancellationToken cancellationToken = default) =>
        _health.HasFreshBackupAsync(withinHours, cancellationToken);

    public Task<Result<string>> CreateAsync(string triggerType, CancellationToken cancellationToken = default) =>
        _backups.BackupToDefaultFolderAsync(triggerType, cancellationToken);
}
