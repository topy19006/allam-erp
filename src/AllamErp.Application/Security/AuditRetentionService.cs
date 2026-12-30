using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Security;

public sealed record RetentionPolicy(int Months, bool Enabled)
{
    public const int DefaultMonths = 24;
}

public sealed record RetentionPreview(DateTime Cutoff, int RowsToArchive, DateTime? OldestRow, DateTime? NewestRow,
    bool Enabled);

/// <summary>
/// سياسة الاحتفاظ بالسجلات (بند ٢٤): سجل التغييرات بيكبر بلا حد.
/// التصدير بيحصل الأول لملف JSON، وبعد ما يتأكد إن الملف اتكتب، بيتمسح القديم.
/// والتقليم بيتشغّل تلقائيًا بعد أي نسخة احتياطية.
/// </summary>
public sealed class AuditRetentionService
{
    public const string MonthsKey = "Security.AuditRetentionMonths";
    public const string EnabledKey = "Security.AuditRetentionEnabled";
    public const string FolderKey = "Security.AuditArchiveFolder";

    private readonly IAppDbContext _db;
    private readonly SettingsService _settings;
    private readonly IClock _clock;
    private readonly IAuditWriter _audit;

    public AuditRetentionService(IAppDbContext db, SettingsService settings, IClock clock, IAuditWriter audit)
    {
        _db = db;
        _settings = settings;
        _clock = clock;
        _audit = audit;
    }

    public async Task<RetentionPolicy> PolicyAsync(CancellationToken cancellationToken = default)
    {
        var months = (int)await _settings.GetDecimalAsync(MonthsKey, RetentionPolicy.DefaultMonths, cancellationToken);
        var enabled = await _settings.GetBoolAsync(EnabledKey, true, cancellationToken);
        return new RetentionPolicy(Math.Clamp(months, 6, 120), enabled);
    }

    public async Task<Result> SavePolicyAsync(RetentionPolicy policy, CancellationToken cancellationToken = default)
    {
        if (policy.Months is < 6 or > 120)
            return Result.Failure(new Error("retention.months", "مدة الاحتفاظ بالسجل من ٦ إلى ١٢٠ شهر"));

        await _settings.SetAsync(MonthsKey, policy.Months.ToString(), cancellationToken);
        await _settings.SetAsync(EnabledKey, policy.Enabled.ToString(), cancellationToken);
        await _audit.WriteAsync("settings.auditRetention", nameof(AppSetting), "Audit",
            newValueJson: $"{policy.Months};{policy.Enabled}", cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<RetentionPreview> PreviewAsync(CancellationToken cancellationToken = default)
    {
        var policy = await PolicyAsync(cancellationToken);
        var cutoff = _clock.UtcNow.AddMonths(-policy.Months);

        var query = _db.AuditLogs.AsNoTracking();
        var rows = await query.CountAsync(a => a.At < cutoff, cancellationToken);
        var oldest = await query.OrderBy(a => a.At).Select(a => (DateTime?)a.At).FirstOrDefaultAsync(cancellationToken);
        var newest = await query.OrderByDescending(a => a.At).Select(a => (DateTime?)a.At)
            .FirstOrDefaultAsync(cancellationToken);

        return new RetentionPreview(cutoff, rows, oldest, newest, policy.Enabled);
    }

    /// <summary>بيصدّر السجل القديم لملف، وبعد ما يتأكد إن الملف اتكتب، بيحذف الصفوف القديمة.</summary>
    public async Task<Result<string>> ArchiveAndTrimAsync(CancellationToken cancellationToken = default)
    {
        var policy = await PolicyAsync(cancellationToken);
        if (!policy.Enabled)
            return Result.Failure<string>(new Error("retention.off", "سياسة الاحتفاظ بالسجل مقفولة من الإعدادات"));

        var cutoff = _clock.UtcNow.AddMonths(-policy.Months);
        var rows = await _db.AuditLogs.AsNoTracking()
            .Where(a => a.At < cutoff)
            .OrderBy(a => a.At)
            .ToListAsync(cancellationToken);

        if (rows.Count == 0)
            return Result<string>.Success(string.Empty);

        var folder = await ArchiveFolderAsync(cancellationToken);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"audit-archive-{_clock.UtcNow:yyyyMMdd-HHmmss}.json");

        await using (var stream = File.Create(path))
        {
            await JsonSerializer.SerializeAsync(stream, rows, new JsonSerializerOptions { WriteIndented = true },
                cancellationToken);
        }

        var written = new FileInfo(path);
        if (!written.Exists || written.Length == 0)
            return Result.Failure<string>(new Error("retention.archive", "فشل تصدير السجل قبل الحذف، مفيش حاجة اتمسحت"));

        // الحذف مسموح من هنا بس، وبعد ما الملف اتأرشف واتأكدنا إنه مش فاضي.
        _db.AllowAuditTrim = true;
        try
        {
            _db.AuditLogs.RemoveRange(rows);
            await _db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            _db.AllowAuditTrim = false;
        }

        await _audit.WriteAsync("audit.trim", nameof(AuditLog), null,
            newValueJson: $"{rows.Count};{path}", reason: $"أقدم من {cutoff:yyyy-MM-dd}", cancellationToken: cancellationToken);

        return Result.Success(path);
    }

    /// <summary>بينده النسخ المجدول بعد كل نسخة ناجحة — عشان التقليم مايحصلش قبل ما البيانات تتأمن.</summary>
    public async Task<Result<string>> RunAfterBackupAsync(CancellationToken cancellationToken = default)
    {
        var policy = await PolicyAsync(cancellationToken);
        if (!policy.Enabled) return Result<string>.Success(string.Empty);

        // التقليم بيتنفّذ بس بعد نسخة احتياطية ناجحة ومتحقق منها. لو النسخة فشلت أو مااتعملتش
        // خالص، مفيش مسح لسجل التدقيق — الأرشيف في ملف مش بديل عن نسخة قاعدة.
        if (!await BackupIsFreshAsync(cancellationToken)) return Result<string>.Success(string.Empty);

        return await ArchiveAndTrimAsync(cancellationToken);
    }

    /// <summary>آخر نسخة احتياطية ناجحة خلال آخر ٢٤ ساعة؟ (بيتكتب من RegisterBackupSuccessAsync).</summary>
    private async Task<bool> BackupIsFreshAsync(CancellationToken cancellationToken)
    {
        var stored = await _settings.GetAsync(AdminSettingKeys.BackupLastSuccessAt, cancellationToken);
        if (string.IsNullOrWhiteSpace(stored)) return false;

        if (!DateTime.TryParse(stored, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                out var lastSuccess))
            return false;

        return _clock.UtcNow - lastSuccess <= TimeSpan.FromHours(24);
    }

    private async Task<string> ArchiveFolderAsync(CancellationToken cancellationToken)
    {
        var configured = await _settings.GetAsync(FolderKey, cancellationToken);
        if (!string.IsNullOrWhiteSpace(configured)) return configured;

        var backupFolder = await _settings.GetAsync(SettingKeys.BackupFolder, cancellationToken);
        if (!string.IsNullOrWhiteSpace(backupFolder)) return Path.Combine(backupFolder, "audit");

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(local, "AllamERP", "audit");
    }
}
