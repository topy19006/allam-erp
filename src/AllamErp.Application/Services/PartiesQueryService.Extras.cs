using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record PartyContactRow(int Id, string Name, string? Role, string? Phone, string? Email, bool IsPrimary);

public sealed record PartyDocumentRow(DateOnly Date, string Document, string Kind, decimal Amount, string Status);

public sealed record PartyFollowUpRow(int Id, DateOnly ContactDate, DateOnly? NextDate, string Channel,
    string? Result, string? Notes, string? By);

public sealed record PartyProfile(int Id, string Kind, string Code, string Name, string? Phone, string? Address,
    string? TaxNumber, decimal Balance, decimal CreditLimit, decimal CreditWarningPct, string CreditStatus,
    string Category, string CategoryLabel, string? PaymentTerms, string? DeliveryAddress, string? DeliveryContactName,
    string? DeliveryContactPhone, string? Notes, AgingBuckets Aging, DateOnly? LastContact, DateOnly? NextContact,
    IReadOnlyList<PartyContactRow> Contacts, IReadOnlyList<PartyDocumentRow> Documents,
    IReadOnlyList<PartyFollowUpRow> FollowUps, IReadOnlyList<SupplierItemRow> SuppliedItems);

public sealed record SupplierItemRow(int Id, int SupplierId, int ItemId, string ItemName, int? LeadTimeDays,
    decimal? LastPrice, string? PaymentTermsText, bool IsPreferred);

public sealed record FollowUpDueRow(string PartyType, int PartyId, string PartyName, string? Phone, DateOnly NextDate,
    int DaysLate, string? Result);

/// <summary>
/// العملاء والموردون: الملف الكامل، جهات الاتصال، حد الائتمان، سجل المتابعة، التصنيف،
/// دمج المكررين، بيانات التسليم، وبيانات توريد المورد.
/// </summary>
public sealed partial class PartiesQueryService
{
    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private IClock Clock => _clock;
    private ICurrentUser CurrentUser => _currentUser;
    private IAuditWriter Audit => _audit;

    // ===== ١: ملف الطرف الكامل =====

    public async Task<PartyProfile?> ProfileAsync(string kind, int partyId,
        CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);

        if (kind == "supplier")
        {
            var supplier = await _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == partyId,
                cancellationToken);
            if (supplier is null) return null;

            var contacts = await _db.PartyContacts.AsNoTracking()
                .Where(c => c.PartyType == "supplier" && c.PartyId == partyId)
                .OrderByDescending(c => c.IsPrimary).ThenBy(c => c.Id)
                .Select(c => new PartyContactRow(c.Id, c.Name, c.Role, c.Phone, c.Email, c.IsPrimary))
                .ToListAsync(cancellationToken);

            var bills = await _db.SupplierBills.AsNoTracking().Where(b => b.SupplierId == partyId)
                .OrderByDescending(b => b.BillDate).Take(10)
                .Select(b => new PartyDocumentRow(b.BillDate, b.BillNumber, "فاتورة مورد", b.Total, b.Status))
                .ToListAsync(cancellationToken);

            var supplierDocuments = bills;

            var followUps = await _db.PartyFollowUps.AsNoTracking()
                .Where(f => f.PartyType == "supplier" && f.PartyId == partyId)
                .OrderByDescending(f => f.ContactDate).ThenByDescending(f => f.Id).Take(50)
                .Select(f => new PartyFollowUpRow(f.Id, f.ContactDate, f.NextDate, f.Channel, f.Result, f.Notes, null))
                .ToListAsync(cancellationToken);

            var supplied = await SuppliedItemsAsync(partyId, cancellationToken);

            var supplierAging = PartyAging.Bucket(
                bills.Select(b => ((DateOnly?)(b.Date.AddDays(supplier.PaymentTermsDays)), b.Amount)), today);

            return new PartyProfile(supplier.Id, "supplier", supplier.Code, supplier.Name, supplier.Phone,
                supplier.Address, supplier.TaxRegNo, RoundingPolicy.Money(supplier.Balance), 0m, 0m, "—",
                supplier.Category ?? "supplier", "مورد", supplier.PaymentTermsText, null, null, null, supplier.Notes,
                supplierAging, followUps.FirstOrDefault()?.ContactDate, followUps.FirstOrDefault(f => f.NextDate != null)?.NextDate,
                contacts, supplierDocuments, followUps, supplied);
        }

        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == partyId && !c.IsDeleted,
            cancellationToken);
        if (customer is null) return null;

        var customerContacts = await _db.PartyContacts.AsNoTracking()
            .Where(c => c.PartyType == "customer" && c.PartyId == partyId)
            .OrderByDescending(c => c.IsPrimary).ThenBy(c => c.Id)
            .Select(c => new PartyContactRow(c.Id, c.Name, c.Role, c.Phone, c.Email, c.IsPrimary))
            .ToListAsync(cancellationToken);

        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == partyId && !i.IsDeleted)
            .OrderByDescending(i => i.InvoiceDate).Take(10)
            .Select(i => new PartyDocumentRow(i.InvoiceDate, i.InvoiceNumber, "فاتورة مبيعات", i.Total, i.Status))
            .ToListAsync(cancellationToken);

        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => j.CustomerId == partyId && !j.IsDeleted)
            .OrderByDescending(j => j.Id).Take(10)
            .Select(j => new PartyDocumentRow(j.CreatedAt == default ? today : DateOnly.FromDateTime(j.CreatedAt),
                j.JobNumber, "أمر طباعة", j.SalePricePerPiece * (j.QtyPrinted > 0 ? j.QtyPrinted : j.QtyRequired) / 1m,
                j.Status))
            .ToListAsync(cancellationToken);

        var payments = await _db.InvoicePayments.AsNoTracking()
            .Where(p => _db.Invoices.Any(i => i.Id == p.InvoiceId && i.CustomerId == partyId))
            .OrderByDescending(p => p.PaymentDate).Take(10)
            .Select(p => new PartyDocumentRow(p.PaymentDate, p.Reference ?? "تحصيل", "تحصيل", p.Amount, "posted"))
            .ToListAsync(cancellationToken);

        var customerFollowUps = await _db.PartyFollowUps.AsNoTracking()
            .Where(f => f.PartyType == "customer" && f.PartyId == partyId)
            .OrderByDescending(f => f.ContactDate).ThenByDescending(f => f.Id).Take(50)
            .Select(f => new PartyFollowUpRow(f.Id, f.ContactDate, f.NextDate, f.Channel, f.Result, f.Notes, null))
            .ToListAsync(cancellationToken);

        var documents = invoices.Concat(jobs).Concat(payments).OrderByDescending(d => d.Date).Take(20).ToList();

        var openInvoices = await _db.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == partyId && !i.IsDeleted && i.Status != InvoiceStatus.Cancelled
                        && i.Status != InvoiceStatus.Paid)
            .Select(i => new { i.InvoiceDate, i.DueDate, i.Total, i.PaidAmount })
            .ToListAsync(cancellationToken);

        var aging = PartyAging.Bucket(openInvoices.Select(i => ((DateOnly?)(i.DueDate ??
                i.InvoiceDate.AddDays(customer.PaymentTermsDays)), RoundingPolicy.Money(i.Total - i.PaidAmount))),
            today);

        var creditStatus = "—";
        if (customer.CreditLimit > 0m)
        {
            var used = customer.Balance;
            if (used > customer.CreditLimit) creditStatus = "تعدّى الحد";
            else if (used >= customer.CreditLimit * customer.CreditWarningPct / 100m) creditStatus = "قرب الحد";
            else creditStatus = "داخل الحد";
        }

        return new PartyProfile(customer.Id, "customer", customer.Code, customer.Name, customer.Phone,
            customer.Address, customer.TaxRegNo, RoundingPolicy.Money(customer.Balance),
            RoundingPolicy.Money(customer.CreditLimit), customer.CreditWarningPct, creditStatus,
            customer.Category, SalesService.CategoryLabel(customer.Category), customer.PaymentTermsText,
            customer.DeliveryAddress, customer.DeliveryContactName, customer.DeliveryContactPhone, customer.Notes,
            aging, customerFollowUps.FirstOrDefault()?.ContactDate,
            customerFollowUps.FirstOrDefault(f => f.NextDate != null)?.NextDate, customerContacts, documents,
            customerFollowUps, Array.Empty<SupplierItemRow>());
    }

    // ===== ٢: جهات اتصال متعددة =====

    public async Task<Result<PartyContact>> SaveContactAsync(string kind, int partyId, int? contactId, string name,
        string? role, string? phone, string? email, bool isPrimary,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure<PartyContact>(new Error("party.contactName", "اسم جهة الاتصال مطلوب"));

        PartyContact contact;
        if (contactId is int id)
        {
            var existing = await _db.PartyContacts.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
            if (existing is null)
                return Result.Failure<PartyContact>(new Error("party.contact", "جهة الاتصال غير موجودة"));
            contact = existing;
        }
        else
        {
            contact = new PartyContact { PartyType = kind == "supplier" ? "supplier" : "customer", PartyId = partyId };
            _db.PartyContacts.Add(contact);
        }

        contact.Name = name.Trim();
        contact.Role = role;
        contact.Phone = phone;
        contact.Email = email;
        contact.IsPrimary = isPrimary;

        if (isPrimary)
        {
            var others = await _db.PartyContacts
                .Where(c => c.PartyType == contact.PartyType && c.PartyId == partyId && c.Id != contact.Id)
                .ToListAsync(cancellationToken);
            foreach (var other in others) other.IsPrimary = false;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await Audit.WriteAsync("party.contact.save", nameof(PartyContact), contact.Id.ToString(),
            newValueJson: $"name={contact.Name};primary={isPrimary}", cancellationToken: cancellationToken);

        return Result.Success(contact);
    }

    public async Task<Result> DeleteContactAsync(int contactId, CancellationToken cancellationToken = default)
    {
        var contact = await _db.PartyContacts.FirstOrDefaultAsync(c => c.Id == contactId, cancellationToken);
        if (contact is null) return Result.Failure(new Error("party.contact", "جهة الاتصال غير موجودة"));

        _db.PartyContacts.Remove(contact);
        await _db.SaveChangesAsync(cancellationToken);
        await Audit.WriteAsync("party.contact.delete", nameof(PartyContact), contactId.ToString(),
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    // ===== ٣ و ٥ و ٨: حد الائتمان، التصنيف، بيانات التسليم، وشروط الدفع =====

    public async Task<Result<Customer>> SaveCustomerSettingsAsync(int customerId, string category, decimal creditLimit,
        decimal creditWarningPct, string? paymentTerms, string? deliveryAddress, string? deliveryContactName,
        string? deliveryContactPhone, string? notes, CancellationToken cancellationToken = default)
    {
        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted,
            cancellationToken);
        if (customer is null) return Result.Failure<Customer>(new Error("party.customer", "العميل غير موجود"));

        if (creditLimit < 0m || creditWarningPct < 0m || creditWarningPct > 100m)
            return Result.Failure<Customer>(new Error("party.credit", "حد الائتمان ونسبة التنبيه قيم غير صحيحة"));

        customer.Category = string.IsNullOrWhiteSpace(category) ? "factory" : category;
        customer.CreditLimit = RoundingPolicy.Money(creditLimit);
        customer.CreditWarningPct = creditWarningPct;
        customer.PaymentTermsText = paymentTerms;
        customer.DeliveryAddress = deliveryAddress;
        customer.DeliveryContactName = deliveryContactName;
        customer.DeliveryContactPhone = deliveryContactPhone;
        customer.Notes = notes;

        await _db.SaveChangesAsync(cancellationToken);
        await Audit.WriteAsync("party.customer.settings", nameof(Customer), customerId.ToString(),
            newValueJson: $"category={customer.Category};limit={customer.CreditLimit};warn={creditWarningPct}",
            cancellationToken: cancellationToken);

        return Result.Success(customer);
    }

    /// <summary>حالة حد الائتمان لعميل: داخل الحد / قرب الحد / تعدّى الحد، بالمبلغ المتبقي.</summary>
    public async Task<(string Status, decimal Limit, decimal Used, decimal Available, bool NeedsApproval)>
        CreditStatusAsync(int customerId, CancellationToken cancellationToken = default)
    {
        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId,
            cancellationToken);
        if (customer is null) return ("—", 0m, 0m, 0m, false);

        if (customer.CreditLimit <= 0m) return ("مفتوح", 0m, customer.Balance, 0m, false);

        var available = RoundingPolicy.Money(customer.CreditLimit - customer.Balance);
        if (customer.Balance > customer.CreditLimit) return ("تعدّى الحد", customer.CreditLimit, customer.Balance, available, true);
        if (customer.Balance >= customer.CreditLimit * customer.CreditWarningPct / 100m)
            return ("قرب الحد", customer.CreditLimit, customer.Balance, available, false);

        return ("داخل الحد", customer.CreditLimit, customer.Balance, available, false);
    }

    // ===== ٤: سجل المتابعة =====

    public async Task<Result<PartyFollowUp>> AddFollowUpAsync(string kind, int partyId, DateOnly contactDate,
        DateOnly? nextDate, string channel, string? result, string? notes,
        CancellationToken cancellationToken = default)
    {
        var followUp = new PartyFollowUp
        {
            PartyType = kind == "supplier" ? "supplier" : "customer",
            PartyId = partyId,
            ContactDate = contactDate,
            NextDate = nextDate,
            Channel = string.IsNullOrWhiteSpace(channel) ? "call" : channel,
            Result = result,
            Notes = notes,
            CreatedAt = Clock.UtcNow,
            CreatedByUserId = CurrentUser.UserId
        };

        _db.PartyFollowUps.Add(followUp);
        await _db.SaveChangesAsync(cancellationToken);
        await Audit.WriteAsync("party.followup", nameof(PartyFollowUp), followUp.Id.ToString(),
            newValueJson: $"next={nextDate:yyyy-MM-dd};channel={followUp.Channel}", cancellationToken: cancellationToken);

        return Result.Success(followUp);
    }

    /// <summary>متابعات مستحقة أو قريبة (قبل الميعاد أو متأخرة) — بتظهر في شاشة العملاء.</summary>
    public async Task<IReadOnlyList<FollowUpDueRow>> DueFollowUpsAsync(DateOnly asOf, int daysAhead = 7,
        CancellationToken cancellationToken = default)
    {
        var limit = asOf.AddDays(daysAhead);
        var rows = await _db.PartyFollowUps.AsNoTracking()
            .Where(f => f.NextDate != null && f.NextDate <= limit)
            .OrderBy(f => f.NextDate)
            .ToListAsync(cancellationToken);

        // آخر متابعة لكل طرف بس (الأحدث)
        var latest = rows
            .GroupBy(r => new { r.PartyType, r.PartyId })
            .Select(g => g.OrderByDescending(x => x.ContactDate).ThenByDescending(x => x.Id).First())
            .ToList();

        var customerIds = latest.Where(r => r.PartyType == "customer").Select(r => r.PartyId).Distinct().ToList();
        var supplierIds = latest.Where(r => r.PartyType == "supplier").Select(r => r.PartyId).Distinct().ToList();

        var customers = await _db.Customers.Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name, c.Phone }).ToDictionaryAsync(c => c.Id, c => c, cancellationToken);
        var suppliers = await _db.Suppliers.Where(s => supplierIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Name, s.Phone }).ToDictionaryAsync(s => s.Id, s => s, cancellationToken);

        var result = new List<FollowUpDueRow>();
        foreach (var row in latest)
        {
            var isCustomer = row.PartyType == "customer";
            var name = isCustomer
                ? customers.TryGetValue(row.PartyId, out var c) ? c.Name : "—"
                : suppliers.TryGetValue(row.PartyId, out var s) ? s.Name : "—";
            var phone = isCustomer
                ? customers.TryGetValue(row.PartyId, out var c2) ? c2.Phone : null
                : suppliers.TryGetValue(row.PartyId, out var s2) ? s2.Phone : null;

            result.Add(new FollowUpDueRow(row.PartyType, row.PartyId, name, phone, row.NextDate!.Value,
                row.NextDate.Value.DayNumber - asOf.DayNumber, row.Result));
        }

        return result.OrderBy(r => r.NextDate).ToList();
    }

    // ===== ٦: دمج المكررين =====

    /// <summary>
    /// دمج طرف مكرر في الأصل: كل الحركات والأرصدة بتتنقل للأصل، والمكرر بيتقفل بسجل.
    /// </summary>
    public async Task<Result> MergePartiesAsync(string kind, int primaryId, int duplicateId, string reason,
        CancellationToken cancellationToken = default)
    {
        if (primaryId == duplicateId)
            return Result.Failure(new Error("party.merge.same", "اختار طرفين مختلفين"));
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure(new Error("party.merge.reason", "سبب الدمج مطلوب"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var duplicateLabel = $"duplicate={duplicateId}";

        if (kind == "supplier")
        {
            var primary = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == primaryId && !s.IsDeleted,
                cancellationToken);
            var duplicate = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == duplicateId && !s.IsDeleted,
                cancellationToken);
            if (primary is null || duplicate is null)
                return Result.Failure(new Error("party.merge.missing", "طرف من الطرفين غير موجود"));

            foreach (var bill in await _db.SupplierBills.Where(b => b.SupplierId == duplicateId).ToListAsync(cancellationToken))
                bill.SupplierId = primaryId;
            foreach (var ret in await _db.SupplierReturns.Where(r => r.SupplierId == duplicateId).ToListAsync(cancellationToken))
                ret.SupplierId = primaryId;
            foreach (var order in await _db.PurchaseOrders.Where(p => p.SupplierId == duplicateId).ToListAsync(cancellationToken))
                order.SupplierId = primaryId;
            foreach (var receipt in await _db.GoodsReceipts.Where(r => r.SupplierId == duplicateId).ToListAsync(cancellationToken))
                receipt.SupplierId = primaryId;
            foreach (var voucher in await _db.Vouchers
                         .Where(v => v.PartyType == "supplier" && v.PartyId == duplicateId).ToListAsync(cancellationToken))
                voucher.PartyId = primaryId;
            foreach (var item in await _db.SupplierItems.Where(i => i.SupplierId == duplicateId).ToListAsync(cancellationToken))
            {
                var exists = await _db.SupplierItems.AnyAsync(
                    i => i.SupplierId == primaryId && i.ItemId == item.ItemId, cancellationToken);
                if (exists) _db.SupplierItems.Remove(item);
                else item.SupplierId = primaryId;
            }

            primary.Balance = RoundingPolicy.Money(primary.Balance + duplicate.Balance);
            duplicate.Balance = 0m;
            duplicate.IsDeleted = true;
            duplicate.DeletedAt = Clock.UtcNow;
            duplicateLabel = $"duplicate={duplicateId};name={duplicate.Name};code={duplicate.Code}";
        }
        else
        {
            var primary = await _db.Customers.FirstOrDefaultAsync(c => c.Id == primaryId && !c.IsDeleted,
                cancellationToken);
            var duplicate = await _db.Customers.FirstOrDefaultAsync(c => c.Id == duplicateId && !c.IsDeleted,
                cancellationToken);
            if (primary is null || duplicate is null)
                return Result.Failure(new Error("party.merge.missing", "طرف من الطرفين غير موجود"));

            foreach (var invoice in await _db.Invoices.Where(i => i.CustomerId == duplicateId).ToListAsync(cancellationToken))
                invoice.CustomerId = primaryId;
            foreach (var quote in await _db.Quotes.Where(q => q.CustomerId == duplicateId).ToListAsync(cancellationToken))
                quote.CustomerId = primaryId;
            foreach (var note in await _db.CreditNotes.Where(c => c.CustomerId == duplicateId).ToListAsync(cancellationToken))
                note.CustomerId = primaryId;
            foreach (var job in await _db.PrintingJobs.Where(j => j.CustomerId == duplicateId).ToListAsync(cancellationToken))
                job.CustomerId = primaryId;
            foreach (var order in await _db.ProductionOrders.Where(o => o.CustomerId == duplicateId).ToListAsync(cancellationToken))
                order.CustomerId = primaryId;
            foreach (var voucher in await _db.Vouchers
                         .Where(v => v.PartyType == "customer" && v.PartyId == duplicateId).ToListAsync(cancellationToken))
                voucher.PartyId = primaryId;

            primary.Balance = RoundingPolicy.Money(primary.Balance + duplicate.Balance);
            duplicate.Balance = 0m;
            duplicate.IsDeleted = true;
            duplicate.DeletedAt = Clock.UtcNow;
            duplicateLabel = $"duplicate={duplicateId};name={duplicate.Name};code={duplicate.Code}";
        }

        foreach (var contact in await _db.PartyContacts
                     .Where(c => c.PartyType == (kind == "supplier" ? "supplier" : "customer") && c.PartyId == duplicateId)
                     .ToListAsync(cancellationToken))
            contact.PartyId = primaryId;

        foreach (var followUp in await _db.PartyFollowUps
                     .Where(f => f.PartyType == (kind == "supplier" ? "supplier" : "customer") && f.PartyId == duplicateId)
                     .ToListAsync(cancellationToken))
            followUp.PartyId = primaryId;

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // السجل بيحمل اسم وكود الطرف المكرر، مش المعرّف بس: بعد الحذف الناعم محدش يقدر يترجم الرقم.
        await Audit.WriteAsync("party.merge", kind == "supplier" ? nameof(Supplier) : nameof(Customer),
            primaryId.ToString(), oldValueJson: duplicateLabel, newValueJson: $"merged_into={primaryId}",
            reason: reason, cancellationToken: cancellationToken);

        return Result.Success();
    }

    // ===== ٩: بيانات توريد المورد =====

    public async Task<IReadOnlyList<SupplierItemRow>> SuppliedItemsAsync(int supplierId,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.SupplierItems.AsNoTracking().Where(i => i.SupplierId == supplierId).ToListAsync(cancellationToken);
        var itemIds = rows.Select(r => r.ItemId).Distinct().ToList();
        var items = await _db.Items.Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Name }).ToDictionaryAsync(i => i.Id, i => i.Name, cancellationToken);

        return rows.Select(r => new SupplierItemRow(r.Id, r.SupplierId, r.ItemId,
            items.TryGetValue(r.ItemId, out var name) ? name : "—", r.LeadTimeDays, r.LastPrice,
            r.PaymentTermsText, r.IsPreferred)).ToList();
    }

    public async Task<Result<SupplierItem>> SaveSupplierItemAsync(int supplierId, int itemId, int? leadTimeDays,
        decimal? lastPrice, string? paymentTerms, bool isPreferred,
        CancellationToken cancellationToken = default)
    {
        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId && !s.IsDeleted,
            cancellationToken);
        if (supplier is null) return Result.Failure<SupplierItem>(new Error("party.supplier", "المورد غير موجود"));

        var item = await _db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, cancellationToken);
        if (item is null) return Result.Failure<SupplierItem>(new Error("party.item", "الصنف غير موجود"));

        var row = await _db.SupplierItems
            .FirstOrDefaultAsync(i => i.SupplierId == supplierId && i.ItemId == itemId, cancellationToken);
        if (row is null)
        {
            row = new SupplierItem { SupplierId = supplierId, ItemId = itemId };
            _db.SupplierItems.Add(row);
        }

        row.LeadTimeDays = leadTimeDays;
        row.LastPrice = lastPrice;
        row.PaymentTermsText = paymentTerms;
        row.IsPreferred = isPreferred;

        await _db.SaveChangesAsync(cancellationToken);
        await Audit.WriteAsync("party.supplierItem", nameof(SupplierItem), row.Id.ToString(),
            newValueJson: $"supplier={supplierId};item={itemId};lead={leadTimeDays};price={lastPrice}",
            cancellationToken: cancellationToken);

        return Result.Success(row);
    }
}
