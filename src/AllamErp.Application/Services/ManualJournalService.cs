using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record ManualJournalRow(int Id, string Number, DateOnly Date, string? Reason, decimal Debit,
    decimal Credit, bool IsPosted, int? ApprovedByUserId);

/// <summary>
/// القيود اليدوية: سبب إلزامي، تتحفظ كمسودة، وماتأثرش على الدفاتر غير لما مدير يعتمدها،
/// وبتظهر في تقرير القيود اليدوية الشهري.
/// </summary>
public sealed class ManualJournalService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public ManualJournalService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<JournalEntry>> CreateDraftAsync(DateOnly date, IReadOnlyList<JournalLineRequest> lines,
        string reason, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Create))
            return Result.Failure<JournalEntry>(new Error("manual.permission", "لا تملك صلاحية إنشاء قيد يدوي"));
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<JournalEntry>(new Error("manual.reason", "سبب القيد اليدوي مطلوب"));

        var result = await _posting.CreateDraftAsync(new PostJournalRequest(date, lines, "manual",
            string.IsNullOrWhiteSpace(reason) ? null : reason, Reason: reason), reason, cancellationToken);

        if (result.IsSuccess)
        {
            await _audit.WriteAsync("journal.manual.draft", nameof(JournalEntry), result.Value.Id.ToString(),
                newValueJson: $"lines={lines.Count}", reason: reason, cancellationToken: cancellationToken);
        }

        return result;
    }

    /// <summary>
    /// ربط مستند (صورة أو PDF) بالقيد — دليل القيد. المستند بيتربط بالقيد سواء كان مسودة أو مرحّل،
    /// وكل ربط بيتسجل في سجل التدقيق عشان يبان مين ربط إيه وامتى.
    /// </summary>
    public async Task<Result<JournalEntry>> AttachDocumentAsync(int entryId, string documentPath,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<JournalEntry>(new Error("manual.permission", "ربط مستند بالقيد يحتاج صلاحية تعديل الحسابات"));
        if (string.IsNullOrWhiteSpace(documentPath))
            return Result.Failure<JournalEntry>(new Error("manual.document", "مسار المستند مطلوب"));

        var entry = await _db.JournalEntries.FirstOrDefaultAsync(e => e.Id == entryId, cancellationToken);
        if (entry is null)
            return Result.Failure<JournalEntry>(new Error("journal.missing", "القيد غير موجود"));

        var previous = entry.AttachmentPath;
        entry.AttachmentPath = documentPath.Trim();
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("journal.attach", nameof(JournalEntry), entry.Id.ToString(),
            oldValueJson: previous, newValueJson: entry.AttachmentPath,
            reason: "ربط مستند بالقيد", cancellationToken: cancellationToken);
        return Result.Success(entry);
    }

    /// <summary>اعتماد المسودة — للمدير أو المحاسب اللي عنده صلاحية تعديل الحسابات.</summary>
    public async Task<Result<JournalEntry>> ApproveAsync(int entryId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<JournalEntry>(new Error("manual.permission", "اعتماد القيود اليدوية للمدير فقط"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var result = await _posting.ApproveDraftAsync(entryId, _currentUser.UserId, cancellationToken);
        if (result.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return result;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _audit.WriteAsync("journal.manual.approve", nameof(JournalEntry), entryId.ToString(),
            newValueJson: result.Value.EntryNumber, cancellationToken: cancellationToken);
        return result;
    }

    public async Task<Result> DeleteDraftAsync(int entryId, string reason, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Delete))
            return Result.Failure(new Error("manual.permission", "حذف المسودة يحتاج صلاحية حذف في الحسابات"));

        var result = await _posting.DeleteDraftAsync(entryId, reason, cancellationToken);
        if (result.IsSuccess)
        {
            await _audit.WriteAsync("journal.manual.delete", nameof(JournalEntry), entryId.ToString(),
                reason: reason, cancellationToken: cancellationToken);
        }

        return result;
    }

    public async Task<List<ManualJournalRow>> ListAsync(DateOnly fromDate, DateOnly toDate, bool onlyDrafts = false,
        CancellationToken cancellationToken = default)
    {
        var query = from entry in _db.JournalEntries.AsNoTracking()
            where entry.JournalType == "manual" && entry.EntryDate >= fromDate && entry.EntryDate <= toDate
            select entry;
        if (onlyDrafts) query = query.Where(e => !e.IsPosted);

        var entries = await query.OrderBy(e => e.EntryDate).ThenBy(e => e.Id).Take(500)
            .Select(e => new
            {
                e.Id, e.EntryNumber, e.EntryDate, e.Reason, e.IsPosted, e.ApprovedByUserId,
                Debit = e.Lines.Sum(l => l.Debit),
                Credit = e.Lines.Sum(l => l.Credit)
            }).ToListAsync(cancellationToken);

        return entries.Select(e => new ManualJournalRow(e.Id, e.EntryNumber, e.EntryDate, e.Reason,
            RoundingPolicy.Money(e.Debit), RoundingPolicy.Money(e.Credit), e.IsPosted, e.ApprovedByUserId)).ToList();
    }

    /// <summary>تقرير القيود اليدوية الشهري: كل القيود اليدوية في الشهر وحالتها.</summary>
    public async Task<List<ManualJournalRow>> MonthlyReportAsync(string month,
        CancellationToken cancellationToken = default)
    {
        if (!DateTime.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var parsed))
            return new List<ManualJournalRow>();

        var start = DateOnly.FromDateTime(parsed);
        return await ListAsync(start, start.AddMonths(1).AddDays(-1), false, cancellationToken);
    }
}
