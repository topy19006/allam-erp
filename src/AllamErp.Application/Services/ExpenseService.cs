using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record ExpenseRow(int Id, string Number, DateOnly Date, string Title, string Category, decimal Amount,
    decimal VatAmount, decimal Total, string Status, string? CostCenter, string? CashBox, string? AttachmentPath,
    bool IsRecurring);

public sealed record ExpenseRequest(string Title, string Category, decimal Amount, string VatTreatment,
    int? CostCenterId, int? CashBoxId, DateOnly Date, string? AttachmentPath, string? Notes);

/// <summary>
/// المصروفات: مصروف ببند ومرفق، بيتحسب عليه ضريبة المدخلات لو خاضع،
/// ومصروفات متكررة بتترحل شهريًا لوحدها مرة واحدة لكل شهر.
/// </summary>
public sealed class ExpenseService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly SettingsService _settings;
    private readonly ApprovalService _approvals;
    private readonly IDocumentSequenceService _numbers;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public ExpenseService(IAppDbContext db, JournalPostingService posting, SettingsService settings,
        ApprovalService approvals, IDocumentSequenceService numbers, IAuditWriter audit, ICurrentUser currentUser,
        IClock clock)
    {
        _db = db;
        _posting = posting;
        _settings = settings;
        _approvals = approvals;
        _numbers = numbers;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public static readonly string[] Categories =
    {
        "كهرباء", "إيجار", "صيانة", "نقل وشحن", "أدوات مكتبية", "اتصالات", "مياه", "نظافة", "ضيافة", "أخرى"
    };

    public async Task<Result<Expense>> CreateAsync(ExpenseRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            return Result.Failure<Expense>(new Error("expense.title", "بند المصروف مطلوب"));
        if (request.Amount <= 0m)
            return Result.Failure<Expense>(new Error("expense.amount", "قيمة المصروف يجب أن تكون أكبر من صفر"));

        if (request.CostCenterId is { } centerId
            && !await _db.CostCenters.AnyAsync(c => c.Id == centerId, cancellationToken))
            return Result.Failure<Expense>(new Error("expense.center", "مركز التكلفة غير موجود"));

        var vatRate = request.VatTreatment == "standard" ? await _settings.DefaultVatRateAsync(cancellationToken) : 0m;
        var vatAmount = RoundingPolicy.Money(request.Amount * vatRate / 100m);
        var total = RoundingPolicy.Money(request.Amount + vatAmount);

        int? cashAccountId = null;
        CashBox? cashBox = null;
        if (request.CashBoxId is { } boxId)
        {
            cashBox = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == boxId, cancellationToken);
            if (cashBox is null) return Result.Failure<Expense>(new Error("expense.cashbox", "الخزينة غير موجودة"));
            var account = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == cashBox.AccountCode, cancellationToken);
            if (account is null)
                return Result.Failure<Expense>(new Error("expense.account", "حساب الخزينة غير موجود"));
            cashAccountId = account.Id;
        }

        var expenseAccountId = await _posting.ResolveAccountIdAsync(AccountKeys.OperatingExpenses, cancellationToken);
        if (expenseAccountId is null)
            return Result.Failure<Expense>(new Error("expense.mapping", "ربط حساب المصروفات غير مكتمل"));

        var vatAccountId = vatAmount > 0m
            ? await _posting.ResolveAccountIdAsync(AccountKeys.InputVat, cancellationToken)
            : null;
        var payableId = cashAccountId is null
            ? await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken)
            : null;

        if (vatAmount > 0m && vatAccountId is null)
            return Result.Failure<Expense>(new Error("expense.mapping", "ربط حساب ضريبة المدخلات غير مكتمل"));
        if (cashAccountId is null && payableId is null)
            return Result.Failure<Expense>(new Error("expense.mapping", "ربط حساب الموردين غير مكتمل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var lines = new List<JournalLineRequest>
        {
            new(expenseAccountId.Value, request.Amount, 0m, request.CostCenterId, request.Title)
        };
        if (vatAmount > 0m) lines.Add(new JournalLineRequest(vatAccountId!.Value, vatAmount, 0m, null, "ضريبة مدخلات"));
        lines.Add(new JournalLineRequest(cashAccountId ?? payableId!.Value, 0m, total, null,
            cashAccountId is null ? "مصروف مستحق" : $"مصروف من {cashBox!.Name}"));

        var number = await _numbers.NextAsync(DocumentNumber.Expense, request.Date.Year, cancellationToken);

        // المصروف بيتحفظ قبل الترحيل عشان القيد ياخد رقمه كمرجع — القيد المرحّل مايتعدلش بعد كده.
        var expense = new Expense
        {
            Title = request.Title.Trim(),
            Category = request.Category,
            ExpenseDate = request.Date,
            Amount = request.Amount,
            VatTreatment = request.VatTreatment,
            VatAmount = vatAmount,
            CostCenterId = request.CostCenterId,
            CashBoxId = request.CashBoxId,
            Status = cashAccountId is null ? "open" : "paid",
            AttachmentPath = request.AttachmentPath,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        _db.Expenses.Add(expense);

        var cashBoxBalanceBefore = cashBox?.Balance;
        if (cashBox is not null) cashBox.Balance = RoundingPolicy.Money(cashBox.Balance - total);

        await _db.SaveChangesAsync(cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(request.Date, lines, "expense",
            $"مصروف {number} - {request.Title}", nameof(Expense), expense.Id), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            // الصف رجع في القاعدة والكيان فاضل متتبَّع بالـId — بيتشال، ورصيد الخزنة يرجع زي ما كان.
            EntityTracker.Detach(_db, expense);
            if (cashBox is not null && cashBoxBalanceBefore is decimal balanceBefore)
                cashBox.Balance = balanceBefore;
            return Result.Failure<Expense>(posted.Error);
        }

        expense.JournalEntryId = posted.Value.Id;
        if (cashBox is not null)
        {
            _db.ExpensePayments.Add(new ExpensePayment
            {
                ExpenseId = expense.Id, PaymentDate = request.Date, Amount = total, Method = "cash",
                CashBoxId = cashBox.Id
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("expense.create", nameof(Expense), expense.Id.ToString(),
            newValueJson: $"{number};{expense.Title};{expense.Amount};vat={vatAmount}",
            cancellationToken: cancellationToken);

        return Result.Success(expense);
    }

    public async Task<Result> PayAsync(int expenseId, int cashBoxId, DateOnly date,
        CancellationToken cancellationToken = default)
    {
        var expense = await _db.Expenses.FirstOrDefaultAsync(e => e.Id == expenseId && !e.IsDeleted, cancellationToken);
        if (expense is null) return Result.Failure(new Error("expense.missing", "المصروف غير موجود"));
        if (expense.Status == "paid") return Result.Failure(new Error("expense.paid", "المصروف مدفوع بالفعل"));

        var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == cashBoxId, cancellationToken);
        if (box is null) return Result.Failure(new Error("expense.cashbox", "الخزينة غير موجودة"));

        var cashAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == box.AccountCode, cancellationToken);
        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
        if (cashAccount is null || payableId is null)
            return Result.Failure(new Error("expense.mapping", "ربط الحسابات غير مكتمل"));

        var total = RoundingPolicy.Money(expense.Amount + expense.VatAmount);
        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(date, new[]
        {
            new JournalLineRequest(payableId.Value, total, 0m, null, $"سداد مصروف {expense.Title}"),
            new JournalLineRequest(cashAccount.Id, 0m, total, null, $"مصروف من {box.Name}")
        }, "expense", $"سداد مصروف {expense.Title}", nameof(Expense), expense.Id), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure(posted.Error);
        }

        expense.Status = "paid";
        expense.CashBoxId = cashBoxId;
        box.Balance = RoundingPolicy.Money(box.Balance - total);
        _db.ExpensePayments.Add(new ExpensePayment
        {
            ExpenseId = expense.Id, PaymentDate = date, Amount = total, Method = "cash", CashBoxId = cashBoxId
        });

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _audit.WriteAsync("expense.pay", nameof(Expense), expense.Id.ToString(),
            newValueJson: $"{total}", cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>حذف المصروف عملية حساسة: بتحتاج موافقة مدير وبتتسجل في السجل.</summary>
    public async Task<Result> DeleteAsync(int expenseId, string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure(new Error("expense.reason", "سبب الحذف مطلوب"));

        var expense = await _db.Expenses.FirstOrDefaultAsync(e => e.Id == expenseId && !e.IsDeleted, cancellationToken);
        if (expense is null) return Result.Failure(new Error("expense.missing", "المصروف غير موجود"));

        var gate = await _approvals.RequireAsync(SensitiveActions.ExpenseDelete, nameof(Expense),
            expense.Id.ToString(), reason, reason, cancellationToken);
        if (gate.IsFailure) return gate;

        expense.IsDeleted = true;
        expense.Status = "deleted";
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("expense.delete", nameof(Expense), expense.Id.ToString(),
            reason: reason, cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<List<ExpenseRow>> ListAsync(DateOnly fromDate, DateOnly toDate, string? category,
        int? costCenterId, CancellationToken cancellationToken = default)
    {
        var query = _db.Expenses.AsNoTracking().Where(e => !e.IsDeleted
                                                           && e.ExpenseDate >= fromDate && e.ExpenseDate <= toDate);
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(e => e.Category == category);
        if (costCenterId is { } centerId) query = query.Where(e => e.CostCenterId == centerId);

        var expenses = await query.OrderByDescending(e => e.ExpenseDate).ThenByDescending(e => e.Id)
            .ToListAsync(cancellationToken);

        var centers = await _db.CostCenters.AsNoTracking().Select(c => new { c.Id, c.NameAr }).ToListAsync(cancellationToken);
        var boxes = await _db.CashBoxes.AsNoTracking().Select(b => new { b.Id, b.Name }).ToListAsync(cancellationToken);

        var rows = new List<ExpenseRow>(expenses.Count);
        foreach (var expense in expenses)
        {
            var number = expense.JournalEntryId is null ? "-" : $"{DocumentNumber.Expense}-{expense.Id:D4}";
            rows.Add(new ExpenseRow(expense.Id, number, expense.ExpenseDate, expense.Title, expense.Category,
                RoundingPolicy.Money(expense.Amount), RoundingPolicy.Money(expense.VatAmount),
                RoundingPolicy.Money(expense.Amount + expense.VatAmount), expense.Status,
                centers.FirstOrDefault(c => c.Id == expense.CostCenterId)?.NameAr,
                boxes.FirstOrDefault(b => b.Id == expense.CashBoxId)?.Name,
                expense.AttachmentPath, false));
        }

        return rows;
    }

    public Task<List<RecurringExpense>> RecurringAsync(CancellationToken cancellationToken = default) =>
        _db.RecurringExpenses.AsNoTracking().OrderBy(r => r.DayOfMonth).ToListAsync(cancellationToken);

    public async Task<Result<RecurringExpense>> SaveRecurringAsync(RecurringExpense request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            return Result.Failure<RecurringExpense>(new Error("recurring.title", "بند المصروف مطلوب"));
        if (request.Amount <= 0m)
            return Result.Failure<RecurringExpense>(new Error("recurring.amount", "المبلغ يجب أن يكون أكبر من صفر"));
        if (request.DayOfMonth is < 1 or > 28)
            return Result.Failure<RecurringExpense>(new Error("recurring.day", "يوم الترحيل من 1 إلى 28"));

        RecurringExpense entity;
        if (request.Id > 0)
        {
            var existing = await _db.RecurringExpenses.FirstOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
            if (existing is null)
                return Result.Failure<RecurringExpense>(new Error("recurring.missing", "المصروف المتكرر غير موجود"));
            entity = existing;
            entity.Title = request.Title;
            entity.Category = request.Category;
            entity.Amount = request.Amount;
            entity.VatTreatment = request.VatTreatment;
            entity.CostCenterId = request.CostCenterId;
            entity.CashBoxId = request.CashBoxId;
            entity.DayOfMonth = request.DayOfMonth;
            entity.StartDate = request.StartDate;
            entity.EndDate = request.EndDate;
            entity.IsActive = request.IsActive;
        }
        else
        {
            entity = new RecurringExpense
            {
                Title = request.Title,
                Category = request.Category,
                Amount = request.Amount,
                VatTreatment = request.VatTreatment,
                CostCenterId = request.CostCenterId,
                CashBoxId = request.CashBoxId,
                DayOfMonth = request.DayOfMonth,
                StartDate = request.StartDate,
                EndDate = request.EndDate,
                IsActive = request.IsActive,
                CreatedAt = _clock.UtcNow
            };
            _db.RecurringExpenses.Add(entity);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("expense.recurring", nameof(RecurringExpense), entity.Id.ToString(),
            newValueJson: $"{entity.Title};{entity.Amount};day={entity.DayOfMonth}", cancellationToken: cancellationToken);
        return Result.Success(entity);
    }

    /// <summary>بيرحّل المصروفات المتكررة المستحقة لحد تاريخ معين، مرة واحدة لكل شهر.</summary>
    public async Task<Result<int>> PostDueRecurringAsync(DateOnly upTo, CancellationToken cancellationToken = default)
    {
        var items = await _db.RecurringExpenses.Where(r => r.IsActive).ToListAsync(cancellationToken);
        var posted = 0;
        var errors = new List<string>();

        foreach (var item in items)
        {
            if (item.StartDate > upTo) continue;
            if (item.EndDate is { } end && end < upTo) continue;

            var month = upTo.ToString("yyyy-MM");
            if (string.Equals(item.LastPostedMonth, month, StringComparison.Ordinal)) continue;

            var dueDate = new DateOnly(upTo.Year, upTo.Month, Math.Min(item.DayOfMonth, DateTime.DaysInMonth(upTo.Year, upTo.Month)));
            if (dueDate > upTo) continue;

            var result = await CreateAsync(new ExpenseRequest(item.Title, item.Category, item.Amount, item.VatTreatment,
                item.CostCenterId, item.CashBoxId, dueDate, null, "مصروف متكرر"), cancellationToken);

            if (result.IsFailure)
            {
                errors.Add($"{item.Title}: {result.Error.Message}");
                continue;
            }

            item.LastPostedMonth = month;
            posted++;
        }

        if (posted > 0) await _db.SaveChangesAsync(cancellationToken);
        if (errors.Count > 0 && posted == 0)
            return Result.Failure<int>(new Error("recurring.failed", string.Join(" | ", errors)));

        return Result.Success(posted);
    }
}
