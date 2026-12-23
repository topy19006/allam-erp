using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Backup;
using AllamErp.Shared;

namespace AllamErp.Infrastructure.Services;

/// <summary>
/// العمليات الخطيرة (بند ١٧٩): استعادة نسخة، ترقية، حذف سنة مالية — كلها بتاخد نسخة احتياطية
/// تلقائية باسم واضح قبلها، ولو النسخة فشلت العملية بتتمنع (مش تتنفذ من غير شبكة أمان).
/// </summary>
public sealed class GuardedOperationService
{
    private readonly BackupService _backups;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;

    public GuardedOperationService(BackupService backups, IAuditWriter audit, IClock clock)
    {
        _backups = backups;
        _audit = audit;
        _clock = clock;
    }

    /// <summary>نسخة أمان باسم واضح قبل العملية. فشلها = منع العملية.</summary>
    public async Task<Result<string>> BackupBeforeAsync(string operation, string folder,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return Result.Failure<string>(new Error("guard.folder", "مجلد النسخ الاحتياطي غير موجود — العملية اتوقفت"));

        var backup = await _backups.BackupAsync(folder, $"pre-{operation}", cancellationToken);
        if (backup.IsFailure)
            return Result.Failure<string>(new Error("guard.backup",
                $"مينفعش ننفّذ «{operation}» من غير نسخة احتياطية سليمة: {backup.Error.Message}"));

        await _audit.WriteAsync("guard.backup", nameof(GuardedOperationService), operation,
            newValueJson: backup.Value, reason: $"نسخة أمان قبل {operation}", cancellationToken: cancellationToken);
        return backup;
    }

    /// <summary>بينفّذ العملية بعد النسخة — ولو العملية فشلت النسخة بتفضل موجودة للرجوع.</summary>
    public async Task<Result<string>> RunAsync(string operation, string folder,
        Func<CancellationToken, Task<Result>> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        var backup = await BackupBeforeAsync(operation, folder, cancellationToken);
        if (backup.IsFailure) return Result.Failure<string>(backup.Error);

        var result = await action(cancellationToken);
        if (result.IsFailure)
        {
            await _audit.WriteAsync("guard.failed", nameof(GuardedOperationService), operation,
                newValueJson: result.Error.Code, reason: "العملية فشلت بعد النسخة — النسخة موجودة للرجوع",
                cancellationToken: cancellationToken);
            return Result.Failure<string>(new Error(result.Error.Code,
                $"{result.Error.Message} — النسخة الاحتياطية محفوظة في {backup.Value}"));
        }

        await _audit.WriteAsync("guard.done", nameof(GuardedOperationService), operation,
            newValueJson: backup.Value, cancellationToken: cancellationToken);
        return backup;
    }

    /// <summary>اسم واضح للنسخة: العملية + التاريخ، عشان أي حد يعرف دي نسخة إيه.</summary>
    public string BackupLabel(string operation) => $"نسخة أمان قبل {operation} — {_clock.Today:yyyy-MM-dd}";
}
