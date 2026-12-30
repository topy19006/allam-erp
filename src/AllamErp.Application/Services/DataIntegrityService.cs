using System.Globalization;
using System.Diagnostics;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>مشكلة في سلامة البيانات. FixKey فاضي معناها إن الإصلاح محتاج تدخل يدوي.</summary>
public sealed record IntegrityIssue(string Code, string Severity, string Title, string Detail, string? Reference,
    string? FixKey = null)
{
    public bool HasFix => !string.IsNullOrWhiteSpace(FixKey);
}

/// <summary>معاينة إصلاح قبل التنفيذ (بند ٥٤): بنقول هنغيّر إيه بالظبط قبل أي كتابة.</summary>
public sealed record FixPreview(string FixKey, string Title, int Affected, IReadOnlyList<string> Lines);

/// <summary>
/// فحص سلامة البيانات: قيود غير متوازنة، أرصدة سالبة، مستندات بأرقام مكررة أو مخالفة للترقيم،
/// وفواتير إجماليها مش مطابق لبنودها — قبل ما المشكلة تكبر.
/// بنود ٥٢ و٥٣ و٥٤: كل فحص بيتسجل بنتيجته، والفحوصات زادت، وكل مشكلة ليها إصلاح مقترح.
/// </summary>
public sealed partial class DataIntegrityService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly IAuditWriter _audit;

    public DataIntegrityService(IAppDbContext db, IClock clock, IAuditWriter audit)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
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
                $"مدين {(entry.Debit).ToString("N2", CultureInfo.InvariantCulture)} مقابل دائن {(entry.Credit).ToString("N2", CultureInfo.InvariantCulture)}", entry.EntryNumber));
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
                $"{row.Name} في {row.NameAr}: {(row.Qty).ToString("N3", CultureInfo.InvariantCulture)}", row.Sku));
        }

        // ٤) خزائن سالبة
        var negativeBoxes = await _db.CashBoxes.AsNoTracking().Where(b => b.Balance < 0)
            .Take(50).Select(b => new { b.Code, b.Name, b.Balance }).ToListAsync(cancellationToken);
        foreach (var box in negativeBoxes)
        {
            issues.Add(new IntegrityIssue("cash.negative", "danger", "رصيد خزينة سالب",
                $"{box.Name}: {(box.Balance).ToString("N2", CultureInfo.InvariantCulture)}", box.Code));
        }

        // ٥) فواتير الإجمالي فيها مش مطابق
        var badInvoices = await _db.Invoices.AsNoTracking()
            .Where(i => i.Total != i.Subtotal + i.AdditionAmount + i.VatAmount)
            .Take(50).Select(i => new { i.InvoiceNumber, i.Total, i.Subtotal, i.AdditionAmount, i.VatAmount })
            .ToListAsync(cancellationToken);
        foreach (var invoice in badInvoices)
        {
            issues.Add(new IntegrityIssue("invoice.total", "warn", "إجمالي فاتورة غير مطابق",
                $"{(invoice.Total).ToString("N2", CultureInfo.InvariantCulture)} ≠ {(invoice.Subtotal + invoice.AdditionAmount + invoice.VatAmount).ToString("N2", CultureInfo.InvariantCulture)}",
                invoice.InvoiceNumber, FixKeys.InvoiceTotal));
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

        // ===== بند ٥٣: فحوصات إضافية =====

        // ١٠) فواتير مصدرة من غير قيد
        var invoicesWithoutEntry = await _db.Invoices.AsNoTracking()
            .Where(i => i.Status != "draft" && i.JournalEntryId == null)
            .Take(50).Select(i => new { i.InvoiceNumber, i.Status, i.Total }).ToListAsync(cancellationToken);
        foreach (var invoice in invoicesWithoutEntry)
        {
            issues.Add(new IntegrityIssue("invoice.noEntry", "danger", "فاتورة من غير قيد محاسبي",
                $"{(invoice.Total).ToString("N2", CultureInfo.InvariantCulture)} وحالتها {invoice.Status}", invoice.InvoiceNumber));
        }

        // ١١) حركات مخزون داخلة من غير تكلفة
        var movementsWithoutCost = await (
            from movement in _db.StockMovements.AsNoTracking()
            join item in _db.Items.AsNoTracking() on movement.ItemId equals item.Id
            where movement.MovementType == "in" && movement.UnitCost == 0 && movement.TotalCost == 0
            select new { item.Sku, movement.Qty, movement.CreatedAt })
            .Take(50).ToListAsync(cancellationToken);
        foreach (var movement in movementsWithoutCost)
        {
            issues.Add(new IntegrityIssue("stock.noCost", "warn", "حركة مخزون من غير تكلفة",
                $"كمية {(movement.Qty).ToString("N3", CultureInfo.InvariantCulture)} بتاريخ {movement.CreatedAt:dd/MM/yyyy} — متوسط التكلفة هيتأثر",
                movement.Sku));
        }

        // ١٢) دفعات مش مربوطة بفاتورة موجودة
        var orphanPayments = await _db.InvoicePayments.AsNoTracking()
            .Where(p => !_db.Invoices.IgnoreQueryFilters().Any(i => i.Id == p.InvoiceId))
            .Take(50).Select(p => new { p.Id, p.Amount, p.PaymentDate }).ToListAsync(cancellationToken);
        foreach (var payment in orphanPayments)
        {
            issues.Add(new IntegrityIssue("payment.orphan", "danger", "دفعة مش مربوطة بفاتورة",
                $"{(payment.Amount).ToString("N2", CultureInfo.InvariantCulture)} بتاريخ {payment.PaymentDate:dd/MM/yyyy}", $"#{payment.Id}"));
        }

        // ١٣) إجمالي المدفوع في الفاتورة مش مطابق لدفعاتها
        var paidMismatch = await (
            from invoice in _db.Invoices.AsNoTracking()
            let paid = invoice.Payments.Sum(p => p.Amount)
            where invoice.Payments.Any() && invoice.PaidAmount != paid
            select new { invoice.InvoiceNumber, invoice.PaidAmount, Paid = paid })
            .Take(50).ToListAsync(cancellationToken);
        foreach (var invoice in paidMismatch)
        {
            issues.Add(new IntegrityIssue("invoice.paidMismatch", "warn", "المدفوع في الفاتورة مش مطابق للدفعات",
                $"{(invoice.PaidAmount).ToString("N2", CultureInfo.InvariantCulture)} في الفاتورة مقابل {(invoice.Paid).ToString("N2", CultureInfo.InvariantCulture)} في الدفعات",
                invoice.InvoiceNumber, FixKeys.InvoicePaid));
        }

        // ١٤) مراجع يتيمة في القيود (المرجع مش موجود)
        var orphanReferences = await _db.JournalEntries.AsNoTracking()
            .Where(e => e.ReferenceType != null && e.ReferenceId != null)
            .Where(e => (e.ReferenceType == "invoice" && !_db.Invoices.IgnoreQueryFilters().Any(i => i.Id == e.ReferenceId))
                        || (e.ReferenceType == "voucher" && !_db.Vouchers.Any(v => v.Id == e.ReferenceId))
                        || (e.ReferenceType == "expense" && !_db.Expenses.IgnoreQueryFilters().Any(x => x.Id == e.ReferenceId)))
            .Take(50).Select(e => new { e.EntryNumber, e.ReferenceType, e.ReferenceId }).ToListAsync(cancellationToken);
        foreach (var entry in orphanReferences)
        {
            issues.Add(new IntegrityIssue("reference.orphan", "warn", "قيد بيرجع لمستند مش موجود",
                $"المرجع {entry.ReferenceType} #{entry.ReferenceId}", entry.EntryNumber));
        }

        // ١٥) قيود بتاريخ بره الفترات المالية المعرفة
        var outsidePeriods = await _db.JournalEntries.AsNoTracking()
            .Where(e => !_db.FiscalPeriods.Any(p => p.StartDate <= e.EntryDate && p.EndDate >= e.EntryDate))
            .Take(50).Select(e => new { e.EntryNumber, e.EntryDate }).ToListAsync(cancellationToken);
        foreach (var entry in outsidePeriods)
        {
            issues.Add(new IntegrityIssue("entry.outsidePeriod", "warn", "قيد بتاريخ بره أي فترة مالية",
                $"{entry.EntryDate:dd/MM/yyyy} — مش تابع لسنة مالية مفتوحة", entry.EntryNumber));
        }

        if (issues.Count == 0)
        {
            issues.Add(new IntegrityIssue("ok", "ok", "مفيش مشاكل",
                $"الفحص اتعمل في {_clock.Today:dd/MM/yyyy} ومفيش أي مشكلة في البيانات", null));
        }

        return issues;
    }

    /// <summary>
    /// بند ٥٢: الفحص بيتشغّل ويتسجل — عشان يبقى فيه سجل «آخر فحص امتى وطلع إيه»
    /// بدل ما يبقى فحص يدوي بس.
    /// </summary>
    public async Task<IntegrityCheckRun> RunAndRecordAsync(string triggerType,
        CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        var issues = await CheckAsync(cancellationToken);
        watch.Stop();

        var real = issues.Where(i => i.Code != "ok").ToList();
        var run = new IntegrityCheckRun
        {
            At = _clock.UtcNow,
            TriggerType = triggerType,
            Scope = "data",
            IssueCount = real.Count,
            DangerCount = real.Count(i => i.Severity == "danger"),
            WarnCount = real.Count(i => i.Severity == "warn"),
            DurationMs = (int)watch.ElapsedMilliseconds,
            Summary = real.Count == 0
                ? "مفيش مشاكل"
                : $"أخطر مشكلة: {real[0].Title} — {real[0].Detail}",
            Issues = real.Take(200).Select(i => new IntegrityCheckIssue
            {
                Code = i.Code,
                Severity = i.Severity,
                Title = i.Title,
                Detail = Cut(i.Detail),
                Reference = Cut(i.Reference),
                FixKey = i.FixKey
            }).ToList()
        };

        _db.IntegrityCheckRuns.Add(run);
        await _db.SaveChangesAsync(cancellationToken);
        return run;
    }

    public Task<IntegrityCheckRun?> LatestAsync(string? scope = null,
        CancellationToken cancellationToken = default) =>
        _db.IntegrityCheckRuns.AsNoTracking()
            .Where(r => scope == null || r.Scope == scope)
            .Include(r => r.Issues)
            .OrderByDescending(r => r.At).FirstOrDefaultAsync(cancellationToken);

    public Task<List<IntegrityCheckRun>> HistoryAsync(int take = 20, CancellationToken cancellationToken = default) =>
        _db.IntegrityCheckRuns.AsNoTracking().OrderByDescending(r => r.At).Take(take)
            .ToListAsync(cancellationToken);

    /// <summary>بند ٥٤: معاينة الإصلاح — بنقول هنعدّل كام سجل وإيه القيم الجديدة قبل أي كتابة.</summary>
    public async Task<Result<FixPreview>> PreviewFixAsync(string fixKey, CancellationToken cancellationToken = default)
    {
        switch (fixKey)
        {
            case FixKeys.InvoiceTotal:
            {
                var rows = await _db.Invoices
                    .Where(i => i.Total != i.Subtotal + i.AdditionAmount + i.VatAmount)
                    .Take(500).ToListAsync(cancellationToken);
                var lines = rows.Select(i =>
                    $"{i.InvoiceNumber}: {(i.Total).ToString("N2", CultureInfo.InvariantCulture)} ← {(i.Subtotal + i.AdditionAmount + i.VatAmount).ToString("N2", CultureInfo.InvariantCulture)}").ToList();
                return Result.Success(new FixPreview(fixKey, "تصحيح إجمالي الفواتير", rows.Count, lines));
            }
            case FixKeys.InvoicePaid:
            {
                var rows = await _db.Invoices.Include(i => i.Payments)
                    .Where(i => i.Payments.Any() && i.PaidAmount != i.Payments.Sum(p => p.Amount))
                    .Take(500).ToListAsync(cancellationToken);
                var lines = rows.Select(i =>
                    $"{i.InvoiceNumber}: مدفوع {(i.PaidAmount).ToString("N2", CultureInfo.InvariantCulture)} ← {(i.Payments.Sum(p => p.Amount)).ToString("N2", CultureInfo.InvariantCulture)}").ToList();
                return Result.Success(new FixPreview(fixKey, "تصحيح المدفوع من الدفعات", rows.Count, lines));
            }
            default:
                return Result.Failure<FixPreview>(new Error("fix.unknown", "مفيش إصلاح آمن للمشكلة دي — محتاجة تدخل يدوي"));
        }
    }

    /// <summary>بند ٥٤: تنفيذ الإصلاح بعد المعاينة، وكل إصلاح بيتسجل في السجل.</summary>
    public async Task<Result<string>> ApplyFixAsync(string fixKey, CancellationToken cancellationToken = default)
    {
        var preview = await PreviewFixAsync(fixKey, cancellationToken);
        if (preview.IsFailure) return Result.Failure<string>(preview.Error);
        if (preview.Value.Affected == 0) return Result.Success("مفيش حاجة محتاجة إصلاح");

        switch (fixKey)
        {
            case FixKeys.InvoiceTotal:
            {
                var rows = await _db.Invoices
                    .Where(i => i.Total != i.Subtotal + i.AdditionAmount + i.VatAmount)
                    .Take(500).ToListAsync(cancellationToken);
                foreach (var invoice in rows) invoice.Total = invoice.Subtotal + invoice.AdditionAmount + invoice.VatAmount;
                await _db.SaveChangesAsync(cancellationToken);
                break;
            }
            case FixKeys.InvoicePaid:
            {
                var rows = await _db.Invoices.Include(i => i.Payments)
                    .Where(i => i.Payments.Any() && i.PaidAmount != i.Payments.Sum(p => p.Amount))
                    .Take(500).ToListAsync(cancellationToken);
                foreach (var invoice in rows) invoice.PaidAmount = invoice.Payments.Sum(p => p.Amount);
                await _db.SaveChangesAsync(cancellationToken);
                break;
            }
            default:
                return Result.Failure<string>(new Error("fix.unknown", "مفيش إصلاح آمن للمشكلة دي — محتاجة تدخل يدوي"));
        }

        await _audit.WriteAsync("integrity.fix", "DataIntegrityService", fixKey,
            newValueJson: $"affected={preview.Value.Affected}", cancellationToken: cancellationToken);
        return Result.Success($"اتصلّح {preview.Value.Affected} سجل");
    }

    private static string? Cut(string? value) =>
        value is null ? null : value.Length <= 250 ? value : value[..250];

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

/// <summary>مفاتيح الإصلاحات الآمنة (بند ٥٤).</summary>
public static class FixKeys
{
    public const string InvoiceTotal = "invoice.recalc-total";
    public const string InvoicePaid = "invoice.recalc-paid";
}
