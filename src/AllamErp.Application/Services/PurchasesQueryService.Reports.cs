using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record SupplierPriceRow(string Sku, string Name, string Supplier, decimal LastPrice, DateOnly LastDate,
    decimal BestPrice, decimal Difference);

public sealed record DeliveryFollowUpRow(string Number, string Supplier, DateOnly OrderDate, DateOnly? ExpectedDate,
    int DaysLate, string Status, string Owner, decimal RemainingValue);

public sealed record SupplierStatementRow(DateOnly Date, string Document, string Type, decimal Debit, decimal Credit,
    decimal Balance);

public sealed record SupplierAging(decimal Current, decimal Days30, decimal Days60, decimal Days90Plus, decimal Total);

public sealed record SupplierStatement(int SupplierId, string Supplier, IReadOnlyList<SupplierStatementRow> Rows,
    SupplierAging Aging, decimal Balance);

public sealed record PrintingMaterialRow(int ItemId, string Sku, string Name, string Kind, decimal Qty, decimal MinQty,
    decimal AvgCost, decimal Value);

public sealed record OpenPurchaseOrderRow(int Id, string Number, string Supplier, DateOnly OrderDate,
    DateOnly? ExpectedDate, string Status, decimal RemainingValue);

public sealed record OpenPurchaseOrderLine(int LineId, string Sku, string Name, decimal Qty, decimal ReceivedQty,
    decimal UnitPrice, decimal VatRatePct);

public sealed record PurchaseRequestRow(int Id, string Number, string Requester, string Department, DateOnly RequestDate,
    string Status, int Lines);

/// <summary>
/// تقارير المشتريات: مقارنة أسعار الموردين، متابعة مواعيد التوريد، كشف حساب المورد وأعمار المستحقات،
/// وتصنيف خامات الطباعة، بالإضافة لقوايم أوامر الشراء المفتوحة والطلبات الداخلية.
/// </summary>
public sealed partial class PurchasesQueryService
{
    /// <summary>
    /// آخر سعر لكل مورد لنفس الصنف. بيقرا من جدول الملخص <c>SupplierItemPrices</c> اللي بيتحدّث مع كل أمر شراء،
    /// بدل ما يجمّع كل سطور أوامر الشراء في كل فتحة (كانت ٢٣٧٧ مللي على ٤٨٠ ألف سطر).
    /// </summary>
    public async Task<CappedList<SupplierPriceRow>> SupplierPriceComparisonAsync(string? search,
        int take = ListCap.DefaultLimit, CancellationToken cancellationToken = default)
    {
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();

        // أرخص سعر لكل صنف بين الموردين — تجميع على جدول الملخص الصغير (مورد × صنف).
        var bestPerItem =
            from price in _db.SupplierItemLastPrices.AsNoTracking()
            group price by price.ItemId into g
            select new { ItemId = g.Key, Best = g.Min(p => p.LastPrice) };

        var rowsQuery =
            from price in _db.SupplierItemLastPrices.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on price.SupplierId equals supplier.Id
            join item in _db.Items.AsNoTracking() on price.ItemId equals item.Id
            join best in bestPerItem on price.ItemId equals best.ItemId
            select new
            {
                ItemId = item.Id,
                item.Sku,
                item.Name,
                Supplier = supplier.Name,
                LastPrice = price.LastPrice,
                LastDate = price.LastDate,
                best.Best
            };

        if (term is not null)
        {
            rowsQuery = rowsQuery.Where(x => x.Sku.Contains(term) || x.Name.Contains(term));
        }

        var total = await rowsQuery.CountAsync(cancellationToken);

        // السقف: الشاشة بتاخد أول ٥٠٠ صف، والتصدير بياخد الكل (take كبير).
        var data = await rowsQuery.OrderBy(x => x.ItemId).ThenBy(x => x.LastPrice)
            .Take(Math.Max(1, take)).ToListAsync(cancellationToken);

        var rows = data.Select(x => new SupplierPriceRow(x.Sku, x.Name, x.Supplier,
                RoundingPolicy.Money(x.LastPrice), x.LastDate, RoundingPolicy.Money(x.Best),
                RoundingPolicy.Money(x.LastPrice - x.Best)))
            .OrderBy(r => r.Sku).ThenBy(r => r.LastPrice)
            .ToList();

        return new CappedList<SupplierPriceRow>(rows, total);
    }

    /// <summary>Orders whose expected date has passed, with how late they are and who is chasing them.</summary>
    public async Task<CappedList<DeliveryFollowUpRow>> DeliveryFollowUpAsync(
        int take = ListCap.DefaultLimit, CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;

        // الأوامر المفتوحة باستعلام واحد بسيط، والمتبقي لكل أمر باستعلام تجميع واحد على السطور.
        // الـLEFT JOIN على تجميع السطور كان EF بيترجمه لاستعلام فرعي لكل صف (٤٨ ألف مرة) = ٣.٣ ثانية.
        var query =
            from po in _db.PurchaseOrders.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on po.SupplierId equals supplier.Id
            where !po.IsDeleted && po.Status != "received" && po.Status != "cancelled"
            select new
            {
                po.Id,
                po.PoNumber,
                Supplier = supplier.Name,
                po.OrderDate,
                po.ExpectedDate,
                po.Status,
                po.FollowUpOwner
            };

        // السقف: الشاشة بتاخد أول ٥٠٠ أمر، والتصدير بياخد الكل.
        var total = await query.CountAsync(cancellationToken);
        var orders = await query.OrderBy(po => po.ExpectedDate).ThenBy(po => po.Id)
            .Take(Math.Max(1, take)).ToListAsync(cancellationToken);

        // المتبقي للأوامر المعروضة بس — تجميع الـ٤٨٠ ألف سطر كله كان بيكلّف ثانيتين
        // من غير أي فايدة، لأن الصفوف اللي بتتعرض ٥٠٠.
        var ids = orders.Select(o => o.Id).ToList();
        // SQLite بيرفض أكتر من ~٣٠ ألف متغير في الاستعلام، فالتصدير (اللي بياخد الكل)
        // بيحسب المتبقي بتجميع واحد على كل السطور بدل قايمة مفاتيح طويلة.
        var remaining = ids.Count > 900
            ? await _db.PurchaseOrderLines.AsNoTracking()
                .GroupBy(l => l.PoId)
                .Select(g => new { PoId = g.Key, Value = g.Sum(l => (l.Qty - l.ReceivedQty) * l.UnitPrice / 1m) })
                .ToDictionaryAsync(x => x.PoId, x => x.Value, cancellationToken)
            : ids.Count == 0
            ? new Dictionary<int, decimal>()
            : await _db.PurchaseOrderLines.AsNoTracking()
                .Where(l => ids.Contains(l.PoId))
                .GroupBy(l => l.PoId)
                .Select(g => new { PoId = g.Key, Value = g.Sum(l => (l.Qty - l.ReceivedQty) * l.UnitPrice / 1m) })
                .ToDictionaryAsync(x => x.PoId, x => x.Value, cancellationToken);

        var rows = orders.Select(po => new DeliveryFollowUpRow(po.PoNumber, po.Supplier, po.OrderDate, po.ExpectedDate,
                po.ExpectedDate is { } due && due < today ? today.DayNumber - due.DayNumber : 0,
                po.Status, string.IsNullOrWhiteSpace(po.FollowUpOwner) ? "—" : po.FollowUpOwner!,
                RoundingPolicy.Money(remaining.TryGetValue(po.Id, out var value) ? value : 0m)))
            .OrderByDescending(r => r.DaysLate).ToList();

        return new CappedList<DeliveryFollowUpRow>(rows, total);
    }

    /// <summary>Supplier statement: every order and invoice on the account, plus the ageing of what is still owed.</summary>
    public async Task<SupplierStatement> SupplierStatementAsync(int supplierId, CancellationToken cancellationToken = default)
    {
        var supplier = await _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == supplierId, cancellationToken);
        var today = _clock.Today;

        var orders = await _db.PurchaseOrders.AsNoTracking()
            .Where(p => p.SupplierId == supplierId && !p.IsDeleted)
            .Select(p => new { p.PoNumber, p.OrderDate, p.Total }).ToListAsync(cancellationToken);
        var bills = await _db.SupplierBills.AsNoTracking()
            .Where(b => b.SupplierId == supplierId)
            .Select(b => new { b.BillNumber, b.BillDate, b.Total, b.PaidAmount, b.DueDate, b.JournalEntryId })
            .ToListAsync(cancellationToken);
        var payments = await _db.Vouchers.AsNoTracking()
            .Where(v => v.PartyType == "supplier" && v.PartyId == supplierId && v.VoucherType == "payment")
            .Select(v => new { v.VoucherNumber, v.VoucherDate, v.Amount }).ToListAsync(cancellationToken);

        // مرتجعات المورد بتقلّل اللي علينا له — من غيرها رصيد الكشف كان بيطلع أكبر من رصيد المورد نفسه.
        var returns = await _db.SupplierReturns.AsNoTracking()
            .Where(r => r.SupplierId == supplierId)
            .Select(r => new { r.ReturnNumber, r.ReturnDate, r.Qty, r.UnitCost }).ToListAsync(cancellationToken);

        // الالتزام على المورد بيتولد عند الاستلام (InventoryService: supplier.Balance += استلام كامل)،
        // والفاتورة بتسجّل فرق السعر بس. الكشف لازم يمشي على نفس الأساس: سطر لكل استلام،
        // وسطر الفاتورة بفرقها — وإلا الرصيد والكشف ما يتفقوش.
        // السطور بتتسحب للذاكرة والجمع في C#: ضرب decimal × decimal جوه SQL بيتخطى
        // محوّل القيمة (الأعمدة مخزّنة INTEGER ×10^4) فيرجّع أرقام ×10000.
        var receiptRows = await _db.GoodsReceipts.AsNoTracking()
            .Where(r => r.SupplierId == supplierId && r.Status != "draft")
            .Select(r => new
            {
                r.ReceiptNumber,
                r.ReceiptDate,
                Lines = r.Lines.Select(l => new { l.AcceptedQty, l.UnitPrice, l.AllocatedLandedCost }).ToList()
            }).ToListAsync(cancellationToken);
        var receipts = receiptRows
            .Select(r => new
            {
                r.ReceiptNumber,
                r.ReceiptDate,
                Value = r.Lines.Sum(l => l.AcceptedQty * l.UnitPrice + l.AllocatedLandedCost)
            }).ToList();

        // فرق سعر الفاتورة = قيمة قيدها (القيد بيسجّل الفرق بس). فاتورة من غير قيد
        // (اتدخلت مباشرة من غير استلام) قيمتها كلها بتتحسب — هي اللي بتعمل الالتزام.
        var billEntryIds = bills.Where(b => b.JournalEntryId is not null).Select(b => b.JournalEntryId!.Value).ToList();
        var varianceByEntry = billEntryIds.Count == 0
            ? new Dictionary<int, decimal>()
            : await _db.JournalLines.AsNoTracking()
                .Where(l => billEntryIds.Contains(l.JournalEntryId))
                .GroupBy(l => l.JournalEntryId)
                // الفرق ممكن يكون موجب (مدين) أو سالب (دائن) — القيد بيسجّل الفرق الصافي.
                .Select(g => new { EntryId = g.Key, Amount = g.Sum(l => l.Debit - l.Credit) })
                .ToDictionaryAsync(x => x.EntryId, x => x.Amount, cancellationToken);

        var rows = new List<SupplierStatementRow>();
        // الالتزامات بتتجمّع للسن بتاريع الاستحقاق، مش تاريخ المستند.
        var charges = new List<(DateOnly Date, DateOnly Due, decimal Amount)>();
        foreach (var order in orders)
            rows.Add(new SupplierStatementRow(order.OrderDate, order.PoNumber, "أمر شراء", 0m, 0m, 0m));
        foreach (var receipt in receipts)
        {
            rows.Add(new SupplierStatementRow(receipt.ReceiptDate, receipt.ReceiptNumber, "استلام خامات", 0m,
                RoundingPolicy.Money(receipt.Value), 0m));
            // الاستلام مالوش شروط سداد مسجّلة، فسنه من تاريخه.
            charges.Add((receipt.ReceiptDate, receipt.ReceiptDate, RoundingPolicy.Money(receipt.Value)));
        }
        // الفاتورة بتسوّي استلامات بالترتيب: اللي بيغطيه الاستلام مش بيتحسب تاني،
        // والباقي (فرق السعر) هو اللي بيتحسب. فاتورة من غير قيد مطابقة = الاستلام غطّاها بالكامل.
        var unallocatedReceipts = RoundingPolicy.Money(receipts.Sum(r => r.Value));
        foreach (var bill in bills.OrderBy(b => b.BillDate))
        {
            var variance = bill.JournalEntryId is int entryId && varianceByEntry.TryGetValue(entryId, out var posted)
                ? RoundingPolicy.Money(posted)
                : RoundingPolicy.Money(bill.Total - Math.Min(bill.Total, unallocatedReceipts));
            var matched = RoundingPolicy.Money(bill.Total - variance);
            unallocatedReceipts = RoundingPolicy.Money(Math.Max(0m, unallocatedReceipts - matched));
            // النوع بيتقال «فرق سعر» بس لما يكون فيه فرق فعلًا: الاستلامات غطّت جزء من الفاتورة
            // والباقي مش صفر. فاتورة من غير استلام = فاتورة مورد عادية، وفاتورة مطابقة للاستلام
            // مالهاش فرق تتسمّى بيه.
            var kind = variance != 0m && Math.Abs(variance - bill.Total) > 0.0001m
                ? "فاتورة مورد — فرق سعر"
                : "فاتورة مورد";
            rows.Add(new SupplierStatementRow(bill.BillDate, bill.BillNumber, kind, 0m,
                RoundingPolicy.Money(variance), 0m));
            // السن من تاريخ الاستحقاق: فاتورة مستحقة النهاردة مش «متأخرة ٤٠ يوم» لأنها اتعملت
            // من ٤٠ يوم. ده نفس أساس الشاشة القديمة وSupplierPayablesLedger.
            if (variance > 0m)
                charges.Add((bill.BillDate, bill.DueDate ?? bill.BillDate, RoundingPolicy.Money(variance)));
        }
        foreach (var payment in payments)
            rows.Add(new SupplierStatementRow(payment.VoucherDate, payment.VoucherNumber, "سداد", payment.Amount, 0m, 0m));
        foreach (var supplierReturn in returns)
            rows.Add(new SupplierStatementRow(supplierReturn.ReturnDate, supplierReturn.ReturnNumber, "مرتجع",
                RoundingPolicy.Money(supplierReturn.Qty * supplierReturn.UnitCost), 0m, 0m));

        var ordered = rows.OrderBy(r => r.Date).ToList();
        var running = 0m;
        var withBalance = new List<SupplierStatementRow>();
        foreach (var row in ordered)
        {
            running = RoundingPolicy.Money(running + row.Credit - row.Debit);
            withBalance.Add(row with { Balance = running });
        }

        // الأعمار بتتحسب على نفس سطور الكشف: كل استلام وكل فرق سعر، والسداد والمرتجعات
        // بتقفل الأقدم الأول (FIFO). قبل كده كانت بتتحسب على الفواتير المفتوحة بس،
        // فاستلام من غير فاتورة كان بيدخل الرصيد ويطلع من الأعمار.
        // فرق سعر سالب (فاتورة أقل من الاستلام) بيقلّل المستحق زي السداد بالظبط.
        var remainingDebits = RoundingPolicy.Money(
            ordered.Where(r => r.Debit > 0m).Sum(r => r.Debit)
            - ordered.Where(r => r.Credit < 0m).Sum(r => r.Credit));
        var current = 0m;
        var days30 = 0m;
        var days60 = 0m;
        var days90 = 0m;
        foreach (var charge in charges.OrderBy(c => c.Date))
        {
            var consumed = Math.Min(charge.Amount, remainingDebits);
            remainingDebits = RoundingPolicy.Money(remainingDebits - consumed);
            var open = RoundingPolicy.Money(charge.Amount - consumed);
            if (open <= 0m) continue;
            var age = today.DayNumber - charge.Due.DayNumber;
            if (age <= 0) current += open;
            else if (age <= 30) days30 += open;
            else if (age <= 60) days60 += open;
            else days90 += open;
        }
        // شبكة أمان: رصيد مخزّن على الطرف أكبر من مجموع سطوره (رصيد افتتاحي أو حركة يدوية).
        var unbilled = RoundingPolicy.Money((supplier?.Balance ?? 0m) -
                                            RoundingPolicy.Money(current + days30 + days60 + days90));
        if (unbilled > 0m) current = RoundingPolicy.Money(current + unbilled);

        var aging = new SupplierAging(RoundingPolicy.Money(current), RoundingPolicy.Money(days30),
            RoundingPolicy.Money(days60), RoundingPolicy.Money(days90),
            RoundingPolicy.Money(current + days30 + days60 + days90));

        return new SupplierStatement(supplierId, supplier?.Name ?? "—", withBalance, aging,
            supplier?.Balance ?? 0m);
    }

    /// <summary>
    /// خامات الطباعة: الفلترة والبحث والتجميع كله في القاعدة (مش تحميل كل الأصناف والأرصدة في الذاكرة)،
    /// والليستة بترجع بسقف العرض — والإجماليات بتيجي من <see cref="PrintingMaterialsSummaryAsync"/>.
    /// </summary>
    public async Task<CappedList<PrintingMaterialRow>> PrintingMaterialsAsync(string? kind, string? search = null,
        int take = ListCap.DefaultLimit, CancellationToken cancellationToken = default)
    {
        if (take <= 0) take = ListCap.DefaultLimit;

        var rows = await PrintingMaterialsQuery(kind, search)
            .Select(x => new
            {
                x.Id, x.Sku, x.Name, Kind = x.MaterialKind!, x.MinQty, x.AvgCost,
                Qty = _db.StockBalances.Where(b => b.ItemId == x.Id).Sum(b => (decimal?)b.Qty) ?? 0m
            })
            .OrderBy(x => x.MinQty - x.Qty > 0m && x.MinQty > 0m ? 0 : 1)
            .ThenBy(x => x.Qty)
            .ThenBy(x => x.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        var page = rows.Select(x => new PrintingMaterialRow(x.Id, x.Sku, x.Name, x.Kind,
            RoundingPolicy.Quantity(x.Qty), x.MinQty, x.AvgCost, RoundingPolicy.Money(x.Qty * x.AvgCost))).ToList();

        var total = await PrintingMaterialsQuery(kind, search).CountAsync(cancellationToken);
        return new CappedList<PrintingMaterialRow>(page, total, take);
    }

    /// <summary>إجماليات خامات الطباعة على كل المطابق للفلتر والبحث: عدد اللي تحت الحد والقيمة.</summary>
    public async Task<(int LowCount, int NoMinimumCount, decimal TotalValue)> PrintingMaterialsSummaryAsync(string? kind,
        string? search = null, CancellationToken cancellationToken = default)
    {
        var rows = PrintingMaterialsQuery(kind, search).Select(x => new
        {
            x.MinQty,
            Qty = _db.StockBalances.Where(b => b.ItemId == x.Id).Sum(b => (decimal?)b.Qty) ?? 0m,
            Value = (_db.StockBalances.Where(b => b.ItemId == x.Id).Sum(b => (decimal?)b.Qty) ?? 0m) * x.AvgCost / 1m
        });

        var low = await rows.CountAsync(x => x.MinQty - x.Qty >= 0m && x.MinQty > 0m, cancellationToken);
        // خامة محدش سجّل لها حد أدنى: مش «فوق الحد» — هي غير مقاسة.
        var noMinimum = await rows.CountAsync(x => x.MinQty <= 0m, cancellationToken);
        var value = await rows.SumAsync(x => x.Value, cancellationToken);
        return (low, noMinimum, RoundingPolicy.Money(value));
    }

    /// <summary>الاستعلام المشترك: الأصناف المصنّفة بعد فلتر النوع والبحث — التجميع بيحصل في القاعدة.</summary>
    private IQueryable<AllamErp.Domain.Entities.Item> PrintingMaterialsQuery(string? kind, string? search) =>
        from i in _db.Items.AsNoTracking()
        where !i.IsDeleted && i.MaterialKind != null && i.MaterialKind != ""
        where string.IsNullOrWhiteSpace(kind) || kind == "all" || i.MaterialKind == kind
        where string.IsNullOrWhiteSpace(search)
              || i.Sku.Contains(search!)
              || i.Name.Contains(search!)
        select i;

    /// <summary>
    /// Orders that still expect goods, for the receiving screen: أقرب تواريخ التوريد الأول،
    /// وبحث اختياري برقم الأمر أو اسم المورد، وإجمالي المتبقي محسوب في القاعدة للأوامر المعروضة بس.
    /// </summary>
    public async Task<IReadOnlyList<OpenPurchaseOrderRow>> OpenOrdersAsync(string? search = null, int take = 200,
        CancellationToken cancellationToken = default)
    {
        var query =
            from po in _db.PurchaseOrders.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on po.SupplierId equals supplier.Id
            where !po.IsDeleted && po.Status != "received" && po.Status != "cancelled"
            select new
            {
                po.Id,
                po.PoNumber,
                Supplier = supplier.Name,
                po.OrderDate,
                po.ExpectedDate,
                po.Status
            };

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.PoNumber.Contains(term) || x.Supplier.Contains(term));
        }

        var orders = await query.OrderBy(x => x.ExpectedDate).ThenBy(x => x.Id)
            .Take(Math.Max(1, take)).ToListAsync(cancellationToken);

        var ids = orders.Select(o => o.Id).ToList();
        // SQLite بيرفض أكتر من ~٣٠ ألف متغير في الاستعلام، فالتصدير (اللي بياخد الكل)
        // بيحسب المتبقي بتجميع واحد على كل السطور بدل قايمة مفاتيح طويلة.
        var remaining = ids.Count > 900
            ? await _db.PurchaseOrderLines.AsNoTracking()
                .GroupBy(l => l.PoId)
                .Select(g => new { PoId = g.Key, Value = g.Sum(l => (l.Qty - l.ReceivedQty) * l.UnitPrice / 1m) })
                .ToDictionaryAsync(x => x.PoId, x => x.Value, cancellationToken)
            : ids.Count == 0
            ? new Dictionary<int, decimal>()
            : await _db.PurchaseOrderLines.AsNoTracking()
                .Where(l => ids.Contains(l.PoId))
                .GroupBy(l => l.PoId)
                .Select(g => new { PoId = g.Key, Value = g.Sum(l => (l.Qty - l.ReceivedQty) * l.UnitPrice / 1m) })
                .ToDictionaryAsync(x => x.PoId, x => x.Value, cancellationToken);

        return orders.Select(po => new OpenPurchaseOrderRow(po.Id, po.PoNumber, po.Supplier, po.OrderDate,
                po.ExpectedDate, po.Status,
                RoundingPolicy.Money(remaining.TryGetValue(po.Id, out var value) ? value : 0m)))
            .ToList();
    }

    /// <summary>The open lines of one order, with what is still outstanding on each.</summary>
    public async Task<IReadOnlyList<OpenPurchaseOrderLine>> OpenLinesAsync(int poId,
        CancellationToken cancellationToken = default)
    {
        var lines = await (
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join item in _db.Items.AsNoTracking() on line.ItemId equals item.Id
            where line.PoId == poId
            orderby line.Id
            select new
            {
                line.Id,
                item.Sku,
                item.Name,
                line.Qty,
                line.ReceivedQty,
                line.UnitPrice,
                line.VatRatePct
            }).ToListAsync(cancellationToken);

        return lines.Select(l => new OpenPurchaseOrderLine(l.Id, l.Sku, l.Name, l.Qty, l.ReceivedQty,
            l.UnitPrice, l.VatRatePct)).ToList();
    }

    /// <summary>Internal purchase requests, newest first.</summary>
    public async Task<IReadOnlyList<PurchaseRequestRow>> RequestsAsync(CancellationToken cancellationToken = default)
    {
        var requests = await _db.PurchaseRequests.AsNoTracking()
            .OrderByDescending(r => r.Id).Take(100)
            .Select(r => new
            {
                r.Id,
                r.RequestNumber,
                r.RequesterName,
                r.Department,
                r.RequestDate,
                r.Status,
                Lines = r.Lines.Count
            }).ToListAsync(cancellationToken);

        return requests.Select(r => new PurchaseRequestRow(r.Id, r.RequestNumber, r.RequesterName, r.Department,
            r.RequestDate, r.Status, r.Lines)).ToList();
    }
}
