using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>حساب مختصر للاختيار في التقارير.</summary>
public sealed record AccountRef(int Id, string Code, string Name, string AccountType)
{
    public string Label => $"{Code} · {Name}";
}

public sealed record VatMonthRow(int Month, string MonthLabel, decimal SalesBase, decimal OutputVat,
    decimal PurchasesBase, decimal InputVat, int InvoiceCount, int BillCount)
{
    public decimal Payable => RoundingPolicy.Money(OutputVat - InputVat);
    public bool IsCredit => Payable < 0m;
}

/// <summary>إقرار ضريبة القيمة المضافة لسنة كاملة، شهر بشهر، من الدفاتر مش من الفواتير بس.</summary>
public sealed record VatYearReport(int Year, IReadOnlyList<VatMonthRow> Months)
{
    public decimal OutputVat => RoundingPolicy.Money(Months.Sum(m => m.OutputVat));
    public decimal InputVat => RoundingPolicy.Money(Months.Sum(m => m.InputVat));
    public decimal Payable => RoundingPolicy.Money(OutputVat - InputVat);
    public decimal SalesBase => RoundingPolicy.Money(Months.Sum(m => m.SalesBase));
    public decimal PurchasesBase => RoundingPolicy.Money(Months.Sum(m => m.PurchasesBase));
    public int InvoiceCount => Months.Sum(m => m.InvoiceCount);
    public int BillCount => Months.Sum(m => m.BillCount);
}

public sealed record DebtAgingRowItem(int PartyId, string Code, string Name, string Phone, decimal Balance,
    decimal Current, decimal Days1To30, decimal Days31To60, decimal Days61To90, decimal Over90, string Worst, int OldestDays)
{
    public decimal Total => RoundingPolicy.Money(Current + Days1To30 + Days31To60 + Days61To90 + Over90);
}

/// <summary>أعمار الديون: كل طرف بخانات ٠-٣٠ / ٣١-٦٠ / ٦١-٩٠ / أكتر من ٩٠.</summary>
public sealed record DebtAgingReport(string Kind, DateOnly AsOf, IReadOnlyList<DebtAgingRowItem> Rows, AgingBuckets Totals)
{
    public string KindLabel => Kind == "supplier" ? "الموردون" : "العملاء";
    public int OverdueCount => Rows.Count(r => r.Days1To30 + r.Days31To60 + r.Days61To90 + r.Over90 > 0m);
    public decimal OverdueTotal => RoundingPolicy.Money(Totals.Days1To30 + Totals.Days31To60 + Totals.Days61To90 + Totals.Over90);
}

internal static class JournalLabels
{
    public static string Of(string? type) => type switch
    {
        "manual" => "يدوي",
        "system" => "تلقائي",
        "reversal" => "قيد عكسي",
        "opening" => "افتتاحي",
        "closing" => "إقفال",
        null or "" => "—",
        _ => type
    };
}

public sealed partial class AccountingSectionService
{
    // ===== دفتر الأستاذ =====

    /// <summary>الحسابات الفرعية المفتوحة اللي ينفع عليها دفتر أستاذ.</summary>
    public async Task<IReadOnlyList<AccountRef>> PostableAccountsAsync(CancellationToken cancellationToken = default) =>
        await _db.Accounts.AsNoTracking()
            .Where(a => !a.IsHeader && a.IsActive)
            .OrderBy(a => a.Code)
            .Select(a => new AccountRef(a.Id, a.Code, a.Name, a.AccountType))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// دفتر أستاذ حساب واحد في فترة. الحساب نفسه هنا (حركة + رصيد افتتاحي)، والترحيل سطر بسطر
    /// بيمر على حاسبة الدومين الوحيدة <see cref="LedgerStatements.BuildLedger"/> عشان ميبقاش فيه حسابين للرصيد الجاري.
    /// </summary>
    public async Task<LedgerStatement?> LedgerAsync(int accountId, DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var account = await _db.Accounts.AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => new AccountRef(a.Id, a.Code, a.Name, a.AccountType))
            .FirstOrDefaultAsync(cancellationToken);
        if (account is null) return null;

        var opening = await (
                from line in _db.JournalLines
                join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
                where entry.IsPosted && line.AccountId == accountId && entry.EntryDate < fromDate
                select line.Debit - line.Credit)
            .SumAsync(cancellationToken);

        var movements = await (
                from line in _db.JournalLines
                join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
                where entry.IsPosted && line.AccountId == accountId
                      && entry.EntryDate >= fromDate && entry.EntryDate <= toDate
                orderby entry.EntryDate, entry.Id, line.Id
                select new
                {
                    entry.EntryDate,
                    entry.EntryNumber,
                    LineDescription = line.Description,
                    EntryDescription = entry.Description,
                    entry.JournalType,
                    line.Debit,
                    line.Credit
                })
            .ToListAsync(cancellationToken);

        var side = account.NormalSideLabel();
        return LedgerStatements.BuildLedger(
            account.Code,
            account.Name,
            side == "مدين" ? "debit" : "credit",
            fromDate,
            toDate,
            opening,
            movements.Select(m => new LedgerMovement(m.EntryDate, m.EntryNumber,
                m.LineDescription ?? m.EntryDescription, m.Debit, m.Credit)));
    }

    // ===== ضريبة القيمة المضافة =====

    /// <summary>
    /// إقرار الضريبة لسنة: كل شهر بضريبته من الدفاتر (حسابي المخرجات والمدخلات)،
    /// ومعاه قاعدة المبيعات والمشتريات من المستندات عشان المحاسب يطابق.
    /// </summary>
    public async Task<VatYearReport> VatYearAsync(int year, CancellationToken cancellationToken = default)
    {
        var outputId = await _posting.ResolveAccountIdAsync(AccountKeys.OutputVat, cancellationToken);
        var inputId = await _posting.ResolveAccountIdAsync(AccountKeys.InputVat, cancellationToken);

        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);

        var ledgerRows = await (
                from line in _db.JournalLines
                join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
                where entry.IsPosted && entry.EntryDate >= yearStart && entry.EntryDate <= yearEnd
                      && (line.AccountId == (outputId ?? -1) || line.AccountId == (inputId ?? -1))
                select new { entry.EntryDate, line.AccountId, line.Debit, line.Credit })
            .ToListAsync(cancellationToken);

        // أعمدة المستندات لازم تقارن بالدفاتر على نفس الأساس: الملغي مستثنى (الدفتر بيرفض ترحيله)
        // والمبلغ بالعملة الأساسية (× سعر الصرف). قبل كده كانت بتجمع `Subtotal` بعملة المستند
        // ومن غير استثناء الملغي، فالمحاسب كان بيشوف فرق في الإقرار مش موجود في الدفاتر.
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled"
                        && i.InvoiceDate >= yearStart && i.InvoiceDate <= yearEnd)
            .Select(i => new { i.InvoiceDate, i.Subtotal, i.VatAmount, i.FxRate })
            .ToListAsync(cancellationToken);

        var bills = await _db.SupplierBills.AsNoTracking()
            .Where(b => b.Status != "cancelled" && b.BillDate >= yearStart && b.BillDate <= yearEnd)
            .Select(b => new { b.BillDate, b.Subtotal, b.VatAmount, b.FxRate })
            .ToListAsync(cancellationToken);

        var months = new List<VatMonthRow>(12);
        for (var month = 1; month <= 12; month++)
        {
            var output = RoundingPolicy.Money(ledgerRows
                .Where(r => r.EntryDate.Month == month && r.AccountId == outputId)
                .Sum(r => r.Credit - r.Debit));
            var input = RoundingPolicy.Money(ledgerRows
                .Where(r => r.EntryDate.Month == month && r.AccountId == inputId)
                .Sum(r => r.Debit - r.Credit));

            var monthInvoices = invoices.Where(i => i.InvoiceDate.Month == month).ToList();
            var monthBills = bills.Where(b => b.BillDate.Month == month).ToList();

            months.Add(new VatMonthRow(
                month,
                MonthName(month),
                RoundingPolicy.Money(monthInvoices.Sum(i => i.Subtotal * BaseFx(i.FxRate))),
                output,
                RoundingPolicy.Money(monthBills.Sum(b => b.Subtotal * BaseFx(b.FxRate))),
                input,
                monthInvoices.Count,
                monthBills.Count));
        }

        return new VatYearReport(year, months);
    }

    /// <summary>سعر الصرف المستخدم في القيد: أقل من أو يساوي صفر معناه عملة أساسية.</summary>
    private static decimal BaseFx(decimal fxRate) => fxRate <= 0m ? 1m : fxRate;

    private static string MonthName(int month) => month switch
    {
        1 => "يناير",
        2 => "فبراير",
        3 => "مارس",
        4 => "أبريل",
        5 => "مايو",
        6 => "يونيو",
        7 => "يوليو",
        8 => "أغسطس",
        9 => "سبتمبر",
        10 => "أكتوبر",
        11 => "نوفمبر",
        12 => "ديسمبر",
        _ => month.ToString(System.Globalization.CultureInfo.InvariantCulture)
    };

    // ===== أعمار الديون =====

    /// <summary>أعمار ديون العملاء أو الموردين في تاريخ — نفس قواعد المبيعات، بقراءة واحدة للقسم.</summary>
    public async Task<DebtAgingReport> DebtAgingAsync(string kind, DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        var normalized = kind == "supplier" ? "supplier" : "customer";

        if (normalized == "supplier")
        {
            var suppliers = await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted)
                .Select(s => new { s.Id, s.Code, s.Name, s.Phone, s.Balance, s.PaymentTermsDays })
                .ToListAsync(cancellationToken);

        // تجميع المستندات في القاعدة لكل (مورد، تاريخ استحقاق) بدل تحميل كل مستند وتصفية لكل مورد.
        var openBills = await _db.SupplierBills.AsNoTracking()
            .Where(b => b.BillDate <= asOf && b.Status != "paid")
            .GroupBy(b => new { b.SupplierId, b.DueDate, b.BillDate })
            .Select(g => new
            {
                g.Key.SupplierId,
                g.Key.DueDate,
                g.Key.BillDate,
                // بالعملة الأساسية: **المتبقي** بيتحوّل بسعر المستند. (مش BaseTotal — ده إجمالي
                // الفاتورة قبل الدفع، واستخدامه هنا بيرجّع المبلغ كامل بعد ما اتدفع.)
                Remaining = g.Sum(x => CurrencyService.ToBase(x.Total - x.PaidAmount,
                    x.FxRate <= 0m ? 1m : x.FxRate))
            })
            .ToListAsync(cancellationToken);
        var billsBySupplier = openBills.ToLookup(b => b.SupplierId);

        var supplierRows = new List<DebtAgingRowItem>();
        foreach (var supplier in suppliers)
        {
            var documents = billsBySupplier[supplier.Id]
                .Select(b => ((DateOnly?)(b.DueDate ?? b.BillDate.AddDays(supplier.PaymentTermsDays)),
                    RoundingPolicy.Money(b.Remaining)))
                .ToList();
            if (documents.Count == 0 && supplier.Balance != 0m) documents.Add((null, supplier.Balance));

            var buckets = PartyAging.Bucket(documents, asOf);
            if (buckets.Total == 0m && supplier.Balance == 0m) continue;

            var oldest = billsBySupplier[supplier.Id].Where(b => b.Remaining > 0m)
                .Select(b => asOf.DayNumber - (b.DueDate ?? b.BillDate).DayNumber)
                .DefaultIfEmpty(0).Max();

                supplierRows.Add(new DebtAgingRowItem(supplier.Id, supplier.Code, supplier.Name, supplier.Phone ?? "—",
                    RoundingPolicy.Money(supplier.Balance), buckets.Current, buckets.Days1To30, buckets.Days31To60,
                    buckets.Days61To90, buckets.Over90, WorstBucket(buckets), Math.Max(0, oldest)));
            }

            var supplierTotals = supplierRows.Aggregate(AgingBuckets.Empty,
                (current, row) => current.Add(new AgingBuckets(row.Current, row.Days1To30, row.Days31To60,
                    row.Days61To90, row.Over90)));
            return new DebtAgingReport("supplier", asOf,
                supplierRows.OrderByDescending(r => r.Total).ToList(), supplierTotals);
        }

        var customers = await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted)
            .Select(c => new { c.Id, c.Code, c.Name, c.Phone, c.Balance, c.PaymentTermsDays })
            .ToListAsync(cancellationToken);

        // تجميع المستندات في القاعدة لكل (عميل، تاريخ استحقاق) بدل تحميل كل فاتورة وتصفيتها لكل عميل.
        // المتبقي بيتحسب من التحصيلات اللي تاريخها ≤ asOf — مش من PaidAmount الجاري،
        // وإلا دفعة بتاريخ لاحق بتقلّل متأخرات فترة قديمة (كشف حقيقي طلع أقل بـ٣٢٬٢٤٠).
        var creditedAsOf = await _db.CreditNotes.AsNoTracking()
            .Where(c => c.Status != "cancelled" && c.IssueDate <= asOf)
            .GroupBy(c => c.InvoiceId)
            .Select(g => new { InvoiceId = g.Key, Total = g.Sum(x => x.Total) })
            .ToDictionaryAsync(x => x.InvoiceId, x => x.Total, cancellationToken);

        // الاستعلام نفسه بيمشي للـLedger عشان يجمّع السندات والدفعات في القاعدة (استعلامين)
        // بدل ما نبعت ١٥٠ ألف معرّف في دفعات ٥٠٠ → ٦٠٠ استعلام.
        // مفيش فلترة على Status = Paid: الحالة جارية بتتقلب «مدفوعة» لحظة التحصيل،
        // فالفاتورة المدفوعة بتاريخ لاحق لازم تفضل ظاهرة في أعمار تاريخ قديم.
        var invoiceQuery = _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.InvoiceDate <= asOf && i.Status != InvoiceStatus.Cancelled);

        var openInvoiceRows = await invoiceQuery
            .Select(i => new { i.Id, i.CustomerId, i.DueDate, i.InvoiceDate, i.Total, i.BaseTotal, i.FxRate, i.PaidAmount })
            .ToListAsync(cancellationToken);

        var (paidAsOf, hasPayments) = await InvoicePaymentLedger.ForInvoicesAsync(_db, invoiceQuery, asOf, cancellationToken);

        var openInvoices = openInvoiceRows
            .GroupBy(i => new { i.CustomerId, i.DueDate, i.InvoiceDate })
            .Select(g => new
            {
                g.Key.CustomerId,
                g.Key.DueDate,
                g.Key.InvoiceDate,
                // بالعملة الأساسية: المتبقي بيتحوّل بسعر الفاتورة قبل الجمع.
                Remaining = g.Sum(x => CurrencyService.ToBase(
                    x.Total - InvoicePaymentLedger.PaidFor(x.Id, paidAsOf)
                    - (creditedAsOf.TryGetValue(x.Id, out var credited) ? credited : 0m),
                    x.FxRate <= 0m ? 1m : x.FxRate))
            })
            .Where(g => g.Remaining > 0m)
            .ToList();
        var invoicesByCustomer = openInvoices.ToLookup(i => i.CustomerId);

        var rows = new List<DebtAgingRowItem>();
        foreach (var customer in customers)
        {
            var documents = invoicesByCustomer[customer.Id]
                .Select(i => ((DateOnly?)InvoiceDueDate.Effective(i.DueDate, i.InvoiceDate, customer.PaymentTermsDays),
                    RoundingPolicy.Money(i.Remaining)))
                .ToList();
            if (documents.Count == 0 && customer.Balance != 0m) documents.Add((null, customer.Balance));

            var buckets = PartyAging.Bucket(documents, asOf);
            if (buckets.Total == 0m && customer.Balance == 0m) continue;

            var oldest = invoicesByCustomer[customer.Id].Where(i => i.Remaining > 0m)
                .Select(i => asOf.DayNumber - InvoiceDueDate.Effective(i.DueDate, i.InvoiceDate, customer.PaymentTermsDays).DayNumber)
                .DefaultIfEmpty(0).Max();

            rows.Add(new DebtAgingRowItem(customer.Id, customer.Code, customer.Name, customer.Phone ?? "—",
                RoundingPolicy.Money(customer.Balance), buckets.Current, buckets.Days1To30, buckets.Days31To60,
                buckets.Days61To90, buckets.Over90, WorstBucket(buckets), Math.Max(0, oldest)));
        }

        var totals = rows.Aggregate(AgingBuckets.Empty,
            (current, row) => current.Add(new AgingBuckets(row.Current, row.Days1To30, row.Days31To60,
                row.Days61To90, row.Over90)));
        return new DebtAgingReport("customer", asOf, rows.OrderByDescending(r => r.Total).ToList(), totals);
    }

    private static string WorstBucket(AgingBuckets buckets)
    {
        if (buckets.Over90 > 0m) return "أكتر من 90 يوم";
        if (buckets.Days61To90 > 0m) return "61-90 يوم";
        if (buckets.Days31To60 > 0m) return "31-60 يوم";
        if (buckets.Days1To30 > 0m) return "1-30 يوم";
        return "حالي";
    }
}

public static class AccountRefLabels
{
    public static string NormalSideLabel(this AccountRef account) =>
        account.AccountType is AccountTaxonomy.Asset or AccountTaxonomy.Expense ? "مدين" : "دائن";
}
