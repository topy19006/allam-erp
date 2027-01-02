using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record JournalLineRequest(int AccountId, decimal Debit, decimal Credit, int? CostCenterId = null, string? Description = null);

public sealed record PostJournalRequest(
    DateOnly EntryDate,
    IReadOnlyList<JournalLineRequest> Lines,
    string JournalType = "system",
    string? Description = null,
    string? ReferenceType = null,
    int? ReferenceId = null,
    string? Reason = null);

/// <summary>
/// The only path that creates journal entries. Every module posts through here so that
/// balance, period state, numbering and account balances are handled once.
/// Callers are responsible for wrapping the whole posting in a transaction.
/// </summary>
public sealed class JournalPostingService
{
    private readonly IAppDbContext _db;
    private readonly IDocumentSequenceService _numbers;
    private readonly IClock _clock;
    private readonly ICurrentUser? _currentUser;
    private readonly IAuditWriter? _audit;

    public JournalPostingService(IAppDbContext db, IDocumentSequenceService numbers, IClock clock,
        ICurrentUser? currentUser = null, IAuditWriter? audit = null)
    {
        _db = db;
        _numbers = numbers;
        _clock = clock;
        _currentUser = currentUser;
        _audit = audit;
    }

    public Task<Result<JournalEntry>> PostAsync(PostJournalRequest request, CancellationToken cancellationToken = default) =>
        PostAsync(request, allowClosedPeriod: false, cancellationToken);

    /// <summary>
    /// allowClosedPeriod مقصورة على القيود العكسية اللي بتعملها الخدمة نفسها (زي إعادة فتح سنة مقفولة):
    /// القيد العكسي لازم يتسجل في الفترة المقفولة نفسها عشان يلغي أثر قيد الإقفال، والفترات بتفضل مقفولة.
    /// أي نوع قيد تاني بيتفحص عادي حتى لو طلب السماح.
    /// </summary>
    internal async Task<Result<JournalEntry>> PostAsync(PostJournalRequest request, bool allowClosedPeriod,
        CancellationToken cancellationToken = default)
    {
        var validation = JournalRules.Validate(request.Lines
            .Select(l => new JournalLineInput(l.AccountId, l.Debit, l.Credit, l.CostCenterId, l.Description))
            .ToList());

        if (validation.Count > 0)
            return Result.Failure<JournalEntry>(new Error("journal.invalid", string.Join(" | ", validation)));

        var year = await _db.FiscalYears
            .FirstOrDefaultAsync(y => y.StartDate <= request.EntryDate && y.EndDate >= request.EntryDate, cancellationToken);
        if (year is null)
            return Result.Failure<JournalEntry>(new Error("journal.noYear", "لا توجد سنة مالية تغطي تاريخ القيد"));

        var period = await _db.FiscalPeriods
            .FirstOrDefaultAsync(p => p.FiscalYearId == year.Id
                                      && p.StartDate <= request.EntryDate
                                      && p.EndDate >= request.EntryDate, cancellationToken);
        if (period is null)
            return Result.Failure<JournalEntry>(new Error("journal.noPeriod", "لا توجد فترة مالية تغطي تاريخ القيد"));

        // القيد العكسي وقيد الإقفال بيكتبوا في السنة اللي بيخصوها حتى لو فتراتها مقفولة:
        // الاتنين بيتعملوا من خدمة إقفال السنة نفسها، مش من مسار ترحيل عادي.
        var systemReversal = allowClosedPeriod
                             && (string.Equals(request.JournalType, "reversal", StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(request.JournalType, "closing", StringComparison.OrdinalIgnoreCase));
        if (!systemReversal && !string.Equals(period.Status, FiscalStatus.Open, StringComparison.OrdinalIgnoreCase))
            return Result.Failure<JournalEntry>(new Error("journal.periodClosed",
                "الفترة المالية مغلقة أو مقفلة، لا يمكن الترحيل فيها"));

        var entryNumber = await _numbers.NextAsync(DocumentNumber.JournalEntry, year.YearCode, cancellationToken);

        var entry = new JournalEntry
        {
            EntryNumber = entryNumber,
            JournalType = request.JournalType,
            FiscalYear = year.YearCode,
            PeriodId = period.Id,
            EntryDate = request.EntryDate,
            Description = request.Description,
            ReferenceType = request.ReferenceType,
            ReferenceId = request.ReferenceId,
            Reason = request.Reason,
            IsPosted = true,
            CreatedAt = _clock.UtcNow
        };

        foreach (var line in request.Lines)
        {
            entry.Lines.Add(new JournalLine
            {
                AccountId = line.AccountId,
                Debit = line.Debit,
                Credit = line.Credit,
                CostCenterId = line.CostCenterId,
                Description = line.Description
            });
        }

        // الفحص قبل الإضافة: أي تحقق ممكن يفشل لازم يسبق أي Add، وإلا القيد يفضل متتبَّع
        // في الـDbContext بعد الفشل وأول SaveChanges تاني في نفس الـscope هيكتبه
        // بترقيم مستهلك ومن غير تحديث أرصدة الحسابات.
        var accountIds = request.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await _db.Accounts.Where(a => accountIds.Contains(a.Id)).ToListAsync(cancellationToken);
        if (accounts.Count != accountIds.Count)
            return Result.Failure<JournalEntry>(new Error("journal.account", "أحد الحسابات غير موجود"));

        _db.JournalEntries.Add(entry);

        foreach (var line in request.Lines)
        {
            var account = accounts.First(a => a.Id == line.AccountId);
            account.Balance += line.Debit - line.Credit;
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsClosedPeriodAbort(ex))
        {
            // القاعدة رفضت القيد لأن الفترة اتقفلت بعد الفحص وقبل الكتابة. بنرجّع رسالة
            // مفهومة، وبعد ما نشيل القيد من التتبّع ونرجّع أرصدة الحسابات اللي عدّلناها —
            // وإلا القيد يفضل معلّق في الذاكرة وأول حفظ تاني يكتبه بترقيم مستهلك.
            Detach(entry, accounts, request);
            return ClosedPeriodFailure();
        }

        return Result.Success(entry);
    }

    private static Result<JournalEntry> ClosedPeriodFailure() =>
        Result.Failure<JournalEntry>(new Error(FiscalAbortCodes.ClosedPeriod,
            "الفترة المالية اتقفلت أثناء تسجيل القيد — القيد اترفض ومفيش حاجة اتسجلت. " +
            "لو القيد لازم يتحسب، افتح الفترة أو سجّله بتاريخ فترة مفتوحة."));

    private static bool IsClosedPeriodAbort(Exception ex) =>
        ex.ToString().Contains(FiscalAbortCodes.ClosedPeriod, StringComparison.Ordinal);

    private void Detach(JournalEntry entry, IReadOnlyList<Account> accounts, PostJournalRequest request)
    {
        if (_db is not DbContext context) return;
        foreach (var line in entry.Lines.ToList()) context.Entry(line).State = EntityState.Detached;
        context.Entry(entry).State = EntityState.Detached;
        foreach (var line in request.Lines)
        {
            var account = accounts.First(a => a.Id == line.AccountId);
            account.Balance -= line.Debit - line.Credit;
        }
    }

    /// <summary>
    /// بند ١٤: القيد المرحّل ممنوع يتعدل أو يتمسح. التصحيح بقيد عكسي مربوط بالقيد الأصلي.
    /// </summary>
    public static Result EnsureEditable(JournalEntry? entry) =>
        entry is { IsPosted: true }
            ? Result.Failure(new Error("journal.posted",
                $"القيد {entry.EntryNumber} مرحّل وممنوع يتعدل أو يتمسح. الصح: اعمل قيد عكسي بتاريخ الإلغاء مربوط بيه."))
            : Result.Success();

    /// <summary>Corrects a posted entry with a linked reversing entry. An entry can be reversed only once.</summary>
    public Task<Result<JournalEntry>> ReverseAsync(int entryId, DateOnly reversalDate, string reason,
        CancellationToken cancellationToken = default) =>
        ReverseCoreAsync(entryId, reversalDate, reason, allowClosedPeriod: false, cancellationToken);

    /// <summary>عكس قيد جوه فترة مقفولة — للخدمات الداخلية بس (إعادة فتح سنة مقفولة).</summary>
    internal Task<Result<JournalEntry>> ReverseInClosedPeriodAsync(int entryId, DateOnly reversalDate, string reason,
        CancellationToken cancellationToken = default) =>
        ReverseCoreAsync(entryId, reversalDate, reason, allowClosedPeriod: true, cancellationToken);

    private async Task<Result<JournalEntry>> ReverseCoreAsync(int entryId, DateOnly reversalDate, string reason,
        bool allowClosedPeriod, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<JournalEntry>(new Error("journal.reason", "سبب العكس مطلوب"));

        var original = await _db.JournalEntries.Include(e => e.Lines)
            .FirstOrDefaultAsync(e => e.Id == entryId, cancellationToken);
        if (original is null)
            return Result.Failure<JournalEntry>(new Error("journal.missing", "القيد غير موجود"));

        var alreadyReversed = await _db.JournalEntries.AnyAsync(e => e.ReversedEntryId == entryId, cancellationToken);
        if (alreadyReversed)
            return Result.Failure<JournalEntry>(new Error("journal.reversed", "هذا القيد معكوس بالفعل"));

        var lines = original.Lines
            .Select(l => new JournalLineRequest(l.AccountId, l.Credit, l.Debit, l.CostCenterId, l.Description))
            .ToList();

        var result = await PostAsync(new PostJournalRequest(
            reversalDate,
            lines,
            "reversal",
            $"عكس القيد {original.EntryNumber}: {reason}",
            original.ReferenceType,
            original.ReferenceId), allowClosedPeriod, cancellationToken);

        if (result.IsFailure) return result;

        result.Value.ReversedEntryId = original.Id;
        result.Value.ReversalReason = reason;
        await _db.SaveChangesAsync(cancellationToken);
        return result;
    }

    /// <summary>
    /// قيد يدوي كمسودة: بيتحقق من التوازن والفترة، لكنه ماياخدش رقم رسمي ولا بيأثر على الأرصدة
    /// إلا بعد موافقة مدير. الرقم بيتاخد وقت الاعتماد، فالمسودة اللي اتشالت ما بتعملش فجوة ترقيم.
    /// </summary>
    public async Task<Result<JournalEntry>> CreateDraftAsync(PostJournalRequest request, string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<JournalEntry>(new Error("journal.reason", "سبب القيد اليدوي مطلوب"));

        var validation = JournalRules.Validate(request.Lines
            .Select(l => new JournalLineInput(l.AccountId, l.Debit, l.Credit, l.CostCenterId, l.Description))
            .ToList());
        if (validation.Count > 0)
            return Result.Failure<JournalEntry>(new Error("journal.invalid", string.Join(" | ", validation)));

        var year = await _db.FiscalYears
            .FirstOrDefaultAsync(y => y.StartDate <= request.EntryDate && y.EndDate >= request.EntryDate, cancellationToken);
        if (year is null)
            return Result.Failure<JournalEntry>(new Error("journal.noYear", "لا توجد سنة مالية تغطي تاريخ القيد"));

        var period = await _db.FiscalPeriods
            .FirstOrDefaultAsync(p => p.FiscalYearId == year.Id
                                      && p.StartDate <= request.EntryDate && p.EndDate >= request.EntryDate, cancellationToken);
        if (period is null)
            return Result.Failure<JournalEntry>(new Error("journal.noPeriod", "لا توجد فترة مالية تغطي تاريخ القيد"));
        if (!string.Equals(period.Status, FiscalStatus.Open, StringComparison.OrdinalIgnoreCase))
            return Result.Failure<JournalEntry>(new Error("journal.periodClosed",
                "الفترة المالية مغلقة أو مقفلة، لا يمكن الترحيل فيها"));

        var entry = new JournalEntry
        {
            EntryNumber = "DR-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
            JournalType = string.IsNullOrWhiteSpace(request.JournalType) ? "manual" : request.JournalType,
            FiscalYear = year.YearCode,
            PeriodId = period.Id,
            EntryDate = request.EntryDate,
            Description = request.Description,
            ReferenceType = request.ReferenceType,
            ReferenceId = request.ReferenceId,
            Reason = reason,
            IsPosted = false,
            CreatedAt = _clock.UtcNow
        };

        foreach (var line in request.Lines)
        {
            entry.Lines.Add(new JournalLine
            {
                AccountId = line.AccountId,
                Debit = line.Debit,
                Credit = line.Credit,
                CostCenterId = line.CostCenterId,
                Description = line.Description
            });
        }

        var accountIds = request.Lines.Select(l => l.AccountId).Distinct().ToList();
        var found = await _db.Accounts.CountAsync(a => accountIds.Contains(a.Id), cancellationToken);
        if (found != accountIds.Count)
            return Result.Failure<JournalEntry>(new Error("journal.account", "أحد الحسابات غير موجود"));

        _db.JournalEntries.Add(entry);
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(entry);
    }

    /// <summary>اعتماد مسودة قيد يدوي: بياخد رقم رسمي، ويتحسب على الأرصدة، ويتسجل مين اعتمده.</summary>
    public async Task<Result<JournalEntry>> ApproveDraftAsync(int entryId, int? approverUserId,
        CancellationToken cancellationToken = default)
    {
        var entry = await _db.JournalEntries.Include(e => e.Lines)
            .FirstOrDefaultAsync(e => e.Id == entryId, cancellationToken);
        if (entry is null) return Result.Failure<JournalEntry>(new Error("journal.missing", "القيد غير موجود"));
        if (entry.IsPosted)
            return Result.Failure<JournalEntry>(new Error("journal.posted", "القيد مرحّل بالفعل"));

        var year = await _db.FiscalYears
            .FirstOrDefaultAsync(y => y.StartDate <= entry.EntryDate && y.EndDate >= entry.EntryDate, cancellationToken);
        if (year is null)
            return Result.Failure<JournalEntry>(new Error("journal.noYear", "لا توجد سنة مالية تغطي تاريخ القيد"));

        var period = await _db.FiscalPeriods
            .FirstOrDefaultAsync(p => p.FiscalYearId == year.Id
                                      && p.StartDate <= entry.EntryDate && p.EndDate >= entry.EntryDate, cancellationToken);
        if (period is null)
            return Result.Failure<JournalEntry>(new Error("journal.noPeriod", "لا توجد فترة مالية تغطي تاريخ القيد"));
        if (!string.Equals(period.Status, FiscalStatus.Open, StringComparison.OrdinalIgnoreCase))
            return Result.Failure<JournalEntry>(new Error("journal.periodClosed",
                "الفترة المالية مغلقة أو مقفلة، لا يمكن الترحيل فيها"));

        var validation = JournalRules.Validate(entry.Lines
            .Select(l => new JournalLineInput(l.AccountId, l.Debit, l.Credit, l.CostCenterId, l.Description)).ToList());
        if (validation.Count > 0)
            return Result.Failure<JournalEntry>(new Error("journal.invalid", string.Join(" | ", validation)));

        // نفس القاعدة: فحص الحسابات قبل أخذ رقم رسمي وقبل تحويل القيد لـ«مرحّل».
        // قبل كده كان بياخد رقم وبيعلّم IsPosted قبل الفحص، فالفشل بيسيب قيد مرحّل بلا أرصدة.
        var accountIds = entry.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await _db.Accounts.Where(a => accountIds.Contains(a.Id)).ToListAsync(cancellationToken);
        foreach (var line in entry.Lines)
        {
            if (accounts.All(a => a.Id != line.AccountId))
                return Result.Failure<JournalEntry>(new Error("journal.account", "أحد الحسابات غير موجود"));
        }

        var number = await _numbers.NextAsync(DocumentNumber.JournalEntry, year.YearCode, cancellationToken);
        entry.EntryNumber = number;
        entry.FiscalYear = year.YearCode;
        entry.PeriodId = period.Id;
        entry.IsPosted = true;
        entry.ApprovedByUserId = approverUserId;
        entry.ApprovedAt = _clock.UtcNow;

        foreach (var line in entry.Lines)
        {
            var account = accounts.First(a => a.Id == line.AccountId);
            account.Balance += line.Debit - line.Credit;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(entry);
    }

    /// <summary>حذف مسودة قيد يدوي — ممنوع على قيد مرحّل (التصحيح بقيد عكسي).</summary>
    public async Task<Result> DeleteDraftAsync(int entryId, string reason, CancellationToken cancellationToken = default)
    {
        // JournalEntry مش مربوط في EntityAccessMap، فالفحص هنا هو خط الدفاع نفسه —
        // أي مستخدم داخل باسم لازم يكون عنده صلاحية حذف في الحسابات.
        if (_currentUser?.UserId is not null
            && !_currentUser.HasPermission(Modules.Accounting, PermissionAction.Delete))
            return Result.Failure(new Error("journal.permission", "حذف مسودة القيد يحتاج صلاحية حذف في الحسابات"));

        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure(new Error("journal.reason", "سبب حذف المسودة مطلوب"));

        var entry = await _db.JournalEntries.Include(e => e.Lines)
            .FirstOrDefaultAsync(e => e.Id == entryId, cancellationToken);
        if (entry is null) return Result.Failure(new Error("journal.missing", "القيد غير موجود"));
        if (entry.IsPosted)
            return Result.Failure(new Error("journal.posted", "القيد مرحّل — التصحيح بقيد عكسي مش بالحذف"));

        var oldValue = $"number={entry.EntryNumber};date={entry.EntryDate:yyyy-MM-dd};"
                       + $"lines={entry.Lines.Count};debit={entry.Lines.Sum(l => l.Debit)}";
        _db.JournalLines.RemoveRange(entry.Lines);
        _db.JournalEntries.Remove(entry);
        await _db.SaveChangesAsync(cancellationToken);

        if (_audit is not null)
            await _audit.WriteAsync("journal.draft.delete", nameof(JournalEntry), entryId.ToString(),
                oldValueJson: oldValue, reason: reason.Trim(), cancellationToken: cancellationToken);

        return Result.Success();
    }

    public async Task<int?> ResolveAccountIdAsync(string mappingKey, CancellationToken cancellationToken = default)
    {
        var mapping = await _db.AccountMappings.AsNoTracking()
            .FirstOrDefaultAsync(m => m.MappingKey == mappingKey, cancellationToken);
        if (mapping is null) return null;

        var account = await _db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Code == mapping.AccountCode, cancellationToken);
        return account?.Id;
    }

    /// <summary>
    /// بيرجع حساب المفتاح، ولو مش مربوط (قاعدة قديمة) بيرجع للحساب البديل
    /// بدل ما الترحيل يفشل — الحسابات الجديدة بتتضاف من شجرة الحسابات.
    /// </summary>
    public async Task<int?> ResolveAccountIdOrAsync(string mappingKey, string fallbackKey,
        CancellationToken cancellationToken = default) =>
        await ResolveAccountIdAsync(mappingKey, cancellationToken)
        ?? await ResolveAccountIdAsync(fallbackKey, cancellationToken);

    public async Task<Result<JournalEntry>> PostBalancedAsync(
        DateOnly entryDate,
        IEnumerable<(string MappingKey, decimal Debit, decimal Credit, int? CostCenterId, string? Description)> rows,
        string journalType = "system",
        string? description = null,
        string? referenceType = null,
        int? referenceId = null,
        CancellationToken cancellationToken = default)
    {
        var rowList = rows.ToList();

        // حل كل مفاتيح الربط باستعلامين بدل استعلامين لكل سطر — الربط شبه ثابت.
        var keys = rowList.Select(r => r.MappingKey).Distinct().ToList();
        var mappings = await _db.AccountMappings.AsNoTracking()
            .Where(m => keys.Contains(m.MappingKey)).ToListAsync(cancellationToken);
        var codes = mappings.Select(m => m.AccountCode).Distinct().ToList();
        var accountsByCode = (await _db.Accounts.AsNoTracking()
                .Where(a => codes.Contains(a.Code)).ToListAsync(cancellationToken))
            .GroupBy(a => a.Code).ToDictionary(g => g.Key, g => g.First().Id);
        var resolved = mappings
            .Where(m => accountsByCode.ContainsKey(m.AccountCode))
            .GroupBy(m => m.MappingKey)
            .ToDictionary(g => g.Key, g => accountsByCode[g.First().AccountCode]);

        var lines = new List<JournalLineRequest>(rowList.Count);
        foreach (var row in rowList)
        {
            if (!resolved.TryGetValue(row.MappingKey, out var accountId))
                return Result.Failure<JournalEntry>(new Error("journal.mapping",
                    $"لا يوجد ربط محاسبي للمفتاح {row.MappingKey}"));
            lines.Add(new JournalLineRequest(accountId, row.Debit, row.Credit, row.CostCenterId, row.Description));
        }

        return await PostAsync(new PostJournalRequest(entryDate, lines, journalType, description, referenceType, referenceId),
            cancellationToken);
    }
}
