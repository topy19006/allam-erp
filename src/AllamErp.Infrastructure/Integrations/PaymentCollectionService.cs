using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

public sealed record CollectionRequest(int InvoiceId, decimal Amount, DateOnly Date, string Method, string Reference,
    int? CashBoxId = null, string? Notes = null);

public sealed record CollectionResult(bool Ok, string Message, int? PaymentId, decimal Commission, bool BankMatched);

public sealed record CommissionRow(string Method, string Name, int Count, decimal Collected, decimal Commission);

public sealed record CommissionReport(DateOnly From, DateOnly To, IReadOnlyList<CommissionRow> Rows)
{
    public decimal TotalCollected => Rows.Sum(r => r.Collected);
    public decimal TotalCommission => Rows.Sum(r => r.Commission);
    public decimal Net => TotalCollected - TotalCommission;
}

/// <summary>
/// بند ١٩٠: تسجيل تحصيل إلكتروني (محفظة / إنستاباي / فيزا) بمرجع العملية،
/// منع تكرار نفس المرجع، مطابقة تلقائية مع كشف البنك، وتقرير عمولات لكل قناة.
/// </summary>
public sealed class PaymentCollectionService
{
    private readonly IIntegrationDbContext _db;
    private readonly SalesService _sales;
    private readonly IClock _clock;

    public PaymentCollectionService(IIntegrationDbContext db, SalesService sales, IClock clock)
    {
        _db = db;
        _sales = sales;
        _clock = clock;
    }

    public async Task<CollectionResult> RecordAsync(CollectionRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Amount <= 0m) return new CollectionResult(false, "المبلغ لازم يكون أكبر من صفر", null, 0m, false);
        if (string.IsNullOrWhiteSpace(request.Reference))
            return new CollectionResult(false, "مرجع العملية مطلوب للتحصيل الإلكتروني", null, 0m, false);

        var reference = request.Reference.Trim();
        var duplicated = await _db.InvoicePayments.AnyAsync(p => p.Reference == reference && p.Method == request.Method,
            cancellationToken);
        if (duplicated)
            return new CollectionResult(false, "نفس مرجع العملية مسجّل قبل كده — العملية متسجلتش مرتين", null, 0m, false);

        var result = await _sales.AddPaymentAsync(request.InvoiceId, request.Amount, request.Date, request.Method,
            request.CashBoxId, cancellationToken);
        if (result.IsFailure) return new CollectionResult(false, result.Error.Message, null, 0m, false);

        var payment = result.Value;
        payment.Reference = reference;
        payment.Notes = request.Notes;
        await _db.SaveChangesAsync(cancellationToken);

        var commission = await CommissionForAsync(request.Method, request.Amount, cancellationToken);
        var matched = await MatchBankLineAsync(payment, cancellationToken);

        return new CollectionResult(true,
            matched ? "التحصيل اتسجل واتطابق مع كشف البنك" : "التحصيل اتسجل (مفيش سطر بنك مطابق لسه)",
            payment.Id, commission, matched);
    }

    private async Task<decimal> CommissionForAsync(string method, decimal amount, CancellationToken cancellationToken)
    {
        var channel = await _db.PaymentChannels.FirstOrDefaultAsync(c => c.Code == method && c.IsActive,
            cancellationToken);
        if (channel is null) return 0m;
        return RoundingPolicy.Money(amount * channel.CommissionPct / 100m + channel.FixedFee);
    }

    /// <summary>مطابقة مع سطر كشف بنك بنفس المبلغ وتاريخ ±٣ أيام ولسه مش متطابق.</summary>
    private async Task<bool> MatchBankLineAsync(InvoicePayment payment, CancellationToken cancellationToken)
    {
        var from = payment.PaymentDate.AddDays(-3);
        var to = payment.PaymentDate.AddDays(3);
        var line = await _db.BankStatementLines
            .Where(l => !l.IsCleared && l.TxDate >= from && l.TxDate <= to && l.Amount == payment.Amount)
            .OrderBy(l => l.TxDate).FirstOrDefaultAsync(cancellationToken);
        if (line is null) return false;

        line.IsCleared = true;
        line.MatchedJournalEntryId = payment.JournalEntryId;
        line.MatchType = "payment";
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<CommissionReport> CommissionsAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var payments = await _db.InvoicePayments
            .Where(p => p.PaymentDate >= from && p.PaymentDate <= to)
            .Select(p => new { p.Method, p.Amount, p.FxRate }).ToListAsync(cancellationToken);
        var channels = await _db.PaymentChannels.Where(c => c.IsActive).ToListAsync(cancellationToken);

        var rows = payments.GroupBy(p => p.Method)
            .Select(g =>
            {
                var channel = channels.FirstOrDefault(c => c.Code == g.Key);
                var collected = g.Sum(x => AllamErp.Domain.Calculators.MoneySums.ToBase(x.Amount, x.FxRate));
                var commission = channel is null
                    ? 0m
                    : RoundingPolicy.Money(collected * channel.CommissionPct / 100m + channel.FixedFee * g.Count());
                return new CommissionRow(g.Key, channel?.NameAr ?? g.Key, g.Count(), RoundingPolicy.Money(collected),
                    commission);
            })
            .OrderByDescending(r => r.Collected)
            .ToList();

        return new CommissionReport(from, to, rows);
    }

    /// <summary>قنوات التحصيل الافتراضية — بتتضاف مرة واحدة لو الجدول فاضي.</summary>
    public async Task<IReadOnlyList<PaymentChannel>> ChannelsAsync(CancellationToken cancellationToken = default)
    {
        var existing = await _db.PaymentChannels.OrderBy(c => c.Code).ToListAsync(cancellationToken);
        if (existing.Count > 0) return existing;

        var defaults = new[]
        {
            new PaymentChannel { Code = "cash", NameAr = "نقدي", CommissionPct = 0m, CreatedAt = _clock.UtcNow },
            new PaymentChannel { Code = "visa", NameAr = "فيزا / كارت", CommissionPct = 1.75m, CreatedAt = _clock.UtcNow },
            new PaymentChannel { Code = "instapay", NameAr = "إنستاباي", CommissionPct = 0m, CreatedAt = _clock.UtcNow },
            new PaymentChannel { Code = "wallet", NameAr = "محفظة إلكترونية", CommissionPct = 1m, CreatedAt = _clock.UtcNow },
            new PaymentChannel { Code = "bank", NameAr = "تحويل بنكي", CommissionPct = 0m, CreatedAt = _clock.UtcNow },
            new PaymentChannel { Code = "cheque", NameAr = "شيك", CommissionPct = 0m, CreatedAt = _clock.UtcNow }
        };
        _db.PaymentChannels.AddRange(defaults);
        await _db.SaveChangesAsync(cancellationToken);
        return defaults;
    }

    public async Task SaveChannelAsync(int id, decimal commissionPct, decimal fixedFee, bool isActive,
        CancellationToken cancellationToken = default)
    {
        var channel = await _db.PaymentChannels.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (channel is null) return;
        channel.CommissionPct = commissionPct;
        channel.FixedFee = fixedFee;
        channel.IsActive = isActive;
        await _db.SaveChangesAsync(cancellationToken);
    }
}
