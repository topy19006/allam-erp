using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

public sealed record AttachmentGroup(string Area, int Files, long Bytes, int Missing);

/// <summary>نتيجة مسح المرفقات (بند ٦١): ملفات على القرص مش مربوطة، ومرفقات مسجلة ومش موجودة.</summary>
public sealed record AttachmentScanResult(IReadOnlyList<string> OrphanFiles, IReadOnlyList<string> MissingFiles,
    long OrphanBytes);

/// <summary>
/// صيانة المرفقات (١٣.٦): حجم المرفقات لكل قسم، وتنظيف/أرشفة القديم بموافقة مدير.
/// </summary>
public sealed class AttachmentMaintenanceService
{
    private readonly AppDbContext _db;
    private readonly ApprovalService _approvals;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;

    public AttachmentMaintenanceService(AppDbContext db, ApprovalService approvals, IAuditWriter audit, IClock clock)
    {
        _db = db;
        _approvals = approvals;
        _audit = audit;
        _clock = clock;
    }

    private sealed record AttachmentEntry(string Area, string Path, DateTime? Date);

    private async Task<List<AttachmentEntry>> EntriesAsync(CancellationToken cancellationToken)
    {
        var entries = new List<AttachmentEntry>();

        foreach (var expense in await _db.Expenses.AsNoTracking()
                     .Where(e => e.AttachmentPath != null && e.AttachmentPath != "")
                     .Select(e => new { e.AttachmentPath, e.ExpenseDate }).ToListAsync(cancellationToken))
        {
            entries.Add(new AttachmentEntry("المصروفات", expense.AttachmentPath!,
                expense.ExpenseDate.ToDateTime(TimeOnly.MinValue)));
        }

        foreach (var entry in await _db.JournalEntries.AsNoTracking()
                     .Where(e => e.AttachmentPath != null && e.AttachmentPath != "")
                     .Select(e => new { e.AttachmentPath, e.EntryDate }).ToListAsync(cancellationToken))
        {
            entries.Add(new AttachmentEntry("القيود اليومية", entry.AttachmentPath!,
                entry.EntryDate.ToDateTime(TimeOnly.MinValue)));
        }

        foreach (var job in await _db.PrintingJobs.AsNoTracking()
                     .Where(j => j.ArtworkPath != null && j.ArtworkPath != "")
                     .Select(j => new { j.ArtworkPath, j.CreatedAt }).ToListAsync(cancellationToken))
        {
            entries.Add(new AttachmentEntry("أوامر الطباعة (تصاميم)", job.ArtworkPath!, job.CreatedAt));
        }

        return entries;
    }

    /// <summary>
    /// بند ٦١: كل ملف على القرص في مجلدات المرفقات مش مربوط بأي مستند = يتيم،
    /// وكل مسار مسجل في القاعدة والملف مش موجود = مرفق مفقود.
    /// </summary>
    public async Task<AttachmentScanResult> ScanAsync(CancellationToken cancellationToken = default)
    {
        var entries = await EntriesAsync(cancellationToken);
        var known = new HashSet<string>(
            entries.Select(e => Path.GetFullPath(e.Path)).Where(p => !string.IsNullOrWhiteSpace(p)),
            StringComparer.OrdinalIgnoreCase);

        var missing = entries.Where(e => !File.Exists(e.Path)).Select(e => e.Path).Distinct().ToList();

        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(entry.Path));
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder)) folders.Add(folder);
        }

        var designFolder = await _db.AppSettings.AsNoTracking()
            .Where(s => s.Key == "Files.DesignFolder").Select(s => s.Value).FirstOrDefaultAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(designFolder) && Directory.Exists(designFolder))
            folders.Add(Path.GetFullPath(designFolder));

        var orphans = new List<string>();
        long orphanBytes = 0;
        foreach (var folder in folders)
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly); }
            catch { continue; }

            foreach (var file in files)
            {
                if (known.Contains(Path.GetFullPath(file))) continue;
                if (Path.GetFileName(file).StartsWith("~$", StringComparison.Ordinal)) continue;  // ملفات أوفيس المؤقتة
                orphans.Add(file);
                try { orphanBytes += new FileInfo(file).Length; } catch { /* ملف مقفول */ }
            }
        }

        return new AttachmentScanResult(orphans, missing, orphanBytes);
    }

    /// <summary>بند ٦١: نقل الملفات اليتيمة لمجلد حجر بدل حذفها — عشان ترجع لو اتضح إنها مهمة.</summary>
    public async Task<Result<int>> QuarantineOrphansAsync(string quarantineFolder,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(quarantineFolder))
            return Result.Failure<int>(new Error("attachments.folder", "مجلد الحجر غير محدد"));

        var scan = await ScanAsync(cancellationToken);
        if (scan.OrphanFiles.Count == 0) return Result.Success(0);

        Directory.CreateDirectory(quarantineFolder);
        var moved = 0;
        foreach (var file in scan.OrphanFiles)
        {
            try
            {
                var name = Path.GetFileName(file);
                var destination = Path.Combine(quarantineFolder, name);
                if (File.Exists(destination)) destination = Path.Combine(quarantineFolder, $"{Guid.NewGuid():N}-{name}");
                File.Move(file, destination);
                moved++;
            }
            catch
            {
                // ملف مستخدم أو مقفول: بيتسيب مكانه
            }
        }

        await _audit.WriteAsync("attachments.quarantine", nameof(AttachmentMaintenanceService), quarantineFolder,
            newValueJson: $"moved={moved}; orphans={scan.OrphanFiles.Count}", cancellationToken: cancellationToken);
        return Result.Success(moved);
    }

    public async Task<List<AttachmentGroup>> ReportAsync(CancellationToken cancellationToken = default)
    {
        var entries = await EntriesAsync(cancellationToken);
        var groups = new List<AttachmentGroup>();

        foreach (var area in entries.GroupBy(e => e.Area))
        {
            long bytes = 0;
            var missing = 0;
            foreach (var entry in area)
            {
                if (File.Exists(entry.Path))
                {
                    try { bytes += new FileInfo(entry.Path).Length; }
                    catch { missing++; }
                }
                else
                {
                    missing++;
                }
            }

            groups.Add(new AttachmentGroup(area.Key, area.Count(), bytes, missing));
        }

        return groups.OrderByDescending(g => g.Bytes).ToList();
    }

    /// <summary>أرشفة المرفقات الأقدم من تاريخ: بتنقل الملفات لمجلد أرشيف بعد موافقة المدير.</summary>
    public async Task<Result<int>> ArchiveOlderThanAsync(DateOnly cutoff, string targetFolder,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(targetFolder) || !Directory.Exists(targetFolder))
            return Result.Failure<int>(new Error("attachments.folder", "مجلد الأرشيف غير موجود"));

        var gate = await _approvals.RequireAsync(SensitiveActions.AttachmentCleanup, nameof(AttachmentMaintenanceService),
            cutoff.ToString("yyyy-MM-dd"), targetFolder, $"أرشفة مرفقات قبل {cutoff:yyyy-MM-dd}", cancellationToken);
        if (gate.IsFailure) return Result.Failure<int>(gate.Error);

        var entries = await EntriesAsync(cancellationToken);
        var moved = 0;

        foreach (var entry in entries.Where(e => e.Date is { } date && date.Date < cutoff.ToDateTime(TimeOnly.MinValue)))
        {
            if (!File.Exists(entry.Path)) continue;

            try
            {
                var name = Path.GetFileName(entry.Path);
                var destination = Path.Combine(targetFolder, name);
                if (File.Exists(destination)) destination = Path.Combine(targetFolder, $"{Guid.NewGuid():N}-{name}");
                File.Move(entry.Path, destination);
                moved++;
            }
            catch
            {
                // ملف مستخدم أو مقفول: بيتسيب مكانه ويتحسب في التقرير
            }
        }

        await _audit.WriteAsync("attachments.archive", nameof(AttachmentMaintenanceService),
            cutoff.ToString("yyyy-MM-dd"), newValueJson: $"moved={moved}", cancellationToken: cancellationToken);
        return Result.Success(moved);
    }
}
