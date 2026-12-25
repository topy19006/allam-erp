using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>نتيجة تجربة الطباعة على القماش.</summary>
public enum SeparationTrialResult
{
    /// <summary>طاب تمام — الفصل بقى جاهز للطباعة.</summary>
    Ok,
    /// <summary>محتاج تعديل — الفصل يفضل معاينة.</summary>
    Adjust,
}

/// <summary>تجربة طباعة فعلية على قماش: التاريخ والقماش والنتيجة.</summary>
public sealed record SeparationTrialRequest(
    DateOnly TrialDate,
    string Fabric,
    string GarmentColor,
    SeparationTrialResult Result,
    string? Notes);

/// <summary>تجربة محفوظة لفصل واحد.</summary>
public sealed record SeparationTrialInfo(
    DateOnly Date,
    string Fabric,
    string GarmentColor,
    string Result,
    string? Notes,
    DateTime RecordedAt)
{
    /// <summary>التجربة ناجحة = الفصل بقى جاهز للطباعة.</summary>
    public bool IsReady => string.Equals(Result, "ok", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// مخزن تجربة الطباعة لفصل — **المكان الوحيد** اللي بيعرف التجربة بتتخزن فين.
///
/// التخزين أعمدة على <c>DesignSeparations</c>: <c>TrialDate</c> (date) ·
/// <c>TrialFabric</c> · <c>TrialGarmentColor</c> · <c>TrialResult</c> · <c>TrialNotes</c>
/// (nvarchar(250)) · <c>TrialRecordedAt</c> (datetime2(0)) · <c>TrialRecordedByUserId</c> (int).
///
/// عمود لكل فصل مش جدول منفصل: الفصل بيتعلم «جاهز» من أول تجربة ناجحة، وتجربة تانية معناها
/// فصل جديد محفوظ. الجدول المنفصل يستاهل بس لو بقى مطلوب سجل تجارب متعدد بتقارير.
/// </summary>
public sealed class SeparationTrialStore
{
    private readonly IAppDbContext _db;

    public SeparationTrialStore(IAppDbContext db) => _db = db;

    public async Task<SeparationTrialInfo?> GetAsync(int separationId, CancellationToken cancellationToken = default)
    {
        var row = await _db.DesignSeparations.AsNoTracking()
            .Where(x => x.Id == separationId)
            .Select(x => new
            {
                x.TrialDate,
                x.TrialFabric,
                x.TrialGarmentColor,
                x.TrialResult,
                x.TrialNotes,
                x.TrialRecordedAt,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null) return null;
        return ToInfo(row.TrialDate, row.TrialFabric, row.TrialGarmentColor, row.TrialResult, row.TrialNotes,
            row.TrialRecordedAt);
    }

    /// <summary>تجارب كذا فصل في استعلام واحد — لقائمة الفصول المحفوظة.</summary>
    public async Task<IReadOnlyDictionary<int, SeparationTrialInfo>> GetManyAsync(
        IReadOnlyList<int> separationIds, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<int, SeparationTrialInfo>();
        if (separationIds.Count == 0) return result;

        var rows = await _db.DesignSeparations.AsNoTracking()
            .Where(x => separationIds.Contains(x.Id))
            .Select(x => new
            {
                x.Id,
                x.TrialDate,
                x.TrialFabric,
                x.TrialGarmentColor,
                x.TrialResult,
                x.TrialNotes,
                x.TrialRecordedAt,
            })
            .ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            if (ToInfo(row.TrialDate, row.TrialFabric, row.TrialGarmentColor, row.TrialResult, row.TrialNotes,
                    row.TrialRecordedAt) is { } trial)
                result[row.Id] = trial;
        }

        return result;
    }

    /// <summary>بيكتب التجربة على الفصل — واللي بيحفظ التغييرات هو اللي بينادي (مش هنا).</summary>
    public async Task<Result> WriteAsync(int separationId, SeparationTrialInfo trial, int? userId,
        CancellationToken cancellationToken = default)
    {
        var separation = await _db.DesignSeparations
            .FirstOrDefaultAsync(x => x.Id == separationId, cancellationToken);
        if (separation is null)
            return Result.Failure(new Error("separation.missing",
                "الفصل المحفوظ مش موجود — احفظ الفصل من جديد."));

        separation.TrialDate = trial.Date;
        separation.TrialFabric = trial.Fabric;
        separation.TrialGarmentColor = trial.GarmentColor;
        separation.TrialResult = trial.Result;
        separation.TrialNotes = trial.Notes;
        separation.TrialRecordedAt = trial.RecordedAt;
        separation.TrialRecordedByUserId = userId;
        return Result.Success();
    }

    private static SeparationTrialInfo? ToInfo(DateOnly? date, string? fabric, string? garment, string? result,
        string? notes, DateTime? recordedAt)
    {
        // فصل ما اتسجلتلوش تجربة = مفيش تاريخ ومفيش نتيجة → معاينة.
        if (date is null && string.IsNullOrWhiteSpace(result)) return null;

        return new SeparationTrialInfo(
            date ?? DateOnly.FromDateTime(recordedAt ?? DateTime.UtcNow),
            fabric ?? string.Empty,
            garment ?? string.Empty,
            string.IsNullOrWhiteSpace(result) ? "adjust" : result!,
            string.IsNullOrWhiteSpace(notes) ? null : notes,
            recordedAt ?? DateTime.UtcNow);
    }
}
