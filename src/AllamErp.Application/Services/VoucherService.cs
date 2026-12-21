using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record VoucherAllocationRequest(int InvoiceId, decimal Amount);

/// <summary>
/// Receipts, payments and transfers. An invoice can never be collected above its remaining balance;
/// any excess on a customer receipt becomes an unallocated credit balance (not an overpaid invoice).
/// </summary>
public sealed class VoucherService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IDocumentSequenceService _numbers;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public VoucherService(IAppDbContext db, JournalPostingService posting, IDocumentSequenceService numbers,
        IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _posting = posting;
        _numbers = numbers;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<Voucher>> CreateReceiptAsync(int customerId, int cashBoxId, decimal amount,
        DateOnly date, IReadOnlyList<VoucherAllocationRequest> allocations,
        CancellationToken cancellationToken = default)
    {
        if (amount <= 0m) return Result.Failure<Voucher>(new Error("voucher.amount", "المبلغ يجب أن يكون أكبر من صفر"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken);
        if (customer is null) return Result.Failure<Voucher>(new Error("voucher.customer", "العميل غير موجود"));

        var cashBox = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == cashBoxId, cancellationToken);
        if (cashBox is null) return Result.Failure<Voucher>(new Error("voucher.cashbox", "الخزينة غير موجودة"));

        var allocatedTotal = allocations.Sum(a => a.Amount);
        if (allocatedTotal < 0m) return Result.Failure<Voucher>(new Error("voucher.allocation", "مبلغ التخصيص غير صالح"));
        if (allocatedTotal > amount)
            return Result.Failure<Voucher>(new Error("voucher.allocation", "التخصيصات أكبر من قيمة السند"));

        var invoices = new List<Invoice>();
        foreach (var allocation in allocations)
        {
            var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == allocation.InvoiceId, cancellationToken);
            if (invoice is null) return Result.Failure<Voucher>(new Error("voucher.invoice", "الفاتورة غير موجودة"));
            if (invoice.CustomerId != customerId)
                return Result.Failure<Voucher>(new Error("voucher.invoice", "الفاتورة لا تخص هذا العميل"));

            var remaining = RoundingPolicy.Money(invoice.Total - invoice.PaidAmount);
            if (allocation.Amount > remaining)
                return Result.Failure<Voucher>(new Error("voucher.overpaid",
                    $"التحصيل على الفاتورة {invoice.InvoiceNumber} أكبر من المتبقي عليها"));

            invoices.Add(invoice);
        }

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var cashAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == cashBox.AccountCode, cancellationToken);
        var receivableAccountId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        var advancesAccountId = await _posting.ResolveAccountIdAsync(AccountKeys.CustomerAdvances, cancellationToken);
        if (cashAccount is null || receivableAccountId is null || advancesAccountId is null)
            return Result.Failure<Voucher>(new Error("voucher.mapping", "ربط الحسابات غير مكتمل"));

        var number = await _numbers.NextAsync(DocumentNumber.Voucher, date.Year, cancellationToken);
        var excess = RoundingPolicy.Money(amount - allocatedTotal);

        var lines = new List<JournalLineRequest>
        {
            new(cashAccount.Id, amount, 0m, null, $"سند قبض {number}")
        };

        if (allocatedTotal > 0m)
            lines.Add(new JournalLineRequest(receivableAccountId.Value, 0m, allocatedTotal, null, "تحصيل فواتير"));
        if (excess > 0m)
            lines.Add(new JournalLineRequest(advancesAccountId.Value, 0m, excess, null, "رصيد دائن غير مخصص"));

        var posted = await _posting.PostAsync(new PostJournalRequest(date, lines, "system",
            $"سند قبض {number} - {customer.Name}", nameof(Voucher)), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<Voucher>(posted.Error);
        }

        var voucher = new Voucher
        {
            VoucherNumber = number,
            VoucherType = "receipt",
            CashBoxId = cashBoxId,
            PartyType = "customer",
            PartyId = customerId,
            Amount = amount,
            PaymentMethod = "cash",
            VoucherDate = date,
            JournalEntryId = posted.Value.Id,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        foreach (var allocation in allocations)
        {
            voucher.Allocations.Add(new VoucherAllocation
            {
                TargetType = "invoice", TargetId = allocation.InvoiceId, Amount = allocation.Amount
            });

            var invoice = invoices.First(i => i.Id == allocation.InvoiceId);
            invoice.PaidAmount = RoundingPolicy.Money(invoice.PaidAmount + allocation.Amount);
            invoice.Status = invoice.PaidAmount >= invoice.Total ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
        }

        cashBox.Balance = RoundingPolicy.Money(cashBox.Balance + amount);
        customer.Balance = RoundingPolicy.Money(customer.Balance - allocatedTotal);
        customer.CreditBalance = RoundingPolicy.Money(customer.CreditBalance + excess);

        _db.Vouchers.Add(voucher);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("voucher.receipt", nameof(Voucher), voucher.Id.ToString(),
            newValueJson: $"amount={amount};allocated={allocatedTotal};credit={excess}",
            cancellationToken: cancellationToken);

        return Result.Success(voucher);
    }

    public async Task<Result<Voucher>> CreatePaymentAsync(int supplierId, int cashBoxId, decimal amount,
        DateOnly date, string? notes = null, CancellationToken cancellationToken = default)
    {
        if (amount <= 0m) return Result.Failure<Voucher>(new Error("voucher.amount", "المبلغ يجب أن يكون أكبر من صفر"));

        var cashBox = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == cashBoxId, cancellationToken);
        if (cashBox is null) return Result.Failure<Voucher>(new Error("voucher.cashbox", "الخزينة غير موجودة"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId, cancellationToken);
        if (supplier is null) return Result.Failure<Voucher>(new Error("voucher.supplier", "المورد غير موجود"));

        var cashAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == cashBox.AccountCode, cancellationToken);
        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
        if (cashAccount is null || payableId is null)
            return Result.Failure<Voucher>(new Error("voucher.mapping", "ربط الحسابات غير مكتمل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var number = await _numbers.NextAsync(DocumentNumber.Voucher, date.Year, cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(date, new[]
        {
            new JournalLineRequest(payableId.Value, amount, 0m, null, "سداد مورد"),
            new JournalLineRequest(cashAccount.Id, 0m, amount, null, $"سند صرف {number}")
        }, "system", $"سند صرف {number} - {supplier.Name}", nameof(Voucher)), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<Voucher>(posted.Error);
        }

        var voucher = new Voucher
        {
            VoucherNumber = number,
            VoucherType = "payment",
            CashBoxId = cashBoxId,
            PartyType = "supplier",
            PartyId = supplierId,
            Amount = amount,
            PaymentMethod = "cash",
            VoucherDate = date,
            Notes = notes,
            JournalEntryId = posted.Value.Id,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        cashBox.Balance = RoundingPolicy.Money(cashBox.Balance - amount);
        supplier.Balance = RoundingPolicy.Money(supplier.Balance - amount);

        _db.Vouchers.Add(voucher);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("voucher.payment", nameof(Voucher), voucher.Id.ToString(),
            newValueJson: $"amount={amount}", cancellationToken: cancellationToken);

        return Result.Success(voucher);
    }
}
