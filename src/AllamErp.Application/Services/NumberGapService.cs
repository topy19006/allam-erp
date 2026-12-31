using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record NumberGapRow(int MissingNumber, string Reason);

/// <summary>
/// تقرير فجوات نوع مستند في سنة. <paramref name="OffSystemCount"/> مستندات ليها رقم
/// مش على شكل «بادئة-سنة-رقم»: النظام ما أصدرهوش، فمش داخل في المسلسل ومش بيتفحص.
/// <paramref name="NotMeasuredReason"/> بيتكتب لما النوع نفسه مش ممكن يتفحص.
/// </summary>
public sealed record NumberGapReport(string DocType, int Year, int Expected, int Found,
    IReadOnlyList<NumberGapRow> Gaps, int OffSystemCount = 0,
    IReadOnlyList<string>? OffSystemSamples = null, string? NotMeasuredReason = null)
{
    /// <summary>نضيف = مفيش فجوات <b>ومفيش</b> أرقام برّه النظام. التقرير ما بيطمّنش على حاجة مش فحصها.</summary>
    public bool IsClean => Gaps.Count == 0 && OffSystemCount == 0 && NotMeasuredReason is null;

    public bool HasOffSystem => OffSystemCount > 0;

    public bool NotMeasured => NotMeasuredReason is not null;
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
        if (docType == DocumentNumber.Expense)
        {
            // المصروفات مش ليها حقل رقم في النظام — الفحص مش ممكن، والتقرير بيقول كده.
            return new NumberGapReport(docType, year, 0, 0, Array.Empty<NumberGapRow>(),
                NotMeasuredReason: "المصروفات مش ليها رقم مستند في النظام، فمفيش مسلسل يتفحص");
        }

        var numbers = await AllNumbersAsync(docType, cancellationToken);

        // أي رقم مش على شكل «بادئة-سنة-رقم» بيتحسب برّه النظام — ما يتشالش في صمت.
        var offSystem = numbers.Where(n => !TryParseOnSystem(n, out _, out _))
            .Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        var samples = offSystem.Take(10).ToList();

        var parsed = numbers
            .Select(n => TryParseOnSystem(n, out var parsedYear, out var parsedSequence)
                ? (Ok: true, Year: parsedYear, Sequence: parsedSequence)
                : (Ok: false, Year: 0, Sequence: 0))
            .Where(x => x.Ok && x.Year == year)
            .Select(x => x.Sequence)
            .Distinct().OrderBy(n => n).ToList();

        if (parsed.Count == 0)
            return new NumberGapReport(docType, year, 0, 0, Array.Empty<NumberGapRow>(),
                offSystem.Count, samples);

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

        return new NumberGapReport(docType, year, max, parsed.Count, gaps, offSystem.Count, samples);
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

    /// <summary>كل أرقام النوع من غير فلتر سنة — الفلترة بتحصل بعد التصنيف، عشان الأرقام
    /// اللي مش على النظام تتحسب مش تتشال.</summary>
    private async Task<List<string>> AllNumbersAsync(string docType, CancellationToken cancellationToken)
    {
        return docType switch
        {
            DocumentNumber.Invoice => await _db.Invoices.AsNoTracking()
                .Select(i => i.InvoiceNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.Quote => await _db.Quotes.AsNoTracking()
                .Select(q => q.QuoteNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.CreditNote => await _db.CreditNotes.AsNoTracking()
                .Select(c => c.NoteNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.JournalEntry => await _db.JournalEntries.AsNoTracking()
                .Select(e => e.EntryNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.Voucher => await _db.Vouchers.AsNoTracking()
                .Select(v => v.VoucherNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.PurchaseOrder => await _db.PurchaseOrders.AsNoTracking()
                .Select(p => p.PoNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.GoodsReceipt => await _db.GoodsReceipts.AsNoTracking()
                .Select(g => g.ReceiptNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.MaterialIssue => await _db.MaterialIssues.AsNoTracking()
                .Select(m => m.IssueNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.ProductionOrder => await _db.ProductionOrders.AsNoTracking()
                .Select(p => p.OrderNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.PrintingJob => await _db.PrintingJobs.AsNoTracking()
                .Select(j => j.JobNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.SupplierBill => await _db.SupplierBills.AsNoTracking()
                .Select(b => b.BillNumber)
                .ToListAsync(cancellationToken),
            DocumentNumber.Expense => new List<string>(), // مفيش حقل رقم — بيتقال صريح في التقرير
            DocumentNumber.WhtCertificate => await _db.WhtCertificates.AsNoTracking()
                .Select(c => c.CertNumber)
                .ToListAsync(cancellationToken),
            _ => new List<string>()
        };
    }

    /// <summary>
    /// الرقم «على النظام»؟ لازم يكون على شكل بادئة-سنة(٤ أرقام)-تسلسل.
    /// «SO-2087» مش على النظام: مفيش سنة، فمش داخل في مسلسل أي سنة.
    /// </summary>
    public static bool TryParseOnSystem(string? documentNumber, out int year, out int sequence)
    {
        year = 0;
        sequence = 0;
        if (string.IsNullOrWhiteSpace(documentNumber)) return false;

        var parts = documentNumber.Trim().Split('-');
        if (parts.Length != 3) return false;
        if (parts[0].Length == 0) return false;
        if (parts[1].Length != 4 || !parts[1].All(char.IsAsciiDigit)) return false;
        if (parts[2].Length == 0 || !parts[2].All(char.IsAsciiDigit)) return false;
        if (!int.TryParse(parts[1], out year)) return false;
        return int.TryParse(parts[2], out sequence);
    }

    /// <summary>آخر مجموعة أرقام في المستند هي الرقم التسلسلي.</summary>
    public static int? ParseNumber(string? documentNumber)
    {
        if (string.IsNullOrWhiteSpace(documentNumber)) return null;
        var digits = new string(documentNumber.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        return int.TryParse(digits, out var value) ? value : null;
    }
}
