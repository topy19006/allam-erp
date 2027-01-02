using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record DocumentEditBlock(bool CanEdit, string? Reason)
{
    public bool NotesOnly => !CanEdit;
}

/// <summary>
/// حماية المستندات اللي عليها حركة: فاتورة اتخصم منها أو اتصرف منها مخزون ممنوع يتغير جوهرها،
/// والملاحظات بس مسموحة، مع رسالة بتقول الحركة المانعة. والإلغاء بقيد عكسي مربوط بالمرجع.
/// </summary>
public sealed class DocumentGuardService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public DocumentGuardService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<DocumentEditBlock> InvoiceAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var invoice = await _db.Invoices.AsNoTracking().Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return new DocumentEditBlock(false, "الفاتورة غير موجودة");
        if (invoice.Status == InvoiceStatus.Cancelled) return new DocumentEditBlock(false, "الفاتورة ملغاة");

        var payments = await _db.InvoicePayments.CountAsync(p => p.InvoiceId == invoiceId, cancellationToken);
        if (payments > 0)
            return new DocumentEditBlock(false, $"فيه {payments} تحصيل مسجل على الفاتورة — التعديل بقيد تصحيحي");

        var notes = await _db.CreditNotes.CountAsync(c => c.InvoiceId == invoiceId, cancellationToken);
        if (notes > 0)
            return new DocumentEditBlock(false, $"فيه {notes} إشعار دائن على الفاتورة");

        var delivered = invoice.Lines.Any(l => l.DeliveredQty > 0m);
        if (delivered)
            return new DocumentEditBlock(false, "فيه كميات اتسلّمت من الفاتورة");

        var movements = await _db.StockMovements
            .CountAsync(m => m.ReferenceType == nameof(Invoice) && m.ReferenceId == invoiceId, cancellationToken);
        if (movements > 0)
            return new DocumentEditBlock(false, $"اتصرف من الفاتورة {movements} حركة مخزون");

        return new DocumentEditBlock(true, null);
    }

    public async Task<Result> EnsureInvoiceEditableAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var block = await InvoiceAsync(invoiceId, cancellationToken);
        return block.CanEdit
            ? Result.Success()
            : Result.Failure(new Error("invoice.locked", block.Reason ?? "الفاتورة عليها حركة ولا تتعدل"));
    }

    /// <summary>تعديل الملاحظات فقط — مسموح دايمًا حتى لو المستند مقفول.</summary>
    public async Task<Result> UpdateInvoiceNotesAsync(int invoiceId, string? note,
        CancellationToken cancellationToken = default)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return Result.Failure(new Error("invoice.missing", "الفاتورة غير موجودة"));

        invoice.AdditionNote = note;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("invoice.notes", nameof(Invoice), invoiceId.ToString(),
            newValueJson: note, cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// إلغاء فاتورة: قيد عكسي بتاريخ الإلغاء مربوط بالقيد الأصلي وسبب إلزامي،
    /// ورد المخزون اللي خرج عليها، ورجوع رصيد العميل. الفاتورة الأصلية تفضل في السجل.
    /// </summary>
    public async Task<Result<Invoice>> CancelInvoiceAsync(int invoiceId, string reason, DateOnly date,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Edit))
            return Result.Failure<Invoice>(new Error("invoice.permission", "لا تملك صلاحية إلغاء فاتورة"));
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<Invoice>(new Error("invoice.reason", "سبب الإلغاء مطلوب"));

        var invoice = await _db.Invoices.Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return Result.Failure<Invoice>(new Error("invoice.missing", "الفاتورة غير موجودة"));
        if (invoice.Status == InvoiceStatus.Cancelled)
            return Result.Failure<Invoice>(new Error("invoice.cancelled", "الفاتورة ملغاة بالفعل"));

        var payments = await _db.InvoicePayments.CountAsync(p => p.InvoiceId == invoiceId, cancellationToken);
        if (payments > 0)
            return Result.Failure<Invoice>(new Error("invoice.paid",
                "الفاتورة عليها تحصيلات — لازم تتلغي التحصيلات الأول أو يتعمل إشعار دائن"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        if (invoice.JournalEntryId is { } entryId)
        {
            var reversed = await _posting.ReverseAsync(entryId, date,
                $"إلغاء فاتورة {invoice.InvoiceNumber}: {reason}", cancellationToken);
            if (reversed.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<Invoice>(reversed.Error);
            }
        }

        if (invoice.CogsJournalEntryId is { } cogsEntryId)
        {
            var reversedCogs = await _posting.ReverseAsync(cogsEntryId, date,
                $"إلغاء تكلفة فاتورة {invoice.InvoiceNumber}: {reason}", cancellationToken);
            if (reversedCogs.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<Invoice>(reversedCogs.Error);
            }
        }

        // رد المخزون اللي خرج مع الفاتورة.
        var movements = await _db.StockMovements
            .Where(m => m.ReferenceType == nameof(Invoice) && m.ReferenceId == invoiceId && m.Qty < 0m)
            .ToListAsync(cancellationToken);

        // أرصدة الأصناف اللي في الفاتورة باستعلام واحد: فاتورة ٣٠ سطر كانت بتعمل ٣٠ استعلام
        // جوه معاملة مفتوحة، وده بيقفل قاعدة SQLite على باقي البرنامج طول عملية الإلغاء.
        var movementItemIds = movements.Select(m => m.ItemId).Distinct().ToList();
        var balances = movementItemIds.Count == 0
            ? new Dictionary<(int ItemId, int WarehouseId), StockBalance>()
            : (await _db.StockBalances.Where(b => movementItemIds.Contains(b.ItemId)).ToListAsync(cancellationToken))
                .ToDictionary(b => (b.ItemId, b.WarehouseId));

        foreach (var movement in movements)
        {
            var qty = Math.Abs(movement.Qty);
            balances.TryGetValue((movement.ItemId, movement.WarehouseId), out var balance);
            if (balance is not null)
            {
                balance.Qty = RoundingPolicy.Quantity(balance.Qty + qty);
                balance.UpdatedAt = _clock.UtcNow;
            }

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = movement.ItemId,
                WarehouseId = movement.WarehouseId,
                MovementType = "return",
                Qty = RoundingPolicy.Quantity(qty),
                UnitCost = movement.UnitCost,
                TotalCost = movement.TotalCost,
                ReferenceType = nameof(Invoice),
                ReferenceId = invoice.Id,
                Reason = $"رد مخزون إلغاء الفاتورة {invoice.InvoiceNumber}",
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        if (customer is not null)
            customer.Balance = RoundingPolicy.Money(customer.Balance - (invoice.BaseTotal > 0m ? invoice.BaseTotal : invoice.Total));

        invoice.Status = InvoiceStatus.Cancelled;
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("invoice.cancel", nameof(Invoice), invoice.Id.ToString(),
            newValueJson: invoice.InvoiceNumber, reason: reason, cancellationToken: cancellationToken);
        return Result.Success(invoice);
    }

    /// <summary>إلغاء سند: قيد عكسي، رجوع الخزينة، رجوع رصيد الطرف، وفك تخصيص الفواتير.</summary>
    public async Task<Result<Voucher>> CancelVoucherAsync(int voucherId, string reason, DateOnly date,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<Voucher>(new Error("voucher.permission", "لا تملك صلاحية إلغاء سند"));
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<Voucher>(new Error("voucher.reason", "سبب الإلغاء مطلوب"));

        var voucher = await _db.Vouchers.Include(v => v.Allocations)
            .FirstOrDefaultAsync(v => v.Id == voucherId, cancellationToken);
        if (voucher is null) return Result.Failure<Voucher>(new Error("voucher.missing", "السند غير موجود"));
        if (voucher.Status == "cancelled")
            return Result.Failure<Voucher>(new Error("voucher.cancelled", "السند ملغي بالفعل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        if (voucher.JournalEntryId is { } entryId)
        {
            var reversed = await _posting.ReverseAsync(entryId, date,
                $"إلغاء سند {voucher.VoucherNumber}: {reason}", cancellationToken);
            if (reversed.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<Voucher>(reversed.Error);
            }
        }

        // الخزنة وأرصدة الأطراف مخزّنة بالعملة الأساسية، والقيد الأصلي حرّكها بالمعادل
        // (AutoPostingService سطر ٢٢٠ / VoucherService سطر ٢٨٢). الإلغاء كان بيرجّع مبلغ السند
        // بعملته، فإلغاء سند صرف ١٠٠٠ دولار (×٥٠) كان بيزوّد الخزنة ١٠٠٠ بدل ٥٠٠٠٠ ويطلّع فرق جرد كاذب.
        var voucherBase = voucher.BaseAmount != 0m
            ? RoundingPolicy.Money(voucher.BaseAmount)
            : CurrencyService.ToBase(voucher.Amount, voucher.FxRate <= 0m ? 1m : voucher.FxRate);

        var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == voucher.CashBoxId, cancellationToken);
        if (box is not null)
        {
            box.Balance = voucher.VoucherType == "receipt"
                ? RoundingPolicy.Money(box.Balance - voucherBase)
                : RoundingPolicy.Money(box.Balance + voucherBase);
        }

        if (voucher.PartyType == "customer" && voucher.PartyId is { } customerId)
        {
            var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken);
            if (customer is not null) customer.Balance = RoundingPolicy.Money(customer.Balance + voucherBase);
        }
        else if (voucher.PartyType == "supplier" && voucher.PartyId is { } supplierId)
        {
            var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId, cancellationToken);
            if (supplier is not null) supplier.Balance = RoundingPolicy.Money(supplier.Balance + voucherBase);
        }

        // فواتير السند كلها باستعلام واحد: كانت بتستعلم فاتورة لكل تخصيص، وسند فيه ٨ تخصيصات
        // = ٨ رحلات للقاعدة في عملية إلغاء واحدة.
        var invoiceIds = voucher.Allocations.Where(a => a.TargetType == "invoice")
            .Select(a => a.TargetId).Distinct().ToList();
        var invoices = invoiceIds.Count == 0
            ? new Dictionary<int, Invoice>()
            : await _db.Invoices.Where(i => invoiceIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, cancellationToken);

        foreach (var allocation in voucher.Allocations.Where(a => a.TargetType == "invoice"))
        {
            if (!invoices.TryGetValue(allocation.TargetId, out var invoice)) continue;
            invoice.PaidAmount = RoundingPolicy.Money(invoice.PaidAmount - allocation.Amount);
            invoice.Status = invoice.PaidAmount <= 0m
                ? InvoiceStatus.Issued
                : invoice.PaidAmount >= invoice.Total ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
        }

        voucher.Status = "cancelled";
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("voucher.cancel", nameof(Voucher), voucher.Id.ToString(),
            newValueJson: voucher.VoucherNumber, reason: reason, cancellationToken: cancellationToken);
        return Result.Success(voucher);
    }
}
