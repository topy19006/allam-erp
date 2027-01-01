using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر مرتجع بقرار الجودة: يرجع مخزون / تالف / إعادة تشغيل.</summary>
public sealed record ReturnLineRequest(int? ItemId, string? Description, decimal Qty, decimal Amount,
    string Action = ReturnAction.Restock, int? ReworkOrderId = null);

public static class ReturnAction
{
    public const string Restock = "restock";
    public const string Scrap = "scrap";
    public const string Rework = "rework";

    public static string Label(string action) => action switch
    {
        Scrap => "تالف",
        Rework => "إعادة تشغيل",
        _ => "يرجع مخزون"
    };
}

/// <summary>ملخص المرتجع بالقرارات وأثرها على التكلفة.</summary>
public sealed record ReturnWithQualityResult(int CreditNoteId, string NoteNumber, decimal Amount,
    decimal RestockedCost, decimal ScrapCost, decimal ReworkCost, IReadOnlyList<string> Decisions);

/// <summary>
/// القسم ٧ — بند ١٣٠: مرتجع العميل بيمر على قرار جودة (يرجع مخزون / تالف / إعادة تشغيل)،
/// وكل قرار بقيده وأثره على التكلفة — بدل ما المرتجع يرجّع مخزون على طول.
/// </summary>
public sealed partial class SalesService
{
    public async Task<Result<ReturnWithQualityResult>> CreateReturnWithQualityAsync(int invoiceId, DateOnly date,
        string reason, IReadOnlyList<ReturnLineRequest> lines, int? warehouseId = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Create))
            return Result.Failure<ReturnWithQualityResult>(new Error("credit.permission",
                "لا تملك صلاحية إنشاء إشعار دائن"));
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<ReturnWithQualityResult>(new Error("credit.reason", "سبب المرتجع مطلوب"));
        if (lines.Count == 0)
            return Result.Failure<ReturnWithQualityResult>(new Error("credit.lines", "لا توجد سطور في المرتجع"));

        foreach (var line in lines)
        {
            if (line.Action is not (ReturnAction.Restock or ReturnAction.Scrap or ReturnAction.Rework))
                return Result.Failure<ReturnWithQualityResult>(new Error("credit.action",
                    $"قرار الجودة «{line.Action}» غير معروف — اختار: يرجع مخزون / تالف / إعادة تشغيل"));
            if (line.Action != ReturnAction.Restock && line.ItemId is null)
                return Result.Failure<ReturnWithQualityResult>(new Error("credit.item",
                    "قرار التالف أو إعادة التشغيل محتاج الصنف عشان تتسجل تكلفته"));
        }

        var invoice = await _db.Invoices.Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && !i.IsDeleted, cancellationToken);
        if (invoice is null)
            return Result.Failure<ReturnWithQualityResult>(new Error("credit.invoice", "الفاتورة غير موجودة"));

        var amount = RoundingPolicy.Money(lines.Sum(l => l.Amount));
        if (amount <= 0m)
            return Result.Failure<ReturnWithQualityResult>(new Error("credit.amount",
                "قيمة المرتجع يجب أن تكون أكبر من صفر"));

        // المتبقي بيخصم اللي اترد قبل كده كمان: مرتجعين ورا بعض ما يعدّوش إجمالي الفاتورة.
        // المدفوع مش بيقلّل المتبقي — اللي دفع زيادة بيبقى رصيد دائن ليه.
        var credited = RoundingPolicy.Money(
            await _db.CreditNotes
                .Where(c => c.InvoiceId == invoiceId && c.Status != "cancelled")
                .SumAsync(c => (decimal?)c.Total, cancellationToken) ?? 0m);
        var remaining = CreditNoteMath.Refundable(invoice.Total, credited);
        if (amount > remaining)
            return Result.Failure<ReturnWithQualityResult>(new Error("credit.exceeds",
                credited > 0m
                    ? $"قيمة المرتجع أكبر من المتبقي على الفاتورة (اترّد قبل كده {(credited).ToString("N2", CultureInfo.InvariantCulture)}، والمتبقي {(remaining).ToString("N2", CultureInfo.InvariantCulture)})"
                    : "قيمة المرتجع أكبر من المتبقي على الفاتورة"));

        var share = CreditNoteMath.Split(amount, invoice.Total, invoice.VatAmount);
        var vatShare = share.Vat;
        var netShare = share.Net;

        var receivableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        var revenueId = await _posting.ResolveAccountIdAsync(AccountKeys.SalesRevenue, cancellationToken);
        var outputVatId = await _posting.ResolveAccountIdAsync(AccountKeys.OutputVat, cancellationToken);
        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        var cogsId = await _posting.ResolveAccountIdAsync(AccountKeys.CostOfGoodsSold, cancellationToken);
        var scrapId = await _posting.ResolveAccountIdOrAsync(AccountKeys.ScrapExpense, AccountKeys.OperatingExpenses,
            cancellationToken);

        if (receivableId is null || revenueId is null || outputVatId is null)
            return Result.Failure<ReturnWithQualityResult>(new Error("credit.mapping", "ربط الحسابات غير مكتمل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var number = await _numbers.NextAsync(DocumentNumber.CreditNote, date.Year, cancellationToken);
        var journalLines = new List<JournalLineRequest>
        {
            new(revenueId.Value, netShare, 0m, null, $"إشعار دائن {number}"),
            new(receivableId.Value, 0m, amount, null, $"إشعار دائن {number}")
        };
        if (vatShare > 0m)
            journalLines.Add(new JournalLineRequest(outputVatId.Value, vatShare, 0m, null, "ضريبة مخرجات"));

        var note = new CreditNote
        {
            NoteNumber = number,
            InvoiceId = invoice.Id,
            CustomerId = invoice.CustomerId,
            IssueDate = date,
            Reason = reason,
            Subtotal = netShare,
            VatAmount = vatShare,
            Total = amount,
            Status = "issued",
            CreatedAt = _clock.UtcNow
        };

        // الإشعار بيتحفظ قبل الترحيل عشان الأقياد التلاتة تاخد رقمه كمرجع —
        // القيد المرحّل مايتعدلش بعد كده.
        _db.CreditNotes.Add(note);
        await _db.SaveChangesAsync(cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(date, journalLines, "system",
            $"إشعار دائن {number}", nameof(CreditNote), note.Id), cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            // الإشعار رجع في القاعدة والكيان فاضل متتبَّع بالـId — بيتشال.
            EntityTracker.Detach(_db, note);
            return Result.Failure<ReturnWithQualityResult>(posted.Error);
        }

        note.JournalEntryId = posted.Value.Id;

        var restockCost = 0m;
        var scrapCost = 0m;
        var reworkCost = 0m;
        var decisions = new List<string>();
        int? targetWarehouse = warehouseId;
        var warehouseResolved = warehouseId is not null;

        // الأصناف وأرصدتها باستعلام لكل نوع بدل استعلامين لكل سطر.
        var returnItemIds = lines.Where(l => l.ItemId is not null && l.Qty > 0m)
            .Select(l => l.ItemId!.Value).Distinct().ToList();
        var returnItems = returnItemIds.Count == 0
            ? new Dictionary<int, Item>()
            : (await _db.Items.Where(i => returnItemIds.Contains(i.Id)).ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id);
        var returnBalances = returnItemIds.Count == 0
            ? new Dictionary<(int ItemId, int WarehouseId), StockBalance>()
            : (await _db.StockBalances.Where(b => returnItemIds.Contains(b.ItemId)).ToListAsync(cancellationToken))
                .ToDictionary(b => (b.ItemId, b.WarehouseId));

        foreach (var line in lines)
        {
            var noteLine = new CreditNoteLine
            {
                Description = line.Description ?? reason,
                Amount = RoundingPolicy.Money(line.Amount),
                ItemId = line.ItemId,
                Qty = RoundingPolicy.Quantity(line.Qty),
                ReturnAction = line.Action,
                ReworkOrderId = line.Action == ReturnAction.Rework ? line.ReworkOrderId : null
            };
            note.Lines.Add(noteLine);

            if (line.ItemId is null || line.Qty <= 0m)
            {
                decisions.Add($"{line.Description ?? reason}: {ReturnAction.Label(line.Action)} بدون كمية مخزنية");
                continue;
            }

            if (!returnItems.TryGetValue(line.ItemId.Value, out var item))
                return Result.Failure<ReturnWithQualityResult>(new Error("credit.item",
                    $"الصنف {line.ItemId} غير موجود"));

            var cost = RoundingPolicy.Money(line.Qty * item.AvgCost);
            noteLine.UnitCost = item.AvgCost;

            if (line.Action == ReturnAction.Scrap)
            {
                noteLine.ScrapCost = cost;
                scrapCost = RoundingPolicy.Money(scrapCost + cost);
                decisions.Add($"{item.Name}: تالف — تكلفة {(cost).ToString("N2", CultureInfo.InvariantCulture)} اتحمّلت على حساب الهالك");
                continue;
            }

            // يرجع مخزون أو إعادة تشغيل: القيمة بترجع للمخزون كأصل، والإصلاح لاحقًا بأمر تشغيل.
            if (!warehouseResolved)
            {
                targetWarehouse ??= await _db.Warehouses.Where(w => !w.IsDeleted)
                    .OrderBy(w => w.Id).Select(w => (int?)w.Id).FirstOrDefaultAsync(cancellationToken);
                warehouseResolved = true;
            }

            if (targetWarehouse is null)
                return Result.Failure<ReturnWithQualityResult>(new Error("credit.warehouse",
                    "لا يوجد مخزن لترجيع الكمية"));

            if (!returnBalances.TryGetValue((item.Id, targetWarehouse.Value), out var balance))
            {
                balance = new StockBalance
                {
                    ItemId = item.Id, WarehouseId = targetWarehouse.Value, Qty = 0m, UpdatedAt = _clock.UtcNow
                };
                _db.StockBalances.Add(balance);
                returnBalances[(item.Id, targetWarehouse.Value)] = balance;
            }

            balance.Qty = RoundingPolicy.Quantity(balance.Qty + line.Qty);
            balance.UpdatedAt = _clock.UtcNow;

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = item.Id,
                WarehouseId = targetWarehouse.Value,
                MovementType = "in",
                Qty = RoundingPolicy.Quantity(line.Qty),
                UnitCost = item.AvgCost,
                TotalCost = cost,
                ReferenceType = nameof(CreditNote),
                Reason = line.Action == ReturnAction.Rework
                    ? $"مرتجع مبيعات {number} — إعادة تشغيل"
                    : $"مرتجع مبيعات {number}",
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });

            note.WarehouseId = targetWarehouse;

            if (line.Action == ReturnAction.Rework)
            {
                reworkCost = RoundingPolicy.Money(reworkCost + cost);
                decisions.Add($"{item.Name}: إعادة تشغيل — القيمة {(cost).ToString("N2", CultureInfo.InvariantCulture)} رجعت للمخزون وتتحمّل على أمر التشغيل");
            }
            else
            {
                restockCost = RoundingPolicy.Money(restockCost + cost);
                decisions.Add($"{item.Name}: يرجع مخزون — تكلفة {(cost).ToString("N2", CultureInfo.InvariantCulture)}");
            }
        }

        var backToStock = RoundingPolicy.Money(restockCost + reworkCost);
        if (backToStock > 0m && inventoryId is not null && cogsId is not null)
        {
            var stockPosted = await _posting.PostAsync(new PostJournalRequest(date, new[]
            {
                new JournalLineRequest(inventoryId.Value, backToStock, 0m, null, $"مرتجع مخزون {number}"),
                new JournalLineRequest(cogsId.Value, 0m, backToStock, null, "تكلفة مرتجع")
            }, "system", $"مرتجع مبيعات {number}", nameof(CreditNote), note.Id), cancellationToken);

            if (stockPosted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<ReturnWithQualityResult>(stockPosted.Error);
            }
        }

        if (scrapCost > 0m && scrapId is not null && cogsId is not null)
        {
            var scrapPosted = await _posting.PostAsync(new PostJournalRequest(date, new[]
            {
                new JournalLineRequest(scrapId.Value, scrapCost, 0m, null, $"تالف مرتجع {number}"),
                new JournalLineRequest(cogsId.Value, 0m, scrapCost, null, "تكلفة تالف مرتجع")
            }, "system", $"تالف مرتجع {number}", nameof(CreditNote), note.Id), cancellationToken);

            if (scrapPosted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<ReturnWithQualityResult>(scrapPosted.Error);
            }
        }

        note.StockReturned = restockCost + reworkCost > 0m;

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        if (customer is not null) customer.Balance = RoundingPolicy.Money(customer.Balance - amount);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("creditnote.quality", nameof(CreditNote), note.Id.ToString(),
            newValueJson: $"amount={amount};restock={restockCost};scrap={scrapCost};rework={reworkCost}",
            reason: reason, cancellationToken: cancellationToken);

        return Result.Success(new ReturnWithQualityResult(note.Id, number, amount, restockCost, scrapCost,
            reworkCost, decisions));
    }

    /// <summary>قرارات الجودة المسجّلة على مرتجع — للمتابعة والتقرير.</summary>
    public async Task<IReadOnlyList<(int NoteId, string NoteNumber, string Description, decimal Qty, string Action,
        decimal ScrapCost)>> ReturnDecisionsAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var rows = await (
            from line in _db.CreditNoteLines.AsNoTracking()
            join note in _db.CreditNotes.AsNoTracking() on line.CreditNoteId equals note.Id
            where note.IssueDate >= fromDate && note.IssueDate <= toDate
            orderby note.IssueDate descending
            select new { note.Id, note.NoteNumber, line.Description, line.Qty, line.ReturnAction, line.ScrapCost })
            .ToListAsync(cancellationToken);

        return rows.Select(r => (r.Id, r.NoteNumber, r.Description ?? "—", r.Qty, r.ReturnAction, r.ScrapCost))
            .ToList();
    }
}
