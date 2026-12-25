using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>قناة واحدة جوه فصل، زي ما المحرك طلّعها.</summary>
public sealed record SeparationChannelInput(
    int PressOrder,
    string Name,
    string Kind,
    string InkHex,
    double AngleDegrees,
    double Lpi,
    double CoveragePercent,
    string? PreviewPath);

/// <summary>طلب حفظ فصل: التصميم وأمر التشغيل (اختياري) والقنوات والأفلام على القرص.</summary>
public sealed record SaveSeparationRequest(
    int? DesignId,
    int? PrintingJobId,
    string DesignName,
    string SourceFileName,
    string SourcePath,
    int ChannelCount,
    double Dpi,
    double DesignWidthCm,
    double DesignHeightCm,
    double InkGrams,
    int PreflightScore,
    string? OptionsJson,
    string? Warnings,
    string OutputFolder,
    string? FilmsPdfPath,
    string? PreviewPath,
    IReadOnlyList<SeparationChannelInput> Channels);

/// <summary>صف في جدول الفصول المحفوظة.</summary>
public sealed record SavedSeparationRow(
    int Id,
    string DesignName,
    int ChannelCount,
    double Dpi,
    string? JobNumber,
    string CreatedAt,
    double InkGrams,
    string? Warnings,
    bool PrintReady);

/// <summary>
/// حفظ فصول تصميمات السلك سكرين وربطها بالرسمة وأمر التشغيل.
/// المحرك نفسه في <c>Allam.Separation</c> ومش بيعرف حاجة عن قاعدة البيانات — الشاشة بتشغّله
/// وتبعته هنا للتوثيق.
/// </summary>
public sealed class DesignSeparationService
{
    public const int MinChannels = 1;
    public const int MaxChannels = 16;

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;

    public DesignSeparationService(IAppDbContext db, IClock clock, ICurrentUser user)
    {
        _db = db;
        _clock = clock;
        _user = user;
    }

    public async Task<Result<DesignSeparation>> SaveAsync(SaveSeparationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Channels.Count == 0)
            return Result.Failure<DesignSeparation>(new Error("separation.empty",
                "الفصل من غير قنوات — شغّل الفصل الأول قبل الحفظ."));

        if (request.ChannelCount is < MinChannels or > MaxChannels)
            return Result.Failure<DesignSeparation>(new Error("separation.channels",
                $"عدد الألوان لازم يكون من {MinChannels} لـ {MaxChannels}."));

        if (string.IsNullOrWhiteSpace(request.SourcePath))
            return Result.Failure<DesignSeparation>(new Error("separation.source",
                "ملف التصميم مش محدد — ارفع التصميم أو اختار رسمة من المكتبة."));

        // اسم التصميم بيطبع على ورقة المحضر وكارت التشغيل — اسم فاضي مش مفيد للمشغّل.
        if (string.IsNullOrWhiteSpace(request.DesignName))
            return Result.Failure<DesignSeparation>(new Error("separation.name",
                "اسم التصميم مطلوب — هو اللي بيتطبع على ورقة الشبلونات."));

        // الأعمدة nvarchar(250): مسار أطول من كده كان بيرمي SqlException وقت الحفظ
        // بدل ما يقول للمستخدم إن المسار طويل.
        foreach (var (label, value) in new[]
                 {
                     ("مسار التصميم", request.SourcePath),
                     ("مجلد الفصل", request.OutputFolder),
                     ("ملف الأفلام", request.FilmsPdfPath),
                     ("ملف المعاينة", request.PreviewPath),
                 })
        {
            if (value is { Length: > 250 })
                return Result.Failure<DesignSeparation>(new Error("separation.path",
                    $"{label} أطول من ٢٥٠ حرف — انقل مجلد البرنامج لمكان أقصر."));
        }

        if (request.DesignId is { } designId
            && !await _db.Designs.AnyAsync(d => d.Id == designId, cancellationToken))
            return Result.Failure<DesignSeparation>(new Error("separation.design",
                "الرسمة المختارة مش موجودة في المكتبة."));

        PrintingJob? job = null;
        if (request.PrintingJobId is { } jobId)
        {
            job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted,
                cancellationToken);
            if (job is null)
                return Result.Failure<DesignSeparation>(new Error("separation.job",
                    "أمر التشغيل المختار مش موجود أو محذوف."));
        }

        var separation = new DesignSeparation
        {
            DesignId = request.DesignId,
            PrintingJobId = request.PrintingJobId,
            DesignName = request.DesignName.Trim(),
            SourceFileName = request.SourceFileName,
            SourcePath = request.SourcePath,
            ChannelCount = request.ChannelCount,
            Dpi = request.Dpi,
            DesignWidthCm = request.DesignWidthCm,
            DesignHeightCm = request.DesignHeightCm,
            InkGrams = request.InkGrams,
            PreflightScore = request.PreflightScore,
            OptionsJson = request.OptionsJson,
            Warnings = request.Warnings,
            OutputFolder = request.OutputFolder,
            FilmsPdfPath = request.FilmsPdfPath,
            PreviewPath = request.PreviewPath,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _user.UserId,
            Channels = request.Channels
                .OrderBy(c => c.PressOrder)
                .Select(c => new DesignSeparationChannel
                {
                    PressOrder = c.PressOrder,
                    Name = c.Name,
                    Kind = c.Kind,
                    InkHex = c.InkHex,
                    AngleDegrees = c.AngleDegrees,
                    Lpi = c.Lpi,
                    CoveragePercent = c.CoveragePercent,
                    PreviewPath = c.PreviewPath
                })
                .ToList()
        };

        _db.DesignSeparations.Add(separation);

        // الربط بأمر التشغيل: عدد الألوان والشبلونات هو اللي طلع من الفصل — ده اللي بتتحسب
        // عليه تكلفة الأفلام والإيمولشن في القسم. الأفلام نفسها **مش** بتتعلم جاهزة هنا:
        // الحالة «معاينة» لحد ما تتعمل تجربة طباعة فعلية على قماش.
        if (job is not null)
        {
            job.ColorsCount = request.ChannelCount;
            if (request.ChannelCount > job.ScreensCount) job.ScreensCount = request.ChannelCount;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(separation);
    }

    public async Task<IReadOnlyList<SavedSeparationRow>> ListAsync(int? designId = null, int? printingJobId = null,
        int take = 50, CancellationToken cancellationToken = default)
    {
        var query = _db.DesignSeparations.AsNoTracking();
        if (designId is { } d) query = query.Where(x => x.DesignId == d);
        if (printingJobId is { } j) query = query.Where(x => x.PrintingJobId == j);

        var rows = await query.OrderByDescending(x => x.Id).Take(Math.Clamp(take, 1, 200))
            .Select(x => new { x.Id, x.DesignName, x.ChannelCount, x.Dpi, x.PrintingJobId, x.CreatedAt, x.InkGrams, x.Warnings })
            .ToListAsync(cancellationToken);

        var jobIds = rows.Where(r => r.PrintingJobId is not null).Select(r => r.PrintingJobId!.Value).Distinct().ToList();
        var jobNumbers = jobIds.Count == 0
            ? new Dictionary<int, string>()
            : await _db.PrintingJobs.AsNoTracking().Where(j => jobIds.Contains(j.Id))
                .ToDictionaryAsync(j => j.Id, j => j.JobNumber, cancellationToken);

        // الحالة جاية من تجربة الطباعة المحفوظة لكل فصل — استعلام واحد لكل الصفوف.
        // الحالة جاية من تجربة الطباعة المحفوظة لكل فصل — استعلام واحد لكل الصفوف.
        var trials = await new SeparationTrialStore(_db).GetManyAsync(rows.Select(r => r.Id).ToList(), cancellationToken);

        return rows.Select(r => new SavedSeparationRow(
            r.Id, r.DesignName, r.ChannelCount, r.Dpi,
            r.PrintingJobId is { } id && jobNumbers.TryGetValue(id, out var number) ? number : null,
            r.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
            r.InkGrams, r.Warnings,
            trials.TryGetValue(r.Id, out var trial) && trial.IsReady)).ToList();
    }

    /// <summary>
    /// تسجيل تجربة طباعة فعلية على القماش. الفصل بيفضل «معاينة» لحد ما التجربة تتعمل؛
    /// لما تطلع ناجحة بيتعلم جاهز للطباعة والأفلام بتتعلم جاهزة على أمر التشغيل المرتبط.
    /// </summary>
    public async Task<Result<SeparationTrialInfo>> RecordTrialAsync(int separationId, SeparationTrialRequest request,
        CancellationToken cancellationToken = default)
    {
        var separation = await _db.DesignSeparations
            .FirstOrDefaultAsync(x => x.Id == separationId, cancellationToken);
        if (separation is null)
            return Result.Failure<SeparationTrialInfo>(new Error("separation.missing",
                "الفصل المحفوظ مش موجود — احفظ الفصل من جديد."));

        if (string.IsNullOrWhiteSpace(request.Fabric))
            return Result.Failure<SeparationTrialInfo>(new Error("separation.trial.fabric",
                "اكتب القماش اللي اتعملت عليه التجربة."));

        var trial = new SeparationTrialInfo(
            request.TrialDate,
            request.Fabric.Trim(),
            request.GarmentColor.Trim(),
            request.Result == SeparationTrialResult.Ok ? "ok" : "adjust",
            string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            _clock.UtcNow);

        var written = await new SeparationTrialStore(_db)
            .WriteAsync(separationId, trial, _user.UserId, cancellationToken);
        if (written.IsFailure) return Result.Failure<SeparationTrialInfo>(written.Error);

        // تجربة ناجحة = الأفلام بقت جاهزة على أمر التشغيل، وعدد الألوان/الشبلونات جاي من الفصل.
        if (trial.IsReady && separation.PrintingJobId is { } jobId)
        {
            var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted,
                cancellationToken);
            if (job is not null)
            {
                job.FilmReady = true;
                job.ColorsCount = separation.ChannelCount;
                if (separation.ChannelCount > job.ScreensCount) job.ScreensCount = separation.ChannelCount;
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(trial);
    }

    public async Task<DesignSeparation?> GetAsync(int id, CancellationToken cancellationToken = default) =>
        await _db.DesignSeparations.AsNoTracking()
            .Include(x => x.Channels)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
}
