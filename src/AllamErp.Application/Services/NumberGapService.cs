using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record NumberGapRow(int MissingNumber, string Reason);

public sealed record NumberGapReport(string DocType, int Year, int Expected, int Found,
    IReadOnlyList<NumberGapRow> Gaps)
{
    public bool IsClean => Gaps.Count == 0;
}

/// <summary>
/// فجوات الترقيم: الرقم بيتاخد جوه نفس معاملة الحفظ، فلو الحفظ فشل الرقم بيرجع مش بيتحرق.
/// اللي بيسيب فجوة فعلية (مستند اتشال) بيتسجل بسببه، والتقرير بيورّي كل رقم ناقص وليه.
/// </summary>
public sealed class NumberGapService
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public NumberGapService(IAppDbContext db, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
    }

    /// <summary>تسجيل فجوة معروفة السبب (مستند ملغي/محذوف بعد ما خد رقم).</summary>
    public async Task RecordAsync(string docType, int year, int missingNumber, string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) reason = "غير محدد";

        var exists = await _db.NumberGapLogs.AnyAsync(
            g => g.DocType == docType && g.Year == year && g.MissingNumber == missingNumber, cancellationToken);
        if (exists) return;

        _db.NumberGapLogs.Add(new NumberGapLog
        {
            DocType = docType,
            Year = year,
            MissingNumber = missingNumber,
            Reason = reason,
            At = _clock.UtcNow,
            UserId = _currentUser.UserId
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>تقرير الفجوات لنوع مستند في سنة: الأرقام الموجودة، الناقص، وسبب كل ناقص.</summary>
    public async Task<NumberGapReport> ReportAsync(string docType, int year,
        CancellationToken cancellationToken = default)
    {
        var numbers = await NumbersAsync(docType, year, cancellationToken);
        var parsed = numbers.Select(ParseNumber).Where(n => n is not null).Select(n => n!.Value)
            .Distinct().OrderBy(n => n).ToList();

        if (parsed.Count == 0) return new NumberGapReport(docType, year, 0, 0, Array.Empty<NumberGapRow>());

        var max = parsed.Max();
        var present = parsed.ToHashSet();
        var logged = await _db.NumberGapLogs.AsNoTracking()
            .Where(g => g.DocType == docType && g.Year == year)
            .ToListAsync(cancellationToken);

        var gaps = new List<NumberGapRow>();
        for (var number = 1; number <= max; number++)
        {
            if (present.Contains(number)) continue;
            var reason = logged.FirstOrDefault(g => g.MissingNumber == number)?.Reason
                         ?? "غير معروف — احتمال حفظ فشل أو مستند اتشال من غير تسجيل سبب";
            gaps.Add(new NumberGapRow(number, reason));
        }

        return new NumberGapReport(docType, year, max, parsed.Count, gaps);
    }

    /// <summary>كل أنواع المستندات اللي ليها ترقيم في سنة.</summary>
    public async Task<List<NumberGapReport>> ReportAllAsync(int year, CancellationToken cancellationToken = default)
    {
        var types = new[]
        {
            DocumentNumber.JournalEntry, DocumentNumber.Invoice, DocumentNumber.Quote, DocumentNumber.CreditNote,
            DocumentNumber.PurchaseOrder, DocumentNumber.GoodsReceipt, DocumentNumber.MaterialIssue,
            DocumentNumber.DeliveryNote, DocumentNumber.ProductionOrder, DocumentNumber.PrintingJob,
            DocumentNumber.Voucher, DocumentNumber.StockCount, DocumentNumber.SupplierBill,
            DocumentNumber.SupplierReturn, DocumentNumber.Expense, DocumentNumber.StockTransfer,
            DocumentNumber.WorkshopCustody, DocumentNumber.PurchaseRequest, DocumentNumber.WhtCertificate
        };

        var reports = new List<NumberGapReport>();
        foreach (var type in types)
            reports.Add(await ReportAsync(type, year, cancellationToken));
        return reports;
    }

    private async Task<List<string>> NumbersAsync(string docType, int year, CancellationToken cancellationToken)
    {
        var yearSuffix = $"-{year:D4}-";
        return docType switch
        {
            DocumentNumber.Invoice => await _db.Invoices.AsNoTracking()
                .Where(i => i.InvoiceNumber.Contains(yearSuffix)).Select(i => i.InvoiceNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.Quote => await _db.Quotes.AsNoTracking()
                .Where(q => q.QuoteNumber.Contains(yearSuffix)).Select(q => q.QuoteNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.CreditNote => await _db.CreditNotes.AsNoTracking()
                .Where(c => c.NoteNumber.Contains(yearSuffix)).Select(c => c.NoteNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.JournalEntry => await _db.JournalEntries.AsNoTracking()
                .Where(e => e.EntryNumber.Contains(yearSuffix)).Select(e => e.EntryNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.Voucher => await _db.Vouchers.AsNoTracking()
                .Where(v => v.VoucherNumber.Contains(yearSuffix)).Select(v => v.VoucherNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.PurchaseOrder => await _db.PurchaseOrders.AsNoTracking()
                .Where(p => p.PoNumber.Contains(yearSuffix)).Select(p => p.PoNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.GoodsReceipt => await _db.GoodsReceipts.AsNoTracking()
                .Where(g => g.ReceiptNumber.Contains(yearSuffix)).Select(g => g.ReceiptNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.MaterialIssue => await _db.MaterialIssues.AsNoTracking()
                .Where(m => m.IssueNumber.Contains(yearSuffix)).Select(m => m.IssueNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.ProductionOrder => await _db.ProductionOrders.AsNoTracking()
                .Where(p => p.OrderNumber.Contains(yearSuffix)).Select(p => p.OrderNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.PrintingJob => await _db.PrintingJobs.AsNoTracking()
                .Where(j => j.JobNumber.Contains(yearSuffix)).Select(j => j.JobNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.SupplierBill => await _db.SupplierBills.AsNoTracking()
                .Where(b => b.BillNumber.Contains(yearSuffix)).Select(b => b.BillNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.Expense => await _db.Expenses.AsNoTracking()
                .Where(e => !e.IsDeleted).Select(e => e.Id.ToString()).ToListAsync(cancellationToken),
            DocumentNumber.WhtCertificate => await _db.WhtCertificates.AsNoTracking()
                .Where(c => c.CertNumber.Contains(yearSuffix)).Select(c => c.CertNumber)
                .ToListAsync(cancellationToken),
            _ => new List<string>()
        };
    }

    /// <summary>آخر مجموعة أرقام في المستند هي الرقم التسلسلي.</summary>
    public static int? ParseNumber(string? documentNumber)
    {
        if (string.IsNullOrWhiteSpace(documentNumber)) return null;
        var digits = new string(documentNumber.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        return int.TryParse(digits, out var value) ? value : null;
    }
}
