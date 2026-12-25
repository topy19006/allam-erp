using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record VoucherAllocationRequest(int InvoiceId, decimal Amount);

/// <summary>
/// Receipts, payments and transfers. An invoice can never be collected above its remaining balance;
/// any excess on a customer receipt becomes an unallocated credit balance (not an overpaid invoice).
/// السداد للمورد بيمشي بضريبة الخصم والإضافة المسجلة عليه، وبيعمل شهادة خصم مرقّمة.
/// </summary>
public sealed class VoucherService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IDocumentSequenceService _numbers;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly SettingsService? _settings;

    public VoucherService(IAppDbContext db, JournalPostingService posting, IDocumentSequenceService numbers,
        IAuditWriter audit, ICurrentUser currentUser, IClock clock, SettingsService? settings = null)
    {
        _db = db;
        _posting = posting;
        _numbers = numbers;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
        _settings = settings;
    }

    private async Task<IReadOnlyList<string>> AmountErrorsAsync(decimal amount, bool confirmed,
        CancellationToken cancellationToken)
    {
        var max = _settings is null ? 0m : await _settings.GetDecimalAsync(AdminSettingKeys.MaxDocumentAmount, 0m, cancellationToken);
        var threshold = _settings is null ? 0m : await _settings.GetDecimalAsync(AdminSettingKeys.LargeAmountConfirmThreshold, 0m, cancellationToken);
        return AmountPolicy.Validate(amount, max, threshold, confirmed);
    }

    public async Task<Result<Voucher>> CreateReceiptAsync(int customerId, int cashBoxId, decimal amount,
        DateOnly date, IReadOnlyList<VoucherAllocationRequest> allocations,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Create))
            return Result.Failure<Voucher>(new Error("voucher.permission", "لا تملك صلاحية إنشاء سند قبض"));

        var amountErrors = await AmountErrorsAsync(amount, false, cancellationToken);
        if (amountErrors.Count > 0)
            return Result.Failure<Voucher>(new Error("voucher.amount", string.Join(" | ", amountErrors)));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken);
        if (customer is null) return Result.Failure<Voucher>(new Error("voucher.customer", "العميل غير موجود"));

        var cashBox = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == cashBoxId, cancellationToken);
        if (cashBox is null) return Result.Failure<Voucher>(new Error("voucher.cashbox", "الخزينة غير موجودة"));

        var allocatedTotal = allocations.Sum(a => a.Amount);
        if (allocatedTotal < 0m) return Result.Failure<Voucher>(new Error("voucher.allocation", "مبلغ التخصيص غير صالح"));
        if (allocatedTotal > amount)
            return Result.Failure<Voucher>(new Error("voucher.allocation", "التخصيصات أكبر من قيمة السند"));

        var invoices = new List<Invoice>();
        // كل فاتورة بتتجمع مرة واحدة: تخصيصين لنفس الفاتورة كانوا بيعدّوا كل واحد لوحده
        // والفاتورة بتتحصّل أكتر من المتبقي عليها.
        foreach (var group in allocations.GroupBy(a => a.InvoiceId))
        {
            var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == group.Key, cancellationToken);
            if (invoice is null) return Result.Failure<Voucher>(new Error("voucher.invoice", "الفاتورة غير موجودة"));
            if (invoice.CustomerId != customerId)
                return Result.Failure<Voucher>(new Error("voucher.invoice", "الفاتورة لا تخص هذا العميل"));
            if (invoice.Status == InvoiceStatus.Cancelled)
                return Result.Failure<Voucher>(new Error("voucher.cancelled",
                    $"الفاتورة {invoice.InvoiceNumber} ملغاة — مينفعش يتحصّل عليها"));

            var requested = RoundingPolicy.Money(group.Sum(a => a.Amount));
            var remaining = RoundingPolicy.Money(invoice.Total - invoice.PaidAmount);
            if (requested > remaining)
                return Result.Failure<Voucher>(new Error("voucher.overpaid",
                    $"التحصيل على الفاتورة {invoice.InvoiceNumber} أكبر من المتبقي عليها"));

            invoices.Add(invoice);
        }

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var cashAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == cashBox.AccountCode, cancellationToken);
        var receivableAccountId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        var advancesAccountId = await _posting.ResolveAccountIdAsync(AccountKeys.CustomerAdvances, cancellationToken);
        var roundingAccountId = await _posting.ResolveAccountIdAsync(AccountKeys.RoundingDifference, cancellationToken);
        if (cashAccount is null || receivableAccountId is null || advancesAccountId is null)
            return Result.Failure<Voucher>(new Error("voucher.mapping", "ربط الحسابات غير مكتمل"));

        var number = await _numbers.NextAsync(DocumentNumber.Voucher, date.Year, cancellationToken);
        var excess = RoundingPolicy.Money(amount - allocatedTotal);

        // التحصيل النقدي بيتقرّب لأصغر وحدة عملة، والفرق بيروح لحساب فروق التقريب مش لرصيد العميل.
        var cashAmount = RoundingPolicy.Cash(amount);
        var rounding = RoundingPolicy.Money(amount - cashAmount);

        var lines = new List<JournalLineRequest>
        {
            new(cashAccount.Id, cashAmount, 0m, null, $"سند قبض {number}")
        };

        if (allocatedTotal > 0m)
            lines.Add(new JournalLineRequest(receivableAccountId.Value, 0m, allocatedTotal, null, "تحصيل فواتير"));
        if (excess > 0m)
            lines.Add(new JournalLineRequest(advancesAccountId.Value, 0m, excess, null, "رصيد دائن غير مخصص"));
        if (rounding != 0m && roundingAccountId is not null)
        {
            if (rounding > 0m)
                lines.Add(new JournalLineRequest(roundingAccountId.Value, rounding, 0m, null, "فرق تقريب تحصيل"));
            else
                lines.Add(new JournalLineRequest(roundingAccountId.Value, 0m, -rounding, null, "فرق تقريب تحصيل"));
        }

        var posted = await _posting.PostAsync(new PostJournalRequest(date, lines, "system",
            $"سند قبض {number} - {customer.Name}", nameof(Voucher), Reason: "سند قبض"), cancellationToken);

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
            CurrencyCode = CurrencyCodes.Base,
            FxRate = 1m,
            BaseAmount = amount,
            PaymentMethod = "cash",
            VoucherDate = date,
            Status = "posted",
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

        cashBox.Balance = RoundingPolicy.Money(cashBox.Balance + cashAmount);
        customer.Balance = RoundingPolicy.Money(customer.Balance - allocatedTotal);
        customer.CreditBalance = RoundingPolicy.Money(customer.CreditBalance + excess);

        _db.Vouchers.Add(voucher);
        await _db.SaveChangesAsync(cancellationToken);

        if (rounding != 0m)
        {
            _db.RoundingEntries.Add(new RoundingEntry
            {
                EntryDate = date,
                SourceType = nameof(Voucher),
                SourceId = voucher.Id,
                Amount = rounding,
                Posted = true,
                JournalEntryId = posted.Value.Id,
                At = _clock.UtcNow
            });
            await _db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("voucher.receipt", nameof(Voucher), voucher.Id.ToString(),
            newValueJson: $"amount={amount};allocated={allocatedTotal};credit={excess};rounding={rounding}",
            cancellationToken: cancellationToken);

        return Result.Success(voucher);
    }

    /// <summary>
    /// سداد مورد: بيتخصم منه ضريبة الخصم والإضافة المسجلة على المورد، والخصم بيتُرحّل على حساب
    /// الضريبة المستحقة، وبيتعمل شهادة خصم مرقّمة تقدر تتطبع وتتسلم للمورد.
    /// </summary>
    public async Task<Result<Voucher>> CreatePaymentAsync(int supplierId, int cashBoxId, decimal amount,
        DateOnly date, string? notes = null, CancellationToken cancellationToken = default,
        string? currencyCode = null, decimal? fxRate = null)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Create))
            return Result.Failure<Voucher>(new Error("voucher.permission", "لا تملك صلاحية إنشاء سند صرف"));

        var amountErrors = await AmountErrorsAsync(amount, false, cancellationToken);
        if (amountErrors.Count > 0)
            return Result.Failure<Voucher>(new Error("voucher.amount", string.Join(" | ", amountErrors)));

        var cashBox = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == cashBoxId, cancellationToken);
        if (cashBox is null) return Result.Failure<Voucher>(new Error("voucher.cashbox", "الخزينة غير موجودة"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId, cancellationToken);
        if (supplier is null) return Result.Failure<Voucher>(new Error("voucher.supplier", "المورد غير موجود"));

        var rate = fxRate ?? 1m;
        if (!CurrencyCodes.IsBase(currencyCode) && rate <= 0m)
            return Result.Failure<Voucher>(new Error("voucher.fx", "سعر الصرف لازم يكون أكبر من صفر"));

        var baseAmount = CurrencyService.ToBase(amount, rate);
        var whtRate = supplier.WhtApplicable ? Math.Clamp(supplier.WhtRatePct, 0m, 100m) : 0m;
        var whtAmount = whtRate <= 0m ? 0m : RoundingPolicy.Money(amount * whtRate / 100m);
        var cashAmount = RoundingPolicy.Money(amount - whtAmount);

        var cashAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Code == cashBox.AccountCode, cancellationToken);
        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
        var whtId = await _posting.ResolveAccountIdAsync(AccountKeys.WithholdingTax, cancellationToken);
        if (cashAccount is null || payableId is null)
            return Result.Failure<Voucher>(new Error("voucher.mapping", "ربط الحسابات غير مكتمل"));
        if (whtAmount > 0m && whtId is null)
            return Result.Failure<Voucher>(new Error("voucher.mapping", "ربط حساب ضريبة الخصم غير مكتمل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var number = await _numbers.NextAsync(DocumentNumber.Voucher, date.Year, cancellationToken);

        var lines = new List<JournalLineRequest>
        {
            new(payableId.Value, baseAmount, 0m, null, "سداد مورد"),
            new(cashAccount.Id, 0m, CurrencyService.ToBase(cashAmount, rate), null, $"سند صرف {number}")
        };
        if (whtAmount > 0m)
            lines.Add(new JournalLineRequest(whtId!.Value, 0m, CurrencyService.ToBase(whtAmount, rate), null,
                "ضريبة خصم وإضافة"));

        var posted = await _posting.PostAsync(new PostJournalRequest(date, lines, "system",
            $"سند صرف {number} - {supplier.Name}", nameof(Voucher), Reason: "سند صرف"), cancellationToken);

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
            WhtAmount = whtAmount,
            WhtRatePct = whtRate,
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? CurrencyCodes.Base : currencyCode.Trim().ToUpperInvariant(),
            FxRate = rate,
            BaseAmount = baseAmount,
            PaymentMethod = "cash",
            VoucherDate = date,
            Notes = notes,
            Status = "posted",
            JournalEntryId = posted.Value.Id,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        cashBox.Balance = RoundingPolicy.Money(cashBox.Balance - CurrencyService.ToBase(cashAmount, rate));
        supplier.Balance = RoundingPolicy.Money(supplier.Balance - amount);

        if (whtAmount > 0m)
        {
            var certNumber = await _numbers.NextAsync(DocumentNumber.WhtCertificate, date.Year, cancellationToken);
            voucher.WhtCertNo = certNumber;
            _db.WhtCertificates.Add(new WhtCertificate
            {
                CertNumber = certNumber,
                SupplierId = supplierId,
                CertDate = date,
                GrossAmount = amount,
                RatePct = whtRate,
                WhtAmount = whtAmount,
                JournalEntryId = posted.Value.Id,
                Notes = notes,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }

        _db.Vouchers.Add(voucher);
        await _db.SaveChangesAsync(cancellationToken);

        // ربط الشهادة بالسند بعد الحفظ (السند بياخد رقمه من قاعدة البيانات).
        if (whtAmount > 0m)
        {
            var certificate = await _db.WhtCertificates
                .FirstOrDefaultAsync(c => c.CertNumber == voucher.WhtCertNo, cancellationToken);
            if (certificate is not null) certificate.VoucherId = voucher.Id;
            await _db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("voucher.payment", nameof(Voucher), voucher.Id.ToString(),
            newValueJson: $"amount={amount};wht={whtAmount};rate={whtRate};cash={cashAmount}",
            cancellationToken: cancellationToken);

        return Result.Success(voucher);
    }
}
