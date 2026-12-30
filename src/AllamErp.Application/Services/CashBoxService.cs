using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record CashBoxRow(int Id, string Code, string Name, string BoxType, string AccountCode,
    decimal Balance, string? Custodian, int Movements, DateOnly? LastMovementOn);

public sealed record CashMovementRow(DateOnly Date, string DocType, string DocNumber, string Description,
    decimal In, decimal Out, decimal RunningBalance, int VoucherId);

public sealed record CashBoxTransfer(int FromBoxId, int ToBoxId, decimal Amount, DateOnly Date, string? Notes);

/// <summary>
/// الخزائن: تعريف خزينة (كاش/بنك/محفظة) ورصيدها وحركتها وتحويل بينها بسند.
/// الرصيد بيتحفظ في الخزينة نفسها زي ما السندات بتعمل، والتحويل بيتسجل كسند من نوع transfer.
/// </summary>
public sealed class CashBoxService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IDocumentSequenceService _numbers;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public CashBoxService(IAppDbContext db, JournalPostingService posting, IDocumentSequenceService numbers,
        IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _posting = posting;
        _numbers = numbers;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public static string TypeTitle(string boxType) => boxType switch
    {
        "bank" => "بنك",
        "wallet" => "محفظة إلكترونية",
        _ => "نقدية"
    };

    public async Task<List<CashBoxRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var boxes = await _db.CashBoxes.AsNoTracking().OrderBy(b => b.Code).ToListAsync(cancellationToken);

        var voucherStats = await _db.Vouchers.AsNoTracking()
            .GroupBy(v => v.CashBoxId)
            .Select(g => new { BoxId = g.Key, Count = g.Count(), Last = g.Max(v => v.VoucherDate) })
            .ToListAsync(cancellationToken);

        var incoming = await _db.Vouchers.AsNoTracking()
            .Where(v => v.ToCashBoxId != null)
            .GroupBy(v => v.ToCashBoxId!.Value)
            .Select(g => new { BoxId = g.Key, Count = g.Count(), Last = g.Max(v => v.VoucherDate) })
            .ToListAsync(cancellationToken);

        var rows = new List<CashBoxRow>(boxes.Count);
        foreach (var box in boxes)
        {
            var outStats = voucherStats.FirstOrDefault(s => s.BoxId == box.Id);
            var inStats = incoming.FirstOrDefault(s => s.BoxId == box.Id);
            var count = (outStats?.Count ?? 0) + (inStats?.Count ?? 0);

            DateOnly? last = null;
            if (outStats is not null) last = outStats.Last;
            if (inStats is not null && (last is null || inStats.Last > last)) last = inStats.Last;

            rows.Add(new CashBoxRow(box.Id, box.Code, box.Name, box.BoxType, box.AccountCode,
                RoundingPolicy.Money(box.Balance), box.Custodian, count, last));
        }

        return rows;
    }

    public async Task<Result<CashBox>> CreateAsync(string code, string name, string boxType, string accountCode,
        string? custodian, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            return Result.Failure<CashBox>(new Error("cashbox.required", "كود واسم الخزينة مطلوبين"));

        if (!await _db.Accounts.AnyAsync(a => a.Code == accountCode, cancellationToken))
            return Result.Failure<CashBox>(new Error("cashbox.account", "حساب الخزينة غير موجود في دليل الحسابات"));

        if (await _db.CashBoxes.AnyAsync(b => b.Code == code, cancellationToken))
            return Result.Failure<CashBox>(new Error("cashbox.duplicate", "كود الخزينة مستخدم بالفعل"));

        var box = new CashBox
        {
            Code = code.Trim(), Name = name.Trim(), BoxType = boxType, AccountCode = accountCode,
            Custodian = custodian, Balance = 0m
        };
        _db.CashBoxes.Add(box);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("cashbox.create", nameof(CashBox), box.Id.ToString(),
            newValueJson: $"{box.Code};{box.Name};{box.BoxType};{box.AccountCode}", cancellationToken: cancellationToken);
        return Result.Success(box);
    }

    public async Task<Result> UpdateAsync(int id, string name, string boxType, string accountCode, string? custodian,
        CancellationToken cancellationToken = default)
    {
        var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (box is null) return Result.Failure(new Error("cashbox.missing", "الخزينة غير موجودة"));
        if (!await _db.Accounts.AnyAsync(a => a.Code == accountCode, cancellationToken))
            return Result.Failure(new Error("cashbox.account", "حساب الخزينة غير موجود"));

        var before = $"{box.Name};{box.BoxType};{box.AccountCode}";
        box.Name = name;
        box.BoxType = boxType;
        box.AccountCode = accountCode;
        box.Custodian = custodian;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("cashbox.update", nameof(CashBox), box.Id.ToString(),
            oldValueJson: before, newValueJson: $"{box.Name};{box.BoxType};{box.AccountCode}",
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>تحويل بين خزنتين بسند؛ ممنوع يسحب أكتر من رصيد الخزينة المصدر.</summary>
    public async Task<Result<Voucher>> TransferAsync(CashBoxTransfer request, CancellationToken cancellationToken = default)
    {
        if (request.FromBoxId == request.ToBoxId)
            return Result.Failure<Voucher>(new Error("transfer.same", "الخزينة المصدر والهدف واحدة"));
        if (request.Amount <= 0m)
            return Result.Failure<Voucher>(new Error("transfer.amount", "المبلغ يجب أن يكون أكبر من صفر"));

        var from = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == request.FromBoxId, cancellationToken);
        var to = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == request.ToBoxId, cancellationToken);
        if (from is null || to is null)
            return Result.Failure<Voucher>(new Error("transfer.missing", "خزينة غير موجودة"));

        if (RoundingPolicy.Money(from.Balance) < request.Amount)
            return Result.Failure<Voucher>(new Error("transfer.balance",
                $"رصيد {from.Name} لا يكفي (المتاح {(from.Balance).ToString("N2", CultureInfo.InvariantCulture)})"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        JournalEntry? entry = null;
        if (!string.Equals(from.AccountCode, to.AccountCode, StringComparison.Ordinal))
        {
            var fromAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == from.AccountCode, cancellationToken);
            var toAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == to.AccountCode, cancellationToken);
            if (fromAccount is null || toAccount is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<Voucher>(new Error("transfer.account", "حساب إحدى الخزنتين غير موجود"));
            }

            var posted = await _posting.PostAsync(new PostJournalRequest(request.Date, new[]
            {
                new JournalLineRequest(toAccount.Id, request.Amount, 0m, null, $"تحويل وارد من {from.Name}"),
                new JournalLineRequest(fromAccount.Id, 0m, request.Amount, null, $"تحويل صادر إلى {to.Name}")
            }, "transfer", $"تحويل بين الخزائن: {from.Name} ← {to.Name}", nameof(Voucher)), cancellationToken);

            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<Voucher>(posted.Error);
            }

            entry = posted.Value;
        }

        var number = await _numbers.NextAsync(DocumentNumber.Voucher, request.Date.Year, cancellationToken);
        var voucher = new Voucher
        {
            VoucherNumber = number,
            VoucherType = "transfer",
            CashBoxId = from.Id,
            ToCashBoxId = to.Id,
            Amount = request.Amount,
            PaymentMethod = "cash",
            VoucherDate = request.Date,
            Notes = request.Notes,
            JournalEntryId = entry?.Id,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        from.Balance = RoundingPolicy.Money(from.Balance - request.Amount);
        to.Balance = RoundingPolicy.Money(to.Balance + request.Amount);
        _db.Vouchers.Add(voucher);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("cashbox.transfer", nameof(Voucher), voucher.Id.ToString(),
            newValueJson: $"{from.Code}->{to.Code};{request.Amount}", cancellationToken: cancellationToken);

        return Result.Success(voucher);
    }

    /// <summary>حركة الخزينة من السندات، بالرصيد الجاري من بداية الفترة.</summary>
    public async Task<List<CashMovementRow>> MovementsAsync(int cashBoxId, DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var box = await _db.CashBoxes.AsNoTracking().FirstOrDefaultAsync(b => b.Id == cashBoxId, cancellationToken);
        if (box is null) return new List<CashMovementRow>();

        // الرصيد الافتتاحي بيتظبط على رصيد الخزينة الحقيقي ناقص حركة الفترة، عشان العمود يجي مطابق للرصيد.
        var netBefore = await _db.Vouchers.AsNoTracking()
            .Where(v => v.VoucherDate < fromDate)
            .SumAsync(v => (v.CashBoxId == cashBoxId ? -v.Amount : 0m) + (v.ToCashBoxId == cashBoxId ? v.Amount : 0m),
                cancellationToken);

        var netInPeriod = await _db.Vouchers.AsNoTracking()
            .Where(v => v.VoucherDate >= fromDate && v.VoucherDate <= toDate)
            .SumAsync(v => (v.CashBoxId == cashBoxId ? -v.Amount : 0m) + (v.ToCashBoxId == cashBoxId ? v.Amount : 0m),
                cancellationToken);

        var before = RoundingPolicy.Money(box.Balance - netBefore - netInPeriod);

        var vouchers = await _db.Vouchers.AsNoTracking()
            .Where(v => v.VoucherDate >= fromDate && v.VoucherDate <= toDate
                        && (v.CashBoxId == cashBoxId || v.ToCashBoxId == cashBoxId))
            .OrderBy(v => v.VoucherDate).ThenBy(v => v.Id)
            .ToListAsync(cancellationToken);

        var running = RoundingPolicy.Money(before);
        var rows = new List<CashMovementRow>(vouchers.Count);
        foreach (var voucher in vouchers)
        {
            var isIn = voucher.ToCashBoxId == cashBoxId;
            var cashIn = isIn ? voucher.Amount : 0m;
            var cashOut = isIn ? 0m : voucher.Amount;
            running = RoundingPolicy.Money(running + cashIn - cashOut);
            rows.Add(new CashMovementRow(voucher.VoucherDate, VoucherTitle(voucher.VoucherType),
                voucher.VoucherNumber, voucher.Notes ?? string.Empty, cashIn, cashOut, running, voucher.Id));
        }

        return rows;
    }

    public static string VoucherTitle(string voucherType) => voucherType switch
    {
        "receipt" => "سند قبض",
        "payment" => "سند صرف",
        "transfer" => "تحويل",
        _ => voucherType
    };
}
