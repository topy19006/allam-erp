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
    /// <summary>The last price each supplier gave for the same item, so the cheapest is visible before ordering.</summary>
    public async Task<CappedList<SupplierPriceRow>> SupplierPriceComparisonAsync(string? search,
        int take = ListCap.DefaultLimit, CancellationToken cancellationToken = default)
    {
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();

        // آخر سطر شراء لكل (صنف، مورد) بيتحدد بـMAX(Id) في القاعدة، وأرخص سعر لكل صنف بـMIN،
        // بدل ما الـ٤٨٠ ألف سطر يتحمّلوا في الذاكرة ويتجمّعوا في C# (كانت ٣.٣ ثانية).
        var lastLines =
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
            where !po.IsDeleted && po.Status != "cancelled"
            group line by new { line.ItemId, po.SupplierId } into g
            select new { g.Key.ItemId, g.Key.SupplierId, LineId = g.Max(l => l.Id) };

        var bestPerItem =
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
            where !po.IsDeleted && po.Status != "cancelled"
            group line by line.ItemId into g
            select new { ItemId = g.Key, Best = g.Min(l => l.UnitPrice) };

        var rowsQuery =
            from last in lastLines
            join line in _db.PurchaseOrderLines.AsNoTracking() on last.LineId equals line.Id
            join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
            join supplier in _db.Suppliers.AsNoTracking() on last.SupplierId equals supplier.Id
            join item in _db.Items.AsNoTracking() on last.ItemId equals item.Id
            join best in bestPerItem on last.ItemId equals best.ItemId
            select new
            {
                ItemId = item.Id,
                item.Sku,
                item.Name,
                Supplier = supplier.Name,
                line.UnitPrice,
                po.OrderDate,
                best.Best
            };

        if (term is not null)
        {
            rowsQuery = rowsQuery.Where(x => x.Sku.Contains(term) || x.Name.Contains(term));
        }

        // السقف: الشاشة بتاخد أول ٥٠٠ صف، والتصدير بياخد الكل (take كبير).
        // العدّاد من مجموعات (صنف × مورد) بس — من غير وصلات الأصناف والموردين.
        var total = await lastLines.CountAsync(cancellationToken);
        // الترتيب في القاعدة بالصنف (مفتاح مفهرس) عشان السقف ياخد أول ٥٠٠ بسرعة،
        // وبعدها بنرتّب الـ٥٠٠ المعروضة بالكود أبجديًا للعرض.
        var data = await rowsQuery.OrderBy(x => x.ItemId).ThenBy(x => x.UnitPrice)
            .Take(Math.Max(1, take)).ToListAsync(cancellationToken);

        var rows = data.Select(x => new SupplierPriceRow(x.Sku, x.Name, x.Supplier,
                RoundingPolicy.Money(x.UnitPrice), x.OrderDate, RoundingPolicy.Money(x.Best),
                RoundingPolicy.Money(x.UnitPrice - x.Best)))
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
            .Select(b => new { b.BillNumber, b.BillDate, b.Total, b.PaidAmount, b.DueDate }).ToListAsync(cancellationToken);
        var payments = await _db.Vouchers.AsNoTracking()
            .Where(v => v.PartyType == "supplier" && v.PartyId == supplierId && v.VoucherType == "payment")
            .Select(v => new { v.VoucherNumber, v.VoucherDate, v.Amount }).ToListAsync(cancellationToken);

        // مرتجعات المورد بتقلّل اللي علينا له — من غيرها رصيد الكشف كان بيطلع أكبر من رصيد المورد نفسه.
        var returns = await _db.SupplierReturns.AsNoTracking()
            .Where(r => r.SupplierId == supplierId)
            .Select(r => new { r.ReturnNumber, r.ReturnDate, r.Qty, r.UnitCost }).ToListAsync(cancellationToken);

        var rows = new List<SupplierStatementRow>();
        foreach (var order in orders)
            rows.Add(new SupplierStatementRow(order.OrderDate, order.PoNumber, "أمر شراء", 0m, 0m, 0m));
        foreach (var bill in bills)
            rows.Add(new SupplierStatementRow(bill.BillDate, bill.BillNumber, "فاتورة مورد", 0m, bill.Total, 0m));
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

        var openBills = bills.Where(b => b.Total - b.PaidAmount > 0.0001m).ToList();
        var current = 0m;
        var days30 = 0m;
        var days60 = 0m;
        var days90 = 0m;
        foreach (var bill in openBills)
        {
            var open = RoundingPolicy.Money(bill.Total - bill.PaidAmount);
            var age = today.DayNumber - (bill.DueDate ?? bill.BillDate).DayNumber;
            if (age <= 0) current += open;
            else if (age <= 30) days30 += open;
            else if (age <= 60) days60 += open;
            else days90 += open;
        }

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
    public async Task<(int LowCount, decimal TotalValue)> PrintingMaterialsSummaryAsync(string? kind,
        string? search = null, CancellationToken cancellationToken = default)
    {
        var rows = PrintingMaterialsQuery(kind, search).Select(x => new
        {
            x.MinQty,
            Qty = _db.StockBalances.Where(b => b.ItemId == x.Id).Sum(b => (decimal?)b.Qty) ?? 0m,
            Value = (_db.StockBalances.Where(b => b.ItemId == x.Id).Sum(b => (decimal?)b.Qty) ?? 0m) * x.AvgCost
        });

        var low = await rows.CountAsync(x => x.MinQty - x.Qty > 0m && x.MinQty > 0m, cancellationToken);
        var value = await rows.SumAsync(x => x.Value, cancellationToken);
        return (low, RoundingPolicy.Money(value));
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
