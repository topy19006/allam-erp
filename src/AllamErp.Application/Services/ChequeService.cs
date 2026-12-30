using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record ChequeCollectionLine(string Account, decimal Debit, decimal Credit);

public sealed record ChequeCollectionEntry(string ChequeNumber, string EntryNumber, DateOnly EntryDate,
    string Description, bool IsPosted, IReadOnlyList<ChequeCollectionLine> Lines);

public sealed record ChequeRow(int Id, string ChequeNumber, string Direction, string DirectionTitle,
    string? BankName, DateOnly DueDate, decimal Amount, string Status, string StatusTitle, int DaysToDue,
    bool IsOverdue, string? PartyName, string? CashBoxName, int? PartyId = null);

public static class ChequeStatus
{
    public const string Pending = "pending";
    public const string Collected = "collected";
    public const string Returned = "returned";
    public const string Cancelled = "cancelled";

    public static string TitleAr(string status) => status switch
    {
        Collected => "محصّل",
        Returned => "مرتجع",
        Cancelled => "ملغي",
        _ => "معلّق"
    };
}

/// <summary>
/// سجل الشيكات الواردة والصادرة بتاريخ استحقاق وحالة (معلّق، محصّل، مرتجع)،
/// والتحصيل بيرحّل قيد على الخزينة، والارتجاع بيعكس القيد.
/// </summary>
public sealed class ChequeService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public ChequeService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<List<ChequeRow>> ListAsync(string? direction, string? status, DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var query = _db.Cheques.AsNoTracking()
            .Where(c => c.DueDate >= fromDate && c.DueDate <= toDate);

        if (!string.IsNullOrWhiteSpace(direction)) query = query.Where(c => c.Direction == direction);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(c => c.Status == status);

        var cheques = await query.OrderBy(c => c.DueDate).ThenBy(c => c.Id).ToListAsync(cancellationToken);
        return await BuildRowsAsync(cheques, cancellationToken);
    }

    public async Task<List<ChequeRow>> DueSoonAsync(int days, CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var limit = today.AddDays(Math.Max(0, days));
        var cheques = await _db.Cheques.AsNoTracking()
            .Where(c => c.Status == ChequeStatus.Pending && c.DueDate <= limit)
            .OrderBy(c => c.DueDate)
            .ToListAsync(cancellationToken);

        return await BuildRowsAsync(cheques, cancellationToken);
    }

    private async Task<List<ChequeRow>> BuildRowsAsync(List<Cheque> cheques, CancellationToken cancellationToken)
    {
        var customerIds = cheques.Where(c => c.PartyType == "customer" && c.PartyId != null)
            .Select(c => c.PartyId!.Value).Distinct().ToList();
        var supplierIds = cheques.Where(c => c.PartyType == "supplier" && c.PartyId != null)
            .Select(c => c.PartyId!.Value).Distinct().ToList();

        var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken);
        var suppliers = await _db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Name }).ToListAsync(cancellationToken);
        var boxes = await _db.CashBoxes.AsNoTracking().Select(b => new { b.Id, b.Name }).ToListAsync(cancellationToken);

        var today = _clock.Today;
        return cheques.Select(cheque =>
        {
            var partyName = cheque.PartyType == "supplier"
                ? suppliers.FirstOrDefault(s => s.Id == cheque.PartyId)?.Name
                : customers.FirstOrDefault(c => c.Id == cheque.PartyId)?.Name;

            var daysToDue = cheque.DueDate.DayNumber - today.DayNumber;
            return new ChequeRow(cheque.Id, cheque.ChequeNumber, cheque.Direction,
                cheque.Direction == "in" ? "وارد" : "صادر", cheque.BankName, cheque.DueDate,
                RoundingPolicy.Money(cheque.Amount), cheque.Status, ChequeStatus.TitleAr(cheque.Status),
                daysToDue, cheque.Status == ChequeStatus.Pending && daysToDue < 0, partyName,
                boxes.FirstOrDefault(b => b.Id == cheque.CashBoxId)?.Name, cheque.PartyId);
        }).ToList();
    }

    /// <summary>
    /// بند ١٤٦: قيد التحصيل اللي اترحّل مع الشيك — للعرض والطباعة بس.
    /// مفيش أي ترحيل جديد هنا، فمستحيل يحصل ترحيل مزدوج.
    /// </summary>
    public async Task<ChequeCollectionEntry?> CollectionEntryAsync(int chequeId,
        CancellationToken cancellationToken = default)
    {
        var cheque = await _db.Cheques.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == chequeId, cancellationToken);
        if (cheque?.JournalEntryId is not { } entryId) return null;

        var entry = await _db.JournalEntries.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == entryId, cancellationToken);
        if (entry is null) return null;

        var lines = await (from line in _db.JournalLines.AsNoTracking()
                           join account in _db.Accounts.AsNoTracking() on line.AccountId equals account.Id
                           where line.JournalEntryId == entryId
                           orderby line.Id
                           select new { account.Name, line.Debit, line.Credit }).ToListAsync(cancellationToken);

        return new ChequeCollectionEntry(cheque.ChequeNumber, entry.EntryNumber, entry.EntryDate,
            entry.Description ?? string.Empty, entry.IsPosted,
            lines.Select(l => new ChequeCollectionLine(l.Name, l.Debit, l.Credit)).ToList());
    }

    public async Task<Result<Cheque>> RegisterAsync(string chequeNumber, string direction, string? bankName,
        DateOnly dueDate, decimal amount, string? partyType, int? partyId, int? cashBoxId, string? notes,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<Cheque>(new Error("cheque.permission", "تسجيل الشيك محتاج صلاحية تعديل على الحسابات"));

        if (string.IsNullOrWhiteSpace(chequeNumber))
            return Result.Failure<Cheque>(new Error("cheque.number", "رقم الشيك مطلوب"));
        if (amount <= 0m)
            return Result.Failure<Cheque>(new Error("cheque.amount", "قيمة الشيك يجب أن تكون أكبر من صفر"));
        if (direction is not ("in" or "out"))
            return Result.Failure<Cheque>(new Error("cheque.direction", "اتجاه الشيك غير صحيح"));

        var cheque = new Cheque
        {
            ChequeNumber = chequeNumber.Trim(),
            Direction = direction,
            BankName = bankName,
            DueDate = dueDate,
            Amount = amount,
            Status = ChequeStatus.Pending,
            PartyType = partyType,
            PartyId = partyId,
            CashBoxId = cashBoxId,
            Notes = notes,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        _db.Cheques.Add(cheque);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("cheque.register", nameof(Cheque), cheque.Id.ToString(),
            newValueJson: $"{cheque.ChequeNumber};{direction};{amount};{dueDate:yyyy-MM-dd}",
            cancellationToken: cancellationToken);

        return Result.Success(cheque);
    }

    /// <summary>تغيير حالة الشيك: التحصيل بيرحّل قيد، والارتجاع بعد التحصيل بيعكس القيد.</summary>
    public async Task<Result> ChangeStatusAsync(int chequeId, string newStatus, DateOnly date,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure(new Error("cheque.permission", "تغيير حالة الشيك محتاج صلاحية تعديل على الحسابات"));

        if (newStatus is not (ChequeStatus.Collected or ChequeStatus.Returned or ChequeStatus.Cancelled))
            return Result.Failure(new Error("cheque.status", "حالة الشيك غير صحيحة"));

        var cheque = await _db.Cheques.FirstOrDefaultAsync(c => c.Id == chequeId, cancellationToken);
        if (cheque is null) return Result.Failure(new Error("cheque.missing", "الشيك غير موجود"));
        if (cheque.Status == newStatus) return Result.Success();
        if (cheque.Status == ChequeStatus.Cancelled)
            return Result.Failure(new Error("cheque.cancelled", "الشيك ملغي ولا يمكن تغيير حالته"));

        var previous = cheque.Status;

        if (newStatus == ChequeStatus.Collected)
        {
            var cashAccountId = await ResolveCashAccountAsync(cheque, cancellationToken);
            if (cashAccountId is null)
                return Result.Failure(new Error("cheque.cashbox", "حدد الخزينة اللي الشيك هيتحصل فيها"));
            var counterId = await _posting.ResolveAccountIdAsync(
                cheque.Direction == "in" ? AccountKeys.AccountsReceivable : AccountKeys.AccountsPayable, cancellationToken);
            if (counterId is null)
                return Result.Failure(new Error("cheque.mapping", "ربط الحسابات غير مكتمل"));

            var debit = cheque.Direction == "in" ? cashAccountId.Value : counterId.Value;
            var credit = cheque.Direction == "in" ? counterId.Value : cashAccountId.Value;

            var posted = await _posting.PostAsync(new PostJournalRequest(date, new[]
            {
                new JournalLineRequest(debit, cheque.Amount, 0m, null, $"تحصيل شيك {cheque.ChequeNumber}"),
                new JournalLineRequest(credit, 0m, cheque.Amount, null, $"شيك {cheque.ChequeNumber}")
            }, "cheque", $"شيك {cheque.ChequeNumber}", nameof(Cheque), cheque.Id), cancellationToken);

            if (posted.IsFailure) return Result.Failure(posted.Error);
            cheque.JournalEntryId = posted.Value.Id;

            if (cheque.CashBoxId is { } boxId)
            {
                var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == boxId, cancellationToken);
                if (box is not null)
                {
                    var delta = cheque.Direction == "in" ? cheque.Amount : -cheque.Amount;
                    box.Balance = RoundingPolicy.Money(box.Balance + delta);
                }
            }
        }
        else if (newStatus == ChequeStatus.Returned && cheque.JournalEntryId is { } entryId)
        {
            var reversal = await _posting.ReverseAsync(entryId, date, $"ارتجاع شيك {cheque.ChequeNumber}",
                cancellationToken);
            if (reversal.IsFailure) return Result.Failure(reversal.Error);

            if (cheque.CashBoxId is { } boxId)
            {
                var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == boxId, cancellationToken);
                if (box is not null)
                {
                    var delta = cheque.Direction == "in" ? -cheque.Amount : cheque.Amount;
                    box.Balance = RoundingPolicy.Money(box.Balance + delta);
                }
            }
        }

        cheque.Status = newStatus;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("cheque.status", nameof(Cheque), cheque.Id.ToString(),
            oldValueJson: previous, newValueJson: newStatus, cancellationToken: cancellationToken);
        return Result.Success();
    }

    private async Task<int?> ResolveCashAccountAsync(Cheque cheque, CancellationToken cancellationToken)
    {
        if (cheque.CashBoxId is { } boxId)
        {
            var box = await _db.CashBoxes.AsNoTracking().FirstOrDefaultAsync(b => b.Id == boxId, cancellationToken);
            if (box is not null)
            {
                var account = await _db.Accounts.AsNoTracking()
                    .FirstOrDefaultAsync(a => a.Code == box.AccountCode, cancellationToken);
                if (account is not null) return account.Id;
            }
        }

        return await _posting.ResolveAccountIdAsync(AccountKeys.Bank, cancellationToken)
               ?? await _posting.ResolveAccountIdAsync(AccountKeys.Cash, cancellationToken);
    }
}
