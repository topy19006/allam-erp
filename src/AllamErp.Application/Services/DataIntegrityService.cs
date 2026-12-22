using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record IntegrityIssue(string Code, string Severity, string Title, string Detail, string? Reference);

/// <summary>
/// فحص سلامة البيانات (١٣.١): قيود غير متوازنة، أرصدة سالبة، مستندات بأرقام مكررة أو مخالفة للترقيم،
/// وفواتير إجماليها مش مطابق لبنودها — قبل ما المشكلة تكبر.
/// </summary>
public sealed class DataIntegrityService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public DataIntegrityService(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<List<IntegrityIssue>> CheckAsync(CancellationToken cancellationToken = default)
    {
        var issues = new List<IntegrityIssue>();

        // ١) قيود غير متوازنة
        var unbalanced = await (
            from entry in _db.JournalEntries.AsNoTracking()
            where entry.IsPosted
            let debit = entry.Lines.Sum(l => l.Debit)
            let credit = entry.Lines.Sum(l => l.Credit)
            where debit != credit
            select new { entry.Id, entry.EntryNumber, Debit = debit, Credit = credit })
            .Take(50).ToListAsync(cancellationToken);

        foreach (var entry in unbalanced)
        {
            issues.Add(new IntegrityIssue("journal.unbalanced", "danger", "قيد غير متوازن",
                $"مدين {entry.Debit:N2} مقابل دائن {entry.Credit:N2}", entry.EntryNumber));
        }

        // ٢) قيود بدون سطور
        var emptyEntries = await _db.JournalEntries.AsNoTracking()
            .Where(e => !e.Lines.Any()).Take(50).Select(e => e.EntryNumber).ToListAsync(cancellationToken);
        foreach (var number in emptyEntries)
        {
            issues.Add(new IntegrityIssue("journal.empty", "danger", "قيد بدون سطور", "القيد ملوش أي طرف", number));
        }

        // ٣) أرصدة مخزون سالبة
        var negativeStock = await (
            from balance in _db.StockBalances.AsNoTracking()
            join item in _db.Items.AsNoTracking() on balance.ItemId equals item.Id
            join warehouse in _db.Warehouses.AsNoTracking() on balance.WarehouseId equals warehouse.Id
            where balance.Qty < 0
            select new { item.Sku, item.Name, warehouse.NameAr, balance.Qty })
            .Take(50).ToListAsync(cancellationToken);

        foreach (var row in negativeStock)
        {
            issues.Add(new IntegrityIssue("stock.negative", "danger", "رصيد مخزون سالب",
                $"{row.Name} في {row.NameAr}: {row.Qty:N3}", row.Sku));
        }

        // ٤) خزائن سالبة
        var negativeBoxes = await _db.CashBoxes.AsNoTracking().Where(b => b.Balance < 0)
            .Take(50).Select(b => new { b.Code, b.Name, b.Balance }).ToListAsync(cancellationToken);
        foreach (var box in negativeBoxes)
        {
            issues.Add(new IntegrityIssue("cash.negative", "danger", "رصيد خزينة سالب",
                $"{box.Name}: {box.Balance:N2}", box.Code));
        }

        // ٥) فواتير الإجمالي فيها مش مطابق
        var badInvoices = await _db.Invoices.AsNoTracking()
            .Where(i => i.Total != i.Subtotal + i.AdditionAmount + i.VatAmount)
            .Take(50).Select(i => new { i.InvoiceNumber, i.Total, i.Subtotal, i.AdditionAmount, i.VatAmount })
            .ToListAsync(cancellationToken);
        foreach (var invoice in badInvoices)
        {
            issues.Add(new IntegrityIssue("invoice.total", "warn", "إجمالي فاتورة غير مطابق",
                $"{invoice.Total:N2} ≠ {invoice.Subtotal + invoice.AdditionAmount + invoice.VatAmount:N2}",
                invoice.InvoiceNumber));
        }

        // ٦) مستندات بأرقام مكررة
        issues.AddRange(await DuplicatesAsync(_db.Invoices.AsNoTracking().Select(i => i.InvoiceNumber), "فاتورة",
            "invoice.duplicate", cancellationToken));
        issues.AddRange(await DuplicatesAsync(_db.Vouchers.AsNoTracking().Select(v => v.VoucherNumber), "سند",
            "voucher.duplicate", cancellationToken));
        issues.AddRange(await DuplicatesAsync(_db.ProductionOrders.AsNoTracking().Select(p => p.OrderNumber), "أمر تشغيل",
            "order.duplicate", cancellationToken));

        // ٧) أرقام لا تتبع قاعدة الترقيم
        var rules = await _db.DocumentNumberRules.AsNoTracking().Where(r => r.IsActive).ToListAsync(cancellationToken);
        var rule = rules.FirstOrDefault(r => r.DocType == DocumentNumber.Invoice);
        if (rule is not null && !string.IsNullOrWhiteSpace(rule.Prefix))
        {
            var wrong = await _db.Invoices.AsNoTracking()
                .Where(i => !i.InvoiceNumber.StartsWith(rule.Prefix))
                .Take(20).Select(i => i.InvoiceNumber).ToListAsync(cancellationToken);
            foreach (var number in wrong)
            {
                issues.Add(new IntegrityIssue("number.prefix", "warn", "رقم مستند لا يتبع قاعدة الترقيم",
                    $"البادئة المطلوبة {rule.Prefix}", number));
            }
        }

        // ٨) بنود قيود على حسابات غير موجودة
        var orphanLines = await _db.JournalLines.AsNoTracking()
            .Where(l => !_db.Accounts.Any(a => a.Id == l.AccountId)).CountAsync(cancellationToken);
        if (orphanLines > 0)
        {
            issues.Add(new IntegrityIssue("journal.orphan", "danger", "بنود قيود على حسابات غير موجودة",
                $"{orphanLines} بند", null));
        }

        // ٩) مستخدمين غير نشطين بصلاحيات مدير
        var inactiveAdmins = await (
            from user in _db.Users.AsNoTracking()
            join role in _db.Roles.AsNoTracking() on user.RoleId equals role.Id
            where !user.IsActive && role.Name == "Admin"
            select user.UserName).Take(20).ToListAsync(cancellationToken);
        foreach (var name in inactiveAdmins)
        {
            issues.Add(new IntegrityIssue("user.inactiveAdmin", "warn", "حساب مدير معطّل",
                "راجع لو محتاج ترجعه أو تغيّر دوره", name));
        }

        if (issues.Count == 0)
        {
            issues.Add(new IntegrityIssue("ok", "ok", "مفيش مشاكل",
                $"الفحص اتعمل في {_clock.Today:yyyy-MM-dd} ومفيش أي مشكلة في البيانات", null));
        }

        return issues;
    }

    private static async Task<List<IntegrityIssue>> DuplicatesAsync(IQueryable<string> numbers, string label,
        string code, CancellationToken cancellationToken)
    {
        var duplicates = await numbers.GroupBy(n => n).Where(g => g.Count() > 1)
            .Select(g => g.Key).Take(20).ToListAsync(cancellationToken);
        return duplicates
            .Select(number => new IntegrityIssue(code, "danger", $"{label} برقم مكرر", "الرقم مستخدم أكتر من مرة", number))
            .ToList();
    }
}
