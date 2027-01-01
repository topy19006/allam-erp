using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>عرض محتاج متابعة.</summary>
public sealed record QuoteFollowUpRow(int Id, string Number, string Customer, string? Phone, DateOnly QuoteDate,
    DateOnly? ValidUntil, DateOnly? NextFollowUp, string Status, decimal Total, string StatusLabel);

/// <summary>سطر تحصيل ميداني في كشف المندوب.</summary>
public sealed record FieldCollectionRow(int Id, string ReceiptNumber, int RepId, string RepName, int CustomerId,
    string Customer, DateOnly Date, decimal Amount, string Method, string Status, int? InvoiceId,
    DateTime? DepositedAt);

/// <summary>مطابقة آخر اليوم: اللي المندوب قبضه واللي ورّده والفرق.</summary>
public sealed record FieldDayReconciliation(int RepId, string RepName, DateOnly Date, decimal Collected,
    decimal Deposited, decimal Outstanding, IReadOnlyList<FieldCollectionRow> Rows);

/// <summary>
/// القسم ٧ — بنود ١٣٢ و١٣٣ و١٣٩: متابعة العروض وحالتها، تحويل العرض لأمر تشغيل أو فاتورة مرة واحدة،
/// والتحصيل الميداني بمطابقة آخر اليوم.
/// </summary>
public sealed partial class SalesService
{
    private static readonly string[] QuoteFollowUpStatuses = { "open", "sent", "accepted", "rejected", "expired" };

    private static string QuoteStatusLabel(string status) => status switch
    {
        "sent" => "اتبعت",
        "accepted" => "مقبول",
        "rejected" => "مرفوض",
        "expired" => "منتهي",
        _ => "مفتوح"
    };

    // ===== ١٣٢: متابعة العروض =====

    /// <summary>تحديث حالة العرض وميعاد المتابعة وسبب الرفض.</summary>
    public async Task<Result> UpdateQuoteFollowUpAsync(int quoteId, string status, DateOnly? nextFollowUp,
        string? lostReason, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Edit))
            return Result.Failure(new Error("sales.permission", "لا تملك صلاحية تعديل عروض الأسعار"));

        var normalized = (status ?? string.Empty).Trim().ToLowerInvariant();
        if (!QuoteFollowUpStatuses.Contains(normalized))
            return Result.Failure(new Error("sales.quote.status",
                "حالة العرض لازم تكون: مفتوح / اتبعت / مقبول / مرفوض / منتهي"));

        var quote = await _db.Quotes.FirstOrDefaultAsync(q => q.Id == quoteId && !q.IsDeleted, cancellationToken);
        if (quote is null) return Result.Failure(new Error("sales.quote", "عرض السعر غير موجود"));
        if (normalized == "rejected" && string.IsNullOrWhiteSpace(lostReason))
            return Result.Failure(new Error("sales.quote.reason", "سبب الرفض مطلوب لتحليل فقد المبيعات"));

        var previous = quote.FollowUpStatus;
        quote.FollowUpStatus = normalized;
        quote.NextFollowUpDate = nextFollowUp;
        quote.LostReason = normalized == "rejected" ? lostReason!.Trim() : null;
        if (normalized == "sent" && quote.SentAt is null) quote.SentAt = _clock.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("sales.quote.followup", nameof(Quote), quoteId.ToString(),
            oldValueJson: previous, newValueJson: normalized, reason: lostReason,
            cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>العروض اللي محتاجة متابعة النهاردة: حالتها مفتوح/اتبعت وميعاد المتابعة جه.</summary>
    public async Task<IReadOnlyList<QuoteFollowUpRow>> QuotesToFollowUpAsync(DateOnly? onDate = null,
        CancellationToken cancellationToken = default)
    {
        var day = onDate ?? _clock.Today;

        var rows = await (
            from quote in _db.Quotes.AsNoTracking()
            join customer in _db.Customers on quote.CustomerId equals customer.Id
            where !quote.IsDeleted
                  && (quote.FollowUpStatus == "open" || quote.FollowUpStatus == "sent")
                  && quote.NextFollowUpDate != null && quote.NextFollowUpDate <= day
            orderby quote.NextFollowUpDate
            select new { quote, customer }).ToListAsync(cancellationToken);

        return rows.Select(r => new QuoteFollowUpRow(r.quote.Id, r.quote.QuoteNumber, r.customer.Name,
            r.customer.Phone, r.quote.QuoteDate, r.quote.ValidUntil, r.quote.NextFollowUpDate,
            r.quote.FollowUpStatus, r.quote.Total, QuoteStatusLabel(r.quote.FollowUpStatus))).ToList();
    }

    // ===== ١٣٣: تحويل العرض لأمر تشغيل أو فاتورة =====

    /// <summary>
    /// تحويل عرض السعر لأمر تشغيل بنفس الأسعار والكميات، ومنع التحويل مرتين
    /// (عرض اتحول لفاتورة مايتحولش لأمر، والعكس).
    /// </summary>
    public async Task<Result<ProductionOrder>> ConvertQuoteToOrderAsync(int quoteId, DateOnly dueDate,
        string department = "sewing", CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Create))
            return Result.Failure<ProductionOrder>(new Error("sales.permission", "لا تملك صلاحية تحويل العروض"));

        var quote = await _db.Quotes.Include(q => q.Lines)
            .FirstOrDefaultAsync(q => q.Id == quoteId && !q.IsDeleted, cancellationToken);
        if (quote is null) return Result.Failure<ProductionOrder>(new Error("sales.quote", "عرض السعر غير موجود"));
        if (quote.ConvertedOrderId is not null || quote.Status == "ordered")
            return Result.Failure<ProductionOrder>(new Error("sales.quoteOrdered",
                "عرض السعر اتحول لأمر تشغيل بالفعل"));
        if (quote.Status == "invoiced")
            return Result.Failure<ProductionOrder>(new Error("sales.quoteUsed",
                "عرض السعر اتحول لفاتورة — مينفعش يتحول لأمر تشغيل كمان"));
        if (quote.ValidUntil is not null && quote.ValidUntil < _clock.Today)
            return Result.Failure<ProductionOrder>(new Error("sales.quoteExpired",
                $"عرض السعر منتهي في {quote.ValidUntil:dd/MM/yyyy} — اعمل عرض جديد"));

        var lines = quote.Lines.OrderBy(l => l.LineNo).ToList();
        var qty = (int)Math.Round(lines.Sum(l => l.Qty), MidpointRounding.AwayFromZero);
        if (qty <= 0)
            return Result.Failure<ProductionOrder>(new Error("sales.quoteQty", "عرض السعر من غير كميات"));

        // Subtotal صافي بعد الخصم؛ الخصم كان بيتحسب مرتين فسعر أمر التشغيل يطلع أقل من الحقيقي.
        var net = RoundingPolicy.Money(quote.Subtotal + quote.AdditionAmount);
        var unitPrice = RoundingPolicy.Money(net / qty);

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var number = await _numbers.NextAsync(DocumentNumber.ProductionOrder, _clock.Today.Year, cancellationToken);
        var order = new ProductionOrder
        {
            OrderNumber = number,
            CustomerId = quote.CustomerId,
            Department = string.IsNullOrWhiteSpace(department) ? "sewing" : department,
            Status = "new",
            OrderDate = _clock.Today,
            DueDate = dueDate,
            Qty = qty,
            SalePrice = unitPrice,
            ProductName = lines.FirstOrDefault()?.Description,
            EstimatedCost = 0m,
            CreatedAt = _clock.UtcNow
        };

        foreach (var line in lines)
        {
            order.CostLines.Add(new OrderCostLine
            {
                Category = "quote",
                Description = line.Description,
                ItemId = line.ItemId,
                Qty = line.Qty,
                Estimated = line.Net,
                Actual = 0m
            });
        }

        _db.ProductionOrders.Add(order);
        await _db.SaveChangesAsync(cancellationToken);

        quote.ConvertedOrderId = order.Id;
        quote.Status = "ordered";
        quote.FollowUpStatus = "accepted";
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("sales.quote.toOrder", nameof(Quote), quoteId.ToString(),
            newValueJson: $"order={order.Id};number={number};qty={qty};unit={unitPrice}",
            cancellationToken: cancellationToken);

        return Result.Success(order);
    }

    /// <summary>كل التحويلات الممكنة لعرض: فاتورة أو أمر تشغيل — للمعاينة قبل التنفيذ.</summary>
    public async Task<IReadOnlyList<string>> QuoteConversionOptionsAsync(int quoteId,
        CancellationToken cancellationToken = default)
    {
        var quote = await _db.Quotes.AsNoTracking().FirstOrDefaultAsync(q => q.Id == quoteId && !q.IsDeleted,
            cancellationToken);
        if (quote is null) return Array.Empty<string>();

        var options = new List<string>();
        var expired = quote.ValidUntil is not null && quote.ValidUntil < _clock.Today;
        if (!expired && quote.Status != "invoiced" && quote.ConvertedOrderId is null) options.Add("فاتورة");
        if (!expired && quote.Status != "invoiced" && quote.ConvertedOrderId is null) options.Add("أمر تشغيل");
        return options;
    }

    // ===== ١٣٩: التحصيل الميداني =====

    /// <summary>تسجيل تحصيل ميداني: الفلوس في عهدة المندوب لحد ما يورّدها للخزنة في آخر اليوم.</summary>
    public async Task<Result<FieldCollection>> RecordFieldCollectionAsync(int repId, int customerId, DateOnly date,
        decimal amount, string method, string? reference, int? invoiceId, string? notes,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Create))
            return Result.Failure<FieldCollection>(new Error("sales.permission", "لا تملك صلاحية تسجيل تحصيل"));
        if (amount <= 0m)
            return Result.Failure<FieldCollection>(new Error("sales.amount", "المبلغ يجب أن يكون أكبر من صفر"));

        var rep = await _db.SalesRepresentatives.AsNoTracking().FirstOrDefaultAsync(r => r.Id == repId && r.IsActive,
            cancellationToken);
        if (rep is null) return Result.Failure<FieldCollection>(new Error("sales.rep", "المندوب غير موجود أو موقوف"));

        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted,
            cancellationToken);
        if (customer is null) return Result.Failure<FieldCollection>(new Error("sales.customer", "العميل غير موجود"));

        if (invoiceId is int id)
        {
            var invoice = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id && !i.IsDeleted,
                cancellationToken);
            if (invoice is null)
                return Result.Failure<FieldCollection>(new Error("sales.invoice", "الفاتورة غير موجودة"));
            if (invoice.CustomerId != customerId)
                return Result.Failure<FieldCollection>(new Error("sales.invoiceCustomer",
                    "الفاتورة لعميل تاني — راجع اختيار الفاتورة"));
            if (amount > RoundingPolicy.Money(invoice.Total - invoice.PaidAmount))
                return Result.Failure<FieldCollection>(new Error("sales.overpaid",
                    "المبلغ أكبر من المتبقي على الفاتورة — استخدم سند قبض للزيادة"));
        }

        var number = await _numbers.NextAsync(DocumentNumber.FieldReceipt, date.Year, cancellationToken);
        var collection = new FieldCollection
        {
            ReceiptNumber = number,
            SalesRepId = repId,
            CustomerId = customerId,
            CollectionDate = date,
            Amount = RoundingPolicy.Money(amount),
            Method = string.IsNullOrWhiteSpace(method) ? "cash" : method,
            Reference = reference,
            InvoiceId = invoiceId,
            Status = "collected",
            Notes = notes,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        _db.FieldCollections.Add(collection);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("sales.field.collect", nameof(FieldCollection), collection.Id.ToString(),
            newValueJson: $"rep={repId};customer={customerId};amount={amount};invoice={invoiceId}",
            reason: notes, cancellationToken: cancellationToken);

        return Result.Success(collection);
    }

    /// <summary>كشف تحصيل المندوب في يوم.</summary>
    public async Task<IReadOnlyList<FieldCollectionRow>> FieldCollectionsAsync(int repId, DateOnly date,
        CancellationToken cancellationToken = default)
    {
        var rows = await (
            from collection in _db.FieldCollections.AsNoTracking()
            join rep in _db.SalesRepresentatives on collection.SalesRepId equals rep.Id
            join customer in _db.Customers on collection.CustomerId equals customer.Id
            where collection.SalesRepId == repId && collection.CollectionDate == date
            orderby collection.Id
            select new { collection, rep.Name, CustomerName = customer.Name }).ToListAsync(cancellationToken);

        return rows.Select(r => new FieldCollectionRow(r.collection.Id, r.collection.ReceiptNumber, repId, r.Name,
            r.collection.CustomerId, r.CustomerName, r.collection.CollectionDate, r.collection.Amount,
            r.collection.Method, r.collection.Status, r.collection.InvoiceId, r.collection.DepositedAt)).ToList();
    }

    /// <summary>
    /// توريد تحصيل المندوب للخزنة: بيتحسب على الفواتير (أو رصيد دائن)، بقيد واحد،
    /// وبعدها التحصيل يبقى «موَرَّد» — ومطابقة آخر اليوم بتقفل.
    /// </summary>
    public async Task<Result<decimal>> DepositFieldCollectionsAsync(int repId, DateOnly date, int cashBoxId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Create))
            return Result.Failure<decimal>(new Error("sales.permission", "لا تملك صلاحية توريد التحصيل"));

        var collections = await _db.FieldCollections
            .Where(c => c.SalesRepId == repId && c.CollectionDate == date && c.Status == "collected")
            .OrderBy(c => c.Id)
            .ToListAsync(cancellationToken);

        if (collections.Count == 0)
            return Result.Failure<decimal>(new Error("sales.field.nothing",
                "مفيش تحصيل غير مورَّد للمندوب في اليوم ده"));

        var total = RoundingPolicy.Money(collections.Sum(c => c.Amount));

        var cashAccountId = await ResolveCashBoxAccountAsync(cashBoxId, cancellationToken);
        var receivableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        if (cashAccountId is null || receivableId is null)
            return Result.Failure<decimal>(new Error("sales.mapping", "ربط الحسابات غير مكتمل"));

        var advancesId = await _posting.ResolveAccountIdAsync(AccountKeys.CustomerAdvances, cancellationToken);

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var journalLines = new List<JournalLineRequest>
        {
            new(cashAccountId.Value, total, 0m, null, $"توريد تحصيل ميداني {date:dd/MM/yyyy}")
        };

        var toInvoices = 0m;
        var toCredit = 0m;

        // الفواتير وعملاءها باستعلامين بدل استعلامين لكل تحصيل.
        var collectionInvoiceIds = collections.Where(c => c.InvoiceId is not null)
            .Select(c => c.InvoiceId!.Value).Distinct().ToList();
        var collectionInvoices = collectionInvoiceIds.Count == 0
            ? new Dictionary<int, Invoice>()
            : (await _db.Invoices.Where(i => collectionInvoiceIds.Contains(i.Id)).ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id);
        var collectionCustomerIds = collectionInvoices.Values.Select(i => i.CustomerId)
            .Concat(collections.Select(c => c.CustomerId)).Distinct().ToList();
        var collectionCustomers = collectionCustomerIds.Count == 0
            ? new Dictionary<int, Customer>()
            : (await _db.Customers.Where(c => collectionCustomerIds.Contains(c.Id)).ToListAsync(cancellationToken))
                .ToDictionary(c => c.Id);

        foreach (var collection in collections)
        {
            if (collection.InvoiceId is int invoiceId)
            {
                collectionInvoices.TryGetValue(invoiceId, out var invoice);
                if (invoice is not null && invoice.Status != InvoiceStatus.Cancelled)
                {
                    var due = RoundingPolicy.Money(invoice.Total - invoice.PaidAmount);
                    var part = Math.Min(due, collection.Amount);
                    if (part > 0m)
                    {
                        invoice.PaidAmount = RoundingPolicy.Money(invoice.PaidAmount + part);
                        invoice.Status = invoice.PaidAmount >= invoice.Total
                            ? InvoiceStatus.Paid
                            : InvoiceStatus.PartiallyPaid;

                        _db.InvoicePayments.Add(new InvoicePayment
                        {
                            InvoiceId = invoice.Id,
                            PaymentDate = date,
                            Amount = part,
                            Method = collection.Method,
                            CashBoxId = cashBoxId,
                            Reference = collection.Reference ?? collection.ReceiptNumber,
                            Notes = $"تحصيل ميداني {collection.ReceiptNumber}",
                            JournalEntryId = null
                        });

                        await ApplyToInstallmentsAsync(invoice.Id, part, cancellationToken);

                        collectionCustomers.TryGetValue(invoice.CustomerId, out var customer);
                        if (customer is not null) customer.Balance = RoundingPolicy.Money(customer.Balance - part);

                        toInvoices = RoundingPolicy.Money(toInvoices + part);
                        var rest = RoundingPolicy.Money(collection.Amount - part);
                        if (rest > 0m)
                        {
                            toCredit = RoundingPolicy.Money(toCredit + rest);
                            if (customer is not null)
                                customer.CreditBalance = RoundingPolicy.Money(customer.CreditBalance + rest);
                        }
                    }
                    else
                    {
                        toCredit = RoundingPolicy.Money(toCredit + collection.Amount);
                        collectionCustomers.TryGetValue(invoice.CustomerId, out var customer);
                        if (customer is not null)
                            customer.CreditBalance = RoundingPolicy.Money(customer.CreditBalance + collection.Amount);
                    }
                }
            }
            else
            {
                toCredit = RoundingPolicy.Money(toCredit + collection.Amount);
                collectionCustomers.TryGetValue(collection.CustomerId, out var customer);
                if (customer is not null)
                    customer.CreditBalance = RoundingPolicy.Money(customer.CreditBalance + collection.Amount);
            }
        }

        if (toInvoices > 0m)
            journalLines.Add(new JournalLineRequest(receivableId.Value, 0m, toInvoices, null, "تحصيل ميداني"));
        if (toCredit > 0m)
        {
            if (advancesId is null)
                return Result.Failure<decimal>(new Error("sales.mapping",
                    "حساب دفعات مقدمة العملاء غير مربوط — مش هينفع يتحفظ رصيد دائن"));
            journalLines.Add(new JournalLineRequest(advancesId.Value, 0m, toCredit, null, "دفعة مقدمة من عميل"));
        }

        var posted = await _posting.PostAsync(new PostJournalRequest(date, journalLines, "system",
            $"توريد تحصيل ميداني {date:dd/MM/yyyy}", "FieldCollectionDeposit"), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<decimal>(posted.Error);
        }

        foreach (var collection in collections)
        {
            collection.Status = "deposited";
            collection.CashBoxId = cashBoxId;
            collection.DepositedAt = _clock.UtcNow;
            collection.JournalEntryId = posted.Value.Id;
        }

        var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == cashBoxId, cancellationToken);
        if (box is not null) box.Balance = RoundingPolicy.Money(box.Balance + total);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("sales.field.deposit", nameof(FieldCollection), repId.ToString(),
            newValueJson: $"date={date:yyyy-MM-dd};total={total};count={collections.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(total);
    }

    /// <summary>مطابقة آخر اليوم: قبض المندوب، اللي ورّده، والفرق اللي في عهدته.</summary>
    public async Task<FieldDayReconciliation?> FieldDayReconciliationAsync(int repId, DateOnly date,
        CancellationToken cancellationToken = default)
    {
        var rep = await _db.SalesRepresentatives.AsNoTracking().FirstOrDefaultAsync(r => r.Id == repId,
            cancellationToken);
        if (rep is null) return null;

        var rows = await FieldCollectionsAsync(repId, date, cancellationToken);
        var collected = RoundingPolicy.Money(rows.Sum(r => r.Amount));
        var deposited = RoundingPolicy.Money(rows.Where(r => r.Status == "deposited").Sum(r => r.Amount));

        return new FieldDayReconciliation(repId, rep.Name, date, collected, deposited,
            RoundingPolicy.Money(collected - deposited), rows);
    }

    /// <summary>وصل قبض صغير للتحصيل الميداني.</summary>
    public async Task<(string CompanyName, string ReceiptNumber, string RepName, string CustomerName, DateOnly Date,
        decimal Amount, string Method, string? Reference)?> FieldReceiptDataAsync(int collectionId,
        CancellationToken cancellationToken = default)
    {
        var row = await (
            from collection in _db.FieldCollections.AsNoTracking()
            join rep in _db.SalesRepresentatives on collection.SalesRepId equals rep.Id
            join customer in _db.Customers on collection.CustomerId equals customer.Id
            where collection.Id == collectionId
            select new { collection, rep.Name, CustomerName = customer.Name }).FirstOrDefaultAsync(cancellationToken);

        if (row is null) return null;

        var companyName = await _settings.GetAsync(SettingKeys.CompanyName, cancellationToken) ?? "علام تكستايل";
        return (companyName, row.collection.ReceiptNumber, row.Name, row.CustomerName, row.collection.CollectionDate,
            row.collection.Amount, row.collection.Method, row.collection.Reference);
    }
}

/// <summary>بيانات عرض السعر الإنجليزي: أسماء الأصناف بالإنجليزي لو متسجلة.</summary>
public sealed record QuoteEnData(string QuoteNumber, DateOnly QuoteDate, DateOnly? ValidUntil, string CustomerName,
    string? CustomerPhone, decimal Subtotal, decimal DiscountAmount, decimal VatAmount, decimal Total,
    string? Terms, IReadOnlyList<(int LineNo, string Description, decimal Qty, decimal UnitPrice, decimal Discount,
        decimal Net, decimal Vat, decimal Total)> Lines);

public sealed partial class SalesService
{
    /// <summary>
    /// بيانات عرض السعر للطباعة الإنجليزية (بند ١٣٤): اسم الصنف الإنجليزي لو موجود،
    /// وإلا الاسم العربي، والترتيب LTR في القالب.
    /// </summary>
    public async Task<QuoteEnData?> QuoteEnDataAsync(int quoteId, CancellationToken cancellationToken = default)
    {
        var quote = await _db.Quotes.AsNoTracking()
            .FirstOrDefaultAsync(q => q.Id == quoteId && !q.IsDeleted, cancellationToken);
        if (quote is null) return null;

        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == quote.CustomerId, cancellationToken);

        var lines = await _db.QuoteLines.AsNoTracking().Where(l => l.QuoteId == quoteId)
            .OrderBy(l => l.LineNo).ToListAsync(cancellationToken);

        var itemIds = lines.Where(l => l.ItemId != null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Name, i.NameEn })
            .ToDictionaryAsync(i => i.Id, i => i, cancellationToken);

        var rows = lines.Select(l =>
        {
            var english = l.ItemId is int id && items.TryGetValue(id, out var item)
                ? (string.IsNullOrWhiteSpace(item.NameEn) ? item.Name : item.NameEn!)
                : l.Description ?? "Item";
            return (l.LineNo, english, l.Qty, l.UnitPrice, l.Discount, l.Net, l.Vat, l.Total);
        }).ToList();

        return new QuoteEnData(quote.QuoteNumber, quote.QuoteDate, quote.ValidUntil, customer?.Name ?? "—",
            customer?.Phone, quote.Subtotal, quote.DiscountAmount, quote.VatAmount, quote.Total,
            customer?.PaymentTermsText, rows);
    }
}
