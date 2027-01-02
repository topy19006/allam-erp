using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>فرق ضريبة على مستند واحد: اللي الفاتورة/الإشعار قاله مقابل اللي القيد رحّله.</summary>
public sealed record VatDocumentDifference(string DocType, string Number, DateOnly Date, decimal DocumentVat,
    decimal LedgerVat)
{
    public decimal Difference => RoundingPolicy.Money(DocumentVat - LedgerVat);
}

public sealed record VatReconciliation(DateOnly FromDate, DateOnly ToDate, decimal InvoiceVat, decimal LedgerOutputVat,
    decimal BillVat, decimal LedgerInputVat, IReadOnlyList<VatDocumentDifference> Differences)
{
    public decimal OutputDifference => RoundingPolicy.Money(InvoiceVat - LedgerOutputVat);
    public decimal InputDifference => RoundingPolicy.Money(BillVat - LedgerInputVat);
    public decimal NetVat => RoundingPolicy.Money(LedgerOutputVat - LedgerInputVat);
    public bool IsClean => OutputDifference == 0m && InputDifference == 0m && Differences.Count == 0;
}

public sealed record MonthlyVatRow(int Month, decimal Sales, decimal Purchases, decimal InvoiceOutputVat,
    decimal BillInputVat, decimal LedgerOutputVat, decimal LedgerInputVat)
{
    public decimal DeclaredVat => RoundingPolicy.Money(InvoiceOutputVat - BillInputVat);
    public decimal LedgerVat => RoundingPolicy.Money(LedgerOutputVat - LedgerInputVat);
    public decimal Difference => RoundingPolicy.Money(DeclaredVat - LedgerVat);
}

public sealed record AnnualTaxReview(int Year, IReadOnlyList<MonthlyVatRow> Months, decimal Sales, decimal Purchases,
    decimal InvoiceOutputVat, decimal BillInputVat, decimal LedgerOutputVat, decimal LedgerInputVat)
{
    public decimal DeclaredVat => RoundingPolicy.Money(InvoiceOutputVat - BillInputVat);
    public decimal LedgerVat => RoundingPolicy.Money(LedgerOutputVat - LedgerInputVat);
    public decimal Difference => RoundingPolicy.Money(DeclaredVat - LedgerVat);
    public bool IsClean => Months.All(m => m.Difference == 0m);
}

/// <summary>
/// مطابقة ضريبة القيمة المضافة بين الفواتير والدفاتر، والمراجعة الضريبية السنوية:
/// كل مستند بيتقارن بقيده، والإجمالي بيتقارن بحركة حساب الضريبة في الفترة.
/// </summary>
public sealed class TaxReconciliationService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;

    public TaxReconciliationService(IAppDbContext db, JournalPostingService posting)
    {
        _db = db;
        _posting = posting;
    }

    public async Task<VatReconciliation> ReconcileAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var outputId = await _posting.ResolveAccountIdAsync(AccountKeys.OutputVat, cancellationToken);
        var inputId = await _posting.ResolveAccountIdAsync(AccountKeys.InputVat, cancellationToken);

        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != InvoiceStatus.Cancelled
                        && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate)
            .Select(i => new { i.Id, i.InvoiceNumber, i.InvoiceDate, i.VatAmount, i.JournalEntryId, i.FxRate })
            .ToListAsync(cancellationToken);

        var creditNotes = await _db.CreditNotes.AsNoTracking()
            .Where(c => c.IssueDate >= fromDate && c.IssueDate <= toDate)
            .Select(c => new { c.Id, c.NoteNumber, c.IssueDate, c.VatAmount, c.JournalEntryId, c.InvoiceId })
            .ToListAsync(cancellationToken);

        var bills = await _db.SupplierBills.AsNoTracking()
            .Where(b => b.BillDate >= fromDate && b.BillDate <= toDate)
            .Select(b => new { b.Id, b.BillNumber, b.BillDate, b.VatAmount, b.JournalEntryId, b.FxRate })
            .ToListAsync(cancellationToken);

        // الإشعار الدائن بياخد سعر صرف فاتورته (مالوش عملة)، والمقارنة مع الدفاتر بالجنيه.
        var fxByInvoice = invoices.ToDictionary(i => i.Id, i => i.FxRate <= 0m ? 1m : i.FxRate);
        decimal FxOf(int invoiceId) => fxByInvoice.TryGetValue(invoiceId, out var fx) ? fx : 1m;

        var entryIds = invoices.Select(i => i.JournalEntryId).Concat(creditNotes.Select(c => c.JournalEntryId))
            .Concat(bills.Select(b => b.JournalEntryId))
            .Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();

        var vatLines = new List<(int EntryId, int AccountId, decimal Debit, decimal Credit)>();
        if (entryIds.Count > 0)
        {
            var raw = await _db.JournalLines.AsNoTracking()
                .Where(l => entryIds.Contains(l.JournalEntryId)
                            && (l.AccountId == outputId || l.AccountId == inputId))
                .Select(l => new { l.JournalEntryId, l.AccountId, l.Debit, l.Credit })
                .ToListAsync(cancellationToken);
            vatLines.AddRange(raw.Select(l => (l.JournalEntryId, l.AccountId, l.Debit, l.Credit)));
        }

        decimal LedgerVat(int? entryId, int? accountId, bool creditSide)
        {
            if (entryId is null || accountId is null) return 0m;
            var lines = vatLines.Where(l => l.EntryId == entryId.Value && l.AccountId == accountId.Value).ToList();
            return RoundingPolicy.Money(creditSide
                ? lines.Sum(l => l.Credit - l.Debit)
                : lines.Sum(l => l.Debit - l.Credit));
        }

        var differences = new List<VatDocumentDifference>();

        foreach (var invoice in invoices)
        {
            var ledger = LedgerVat(invoice.JournalEntryId, outputId, creditSide: true);
            if (RoundingPolicy.Money(invoice.VatAmount) != ledger)
                differences.Add(new VatDocumentDifference("فاتورة", invoice.InvoiceNumber, invoice.InvoiceDate,
                    invoice.VatAmount, ledger));
        }

        foreach (var note in creditNotes)
        {
            var ledger = LedgerVat(note.JournalEntryId, outputId, creditSide: true);
            if (RoundingPolicy.Money(-note.VatAmount) != ledger)
                differences.Add(new VatDocumentDifference("إشعار دائن", note.NoteNumber, note.IssueDate,
                    -note.VatAmount, ledger));
        }

        foreach (var bill in bills)
        {
            var ledger = LedgerVat(bill.JournalEntryId, inputId, creditSide: false);
            if (RoundingPolicy.Money(bill.VatAmount) != ledger)
                differences.Add(new VatDocumentDifference("فاتورة مورد", bill.BillNumber, bill.BillDate,
                    bill.VatAmount, ledger));
        }

        var invoiceVat = RoundingPolicy.Money(
            invoices.Sum(i => AllamErp.Domain.Calculators.MoneySums.ToBase(i.VatAmount, i.FxRate))
            - creditNotes.Sum(c => AllamErp.Domain.Calculators.MoneySums.ToBase(c.VatAmount, FxOf(c.InvoiceId))));
        var billVat = RoundingPolicy.Money(
            bills.Sum(b => AllamErp.Domain.Calculators.MoneySums.ToBase(b.VatAmount, b.FxRate)));

        var ledgerOutput = outputId is null ? 0m : await NetCreditAsync(outputId.Value, fromDate, toDate, cancellationToken);
        var ledgerInput = inputId is null ? 0m : await NetDebitAsync(inputId.Value, fromDate, toDate, cancellationToken);

        return new VatReconciliation(fromDate, toDate, invoiceVat, ledgerOutput, billVat, ledgerInput, differences);
    }

    /// <summary>المراجعة السنوية: شهر بشهر مطابقة بين الإقرار (من المستندات) والدفاتر، جاهزة للمراجع.</summary>
    public async Task<AnnualTaxReview> AnnualReviewAsync(int year, CancellationToken cancellationToken = default)
    {
        var fromDate = new DateOnly(year, 1, 1);
        var toDate = new DateOnly(year, 12, 31);

        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != InvoiceStatus.Cancelled
                        && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate)
            .Select(i => new { i.Id, i.InvoiceDate, i.Subtotal, i.DiscountAmount, i.AdditionAmount, i.VatAmount,
                i.BaseTotal, i.FxRate })
            .ToListAsync(cancellationToken);

        // الإشعار الدائن مالهوش عملة: بياخد سعر صرف فاتورته.
        var creditNotes = await _db.CreditNotes.AsNoTracking()
            .Where(c => c.IssueDate >= fromDate && c.IssueDate <= toDate)
            .Select(c => new { c.InvoiceId, c.IssueDate, c.Subtotal, c.VatAmount })
            .ToListAsync(cancellationToken);

        var bills = await _db.SupplierBills.AsNoTracking()
            .Where(b => b.BillDate >= fromDate && b.BillDate <= toDate)
            .Select(b => new { b.BillDate, b.Subtotal, b.VatAmount, b.BaseTotal, b.FxRate })
            .ToListAsync(cancellationToken);

        // كل الأرقام هنا بالعملة الأساسية: الإقرار والدفاتر بالجنيه، والمستند ممكن يكون بعملة أجنبية.
        var fxByInvoice = invoices.ToDictionary(i => i.Id, i => i.FxRate <= 0m ? 1m : i.FxRate);
        decimal FxOf(int invoiceId) => fxByInvoice.TryGetValue(invoiceId, out var fx) ? fx : 1m;

        var rows = new List<MonthlyVatRow>(12);
        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(year, month, 1);
            var end = start.AddMonths(1).AddDays(-1);

            var sales = RoundingPolicy.Money(invoices
                .Where(i => i.InvoiceDate >= start && i.InvoiceDate <= end)
                // Subtotal بعد خصم الفاتورة — طرح DiscountAmount تاني كان بيقلّل أساس ضريبة
                // المخرجات بقيمة الخصم في الإقرار (فاتورة ١٠٬٠٠٠ بخصم ٧٥٠ كانت بتقرّر على ٨٬٥٠٠).
                .Sum(i => AllamErp.Domain.Calculators.MoneySums.ToBase(i.Subtotal + i.AdditionAmount, i.FxRate))
                - creditNotes.Where(c => c.IssueDate >= start && c.IssueDate <= end)
                    .Sum(c => AllamErp.Domain.Calculators.MoneySums.ToBase(c.Subtotal, FxOf(c.InvoiceId))));
            var purchases = RoundingPolicy.Money(bills
                .Where(b => b.BillDate >= start && b.BillDate <= end)
                .Sum(b => AllamErp.Domain.Calculators.MoneySums.BaseOf(b.BaseTotal, b.Subtotal, b.FxRate)));
            var invoiceVat = RoundingPolicy.Money(
                invoices.Where(i => i.InvoiceDate >= start && i.InvoiceDate <= end)
                    .Sum(i => AllamErp.Domain.Calculators.MoneySums.ToBase(i.VatAmount, i.FxRate))
                - creditNotes.Where(c => c.IssueDate >= start && c.IssueDate <= end)
                    .Sum(c => AllamErp.Domain.Calculators.MoneySums.ToBase(c.VatAmount, FxOf(c.InvoiceId))));
            var billVat = RoundingPolicy.Money(bills
                .Where(b => b.BillDate >= start && b.BillDate <= end)
                .Sum(b => AllamErp.Domain.Calculators.MoneySums.ToBase(b.VatAmount, b.FxRate)));

            var reconciliation = await ReconcileAsync(start, end, cancellationToken);
            rows.Add(new MonthlyVatRow(month, sales, purchases, invoiceVat, billVat,
                reconciliation.LedgerOutputVat, reconciliation.LedgerInputVat));
        }

        return new AnnualTaxReview(year, rows, RoundingPolicy.Money(rows.Sum(r => r.Sales)),
            RoundingPolicy.Money(rows.Sum(r => r.Purchases)), RoundingPolicy.Money(rows.Sum(r => r.InvoiceOutputVat)),
            RoundingPolicy.Money(rows.Sum(r => r.BillInputVat)), RoundingPolicy.Money(rows.Sum(r => r.LedgerOutputVat)),
            RoundingPolicy.Money(rows.Sum(r => r.LedgerInputVat)));
    }

    private async Task<decimal> NetCreditAsync(int accountId, DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        var value = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate >= fromDate && entry.EntryDate <= toDate
            select line.Credit - line.Debit).SumAsync(ct);
        return RoundingPolicy.Money(value);
    }

    private async Task<decimal> NetDebitAsync(int accountId, DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        var value = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate >= fromDate && entry.EntryDate <= toDate
            select line.Debit - line.Credit).SumAsync(ct);
        return RoundingPolicy.Money(value);
    }
}
