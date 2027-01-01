using System.Globalization;
using System.IO;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

/// <summary>رسمة للاختيار السريع من المكتبة جوه أمر الطباعة.</summary>
public sealed record DesignPickerItem(int Id, string Name, string Code, int Version, string FilePath)
{
    public string Label => $"{Name} · {Code} · نسخة {Version}";
}

/// <summary>بيانات استيراد رسمة من ملف على الجهاز.</summary>
public sealed record DesignImport(
    string Name,
    string? Code,
    int? CustomerId,
    decimal WidthCm,
    decimal HeightCm,
    int ColorCount,
    string? Placement,
    string? Notes,
    string SourcePath,
    DateOnly? ApprovedAt = null);

/// <summary>
/// مكتبة الرسمات: الأصل بيتحفظ كملف جوه مجلد البرنامج (مفيش إنترنت)، والبيانات في قاعدة البيانات،
/// وكل استخدام في أمر طباعة بيتسجل عشان تعرف الرسمة استُخدمت في أنهي أوامر.
/// </summary>
public sealed class DesignLibraryService
{
    /// <summary>حد أقصى ٤٠ ميجا للرسمة الواحدة — ملفات AI/EPS بتكبر.</summary>
    public const long MaxBytes = 40L * 1024 * 1024;

    private static readonly string[] AllowedExtensions =
    {
        ".jpg", ".jpeg", ".png", ".pdf", ".ai", ".eps", ".tif", ".tiff"
    };

    private static readonly string[] BlockedExtensions =
    {
        ".exe", ".dll", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".msi", ".scr", ".com", ".jar"
    };

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;

    public DesignLibraryService(IAppDbContext db, IClock clock, ICurrentUser user)
    {
        _db = db;
        _clock = clock;
        _user = user;
    }

    public static string Folder
    {
        get
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "designs");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    public async Task<Result<Design>> ImportAsync(DesignImport input, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            return Result.Failure<Design>(new Error("design.name", "اسم الرسمة مطلوب"));

        var check = Validate(input.SourcePath);
        if (check.IsFailure) return Result.Failure<Design>(check.Error);

        string target;
        try
        {
            var extension = Path.GetExtension(input.SourcePath).ToLowerInvariant();
            target = Path.Combine(Folder, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}{extension}");
            File.Copy(input.SourcePath, target, overwrite: false);
        }
        catch (Exception ex)
        {
            return Result.Failure<Design>(new Error("design.copy", $"مش قادر أحفظ الملف: {ex.Message}"));
        }

        var design = new Design
        {
            Name = input.Name.Trim(),
            Code = string.IsNullOrWhiteSpace(input.Code) ? await NextCodeAsync(cancellationToken) : input.Code!.Trim(),
            CustomerId = input.CustomerId,
            Version = 1,
            ApprovedAt = input.ApprovedAt,
            WidthCm = input.WidthCm,
            HeightCm = input.HeightCm,
            ColorCount = input.ColorCount,
            Placement = input.Placement,
            Notes = input.Notes,
            FilePath = target,
            OriginalFileName = Path.GetFileName(input.SourcePath),
            ContentType = ContentTypeOf(Path.GetExtension(input.SourcePath)),
            FileSizeBytes = new FileInfo(target).Length,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _user.UserId
        };

        _db.Designs.Add(design);
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(design);
    }

    /// <summary>نسخة جديدة من نفس الرسمة — القديمة بتفضل زي ما هي في السجل.</summary>
    public async Task<Result<Design>> NewVersionAsync(int designId, string sourcePath,
        CancellationToken cancellationToken = default)
    {
        var current = await _db.Designs.FirstOrDefaultAsync(d => d.Id == designId, cancellationToken);
        if (current is null) return Result.Failure<Design>(new Error("design.missing", "الرسمة مش موجودة"));

        var check = Validate(sourcePath);
        if (check.IsFailure) return Result.Failure<Design>(check.Error);

        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        var target = Path.Combine(Folder, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}{extension}");
        File.Copy(sourcePath, target, overwrite: false);

        current.Version += 1;
        current.FilePath = target;
        current.OriginalFileName = Path.GetFileName(sourcePath);
        current.ContentType = ContentTypeOf(extension);
        current.FileSizeBytes = new FileInfo(target).Length;
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(current);
    }

    public async Task<IReadOnlyList<Design>> SearchAsync(string? text, int? customerId,
        CancellationToken cancellationToken = default)
    {
        var query = _db.Designs.AsNoTracking().Where(d => d.IsActive);

        if (customerId is { } id) query = query.Where(d => d.CustomerId == id);
        if (!string.IsNullOrWhiteSpace(text))
        {
            var term = text.Trim();
            query = query.Where(d => d.Name.Contains(term) || d.Code.Contains(term));
        }

        return await query.OrderByDescending(d => d.CreatedAt).Take(200).ToListAsync(cancellationToken);
    }

    /// <summary>عدد الأوامر اللي استخدمت كل رسمة — بيتعرض في المكتبة.</summary>
    public async Task<IReadOnlyDictionary<int, int>> UsageCountsAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _db.DesignUsages.AsNoTracking()
            .GroupBy(u => u.DesignId)
            .Select(g => new { DesignId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(r => r.DesignId, r => r.Count);
    }

    /// <summary>يربط الرسمة بأمر طباعة ويسجّل الاستخدام.</summary>
    public async Task<Result> AttachToJobAsync(int designId, int printingJobId,
        CancellationToken cancellationToken = default)
    {
        var design = await _db.Designs.FirstOrDefaultAsync(d => d.Id == designId, cancellationToken);
        if (design is null) return Result.Failure(new Error("design.missing", "الرسمة مش موجودة"));

        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == printingJobId, cancellationToken);
        if (job is null) return Result.Failure(new Error("job.missing", "أمر الطباعة مش موجود"));

        job.DesignId = design.Id;
        job.DesignName = design.Name;
        job.ArtworkPath = design.FilePath;

        var existing = await _db.DesignUsages
            .FirstOrDefaultAsync(u => u.DesignId == designId && u.PrintingJobId == printingJobId, cancellationToken);

        if (existing is null)
        {
            _db.DesignUsages.Add(new DesignUsage
            {
                DesignId = designId,
                PrintingJobId = printingJobId,
                Version = design.Version,
                UsedAt = _clock.UtcNow,
                UsedByUserId = _user.UserId
            });
        }
        else
        {
            existing.Version = design.Version;
            existing.UsedAt = _clock.UtcNow;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>ربط بالرسمة بعد حفظ الأمر — بنلاقي الأمر برقمه.</summary>
    public async Task<Result> AttachToJobNumberAsync(string jobNumber, int designId,
        CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.JobNumber == jobNumber, cancellationToken);
        if (job is null) return Result.Failure(new Error("job.missing", "أمر الطباعة مش موجود"));
        return await AttachToJobAsync(designId, job.Id, cancellationToken);
    }

    /// <summary>قايمة مختصرة للاختيار من المكتبة.</summary>
    public async Task<IReadOnlyList<DesignPickerItem>> PickerAsync(CancellationToken cancellationToken = default) =>
        await _db.Designs.AsNoTracking()
            .Where(d => d.IsActive)
            .OrderByDescending(d => d.CreatedAt)
            .Take(200)
            .Select(d => new DesignPickerItem(d.Id, d.Name, d.Code, d.Version, d.FilePath))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DesignUsage>> UsagesAsync(int designId,
        CancellationToken cancellationToken = default) =>
        await _db.DesignUsages.AsNoTracking()
            .Where(u => u.DesignId == designId)
            .OrderByDescending(u => u.UsedAt)
            .Take(200)
            .ToListAsync(cancellationToken);

    private static Result Validate(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return Result.Failure(new Error("design.missing", "الملف مش موجود"));

        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (BlockedExtensions.Contains(extension))
            return Result.Failure(new Error("design.blocked", "الملفات التنفيذية ممنوعة"));
        if (!AllowedExtensions.Contains(extension))
            return Result.Failure(new Error("design.type",
                $"النوع {extension} مش مسموح — المسموح JPG/PNG/PDF/AI/EPS/TIF"));

        var size = new FileInfo(sourcePath).Length;
        if (size > MaxBytes)
            return Result.Failure(new Error("design.size",
                $"حجم الملف {(size / (1024.0 * 1024.0)).ToString("N1", CultureInfo.InvariantCulture)} ميجا — الحد الأقصى 40 ميجا"));

        return Result.Success();
    }

    private static string ContentTypeOf(string extension) => extension.ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".ai" => "application/postscript",
        ".eps" => "application/postscript",
        ".png" => "image/png",
        ".tif" or ".tiff" => "image/tiff",
        _ => "image/jpeg"
    };

    private async Task<string> NextCodeAsync(CancellationToken cancellationToken)
    {
        var count = await _db.Designs.CountAsync(cancellationToken);
        return $"DS-{count + 1:0000}";
    }
}
