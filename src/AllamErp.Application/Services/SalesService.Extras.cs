using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record QuoteLineRow(int LineNo, string Description, decimal Qty, decimal UnitPrice, decimal Total);

public sealed record QuoteDetail(int Id, string Number, DateOnly Date, DateOnly? ValidUntil, string Status,
    string StatusLabel, string CustomerName, decimal Total, decimal Subtotal, decimal Vat, string? Terms,
    IReadOnlyList<QuoteLineRow> Lines,
    // «النهاردة» بتيجي من ساعة الخدمة المحقونة، مش من ساعة الجهاز — عشان صلاحية العرض
    // ماتتغيّرش لوحدها بين ليلة وضحاها.
    DateOnly Today)
{
    public bool IsExpired => ValidUntil is not null && ValidUntil < Today;
    public bool CanConvert => Status != "invoiced" && !IsExpired;
}

public sealed record CreditNoteLineRequest(int? ItemId, string? Description, decimal Qty, decimal Amount,
    int? InvoiceLineId = null);

public sealed record CreditNoteRow(int Id, string Number, DateOnly Date, string CustomerName, string InvoiceNumber,
    decimal Total, bool StockReturned, string? Reason, string EtaStatus = "")
{
    /// <summary>حالة الإشعار عند الفاتورة الإلكترونية بالعربي — «صادر» أو «مسودة محتاجة إرسال».</summary>
    public string EtaStatusLabel => EtaDocumentStatus.Label(EtaStatus) switch
    {
        "لسه ما اتبعتتش" => "مش متولّد",
        var label when EtaStatus == EtaDocumentStatus.Draft => "مسودة محتاجة إرسال",
        var label when EtaStatus == EtaDocumentStatus.Prepared => "جاهز للإرسال",
        var label => label
    };

    public string EtaTone => EtaDocumentStatus.Tone(EtaStatus);

    /// <summary>ينفع يتبعت دلوقتي: متولّد أو مسودة أو فشل — ومش خلص عند الضريبة.</summary>
    public bool CanSendEta => !EtaDocumentStatus.IsFinal(EtaStatus);
}

public sealed record PartyStatementRow(DateOnly Date, string Kind, string Document, string Description,
    decimal Debit, decimal Credit, decimal Balance);

public sealed record StatementResult(string PartyName, string PartyCode, string Kind, DateOnly From, DateOnly To,
    decimal OpeningBalance, decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance,
    IReadOnlyList<PartyStatementRow> Rows);

public sealed record AgingRow(int PartyId, string Code, string Name, string Phone, decimal Balance,
    AgingBuckets Buckets, string WorstBucket, int OldestDays, decimal OpeningOnly = 0m);

public sealed record AgingResult(string Kind, DateOnly AsOf, AgingBuckets Total, IReadOnlyList<AgingRow> Rows,
    decimal OpeningOnlyTotal = 0m);

public sealed record CollectionAllocation(int InvoiceId, string InvoiceNumber, DateOnly InvoiceDate, decimal Amount);

public sealed record CollectionResult(int CustomerId, decimal Amount, decimal Allocated, decimal Unallocated,
    IReadOnlyList<CollectionAllocation> Allocations, int? JournalEntryId);

public sealed record InvoiceJobLine(int LineNo, string Description, decimal Qty, decimal DeliveredQty,
    int? PrintingJobId, string? JobNumber, int? ProductionOrderId, string? OrderNumber, decimal AvailableToDeliver);

public sealed record DiscountLimit(decimal MaxPct, string RoleName, bool RequiresApproval);

public sealed record SalesItemRow(string Name, decimal Qty, decimal Revenue, decimal Cost, decimal Profit,
    decimal? ProfitPct, decimal RevenueWithoutCost = 0m);

public sealed record SalesCustomerRow(int CustomerId, string Code, string Name, string Category, decimal Revenue,
    decimal Collected, decimal Outstanding, decimal Cost, decimal Profit, decimal? ProfitPct, int InvoiceCount,
    decimal RevenueWithoutCost = 0m);

/// <summary>
/// بيانات الإيصال الحراري. <paramref name="Discount"/> هو خصم الفاتورة <b>شامل الضريبة</b>،
/// و<paramref name="Subtotal"/> مجموع البنود قبل الضريبة وقبل خصم الفاتورة، و<paramref name="VatAmount"/>
/// ض.ق.م محسوبة على البنود قبل خصم الفاتورة. كده السلّم بيقفل: Subtotal + Vat − Discount = Total.
/// </summary>
public sealed record ThermalReceiptData(string CompanyName, string? TaxNumber, string? Phone, string InvoiceNumber,
    DateOnly Date, string CustomerName, IReadOnlyList<InvoiceLineRow> Lines, decimal Total, decimal Paid,
    decimal Remaining, decimal Discount, string? Terms, string? DeliveryAddress,
    decimal Subtotal = 0m, decimal VatAmount = 0m, decimal VatRatePct = 0m, decimal AdditionAmount = 0m);

/// <summary>
/// الجزء الثاني من المبيعات: عروض الأسعار وتحويلها، المرتجعات بالقيد والمخزون، كشف الحساب،
/// أعمار الديون، التحصيل الكامل من الخزنة، ربط الفاتورة بالشغل، الخصم بموافقة،
/// الإيصال الحراري، وتحليل المبيعات بالصنف والعميل.
/// </summary>
public sealed partial class SalesService
{
    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    // ===== ١: عروض الأسعار =====

    public async Task<QuoteDetail?> QuoteDetailAsync(int quoteId, CancellationToken cancellationToken = default)
    {
        var quote = await _db.Quotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == quoteId && !q.IsDeleted,
            cancellationToken);
        if (quote is null) return null;

        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == quote.CustomerId,
            cancellationToken);
        var lines = await _db.QuoteLines.AsNoTracking().Where(l => l.QuoteId == quoteId).OrderBy(l => l.LineNo)
            .Select(l => new QuoteLineRow(l.LineNo, l.Description ?? "—", l.Qty, l.UnitPrice, l.Total))
            .ToListAsync(cancellationToken);

        var statusLabel = quote.Status == "invoiced"
            ? "تحوّل لفاتورة"
            : quote.ValidUntil is not null && quote.ValidUntil < _clock.Today ? "منتهي" : "ساري";

        return new QuoteDetail(quote.Id, quote.QuoteNumber, quote.QuoteDate, quote.ValidUntil, quote.Status,
            statusLabel, customer?.Name ?? "—", RoundingPolicy.Money(quote.Total),
            RoundingPolicy.Money(quote.Subtotal), RoundingPolicy.Money(quote.VatAmount), customer?.PaymentTermsText,
            lines, _clock.Today);
    }

    /// <summary>تحويل عرض السعر لفاتورة بنفس السعر — من غير أي إعادة تسعير.</summary>
    public async Task<Result<Invoice>> ConvertQuoteAsync(int quoteId, DateOnly? invoiceDate = null,
        CancellationToken cancellationToken = default)
    {
        var quote = await _db.Quotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == quoteId && !q.IsDeleted,
            cancellationToken);
        if (quote is null) return Result.Failure<Invoice>(new Error("sales.quote", "عرض السعر غير موجود"));
        if (quote.Status == "invoiced")
            return Result.Failure<Invoice>(new Error("sales.quoteUsed", "تم تحويل عرض السعر إلى فاتورة بالفعل"));
        if (quote.ValidUntil is not null && quote.ValidUntil < _clock.Today)
            return Result.Failure<Invoice>(new Error("sales.quoteExpired",
                $"عرض السعر منتهي في {quote.ValidUntil:dd/MM/yyyy} — اعمل عرض جديد بالسعر الحالي"));

        var request = new InvoiceRequest(quote.CustomerId, invoiceDate ?? _clock.Today,
            quote.ValidUntil, Array.Empty<SalesLineRequest>(), DiscountKind.None, 0m, 0m, null,
            SourceQuoteId: quote.Id);

        return await CreateInvoiceAsync(request, cancellationToken);
    }


    /// <summary>
    /// توزيع مبلغ المرتجع بين الصافي والضريبة بنسبة كل بند راجع.
    /// البند بيتطابق مع سطر الفاتورة بالمعرّف أو بالصنف؛ واللي مش بيتطابق بياخد نسبة الفاتورة الضريبية.
    /// </summary>
    private static (decimal Net, decimal Vat) AllocateReturn(Invoice invoice, IReadOnlyList<CreditNoteLineRequest> lines,
        decimal amount)
    {
        var net = 0m;
        var vat = 0m;
        var allocated = 0m;

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var share = index == lines.Count - 1
                ? RoundingPolicy.Money(amount - allocated)
                : RoundingPolicy.Money(line.Amount);
            allocated = RoundingPolicy.Money(allocated + share);

            // مطابقة البند الراجع بالبند اللي في الفاتورة: بالمعرّف، وبعدين بالصنف، وبعدين بالوصف —
            // شاشة الإشعارات بتبعت الوصف بس، ومن غير المطابقة دي كانت بتاخد متوسط نسبة الفاتورة
            // فبند معفى في فاتورة فيها بنود ١٤٪ كان بيرجّع ضريبة مكانش اتدفع (٢٧ ديسمبر).
            var invoiceLine = line.InvoiceLineId is int lineId
                ? invoice.Lines.FirstOrDefault(l => l.Id == lineId)
                : line.ItemId is int itemId
                    ? invoice.Lines.FirstOrDefault(l => l.ItemId == itemId)
                    : !string.IsNullOrWhiteSpace(line.Description)
                        ? invoice.Lines.FirstOrDefault(l =>
                            string.Equals(l.Description?.Trim(), line.Description!.Trim(),
                                StringComparison.OrdinalIgnoreCase))
                        : null;

            var rate = invoiceLine?.VatRatePct
                       ?? (invoice.Subtotal > 0m ? RoundingPolicy.Percent(invoice.VatAmount * 100m / invoice.Subtotal) : 0m);

            var lineNet = rate > 0m ? RoundingPolicy.Money(share / (1m + rate / 100m)) : share;
            net = RoundingPolicy.Money(net + lineNet);
            vat = RoundingPolicy.Money(vat + RoundingPolicy.Money(share - lineNet));
        }

        return (RoundingPolicy.Money(net), RoundingPolicy.Money(vat));
    }


    /// <summary>
    /// المخزن اللي الصنف خرج منه فعلاً لأمر الفاتورة — ده المكان الصح اللي المرتجع يرجع له.
    /// لو مفيش حركة صرف مربوطة بالأمر، بترجع null والشاشة بتستخدم الاستثناء الأخير (متسجّل في اللوج).
    /// </summary>
    /// <summary>
    /// نفس منطق <see cref="ItemReturnWarehouseAsync"/> لكل أصناف الإشعار باستعلام واحد:
    /// آخر حركة صرف لكل صنف على أمر/طبعة الفاتورة.
    /// </summary>
    private async Task<Dictionary<int, int>> ReturnWarehousesAsync(Invoice invoice, IReadOnlyList<int> itemIds,
        CancellationToken cancellationToken)
    {
        if (itemIds.Count == 0) return new Dictionary<int, int>();

        var orderId = invoice.ProductionOrderId;
        var jobId = invoice.PrintingJobId;
        if (orderId is null && jobId is null) return new Dictionary<int, int>();

        var movements = await _db.StockMovements.AsNoTracking()
            .Where(m => itemIds.Contains(m.ItemId) && m.MovementType == "out"
                        && ((orderId != null && m.ProductionOrderId == orderId)
                            || (jobId != null && m.PrintingJobId == jobId)))
            .Select(m => new { m.Id, m.ItemId, m.WarehouseId })
            .ToListAsync(cancellationToken);

        return movements
            .GroupBy(m => m.ItemId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.Id).First().WarehouseId);
    }

    private async Task<int?> ItemReturnWarehouseAsync(Invoice invoice, int itemId,
        CancellationToken cancellationToken)
    {
        var orderId = invoice.ProductionOrderId;
        var jobId = invoice.PrintingJobId;
        if (orderId is null && jobId is null) return null;

        return await _db.StockMovements.AsNoTracking()
            .Where(m => m.ItemId == itemId && m.MovementType == "out"
                        && ((orderId != null && m.ProductionOrderId == orderId)
                            || (jobId != null && m.PrintingJobId == jobId)))
            .OrderByDescending(m => m.Id)
            .Select(m => (int?)m.WarehouseId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    // ===== ٢: مرتجع مبيعات (إشعار دائن) =====

    /// <summary>
    /// إشعار دائن بيخصم من الفاتورة، بيرجّع الكميات للمخزن بحركة مخزنية وقيد،
    /// وبيرجّع رصيد العميل — الأرقام بتتصلّح في الحال.
    /// </summary>
    public async Task<Result<CreditNote>> CreateCreditNoteWithStockAsync(int invoiceId, DateOnly date, string reason,
        IReadOnlyList<CreditNoteLineRequest> lines, int? warehouseId = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Create))
            return Result.Failure<CreditNote>(new Error("credit.permission", "لا تملك صلاحية إنشاء إشعار دائن"));
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<CreditNote>(new Error("credit.reason", "سبب الإشعار الدائن مطلوب"));
        if (lines.Count == 0 || lines.All(l => l.Amount <= 0m && l.Qty <= 0m))
            return Result.Failure<CreditNote>(new Error("credit.lines", "لا توجد سطور في المرتجع"));

        var invoice = await _db.Invoices.Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && !i.IsDeleted, cancellationToken);
        if (invoice is null) return Result.Failure<CreditNote>(new Error("credit.invoice", "الفاتورة غير موجودة"));
        if (invoice.Status == InvoiceStatus.Cancelled)
            return Result.Failure<CreditNote>(new Error("credit.cancelled",
                "الفاتورة ملغاة — مينفعش يتعمل عليها إشعار دائن"));

        var amount = RoundingPolicy.Money(lines.Sum(l => l.Amount));
        if (amount <= 0m)
            return Result.Failure<CreditNote>(new Error("credit.amount", "قيمة المرتجع يجب أن تكون أكبر من صفر"));

        // الإشعارات السابقة على نفس الفاتورة بتتخصم من المتاح — وإلا ينفع نرجّع نفس المبلغ مرتين.
        var alreadyCredited = RoundingPolicy.Money(await _db.CreditNotes
            .Where(c => c.InvoiceId == invoiceId && c.Status != "cancelled")
            .SumAsync(c => (decimal?)c.Total, cancellationToken) ?? 0m);

        var remaining = RoundingPolicy.Money(invoice.Total - invoice.PaidAmount - alreadyCredited);
        if (amount > remaining)
            return Result.Failure<CreditNote>(new Error("credit.exceeds",
                $"الإشعار الدائن أكبر من المتاح على الفاتورة ({(remaining).ToString("N2", CultureInfo.InvariantCulture)} بعد خصم الإشعارات السابقة والمدفوع)"));

        // الضريبة على المرتجع بنسبة البند اللي راجع نفسه، مش بنسبة الفاتورة كلها:
        // فاتورة فيها بنود ١٤٪ وبنود معفاة لو رجعت البند المعفى مش المفروض ترجّع ضريبة.
        var (netShare, vatShare) = AllocateReturn(invoice, lines, amount);

        var receivableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        var revenueId = await _posting.ResolveAccountIdAsync(AccountKeys.SalesRevenue, cancellationToken);
        var outputVatId = await _posting.ResolveAccountIdAsync(AccountKeys.OutputVat, cancellationToken);
        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        var cogsId = await _posting.ResolveAccountIdAsync(AccountKeys.CostOfGoodsSold, cancellationToken);
        if (receivableId is null || revenueId is null || outputVatId is null)
            return Result.Failure<CreditNote>(new Error("credit.mapping", "ربط الحسابات غير مكتمل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var number = await _numbers.NextAsync(DocumentNumber.CreditNote, date.Year, cancellationToken);
        var journalLines = new List<JournalLineRequest>
        {
            new(revenueId.Value, netShare, 0m, null, $"إشعار دائن {number}"),
            new(receivableId.Value, 0m, amount, null, $"إشعار دائن {number}")
        };
        if (vatShare > 0m) journalLines.Add(new JournalLineRequest(outputVatId.Value, vatShare, 0m, null, "ضريبة مخرجات"));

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

        // الإشعار بيتحفظ قبل الترحيل عشان القيد ياخد رقمه كمرجع — القيد المرحّل مايتعدلش بعد كده.
        _db.CreditNotes.Add(note);
        await _db.SaveChangesAsync(cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(date, journalLines, "system",
            $"إشعار دائن {number}", nameof(CreditNote), note.Id), cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            // الإشعار رجع في القاعدة والكيان فاضل متتبَّع بالـId — بيتشال.
            EntityTracker.Detach(_db, note);
            return Result.Failure<CreditNote>(posted.Error);
        }

        note.JournalEntryId = posted.Value.Id;

        // الأصناف ومخازن أوامرها وأرصدتها باستعلام لكل نوع بدل ٣ استعلامات لكل سطر.
        // مخزن أمر الفاتورة بيتحسب لكل صنف مرة واحدة (آخر حركة صرف للأمر) بدل استعلام جواه.
        var noteItemIds = lines.Where(l => l.ItemId is not null && l.Qty > 0m)
            .Select(l => l.ItemId!.Value).Distinct().ToList();
        var noteItems = noteItemIds.Count == 0
            ? new Dictionary<int, Item>()
            : (await _db.Items.Where(i => noteItemIds.Contains(i.Id)).ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id);
        var orderWarehouseByItem = await ReturnWarehousesAsync(invoice, noteItemIds, cancellationToken);
        var noteBalances = noteItemIds.Count == 0
            ? new Dictionary<(int ItemId, int WarehouseId), StockBalance>()
            : (await _db.StockBalances.Where(b => noteItemIds.Contains(b.ItemId)).ToListAsync(cancellationToken))
                .ToDictionary(b => (b.ItemId, b.WarehouseId));
        int? fallbackWarehouse = null;
        var fallbackResolved = false;

        var stockCost = 0m;
        var returnedQty = 0m;
        foreach (var line in lines)
        {
            var noteLine = new CreditNoteLine
            {
                Description = line.Description ?? reason,
                Amount = RoundingPolicy.Money(line.Amount),
                ItemId = line.ItemId,
                Qty = RoundingPolicy.Quantity(line.Qty)
            };
            note.Lines.Add(noteLine);

            if (line.ItemId is null || line.Qty <= 0m) continue;

            if (!noteItems.TryGetValue(line.ItemId.Value, out var item)) continue;

            // المرتجع بيرجع لمخزن أمر الفاتورة الأصلية؛ أول مخزن بالـId استثناء أخير متسجّل في اللوج.
            int? targetWarehouse = warehouseId
                                   ?? (orderWarehouseByItem.TryGetValue(item.Id, out var orderWarehouse)
                                       ? orderWarehouse
                                       : null);
            if (targetWarehouse is null)
            {
                if (!fallbackResolved)
                {
                    fallbackWarehouse = await _db.Warehouses.Where(w => !w.IsDeleted)
                        .OrderBy(w => w.Id).Select(w => (int?)w.Id).FirstOrDefaultAsync(cancellationToken);
                    fallbackResolved = true;
                }

                targetWarehouse = fallbackWarehouse;
                if (targetWarehouse is not null)
                    await _audit.WriteAsync("creditnote.warehouse.fallback", nameof(CreditNote), invoiceId.ToString(),
                        reason: "مفيش مخزن لأمر الفاتورة — اترجع لأول مخزن",
                        cancellationToken: cancellationToken);
            }

            if (targetWarehouse is null)
                return Result.Failure<CreditNote>(new Error("credit.warehouse", "لا يوجد مخزن لترجيع الكمية"));

            if (!noteBalances.TryGetValue((item.Id, targetWarehouse.Value), out var balance))
            {
                balance = new StockBalance
                {
                    ItemId = item.Id, WarehouseId = targetWarehouse.Value, Qty = 0m, UpdatedAt = _clock.UtcNow
                };
                _db.StockBalances.Add(balance);
                noteBalances[(item.Id, targetWarehouse.Value)] = balance;
            }

            balance.Qty = RoundingPolicy.Quantity(balance.Qty + line.Qty);
            balance.UpdatedAt = _clock.UtcNow;

            var cost = RoundingPolicy.Money(line.Qty * item.AvgCost);
            stockCost += cost;
            returnedQty += line.Qty;
            noteLine.UnitCost = item.AvgCost;

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = item.Id,
                WarehouseId = targetWarehouse.Value,
                MovementType = "in",
                Qty = RoundingPolicy.Quantity(line.Qty),
                UnitCost = item.AvgCost,
                TotalCost = cost,
                ReferenceType = nameof(CreditNote),
                Reason = $"مرتجع مبيعات {number}",
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });

            note.WarehouseId = targetWarehouse;
        }

        if (stockCost > 0m && inventoryId is not null && cogsId is not null)
        {
            var stockPosted = await _posting.PostAsync(new PostJournalRequest(date, new[]
            {
                new JournalLineRequest(inventoryId.Value, RoundingPolicy.Money(stockCost), 0m, null,
                    $"مرتجع مخزون {number}"),
                new JournalLineRequest(cogsId.Value, 0m, RoundingPolicy.Money(stockCost), null, "تكلفة مرتجع")
            }, "system", $"مرتجع مبيعات {number}", nameof(CreditNote), note.Id), cancellationToken);
            if (stockPosted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<CreditNote>(stockPosted.Error);
            }
        }

        note.StockReturned = returnedQty > 0m;

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        if (customer is not null) customer.Balance = RoundingPolicy.Money(customer.Balance - amount);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("creditnote.stock", nameof(CreditNote), note.Id.ToString(),
            newValueJson: $"amount={amount};qty={returnedQty};cost={stockCost}", reason: reason,
            cancellationToken: cancellationToken);

        return Result.Success(note);
    }

    public async Task<IReadOnlyList<CreditNoteRow>> ListCreditNotesAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var notes = await (
            from note in _db.CreditNotes.AsNoTracking()
            join customer in _db.Customers on note.CustomerId equals customer.Id
            join invoice in _db.Invoices on note.InvoiceId equals invoice.Id
            where note.IssueDate >= fromDate && note.IssueDate <= toDate
            orderby note.IssueDate descending, note.Id descending
            select new CreditNoteRow(note.Id, note.NoteNumber, note.IssueDate, customer.Name, invoice.InvoiceNumber,
                note.Total, note.StockReturned, note.Reason, string.Empty))
            .Take(300).ToListAsync(cancellationToken);

        // حالة كل إشعار عند الفاتورة الإلكترونية (لو الوصول لسجلات ETA متاح في السياق ده).
        if (_db is IEtaDbContext eta && notes.Count > 0)
        {
            var ids = notes.Select(n => n.Id).ToList();
            var numbers = notes.Select(n => n.Number).ToList();
            var documents = await eta.EtaDocuments.AsNoTracking()
                .Where(d => d.DocumentType == "c"
                            && ((d.CreditNoteId != null && ids.Contains(d.CreditNoteId.Value))
                                || numbers.Contains(d.InternalId)))
                .OrderBy(d => d.Id)
                .Select(d => new { d.CreditNoteId, d.InternalId, d.Status })
                .ToListAsync(cancellationToken);

            notes = notes.Select(note =>
            {
                var document = documents.LastOrDefault(d => d.CreditNoteId == note.Id)
                               ?? documents.LastOrDefault(d => d.InternalId == note.Number);
                return document is null ? note : note with { EtaStatus = document.Status };
            }).ToList();
        }

        return notes;
    }

    // ===== ٣ و ٨.٧: كشف الحساب =====

    /// <summary>كشف حساب عميل أو مورد في تاريخ: المستندات والمدفوعات والرصيد الافتتاحي والختامي.</summary>
    public async Task<StatementResult?> StatementAsync(string kind, int partyId, DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        if (kind == "supplier")
        {
            var supplier = await _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == partyId,
                cancellationToken);
            if (supplier is null) return null;

            var bills = await _db.SupplierBills.AsNoTracking()
                .Where(b => b.SupplierId == partyId && b.BillDate <= to)
                .Select(b => new { b.BillNumber, b.BillDate, b.Total }).ToListAsync(cancellationToken);
            var payments = await _db.Vouchers.AsNoTracking()
                .Where(v => v.PartyType == "supplier" && v.PartyId == partyId && v.VoucherDate <= to)
                .Select(v => new { v.VoucherNumber, v.VoucherDate, v.Amount }).ToListAsync(cancellationToken);
            var returns = await _db.SupplierReturns.AsNoTracking()
                .Where(r => r.SupplierId == partyId && r.ReturnDate <= to)
                .Select(r => new { r.ReturnNumber, r.ReturnDate, r.Qty, r.UnitCost }).ToListAsync(cancellationToken);

            var rows = new List<PartyStatementRow>();
            foreach (var bill in bills)
                rows.Add(new PartyStatementRow(bill.BillDate, "bill", bill.BillNumber, "فاتورة مورد", 0m, bill.Total, 0m));
            foreach (var ret in returns)
                rows.Add(new PartyStatementRow(ret.ReturnDate, "return", ret.ReturnNumber, "مرتجع للمورد",
                    RoundingPolicy.Money(ret.Qty * ret.UnitCost), 0m, 0m));
            foreach (var payment in payments)
                rows.Add(new PartyStatementRow(payment.VoucherDate, "payment", payment.VoucherNumber, "سداد للمورد",
                    payment.Amount, 0m, 0m));

            return BuildStatement(supplier.Name, supplier.Code, "supplier", from, to, rows);
        }

        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == partyId && !c.IsDeleted,
            cancellationToken);
        if (customer is null) return null;

        // الملغي مستثنى من الطرفين: الفاتورة الملغية مش مستحق، والإشعار الملغي مش خصم.
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == partyId && !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate <= to)
            .Select(i => new { i.Id, i.InvoiceNumber, i.InvoiceDate, i.Total, i.PaidAmount, i.FxRate })
            .ToListAsync(cancellationToken);
        var invoiceIds = invoices.Select(i => i.Id).ToList();

        // الدفعات من نفس مصدر الأعمار والرئيسية (`InvoicePaymentLedger`): دفعات الفواتير
        // **وسندات القبض المرصودة**. قبل كده الكشف كان بيقرا `InvoicePayments` بس، فكل تحصيل
        // اتسجل بسند قبض كان بيفضل ظاهر كأنه مستحق — ورصيد الكشف ما كانش يطابق المستحق.
        var datedPayments = await InvoicePaymentLedger.RowsUpToAsync(_db, to, cancellationToken);
        var invoicePayments = datedPayments.Where(p => invoiceIds.Contains(p.InvoiceId)).ToList();
        var paidInvoiceIds = invoicePayments.Select(p => p.InvoiceId).ToHashSet();

        var credits = await _db.CreditNotes.AsNoTracking()
            .Where(c => c.CustomerId == partyId && c.Status != "cancelled" && c.IssueDate <= to)
            .Select(c => new { c.NoteNumber, c.IssueDate, c.Total, c.InvoiceId }).ToListAsync(cancellationToken);

        var invoiceNumbers = invoices.ToDictionary(i => i.Id, i => i.InvoiceNumber);
        // الكشف بالعملة الأساسية: الفاتورة والإشعار بسعر صرف فاتورتهما، والدفعة بسعر يوم التحصيل.
        var invoiceFx = invoices.ToDictionary(i => i.Id, i => i.FxRate);

        var customerRows = new List<PartyStatementRow>();
        foreach (var invoice in invoices)
            customerRows.Add(new PartyStatementRow(invoice.InvoiceDate, "invoice", invoice.InvoiceNumber, "فاتورة مبيعات",
                InvoicePaymentLedger.ToBase(invoice.Total, invoice.FxRate), 0m, 0m));
        foreach (var note in credits)
            customerRows.Add(new PartyStatementRow(note.IssueDate, "credit", note.NoteNumber, "إشعار دائن", 0m,
                InvoicePaymentLedger.ToBase(note.Total, invoiceFx.GetValueOrDefault(note.InvoiceId)), 0m));
        foreach (var payment in invoicePayments)
            customerRows.Add(new PartyStatementRow(payment.Date, "payment", "—",
                $"تحصيل فاتورة {invoiceNumbers.GetValueOrDefault(payment.InvoiceId, "—")}", 0m,
                payment.BaseAmount > 0m ? payment.BaseAmount : payment.Amount, 0m));

        // فاتورة عليها دفعة في رصيدها من غير مستند مؤرخ (بيانات مستوردة أو مدخلة يدوي):
        // بتتعرض كدفعة بتاريخ الفاتورة — نفس القاعدة اللي المستحق بيستخدمها، وإلا الكشف
        // كان بيطلع أعلى من الأعمار بنفس المبالغ دي.
        foreach (var invoice in invoices.Where(i => !paidInvoiceIds.Contains(i.Id) && i.PaidAmount > 0m))
            customerRows.Add(new PartyStatementRow(invoice.InvoiceDate, "payment", "—",
                $"دفعة مسجلة على فاتورة {invoice.InvoiceNumber}", 0m,
                RoundingPolicy.Money(InvoicePaymentLedger.ToBase(invoice.PaidAmount, invoice.FxRate)), 0m));

        var result = BuildStatement(customer.Name, customer.Code, "customer", from, to, customerRows);
        return customer.OpeningBalance == 0m
            ? result
            : result with
            {
                OpeningBalance = RoundingPolicy.Money(result.OpeningBalance + customer.OpeningBalance),
                ClosingBalance = RoundingPolicy.Money(result.ClosingBalance + customer.OpeningBalance)
            };
    }

    private static StatementResult BuildStatement(string name, string code, string kind, DateOnly from, DateOnly to,
        List<PartyStatementRow> rows)
    {
        var opening = RoundingPolicy.Money(rows.Where(r => r.Date < from).Sum(r => r.Debit - r.Credit));

        var inRange = rows.Where(r => r.Date >= from && r.Date <= to)
            .OrderBy(r => r.Date).ThenBy(r => r.Kind).ToList();

        var running = opening;
        var built = new List<PartyStatementRow>(inRange.Count);
        foreach (var row in inRange)
        {
            running = RoundingPolicy.Money(running + row.Debit - row.Credit);
            built.Add(row with { Balance = running });
        }

        return new StatementResult(name, code, kind, from, to, opening, RoundingPolicy.Money(inRange.Sum(r => r.Debit)),
            RoundingPolicy.Money(inRange.Sum(r => r.Credit)), running, built);
    }

    // ===== ٤ و ٨.١٠: أعمار الديون =====

    /// <summary>أعمار الديون لكل عميل أو مورد في تاريخ: ٠-٣٠ / ٣١-٦٠ / ٦١-٩٠ / أكتر من ٩٠.</summary>
    public async Task<AgingResult> AgingAsync(string kind, DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        var rows = new List<AgingRow>();

        if (kind == "supplier")
        {
            var suppliers = await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted)
                .Select(s => new { s.Id, s.Code, s.Name, s.Phone, s.Balance })
                .ToListAsync(cancellationToken);

            // نفس مصدر لوحة المالك وشاشة المشتريات وتقرير أعمار الموردين: SupplierPayablesLedger.
            // قبل كده الشاشة دي كانت بتقرا فواتير الموردين لوحدها بـ`Status != "paid"` من غير
            // استثناء الملغي، فكانت بتطلع رقم رابع لنفس «المستحق للموردين».
            var payables = (await SupplierPayablesLedger.LinesAsync(_db, cancellationToken))
                .ToDictionary(line => line.SupplierId);

            foreach (var supplier in suppliers)
            {
                if (!payables.TryGetValue(supplier.Id, out var payable)) continue;

                var documents = payable.Bills
                    .Select(b => ((DateOnly?)b.DueDate, b.Remaining))
                    .ToList();

                // الجزء من رصيد المورد اللي مالهوش فاتورة مفتوحة (رصيد افتتاحي) بيتحسب «حالي»
                // جوّه الخانات، وبيتعرض كمان كسطر معلومة — من غير ما يتجمع تاني، عشان
                // مجموع الخانات يساوي الرصيد بالظبط.
                var buckets = PartyAging.Bucket(documents, asOf, payable.Total);
                var openingOnly = RoundingPolicy.Money(payable.Total - documents.Sum(d => d.Remaining));
                if (buckets.Total == 0m && openingOnly == 0m) continue;

                var oldest = documents
                    .Select(b => asOf.DayNumber - (b.Item1 ?? asOf).DayNumber)
                    .DefaultIfEmpty(0).Max();

                rows.Add(new AgingRow(supplier.Id, supplier.Code, supplier.Name, supplier.Phone ?? "—",
                    RoundingPolicy.Money(supplier.Balance), buckets, WorstBucket(buckets), Math.Max(0, oldest),
                    openingOnly));
            }
        }
        else
        {
            var customers = await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted)
                .Select(c => new { c.Id, c.Code, c.Name, c.Phone, c.Balance, c.PaymentTermsDays })
                .ToListAsync(cancellationToken);

            // المستحق بيتقرا من InvoicePaymentLedger — نفس مصدر لوحة المالك والرئيسية:
            // دفعات الفواتير + سندات القبض المرصودة بتاريخ، والإشعارات الدائنة، والتقييد عند صفر.
            // قبل كده الشاشة دي كانت بتقرا دفعات الفواتير بس (من غير سندات القبض)، فكانت
            // بتطلع متأخرات أكبر من اللوحة لنفس العميل.
            var openInvoices = await InvoicePaymentLedger.OpenInvoicesAsync(_db, asOf, cancellationToken);

            // تجميع المستندات مرة واحدة بالعميل: البحث الخطي لكل عميل كان بيخلي الشاشة
            // تقرا ٦٠ ألف فاتورة × ١٢ ألف عميل.
            var byCustomer = openInvoices.GroupBy(i => i.CustomerId)
                .ToDictionary(g => g.Key, g => g.ToList());

            foreach (var customer in customers)
            {
                byCustomer.TryGetValue(customer.Id, out var customerInvoices);

                var documents = new List<(DateOnly? DueDate, decimal Remaining)>();
                if (customerInvoices is not null)
                {
                    foreach (var invoice in customerInvoices)
                        documents.Add((invoice.DueDate, invoice.Remaining));
                }

                // نفس القاعدة للعميل: الجزء غير المغطّى بمستند مفتوح يدخل «حالي» جوّه الخانات،
                // والرصيد الافتتاحي بيتعرض كمعلومة جانبها. قبل كده عميل برصيد مخزّن ١١٨٬١٣٨
                // وفاتورة مفتوحة ١٬٠٠٠ كان يطلع: رصيد ١١٨٬١٣٨ وخانات ١٬٠٠٠ — ١١٧٬١٣٨ تختفي.
                var buckets = PartyAging.Bucket(documents, asOf, customer.Balance);
                var openingOnly = RoundingPolicy.Money(customer.Balance - documents.Sum(d => d.Remaining));
                if (buckets.Total == 0m && customer.Balance == 0m) continue;

                var oldest = customerInvoices is null
                    ? 0
                    : customerInvoices.Select(i => asOf.DayNumber - i.DueDate.DayNumber).DefaultIfEmpty(0).Max();

                rows.Add(new AgingRow(customer.Id, customer.Code, customer.Name, customer.Phone ?? "—",
                    RoundingPolicy.Money(customer.Balance), buckets, WorstBucket(buckets), Math.Max(0, oldest),
                    openingOnly));
            }
        }

        var total = rows.Aggregate(AgingBuckets.Empty, (current, row) => current.Add(row.Buckets));
        return new AgingResult(kind, asOf, total, rows.OrderByDescending(r => r.Buckets.Total).ToList(),
            RoundingPolicy.Money(rows.Sum(r => r.OpeningOnly)));
    }

    private static string WorstBucket(AgingBuckets buckets)
    {
        if (buckets.Over90 > 0m) return "أكتر من 90 يوم";
        if (buckets.Days61To90 > 0m) return "61-90 يوم";
        if (buckets.Days31To60 > 0m) return "31-60 يوم";
        if (buckets.Days1To30 > 0m) return "1-30 يوم";
        return "حالي";
    }

    // ===== ٥: تحصيل كامل من الخزنة =====

    /// <summary>
    /// تحصيل من عميل: مبلغ وطريقة دفع وخزنة أو بنك ومرجع، بيتوزّع على الفواتير المفتوحة
    /// بالأقدم أولًا، بقيد واحد وترصيد تلقائي.
    /// </summary>
    public async Task<Result<CollectionResult>> CollectAsync(int customerId, decimal amount, DateOnly date,
        string method, int? cashBoxId, string? reference, string? notes,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Create))
            return Result.Failure<CollectionResult>(new Error("sales.permission", "لا تملك صلاحية تسجيل تحصيل"));
        if (amount <= 0m)
            return Result.Failure<CollectionResult>(new Error("sales.amount", "المبلغ يجب أن يكون أكبر من صفر"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted,
            cancellationToken);
        if (customer is null) return Result.Failure<CollectionResult>(new Error("sales.customer", "العميل غير موجود"));

        var openInvoices = await _db.Invoices
            .Where(i => i.CustomerId == customerId && !i.IsDeleted && i.Status != InvoiceStatus.Cancelled
                        && i.Status != InvoiceStatus.Paid)
            .OrderBy(i => i.InvoiceDate).ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);

        var outstanding = RoundingPolicy.Money(openInvoices
            .Sum(i => CurrencyService.ToBase(i.Total - i.PaidAmount, i.FxRate)));
        if (outstanding <= 0m)
            return Result.Failure<CollectionResult>(new Error("sales.nothing",
                "مفيش فواتير مفتوحة على العميل — استخدم سند قبض للدفعة المقدمة"));

        var toAllocate = Math.Min(amount, outstanding);

        var cashAccountId = cashBoxId is int boxId
            ? await ResolveCashBoxAccountAsync(boxId, cancellationToken)
            : await _posting.ResolveAccountIdAsync(AccountKeys.Cash, cancellationToken);
        var receivableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        if (cashAccountId is null || receivableId is null)
            return Result.Failure<CollectionResult>(new Error("sales.mapping", "ربط الحسابات غير مكتمل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(date, new[]
        {
            new JournalLineRequest(cashAccountId.Value, RoundingPolicy.Money(toAllocate), 0m, null,
                $"تحصيل من العميل {customer.Name}"),
            new JournalLineRequest(receivableId.Value, 0m, RoundingPolicy.Money(toAllocate), null, "تحصيل من عميل")
        }, "system", $"تحصيل من {customer.Name}", nameof(Customer), customer.Id), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<CollectionResult>(posted.Error);
        }

        var allocations = new List<CollectionAllocation>();
        var remaining = RoundingPolicy.Money(toAllocate);
        foreach (var invoice in openInvoices)
        {
            if (remaining <= 0m) break;
            var due = RoundingPolicy.Money(invoice.Total - invoice.PaidAmount);
            if (due <= 0m) continue;

            var part = Math.Min(due, remaining);
            remaining = RoundingPolicy.Money(remaining - part);

            invoice.PaidAmount = RoundingPolicy.Money(invoice.PaidAmount + part);
            invoice.Status = invoice.PaidAmount >= invoice.Total ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
            await ApplyToInstallmentsAsync(invoice.Id, part, cancellationToken);

            _db.InvoicePayments.Add(new InvoicePayment
            {
                InvoiceId = invoice.Id,
                PaymentDate = date,
                Amount = part,
                Method = method,
                CashBoxId = cashBoxId,
                Reference = reference,
                Notes = notes,
                JournalEntryId = posted.Value.Id
            });

            allocations.Add(new CollectionAllocation(invoice.Id, invoice.InvoiceNumber, invoice.InvoiceDate, part));
        }

        customer.Balance = RoundingPolicy.Money(customer.Balance - toAllocate);
        if (cashBoxId is int cashId)
        {
            var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == cashId, cancellationToken);
            if (box is not null) box.Balance = RoundingPolicy.Money(box.Balance + toAllocate);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("sales.collect", nameof(Customer), customer.Id.ToString(),
            newValueJson: $"amount={toAllocate};invoices={allocations.Count};ref={reference}",
            cancellationToken: cancellationToken);

        return Result.Success(new CollectionResult(customerId, RoundingPolicy.Money(amount),
            RoundingPolicy.Money(toAllocate), RoundingPolicy.Money(amount - toAllocate), allocations,
            posted.Value.Id));
    }

    // ===== ٦: ربط الفاتورة بالشغل =====

    public async Task<IReadOnlyList<InvoiceJobLine>> InvoiceJobLinesAsync(int invoiceId,
        CancellationToken cancellationToken = default)
    {
        var invoice = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return Array.Empty<InvoiceJobLine>();

        var lines = await _db.InvoiceLines.AsNoTracking().Where(l => l.InvoiceId == invoiceId)
            .OrderBy(l => l.LineNo).ToListAsync(cancellationToken);

        var jobIds = lines.Where(l => l.PrintingJobId != null).Select(l => l.PrintingJobId!.Value).Distinct().ToList();
        var jobs = await _db.PrintingJobs.AsNoTracking().Where(j => jobIds.Contains(j.Id))
            .Select(j => new { j.Id, j.JobNumber, j.QtyPrinted, j.QtyRequired })
            .ToDictionaryAsync(j => j.Id, j => j, cancellationToken);

        var orderIds = lines.Where(l => l.ProductionOrderId != null).Select(l => l.ProductionOrderId!.Value)
            .Distinct().ToList();
        var orders = await _db.ProductionOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.OrderNumber, o.Qty })
            .ToDictionaryAsync(o => o.Id, o => o, cancellationToken);

        var rows = new List<InvoiceJobLine>(lines.Count);
        foreach (var line in lines)
        {
            string? jobNumber = null;
            var produced = line.Qty;
            if (line.PrintingJobId is int jobId && jobs.TryGetValue(jobId, out var job))
            {
                jobNumber = job.JobNumber;
                produced = job.QtyPrinted > 0 ? job.QtyPrinted : job.QtyRequired;
            }

            string? orderNumber = null;
            if (line.ProductionOrderId is int orderId && orders.TryGetValue(orderId, out var order))
            {
                orderNumber = order.OrderNumber;
                produced = Math.Min(produced, order.Qty);
            }

            var available = Math.Max(0m, Math.Min(line.Qty, produced) - line.DeliveredQty);

            rows.Add(new InvoiceJobLine(line.LineNo, line.Description ?? "—", line.Qty, line.DeliveredQty,
                line.PrintingJobId, jobNumber, line.ProductionOrderId, orderNumber, RoundingPolicy.Quantity(available)));
        }

        return rows;
    }

    /// <summary>ربط سطور الفاتورة بأوامر الطباعة أو الإنتاج — عشان تعرف اتسلّم ولا لأ.</summary>
    public async Task<Result> LinkInvoiceLinesAsync(int invoiceId,
        IReadOnlyList<(int LineNo, int? PrintingJobId, int? ProductionOrderId)> links,
        CancellationToken cancellationToken = default)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId && !i.IsDeleted,
            cancellationToken);
        if (invoice is null) return Result.Failure(new Error("sales.invoice", "الفاتورة غير موجودة"));

        var lines = await _db.InvoiceLines.Where(l => l.InvoiceId == invoiceId).ToListAsync(cancellationToken);

        // أوامر الطباعة والإنتاج كلها باستعلامين بدل استعلام لكل سطر مربوط.
        var linkJobIds = links.Where(l => l.PrintingJobId is not null).Select(l => l.PrintingJobId!.Value)
            .Distinct().ToList();
        var linkJobs = linkJobIds.Count == 0
            ? new Dictionary<int, PrintingJob>()
            : (await _db.PrintingJobs.AsNoTracking().Where(j => linkJobIds.Contains(j.Id))
                    .ToListAsync(cancellationToken))
                .ToDictionary(j => j.Id);
        var linkOrderIds = links.Where(l => l.ProductionOrderId is not null).Select(l => l.ProductionOrderId!.Value)
            .Distinct().ToList();
        var linkOrders = linkOrderIds.Count == 0
            ? new Dictionary<int, ProductionOrder>()
            : (await _db.ProductionOrders.AsNoTracking().Where(o => linkOrderIds.Contains(o.Id))
                    .ToListAsync(cancellationToken))
                .ToDictionary(o => o.Id);

        foreach (var (lineNo, printingJobId, productionOrderId) in links)
        {
            var line = lines.FirstOrDefault(l => l.LineNo == lineNo);
            if (line is null)
                return Result.Failure(new Error("sales.line", $"السطر {lineNo} غير موجود في الفاتورة"));

            if (printingJobId is int jobId)
            {
                linkJobs.TryGetValue(jobId, out var job);
                if (job is null)
                    return Result.Failure(new Error("sales.job", $"أمر الطباعة {jobId} غير موجود"));
                if (job.CustomerId != invoice.CustomerId)
                    return Result.Failure(new Error("sales.jobCustomer", "أمر الطباعة لعميل تاني"));
            }

            if (productionOrderId is int orderId)
            {
                linkOrders.TryGetValue(orderId, out var order);
                if (order is null)
                    return Result.Failure(new Error("sales.order", $"أمر الإنتاج {orderId} غير موجود"));
            }

            line.PrintingJobId = printingJobId;
            line.ProductionOrderId = productionOrderId;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("sales.link", nameof(Invoice), invoiceId.ToString(),
            newValueJson: $"lines={links.Count}", cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>تسليم كمية من سطر: ممنوع تتعدّى المتنفّذ في أمر الطباعة/الإنتاج.</summary>
    public async Task<Result<decimal>> DeliverLineAsync(int invoiceId, int lineNo, decimal qty,
        CancellationToken cancellationToken = default)
    {
        if (qty <= 0m) return Result.Failure<decimal>(new Error("sales.qty", "الكمية لازم تكون أكبر من صفر"));

        var line = await _db.InvoiceLines.FirstOrDefaultAsync(l => l.InvoiceId == invoiceId && l.LineNo == lineNo,
            cancellationToken);
        if (line is null) return Result.Failure<decimal>(new Error("sales.line", "السطر غير موجود"));

        var available = (await InvoiceJobLinesAsync(invoiceId, cancellationToken))
            .FirstOrDefault(l => l.LineNo == lineNo)?.AvailableToDeliver ?? 0m;

        if (qty > available)
            return Result.Failure<decimal>(new Error("sales.notProduced",
                $"الكمية المتنفّذة المتاحة للتسليم {available} بس — الباقي لسه مااتنفّذش"));

        line.DeliveredQty = RoundingPolicy.Quantity(line.DeliveredQty + qty);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("sales.deliver", nameof(Invoice), invoiceId.ToString(),
            newValueJson: $"line={lineNo};qty={qty};total={line.DeliveredQty}", cancellationToken: cancellationToken);

        return Result.Success(line.DeliveredQty);
    }

    // ===== ٧: خصم بموافقة =====

    /// <summary>أقصى خصم مسموح لدور المستخدم الحالي — من جدول قواعد الخصم.</summary>
    public async Task<DiscountLimit> DiscountLimitAsync(CancellationToken cancellationToken = default)
    {
        var roleName = _currentUser.RoleName ?? string.Empty;
        var rule = await _db.SalesDiscountRules.AsNoTracking()
            .Where(r => r.IsActive && r.RoleName == roleName)
            .OrderByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (rule is not null) return new DiscountLimit(rule.MaxDiscountPct, roleName, true);

        var fallback = await _settings.GetDecimalAsync(SettingKeys.MinMarginPct, 5m, cancellationToken);
        return new DiscountLimit(fallback, roleName, true);
    }

    /// <summary>
    /// الموافقة مش حقل بيتكتب فيه اسم: اللي بيعتمد لازم يكون مدير فعلًا.
    /// المدير هنا = صاحب صلاحية تعديل الإعدادات (نفس تعريف «آخر مدير نشط» في إدارة المستخدمين)،
    /// والاسم اللي بيتسجل هو اسم المستخدم اللي داخل دلوقتي — مش أي اسم يتكتب في الخانة.
    /// من غير جلسة (سياق نظام: ترحيل، اختبارات) مفيش مستخدم يتفحص زي باقي الحراس.
    /// </summary>
    private bool IsApprover() =>
        _currentUser.UserId is null
            ? !_currentUser.HasSignedOut
            : _currentUser.HasPermission(Modules.Settings, PermissionAction.Edit);

    /// <summary>تسجيل موافقة مدير على خصم أو تجاوز حد ائتمان — بترجع رقم الموافقة اللي بيتحفظ على الفاتورة.</summary>
    public async Task<Result<ApprovalRecord>> ApproveAsync(string scope, string kind, string entityType, int entityId,
        decimal? amount, decimal? pct, string approvedByName, string? reason,
        CancellationToken cancellationToken = default)
    {
        if (!IsApprover())
            return Result.Failure<ApprovalRecord>(new Error("approval.permission",
                "اعتماد خصم أو تجاوز حد ائتمان صلاحية مدير — الطلب بيتسجل والمدير بيعتمده من شاشة الاعتمادات"));

        if (string.IsNullOrWhiteSpace(approvedByName) && string.IsNullOrWhiteSpace(_currentUser.FullName))
            return Result.Failure<ApprovalRecord>(new Error("approval.name", "اسم المعتمد مطلوب"));

        var approverName = string.IsNullOrWhiteSpace(_currentUser.FullName)
            ? approvedByName!.Trim()
            : _currentUser.FullName!;

        var approval = new ApprovalRecord
        {
            Scope = scope,
            Kind = kind,
            EntityType = entityType,
            EntityId = entityId,
            Amount = amount,
            Pct = pct,
            Reason = reason,
            RequestedByUserId = _currentUser.UserId,
            RequestedByName = _currentUser.FullName ?? _currentUser.UserName,
            ApprovedByName = approverName,
            ApprovedByUserId = _currentUser.UserId,
            ApprovedAt = _clock.UtcNow
        };

        _db.ApprovalRecords.Add(approval);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync($"approval.{kind}", entityType, entityId.ToString(),
            newValueJson: $"approved_by={approval.ApprovedByName};pct={pct};amount={amount}", reason: reason,
            cancellationToken: cancellationToken);

        return Result.Success(approval);
    }

    // ===== ٩: مبيعات حسب الصنف والعميل =====

    public async Task<IReadOnlyList<SalesItemRow>> SalesByItemAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var lines = await (
            from line in _db.InvoiceLines.AsNoTracking()
            join invoice in _db.Invoices on line.InvoiceId equals invoice.Id
            where !invoice.IsDeleted && invoice.Status != InvoiceStatus.Cancelled
                  && invoice.InvoiceDate >= fromDate && invoice.InvoiceDate <= toDate
            select new { line.ItemId, line.Description, line.Qty, line.Net, invoice.CogsPosted })
            .ToListAsync(cancellationToken);

        var itemIds = lines.Where(l => l.ItemId != null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Name, i.AvgCost }).ToDictionaryAsync(i => i.Id, i => i, cancellationToken);

        var grouped = lines.GroupBy(l => l.ItemId is int id && items.ContainsKey(id)
            ? items[id].Name
            : l.Description ?? "بدون صنف");

        var rows = new List<SalesItemRow>();
        foreach (var group in grouped)
        {
            var qty = group.Sum(l => l.Qty);
            var revenue = RoundingPolicy.Money(group.Sum(l => l.Net));
            var cost = RoundingPolicy.Money(group.Sum(l =>
                l.ItemId is int id && items.ContainsKey(id) ? l.Qty * items[id].AvgCost : 0m));
            var profit = RoundingPolicy.Money(revenue - cost);
            var pct = MarginMath.MarginPct(revenue, cost, costRecorded: cost > 0m);
            // الإيراد اللي تكلفته مش مرحّلة: تكلفته بتطلع صفر وربحه بيطلع مساوي لإيراده،
            // فالشاشة بتقول «مش مسجلة» بدل ما تعرض هامش ١٠٠٪ مش حقيقي.
            // المصدر واحد: CogsPosted على الفاتورة (بعد #902 معناها «قيد تكلفة حقيقي اترحّل»)،
            // مش إعادة حساب من AvgCost — وإلا يبقى عندنا قاعدتين لنفس السؤال وهما هيفترقوا.
            // بوابتين من نفس الحقيقة: الفاتورة مرحّلتش قيد تكلفة (CogsPosted)، أو السطر نفسه
            // صنفه من غير متوسط تكلفة. الاتنين نفس السؤال على مستويين — سطر بلا تكلفة جوه
            // فاتورة مرحّلة لازم يبان، والفاتورة اللي عمرها ما رحّلت لازم تبان كلها.
            var unknown = RoundingPolicy.Money(group.Sum(l =>
                !l.CogsPosted || l.ItemId is not int lid || !items.ContainsKey(lid) || items[lid].AvgCost <= 0m
                    ? l.Net
                    : 0m));
            rows.Add(new SalesItemRow(group.Key, qty, revenue, cost, profit, pct, unknown));
        }

        return rows.OrderByDescending(r => r.Revenue).ToList();
    }

    public async Task<IReadOnlyList<SalesCustomerRow>> SalesByCustomerAsync(DateOnly fromDate, DateOnly toDate,
        int top = 50, CancellationToken cancellationToken = default)
    {
        // نفس قاعدة ربحية العملاء: جوين في القاعدة، ومفيش قايمة معرّفات فواتير في الذاكرة.
        var invoices = await (
            from invoice in _db.Invoices.AsNoTracking()
            join customer in _db.Customers.AsNoTracking() on invoice.CustomerId equals customer.Id
            where !invoice.IsDeleted && invoice.Status != InvoiceStatus.Cancelled
                  && invoice.InvoiceDate >= fromDate && invoice.InvoiceDate <= toDate
            select new
            {
                customer.Id, customer.Code, customer.Name, customer.Category,
                InvoiceId = invoice.Id, invoice.Total, invoice.BaseTotal, invoice.FxRate, invoice.PaidAmount
            }).ToListAsync(cancellationToken);

        // يسار مش داخلي: السطر اللي صنفه مش موجود تكلفته صفر، ولازم إيراده يتحسب «من غير تكلفة»
        // بدل ما يختفي من الحساب ويفضل ربحه كامل.
        var costs = await (
            from invoice in _db.Invoices.AsNoTracking()
            join line in _db.InvoiceLines.AsNoTracking() on invoice.Id equals line.InvoiceId
            join item in _db.Items.AsNoTracking() on line.ItemId equals (int?)item.Id into itemJoin
            from item in itemJoin.DefaultIfEmpty()
            where !invoice.IsDeleted && invoice.Status != InvoiceStatus.Cancelled
                  && invoice.InvoiceDate >= fromDate && invoice.InvoiceDate <= toDate
            select new
            {
                invoice.CustomerId, line.Qty, line.Net, invoice.CogsPosted,
                AvgCost = item == null ? 0m : item.AvgCost
            }).ToListAsync(cancellationToken);

        var costByCustomer = new Dictionary<int, decimal>();
        var unknownByCustomer = new Dictionary<int, decimal>();
        foreach (var line in costs)
        {
            var value = line.Qty * line.AvgCost;
            costByCustomer[line.CustomerId] = costByCustomer.TryGetValue(line.CustomerId, out var current)
                ? current + value
                : value;
            // نفس القاعدة اللي فوق: CogsPosted هو اللي بيقول إن التكلفة اترحّلت.
            if (!line.CogsPosted || line.AvgCost <= 0m)
            {
                unknownByCustomer[line.CustomerId] =
                    (unknownByCustomer.TryGetValue(line.CustomerId, out var unknownSoFar) ? unknownSoFar : 0m)
                    + line.Net;
            }
        }

        var rows = new List<SalesCustomerRow>();
        foreach (var group in invoices.GroupBy(i => new { i.Id, i.Code, i.Name, i.Category }))
        {
            // بالعملة الأساسية — تجميع بعملة المستند بيخلط عملات.
            var revenue = RoundingPolicy.Money(group
                .Sum(i => CurrencyService.BaseOf(i.BaseTotal, i.Total, i.FxRate)));
            var collected = RoundingPolicy.Money(group.Sum(i => CurrencyService.ToBase(i.PaidAmount, i.FxRate)));
            var cost = RoundingPolicy.Money(costByCustomer.TryGetValue(group.Key.Id, out var lineCost) ? lineCost : 0m);
            var profit = RoundingPolicy.Money(revenue - cost);
            var pct = MarginMath.MarginPct(revenue, cost, costRecorded: cost > 0m);

            var unknown = RoundingPolicy.Money(
                unknownByCustomer.TryGetValue(group.Key.Id, out var unknownRevenue) ? unknownRevenue : 0m);
            rows.Add(new SalesCustomerRow(group.Key.Id, group.Key.Code, group.Key.Name,
                CategoryLabel(group.Key.Category), revenue, collected, RoundingPolicy.Money(revenue - collected),
                cost, profit, pct, group.Select(i => i.InvoiceId).Distinct().Count(), unknown));
        }

        return rows.OrderByDescending(r => r.Revenue).Take(Math.Max(1, top)).ToList();
    }

    /// <summary>
    /// فواتير الفترة اللي تكلفة بضاعتها مش مرحّلة. المصدر واحد: <c>CogsPosted</c> — بعد #902
    /// معناها «قيد تكلفة حقيقي اترحّل»، فمفيش إعادة حساب من متوسط التكلفة هنا كمان.
    /// ربحها بيطلع = إيرادها والهامش 100% — الرقم ده لازم يبان جنبه السبب على الشاشة.
    /// </summary>
    public async Task<(int Invoices, decimal Revenue)> InvoicesWithoutCostAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var withoutCost = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != InvoiceStatus.Cancelled && !i.CogsPosted
                        && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate && i.Total > 0m)
            .Select(i => new { i.Id, i.Total, i.BaseTotal, i.FxRate })
            .ToListAsync(cancellationToken);

        return (withoutCost.Count, RoundingPolicy.Money(withoutCost
            .Sum(i => CurrencyService.BaseOf(i.BaseTotal, i.Total, i.FxRate))));
    }

    internal static string CategoryLabel(string? category) => category switch
    {
        "brand" => "براند",
        "merchant" => "تاجر",
        "individual" => "فرد",
        _ => "مصنع"
    };

    // ===== ١٠ و ٨: بيانات الفاتورة والإيصال الحراري =====

    /// <summary>بيانات الفاتورة للطباعة: الرقم الضريبي والعنوان من الإعدادات وشروط الدفع من العميل.</summary>
    public async Task<ThermalReceiptData?> ReceiptDataAsync(int invoiceId,
        CancellationToken cancellationToken = default)
    {
        var invoice = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == invoiceId,
            cancellationToken);
        if (invoice is null) return null;

        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == invoice.CustomerId,
            cancellationToken);
        var lines = await _db.InvoiceLines.AsNoTracking().Where(l => l.InvoiceId == invoiceId).OrderBy(l => l.LineNo)
            .Select(l => new InvoiceLineRow(l.LineNo, l.Description ?? "—", l.Qty, l.UnitPrice, l.Total, l.VatRatePct,
                l.Discount, l.Net))
            .ToListAsync(cancellationToken);

        var companyName = await _settings.GetAsync(SettingKeys.CompanyName, cancellationToken) ?? "علام تكستايل";
        var taxNumber = await _settings.GetAsync(SettingKeys.CompanyTaxNo, cancellationToken);
        var phone = await _settings.GetAsync(SettingKeys.CompanyPhone, cancellationToken);

        // سلّم الإيصال كله بيتحسب من سطور الفاتورة نفسها + إجماليها المخزّن:
        // مجموع البنود (قبل الضريبة وقبل خصم الفاتورة) + ض.ق.م = الإجمالي قبل الخصم،
        // وناقص خصم الفاتورة (شامل ضريبته) = الإجمالي اللي في الفاتورة بالظبط.
        var netBefore = 0m;
        var vatBefore = 0m;
        foreach (var line in lines)
        {
            var gross = RoundingPolicy.Money(line.Qty * line.UnitPrice) - line.Discount;
            netBefore += gross;
            vatBefore += RoundingPolicy.Cash(gross * line.VatRatePct / 100m);
        }
        var total = RoundingPolicy.Money(invoice.Total);
        // خصم الفاتورة شامل الضريبة = الفرق بين الإجمالي قبل الخصم والإجمالي المخزّن،
        // فضمن الورقة إن الطرح يقفل بالقرش مهما كانت طريقة التقريب.
        // الإضافة جزء من الإجمالي قبل الخصم: total = net + vat + addition − discount،
        // فبدون ما نضيفها هنا الخصم المطبوع بيطلع ناقص بقيمة الإضافة.
        var addition = RoundingPolicy.Money(invoice.AdditionAmount);
        var discountWithVat = invoice.DiscountAmount > 0m
            ? RoundingPolicy.Money(netBefore + vatBefore + addition - total)
            : 0m;
        var rates = lines.Select(l => l.VatRatePct).Distinct().ToList();
        var shownRate = rates.Count == 1 ? rates[0] : 0m;

        return new ThermalReceiptData(companyName, taxNumber, phone, invoice.InvoiceNumber, invoice.InvoiceDate,
            customer?.Name ?? "—", lines, total,
            RoundingPolicy.Money(invoice.PaidAmount),
            RoundingPolicy.Money(total - invoice.PaidAmount),
            discountWithVat, customer?.PaymentTermsText, customer?.DeliveryAddress,
            RoundingPolicy.Money(netBefore), RoundingPolicy.Money(vatBefore), shownRate, addition);
    }

    /// <summary>
    /// فاتورة من أمر سبليميشن: إيراد القسم كان عايش على الأمر لوحده ومش واصل لأي فاتورة.
    /// بند واحد بوصف الأمر، والكمية والسعر من الأمر نفسه، والربط محفوظ على الفاتورة.
    /// </summary>
    public async Task<Result<Invoice>> CreateInvoiceFromSublimationAsync(int orderId, DateOnly? invoiceDate = null,
        CancellationToken cancellationToken = default)
    {
        var order = await _db.SublimationOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null)
            return Result.Failure<Invoice>(new Error("sales.subOrder", "أمر السبليميشن غير موجود"));

        var existing = await _db.Invoices.AsNoTracking()
            .FirstOrDefaultAsync(i => i.SublimationOrderId == orderId && !i.IsDeleted, cancellationToken);
        if (existing is not null)
            return Result.Failure<Invoice>(new Error("sales.subInvoiced",
                $"أمر السبليميشن متفوتر بالفعل في {existing.InvoiceNumber}"));

        var metres = order.FabricMetres > 0m ? order.FabricMetres : 1m;
        var unitPrice = metres > 0m ? RoundingPolicy.Money(order.Revenue / metres) : order.Revenue;
        if (unitPrice <= 0m)
            return Result.Failure<Invoice>(new Error("sales.subPrice",
                "أمر السبليميشن مفيش له سعر بيع — حدّد السعر من الحاسبة الأول"));

        // نسبة الضريبة الافتراضية من الإعدادات — نفس اللي بتحصل لأي فاتورة بيع من الشاشة.
        // كانت صفر، فكل فاتورة سبليميشن طلعت من النظام كانت ناقصة ضريبة في القيد والإقرار.
        var vatRate = await _settings.DefaultVatRateAsync(cancellationToken);
        var lines = new List<SalesLineRequest>
        {
            new(1, null, $"سبليميشن — {order.DesignName ?? order.OrderNumber}", metres, unitPrice, 0m, vatRate)
        };

        var date = invoiceDate ?? _clock.Today;
        var request = new InvoiceRequest(order.CustomerId, date, date.AddDays(30), lines,
            DiscountKind.None, 0m, 0m, null, SublimationOrderId: order.Id);

        return await CreateInvoiceAsync(request, cancellationToken);
    }

    /// <summary>
    /// فاتورة من أمر إنتاج (الخياطة وغيرها): الأمر كان ليه سعر وكمية وتكلفة على الشاشة،
    /// ومفيش طريق يوصّل إيراده لفاتورة وقيد. بند واحد من الأمر، والربط على ProductionOrderId.
    /// </summary>
    public async Task<Result<Invoice>> CreateInvoiceFromProductionOrderAsync(int orderId,
        DateOnly? invoiceDate = null, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null)
            return Result.Failure<Invoice>(new Error("sales.prodOrder", "أمر الإنتاج غير موجود"));
        if (order.Status == "cancelled")
            return Result.Failure<Invoice>(new Error("sales.prodCancelled", "الأمر ملغي — مينفعش يتفوتر"));

        var existing = await _db.Invoices.AsNoTracking()
            .FirstOrDefaultAsync(i => i.ProductionOrderId == orderId && !i.IsDeleted, cancellationToken);
        if (existing is not null)
            return Result.Failure<Invoice>(new Error("sales.prodInvoiced",
                $"الأمر متفوتر بالفعل في {existing.InvoiceNumber}"));

        if (order.Qty <= 0)
            return Result.Failure<Invoice>(new Error("sales.prodQty", "كمية الأمر صفر — ظبط الكمية الأول"));
        if (order.SalePrice <= 0m)
            return Result.Failure<Invoice>(new Error("sales.prodPrice",
                "الأمر مفيش له سعر بيع — حدّد سعر القطعة الأول"));

        var vatRate = await _settings.DefaultVatRateAsync(cancellationToken);
        var title = string.IsNullOrWhiteSpace(order.ProductName) ? "أمر إنتاج" : order.ProductName!;
        var lines = new List<SalesLineRequest>
        {
            new(1, null, $"{title} ({order.OrderNumber})", order.Qty, order.SalePrice, 0m, vatRate)
        };

        var date = invoiceDate ?? _clock.Today;
        var request = new InvoiceRequest(order.CustomerId, date, date.AddDays(30), lines,
            DiscountKind.None, 0m, 0m, null, ProductionOrderId: order.Id);

        return await CreateInvoiceAsync(request, cancellationToken);
    }

    /// <summary>
    /// فاتورة من أمر DTF: الأمر كان بيتكلف على الشاشة ومش بيوصل لأي فاتورة ولا قيد إيراد.
    /// بند واحد بوصف الأمر، والكمية والسعر من الأمر نفسه، والربط محفوظ على الفاتورة
    /// (وقيد الإيراد بيتولد من الفاتورة زي أي فاتورة بيع).
    /// </summary>
    public async Task<Result<Invoice>> CreateInvoiceFromDtfAsync(int orderId, DateOnly? invoiceDate = null,
        CancellationToken cancellationToken = default)
    {
        var order = await _db.DtfOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null)
            return Result.Failure<Invoice>(new Error("sales.dtfOrder", "أمر DTF غير موجود"));
        if (order.Status == DtfStatus.Cancelled)
            return Result.Failure<Invoice>(new Error("sales.dtfCancelled", "أمر DTF ملغي — مينفعش يتفوتر"));

        var existing = await _db.Invoices.AsNoTracking()
            .FirstOrDefaultAsync(i => i.DtfOrderId == orderId && !i.IsDeleted, cancellationToken);
        if (existing is not null)
            return Result.Failure<Invoice>(new Error("sales.dtfInvoiced",
                $"أمر DTF متفوتر بالفعل في {existing.InvoiceNumber}"));

        var qty = order.QtyRequired > 0 ? order.QtyRequired : order.QtyProduced;
        if (qty <= 0)
            return Result.Failure<Invoice>(new Error("sales.dtfQty", "كمية أمر DTF صفر — ظبط الكمية الأول"));

        // ٤ خانات عشرية زي أعمدة الفلوس، عشان إجمالي البند يرجع مطابق لسعر الأمر بالقرش.
        var unitPrice = order.SellingPriceTotal > 0m ? Math.Round(order.SellingPriceTotal / qty, 4) : 0m;
        if (unitPrice <= 0m)
            return Result.Failure<Invoice>(new Error("sales.dtfPrice",
                "أمر DTF مفيش له سعر بيع — حدّد سعر الأمر الأول"));

        // نسبة الضريبة الافتراضية من الإعدادات — نفس اللي بتحصل لأي فاتورة بيع من الشاشة.
        // لو سبتها صفر الفاتورة بتطلع من غير ضريبة والقيد بيطلع ناقص.
        var vatRate = await _settings.DefaultVatRateAsync(cancellationToken);
        var lines = new List<SalesLineRequest>
        {
            new(1, null, $"DTF — {order.JobName} ({order.OrderNumber})", qty, unitPrice, 0m, vatRate)
        };

        var date = invoiceDate ?? _clock.Today;
        var request = new InvoiceRequest(order.CustomerId, date, date.AddDays(30), lines,
            DiscountKind.None, 0m, 0m, null, DtfOrderId: order.Id);

        return await CreateInvoiceAsync(request, cancellationToken);
    }
}
