using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>طرف داخل مجموعة مكررة.</summary>
public sealed record DuplicatePartyRow(int Id, string Code, string Name, string? Phone, decimal Balance,
    int Documents, DateOnly? LastActivity);

/// <summary>مجموعة مكررة: نوع التطابق (رقم/اسم) والطرفين أو أكتر.</summary>
public sealed record DuplicateGroup(string Kind, string MatchOn, string Key, IReadOnlyList<DuplicatePartyRow> Parties);

/// <summary>معاينة دمج: إيه اللي هينتقل من المكرر للأصل قبل التنفيذ.</summary>
public sealed record MergePreview(string Kind, int PrimaryId, string PrimaryName, int DuplicateId,
    string DuplicateName, decimal DuplicateBalance, int Invoices, int Quotes, int CreditNotes, int Jobs,
    int Orders, int Vouchers, string Summary);

/// <summary>
/// القسم ٧ — بند ١٣٧: كشف تلقائي للعملاء المكررين (نفس الرقم أو نفس الاسم) بمعاينة قبل الدمج.
/// </summary>
public sealed partial class PartiesQueryService
{
    private static string NormalizePhone(string? phone) =>
        new string((phone ?? string.Empty).Where(char.IsDigit).ToArray());

    private static string NormalizeName(string? name) =>
        new string((name ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '.').ToArray())
            .ToLowerInvariant();

    /// <summary>مجموعات العملاء المكررين: نفس رقم التليفون، أو نفس الاسم بعد التطبيع.</summary>
    public async Task<IReadOnlyList<DuplicateGroup>> FindDuplicateCustomersAsync(
        CancellationToken cancellationToken = default)
    {
        var customers = await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted)
            .Select(c => new { c.Id, c.Code, c.Name, c.Phone, c.Balance }).ToListAsync(cancellationToken);
        if (customers.Count < 2) return Array.Empty<DuplicateGroup>();

        var ids = customers.Select(c => c.Id).ToList();
        var invoiceCounts = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && ids.Contains(i.CustomerId))
            .GroupBy(i => i.CustomerId).Select(g => new { CustomerId = g.Key, Count = g.Count(), Last = g.Max(i => i.InvoiceDate) })
            .ToListAsync(cancellationToken);

        DuplicatePartyRow ToRow(int id)
        {
            var customer = customers.First(c => c.Id == id);
            var stats = invoiceCounts.FirstOrDefault(s => s.CustomerId == id);
            return new DuplicatePartyRow(customer.Id, customer.Code, customer.Name, customer.Phone, customer.Balance,
                stats?.Count ?? 0, stats?.Last);
        }

        var groups = new List<DuplicateGroup>();

        foreach (var byPhone in customers
                     .Where(c => NormalizePhone(c.Phone).Length >= 7)
                     .GroupBy(c => NormalizePhone(c.Phone))
                     .Where(g => g.Count() > 1))
        {
            groups.Add(new DuplicateGroup("customer", "رقم التليفون", byPhone.Key,
                byPhone.Select(c => ToRow(c.Id)).OrderByDescending(r => r.Balance).ToList()));
        }

        foreach (var byName in customers
                     .Where(c => NormalizeName(c.Name).Length >= 3)
                     .GroupBy(c => NormalizeName(c.Name))
                     .Where(g => g.Count() > 1))
        {
            var key = byName.First().Name;
            groups.Add(new DuplicateGroup("customer", "الاسم", key,
                byName.Select(c => ToRow(c.Id)).OrderByDescending(r => r.Balance).ToList()));
        }

        // مجموعات متطابقة في الرقم والاسم بنفس الوقت بنعرضها مرة واحدة
        var seen = new HashSet<string>();
        return groups
            .Where(g =>
            {
                var signature = string.Join(",", g.Parties.Select(p => p.Id).OrderBy(id => id));
                return seen.Add(signature);
            })
            .ToList();
    }

    /// <summary>معاينة الدمج: كل حركة المكرر وأرصدته قبل ما تتنقل للأصل.</summary>
    public async Task<MergePreview?> MergePreviewAsync(string kind, int primaryId, int duplicateId,
        CancellationToken cancellationToken = default)
    {
        if (primaryId == duplicateId) return null;

        if (kind == "supplier")
        {
            var primary = await _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == primaryId,
                cancellationToken);
            var duplicate = await _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == duplicateId,
                cancellationToken);
            if (primary is null || duplicate is null) return null;

            var bills = await _db.SupplierBills.CountAsync(b => b.SupplierId == duplicateId, cancellationToken);
            var returns = await _db.SupplierReturns.CountAsync(r => r.SupplierId == duplicateId, cancellationToken);
            var orders = await _db.PurchaseOrders.CountAsync(p => p.SupplierId == duplicateId, cancellationToken);
            var vouchers = await _db.Vouchers.CountAsync(
                v => v.PartyType == "supplier" && v.PartyId == duplicateId, cancellationToken);

            return new MergePreview(kind, primary.Id, primary.Name, duplicate.Id, duplicate.Name, duplicate.Balance,
                bills, returns, 0, 0, orders, vouchers,
                $"هتنتقل {bills} فاتورة مورد و{returns} مرتجع و{orders} أمر شراء و{vouchers} سند، " +
                $"ورصيد {(duplicate.Balance).ToString("N2", CultureInfo.InvariantCulture)} — والمكرر «{duplicate.Name}» بيتقفل.");
        }

        var primaryCustomer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == primaryId,
            cancellationToken);
        var duplicateCustomer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == duplicateId,
            cancellationToken);
        if (primaryCustomer is null || duplicateCustomer is null) return null;

        var invoiceCount = await _db.Invoices.CountAsync(i => i.CustomerId == duplicateId, cancellationToken);
        var quoteCount = await _db.Quotes.CountAsync(q => q.CustomerId == duplicateId, cancellationToken);
        var noteCount = await _db.CreditNotes.CountAsync(c => c.CustomerId == duplicateId, cancellationToken);
        var jobCount = await _db.PrintingJobs.CountAsync(j => j.CustomerId == duplicateId, cancellationToken);
        var orderCount = await _db.ProductionOrders.CountAsync(o => o.CustomerId == duplicateId, cancellationToken);
        var voucherCount = await _db.Vouchers.CountAsync(
            v => v.PartyType == "customer" && v.PartyId == duplicateId, cancellationToken);

        return new MergePreview(kind, primaryCustomer.Id, primaryCustomer.Name, duplicateCustomer.Id,
            duplicateCustomer.Name, duplicateCustomer.Balance, invoiceCount, quoteCount, noteCount, jobCount,
            orderCount, voucherCount,
            $"هتنتقل {invoiceCount} فاتورة و{quoteCount} عرض سعر و{noteCount} إشعار دائن و{jobCount} أمر طباعة " +
            $"و{orderCount} أمر إنتاج و{voucherCount} سند، ورصيد {(duplicateCustomer.Balance).ToString("N2", CultureInfo.InvariantCulture)} — " +
            $"والمكرر «{duplicateCustomer.Name}» بيتقفل.");
    }
}
