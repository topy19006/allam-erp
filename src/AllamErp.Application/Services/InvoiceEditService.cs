using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>اللي بيتغيّر في فاتورة قائمة: بنودها والخصم وميعاد التسليم والملاحظات.</summary>
public sealed record InvoiceEditRequest(IReadOnlyList<SalesLineRequest> Lines, DiscountKind DiscountKind,
    decimal DiscountValue, DateOnly? DueDate, string? AdditionNote, int? DiscountApprovalId = null);

/// <summary>
/// تعديل فاتورة مبيعات قائمة: مسموح بس للفاتورة اللي عليها حركة ممنوعة (تحصيل، صرف مخزون،
/// تسليم أو إشعار دائن) — الحماية نفسها في <see cref="DocumentGuardService"/>.
/// إعادة الحساب بتمشي على نفس <see cref="InvoiceCalculator"/> بتاع الإصدار،
/// والفرق بس هو اللي بيترحّل بقيد تصحيحي، ورصيد العميل بيتحرك بالفرق.
/// </summary>
public sealed class InvoiceEditService
{
    private readonly IAppDbContext _db;
    private readonly DocumentGuardService _guard;
    private readonly JournalPostingService _posting;
    private readonly SettingsService _settings;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public InvoiceEditService(IAppDbContext db, DocumentGuardService guard, JournalPostingService posting,
        SettingsService settings, IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _guard = guard;
        _posting = posting;
        _settings = settings;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<Invoice>> UpdateAsync(int invoiceId, InvoiceEditRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Edit))
            return Result.Failure<Invoice>(new Error("invoice.permission", "لا تملك صلاحية تعديل فاتورة"));

        var invoice = await _db.Invoices.Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && !i.IsDeleted, cancellationToken);
        if (invoice is null)
            return Result.Failure<Invoice>(new Error("invoice.missing", "الفاتورة غير موجودة"));

        var block = await _guard.InvoiceAsync(invoiceId, cancellationToken);
        if (!block.CanEdit)
            return Result.Failure<Invoice>(new Error("invoice.locked", block.Reason ?? "الفاتورة عليها حركة ولا تتعدل"));

        if (request.Lines.Count == 0)
            return Result.Failure<Invoice>(new Error("invoice.empty", "الفاتورة لازم يكون فيها بند واحد على الأقل"));
        if (request.Lines.Any(l => l.Qty <= 0m))
            return Result.Failure<Invoice>(new Error("invoice.qty", "كمية البند لازم تكون أكبر من صفر"));
        if (request.Lines.Any(l => l.UnitPrice < 0m))
            return Result.Failure<Invoice>(new Error("invoice.price", "سعر البند مايكونش سالب"));
        if (request.Lines.Any(l => l.VatRatePct < 0m || l.VatRatePct > 100m))
            return Result.Failure<Invoice>(new Error("invoice.vat", "نسبة الضريبة لازم تكون بين ٠ و١٠٠"));

        InvoiceResult totals;
        try
        {
            var inputs = request.Lines
                .Select((line, index) => new InvoiceLineInput(index + 1, line.Qty, line.UnitPrice, line.Discount,
                    line.VatRatePct, line.Description))
                .ToList();

            totals = InvoiceCalculator.Calculate(inputs, request.DiscountKind, request.DiscountValue,
                invoice.AdditionAmount, invoice.VatRatePct, invoice.VatRatePct);
        }
        catch (DomainException ex)
        {
            return Result.Failure<Invoice>(new Error("invoice.invalid", ex.Message));
        }

        // نفس قاعدة الإصدار: الخصم الكلي (بنود + فاتورة) فوق حد الدور لازم موافقة مدير مسجّلة.
        var discountPct = InvoiceCalculator.TotalDiscountPct(totals);
        var roleName = _currentUser.RoleName ?? string.Empty;
        var rule = await _db.SalesDiscountRules.AsNoTracking()
            .Where(r => r.IsActive && r.RoleName == roleName)
            .OrderByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var maxDiscountPct = rule is not null
            ? rule.MaxDiscountPct
            : await _settings.GetDecimalAsync(SettingKeys.DefaultDiscountLimitPct, 5m, cancellationToken);

        if (discountPct > maxDiscountPct)
        {
            if (request.DiscountApprovalId is null)
                return Result.Failure<Invoice>(new Error("invoice.discountLimit",
                    $"الخصم {(discountPct).ToString("N2", CultureInfo.InvariantCulture)}% أكبر من حد دور {roleName} ({(maxDiscountPct).ToString("N2", CultureInfo.InvariantCulture)}%) — " +
                    "محتاج موافقة مدير مسجّلة"));

            var discountApproval = await _db.ApprovalRecords
                .FirstOrDefaultAsync(a => a.Id == request.DiscountApprovalId.Value, cancellationToken);
            if (discountApproval is null)
                return Result.Failure<Invoice>(new Error("invoice.discountApproval", "موافقة الخصم غير موجودة"));
            invoice.DiscountApprovalId = discountApproval.Id;
        }
        else
        {
            invoice.DiscountApprovalId = null;
        }

        var fxRate = invoice.FxRate <= 0m ? 1m : invoice.FxRate;
        var oldBaseTotal = invoice.BaseTotal;
        var oldBaseSubtotal = CurrencyService.ToBase(invoice.Subtotal, fxRate);
        var oldBaseVat = CurrencyService.ToBase(invoice.VatAmount, fxRate);

        var newBaseTotal = CurrencyService.ToBase(totals.Total, fxRate);
        var newBaseSubtotal = CurrencyService.ToBase(totals.Subtotal, fxRate);
        var newBaseVat = CurrencyService.ToBase(totals.VatAmount, fxRate);

        var deltaTotal = RoundingPolicy.Money(newBaseTotal - oldBaseTotal);
        var deltaSubtotal = RoundingPolicy.Money(newBaseSubtotal - oldBaseSubtotal);
        var deltaVat = RoundingPolicy.Money(newBaseVat - oldBaseVat);

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        // البنود بتتبدل كلها: نفس ترقيم السطور الجديد، وأي سطر قديم بيتشال.
        _db.InvoiceLines.RemoveRange(invoice.Lines);
        invoice.Lines.Clear();

        foreach (var line in totals.Lines)
        {
            var source = request.Lines.FirstOrDefault(l => l.LineNo == line.LineNo)
                         ?? request.Lines[line.LineNo - 1];
            invoice.Lines.Add(new InvoiceLine
            {
                InvoiceId = invoice.Id,
                LineNo = line.LineNo,
                ItemId = source.ItemId,
                Description = source.Description,
                Qty = line.Qty,
                UnitPrice = line.UnitPrice,
                Discount = line.LineDiscount,
                Net = line.Net,
                VatRatePct = line.VatRatePct,
                Vat = line.Vat,
                Total = line.Total,
                PrintingJobId = source.PrintingJobId,
                ProductionOrderId = source.ProductionOrderId
            });
        }

        invoice.Subtotal = totals.Subtotal;
        invoice.DiscountKind = request.DiscountKind.ToString().ToLowerInvariant();
        invoice.DiscountValue = RoundingPolicy.Money(request.DiscountValue);
        invoice.DiscountAmount = totals.InvoiceDiscountAmount;
        invoice.VatAmount = totals.VatAmount;
        invoice.Total = totals.Total;
        invoice.BaseTotal = newBaseTotal;
        if (request.DueDate is DateOnly due) invoice.DueDate = due;
        invoice.AdditionNote = request.AdditionNote;

        // العمولة بتتحسب على الصافي بعد الخصم — فأي تعديل في البنود أو الخصم لازم يعيد حسابها.
        var oldCommission = invoice.CommissionAmount;
        var newCommission = invoice.CommissionPct > 0m
            ? RoundingPolicy.Money((totals.Total - totals.VatAmount) * invoice.CommissionPct / 100m)
            : 0m;
        var commissionDelta = RoundingPolicy.Money(newCommission - oldCommission);
        invoice.CommissionAmount = newCommission;

        if (deltaTotal != 0m || deltaSubtotal != 0m || deltaVat != 0m)
        {
            var receivableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
            var revenueId = await _posting.ResolveAccountIdAsync(AccountKeys.SalesRevenue, cancellationToken);
            var outputVatId = await _posting.ResolveAccountIdAsync(AccountKeys.OutputVat, cancellationToken);

            if (receivableId is null || revenueId is null || outputVatId is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<Invoice>(new Error("invoice.mapping", "ربط الحسابات غير مكتمل"));
            }

            // القيد التصحيحي: الموجب بيزوّد المستحق والإيراد والضريبة، والسالب بيعكسهم.
            var journalLines = new List<JournalLineRequest>
            {
                SignedLine(receivableId.Value, deltaTotal, $"تعديل فاتورة {invoice.InvoiceNumber} — مدينون")
            };
            if (deltaSubtotal != 0m)
                journalLines.Add(SignedLine(revenueId.Value, -deltaSubtotal, "تعديل مبيعات"));
            if (deltaVat != 0m)
                journalLines.Add(SignedLine(outputVatId.Value, -deltaVat, "تعديل ضريبة مخرجات"));

            var posted = await _posting.PostAsync(new PostJournalRequest(_clock.Today, journalLines, "system",
                $"تعديل فاتورة {invoice.InvoiceNumber}", nameof(Invoice), invoice.Id, "تعديل فاتورة مبيعات"),
                cancellationToken);

            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<Invoice>(posted.Error);
            }
        }

        // العمولة المرحّلة بترحّل فرقها بقيد تصحيحي — مش بتسيب رصيد قديم على الدفاتر.
        if (commissionDelta != 0m && invoice.CommissionPosted)
        {
            var commissionExpenseId = await _posting.ResolveAccountIdAsync(AccountKeys.CommissionsExpense, cancellationToken);
            var commissionPayableId = await _posting.ResolveAccountIdAsync(AccountKeys.CommissionsPayable, cancellationToken);
            if (commissionExpenseId is not null && commissionPayableId is not null)
            {
                var commissionPosted = await _posting.PostAsync(new PostJournalRequest(_clock.Today, new[]
                {
                    SignedLine(commissionExpenseId.Value, commissionDelta, $"تعديل عمولة فاتورة {invoice.InvoiceNumber}"),
                    SignedLine(commissionPayableId.Value, -commissionDelta, "تعديل عمولات مستحقة")
                }, "system", $"تعديل عمولة فاتورة {invoice.InvoiceNumber}", nameof(Invoice), invoice.Id,
                    "تعديل عمولة"), cancellationToken);

                if (commissionPosted.IsFailure)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return Result.Failure<Invoice>(commissionPosted.Error);
                }
            }
        }

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        if (customer is not null) customer.Balance = RoundingPolicy.Money(customer.Balance + deltaTotal);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("invoice.edit", nameof(Invoice), invoice.Id.ToString(),
            oldValueJson: $"total={(oldBaseTotal).ToString("N2", CultureInfo.InvariantCulture)};lines={request.Lines.Count}",
            newValueJson: $"total={(newBaseTotal).ToString("N2", CultureInfo.InvariantCulture)};delta={(deltaTotal).ToString("N2", CultureInfo.InvariantCulture)};lines={request.Lines.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(invoice);
    }

    /// <summary>سطر قيد بإشارة: الموجب مدين والسالب دائن — الفرق بس هو اللي بيترحّل.</summary>
    private static JournalLineRequest SignedLine(int accountId, decimal signedAmount, string description) =>
        signedAmount >= 0m
            ? new JournalLineRequest(accountId, signedAmount, 0m, null, description)
            : new JournalLineRequest(accountId, 0m, -signedAmount, null, description);
}
