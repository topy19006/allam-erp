using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سلفة اتصرفت أو اتحصّل قسط منها، ومعاها القيد اللي اترحّل.</summary>
public sealed record LoanResult(Loan Loan, JournalEntry Entry);

/// <summary>
/// سلف العاملين مربوطة بالدفاتر: الصرف بيخرج من الخزنة على حساب «سلف العاملين»،
/// والتحصيل بيرجع للحساب تاني، والمسير بعد كده بيخصم الأقساط من نفس الحساب.
/// قبل كده الشاشة كانت بتسجّل السلفة على الجدول بس، فحساب السلف في الدفاتر كان بيفضل صفر
/// وبيقلب بالسالب أول ما المسير يخصم قسط — يعني رصيد الحساب مكانش بيساوي حركاته.
/// </summary>
public sealed class LoanService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;

    public LoanService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit, IClock clock)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _clock = clock;
    }

    /// <summary>
    /// صرف سلفة: قيد مدين على حساب السلف ودائن على الخزنة اللي صرفت (أو حساب الخزينة العام).
    /// لو الخزنة مفيهاش الرصيد الكافي العملية بتترفض ومفيش أي حاجة بتتسجل.
    /// </summary>
    public async Task<Result<LoanResult>> IssueAsync(int employeeId, decimal amount, int installments,
        string startMonth, int? cashBoxId = null, DateOnly? date = null,
        CancellationToken cancellationToken = default)
    {
        if (amount <= 0m)
            return Result.Failure<LoanResult>(new Error("loan.amount", "قيمة السلفة لازم تكون أكبر من صفر"));
        if (installments <= 0)
            return Result.Failure<LoanResult>(new Error("loan.installments", "عدد الأقساط لازم يكون أكبر من صفر"));

        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted,
            cancellationToken);
        if (employee is null)
            return Result.Failure<LoanResult>(new Error("loan.employee", "العامل غير موجود"));
        if (employee.Status != "active")
            return Result.Failure<LoanResult>(new Error("loan.employee", "العامل مش على رأس العمل"));

        var loansAccount = await _posting.ResolveAccountIdAsync(AccountKeys.LoansReceivable, cancellationToken);
        if (loansAccount is null)
            return Result.Failure<LoanResult>(new Error("loan.mapping", "حساب سلف العاملين غير مربوط"));

        CashBox? box = null;
        if (cashBoxId is { } boxId)
        {
            box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == boxId, cancellationToken);
            if (box is null)
                return Result.Failure<LoanResult>(new Error("loan.cashbox", "الخزنة غير موجودة"));
            if (box.Balance < amount)
                return Result.Failure<LoanResult>(new Error("loan.cashbox",
                    $"رصيد الخزنة {(box.Balance).ToString("N2", CultureInfo.InvariantCulture)} أقل من السلفة {(amount).ToString("N2", CultureInfo.InvariantCulture)}"));
        }

        var cashAccount = box is null
            ? await _posting.ResolveAccountIdAsync(AccountKeys.Cash, cancellationToken)
            : await ResolveAccountByCodeAsync(box.AccountCode, cancellationToken);
        if (cashAccount is null)
            return Result.Failure<LoanResult>(new Error("loan.mapping", "حساب الخزنة غير مربوط"));

        var entryDate = date ?? _clock.Today;
        var rounded = RoundingPolicy.Money(amount);

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var loan = new Loan
        {
            EmployeeId = employeeId,
            Amount = rounded,
            InstallmentCount = installments,
            InstallmentAmount = RoundingPolicy.Money(rounded / installments),
            Remaining = rounded,
            StartMonth = startMonth,
            CashBoxId = cashBoxId,
            Status = "active"
        };
        _db.Loans.Add(loan);
        await _db.SaveChangesAsync(cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(entryDate, new List<JournalLineRequest>
        {
            new(loansAccount.Value, rounded, 0m, null, $"سلفة {employee.FullName}"),
            new(cashAccount.Value, 0m, rounded, null, $"صرف سلفة {employee.FullName}")
        }, "system", $"صرف سلفة {employee.FullName}", nameof(Loan), loan.Id), cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<LoanResult>(posted.Error);
        }

        loan.JournalEntryId = posted.Value.Id;
        if (box is not null) box.Balance = RoundingPolicy.Money(box.Balance - rounded);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("loan.issue", nameof(Loan), loan.Id.ToString(),
            newValueJson: $"amount={rounded};installments={installments};entry={posted.Value.EntryNumber}",
            cancellationToken: cancellationToken);

        return Result.Success(new LoanResult(loan, posted.Value));
    }

    /// <summary>
    /// تحصيل قسط (أو سداد كامل) من العامل: قيد مدين على الخزنة ودائن على حساب السلف،
    /// والمتبقي على السلفة بيقل، والسلفة بتتقفل لما توصل صفر.
    /// </summary>
    public async Task<Result<LoanResult>> RepayAsync(int loanId, decimal? amount = null, int? cashBoxId = null,
        DateOnly? date = null, CancellationToken cancellationToken = default)
    {
        var loan = await _db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, cancellationToken);
        if (loan is null) return Result.Failure<LoanResult>(new Error("loan.missing", "السلفة غير موجودة"));
        if (loan.Status != "active")
            return Result.Failure<LoanResult>(new Error("loan.closed", "السلفة مش مفتوحة"));

        var due = RoundingPolicy.Money(amount ?? (loan.InstallmentAmount > 0m
            ? loan.InstallmentAmount
            : loan.Remaining));
        if (due <= 0m) return Result.Failure<LoanResult>(new Error("loan.amount", "قيمة القسط لازم تكون أكبر من صفر"));
        if (due > loan.Remaining) due = RoundingPolicy.Money(loan.Remaining);

        var loansAccount = await _posting.ResolveAccountIdAsync(AccountKeys.LoansReceivable, cancellationToken);
        if (loansAccount is null)
            return Result.Failure<LoanResult>(new Error("loan.mapping", "حساب سلف العاملين غير مربوط"));

        CashBox? box = null;
        if (cashBoxId is { } boxId)
        {
            box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == boxId, cancellationToken);
            if (box is null) return Result.Failure<LoanResult>(new Error("loan.cashbox", "الخزنة غير موجودة"));
        }

        var cashAccount = box is null
            ? await _posting.ResolveAccountIdAsync(AccountKeys.Cash, cancellationToken)
            : await ResolveAccountByCodeAsync(box.AccountCode, cancellationToken);
        if (cashAccount is null)
            return Result.Failure<LoanResult>(new Error("loan.mapping", "حساب الخزنة غير مربوط"));

        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == loan.EmployeeId, cancellationToken);
        var name = employee?.FullName ?? "العامل";
        var entryDate = date ?? _clock.Today;

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(entryDate, new List<JournalLineRequest>
        {
            new(cashAccount.Value, due, 0m, null, $"تحصيل قسط سلفة {name}"),
            new(loansAccount.Value, 0m, due, null, $"قسط سلفة {name}")
        }, "system", $"تحصيل قسط سلفة {name}", nameof(Loan), loan.Id), cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<LoanResult>(posted.Error);
        }

        loan.Remaining = RoundingPolicy.Money(loan.Remaining - due);
        if (loan.Remaining <= 0m)
        {
            loan.Remaining = 0m;
            loan.Status = "closed";
            loan.ClosedAt = entryDate;
        }

        if (box is not null) box.Balance = RoundingPolicy.Money(box.Balance + due);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("loan.repay", nameof(Loan), loan.Id.ToString(),
            newValueJson: $"paid={due};remaining={loan.Remaining};entry={posted.Value.EntryNumber}",
            cancellationToken: cancellationToken);

        return Result.Success(new LoanResult(loan, posted.Value));
    }

    private async Task<int?> ResolveAccountByCodeAsync(string code, CancellationToken cancellationToken) =>
        await _db.Accounts.Where(a => a.Code == code).Select(a => (int?)a.Id).FirstOrDefaultAsync(cancellationToken);
}
