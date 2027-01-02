using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// أسعار الصرف: العملة الأساسية هي الجنيه، وأي عملة تانية لها سعر سريان بتاريخ.
/// المستند بياخد سعر اليوم اللي اتعمل فيه ويثبته، فتغيير السعر بعد كده مايغيّرش قيود قديمة.
/// </summary>
public sealed class CurrencyService
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;

    public CurrencyService(IAppDbContext db, IAuditWriter audit, IClock clock)
    {
        _db = db;
        _audit = audit;
        _clock = clock;
    }

    public Task<List<CurrencyRate>> RatesAsync(CancellationToken cancellationToken = default) =>
        _db.CurrencyRates.AsNoTracking()
            .OrderByDescending(r => r.IsActive).ThenBy(r => r.Code).ThenByDescending(r => r.EffectiveDate)
            .ToListAsync(cancellationToken);

    public async Task<Result<CurrencyRate>> SaveRateAsync(string code, string nameAr, decimal rate,
        DateOnly effectiveDate, CancellationToken cancellationToken = default)
    {
        code = (code ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length is < 2 or > 3)
            return Result.Failure<CurrencyRate>(new Error("currency.code", "كود العملة لازم يكون 2 أو 3 حروف"));
        if (rate <= 0m)
            return Result.Failure<CurrencyRate>(new Error("currency.rate", "سعر الصرف لازم يكون أكبر من صفر"));

        var existing = await _db.CurrencyRates
            .FirstOrDefaultAsync(r => r.Code == code && r.EffectiveDate == effectiveDate, cancellationToken);

        if (existing is not null)
        {
            var old = existing.Rate;
            existing.Rate = RoundingPolicy.Money(rate);
            existing.NameAr = string.IsNullOrWhiteSpace(nameAr) ? existing.NameAr : nameAr.Trim();
            existing.IsActive = true;
            await _db.SaveChangesAsync(cancellationToken);
            await _audit.WriteAsync("currency.rate.update", nameof(CurrencyRate), existing.Id.ToString(),
                oldValueJson: old.ToString(System.Globalization.CultureInfo.InvariantCulture),
                newValueJson: existing.Rate.ToString(System.Globalization.CultureInfo.InvariantCulture),
                cancellationToken: cancellationToken);
            return Result.Success(existing);
        }

        var created = new CurrencyRate
        {
            Code = code,
            NameAr = string.IsNullOrWhiteSpace(nameAr) ? code : nameAr.Trim(),
            Rate = RoundingPolicy.Money(rate),
            EffectiveDate = effectiveDate,
            IsActive = true,
            CreatedAt = _clock.UtcNow
        };
        _db.CurrencyRates.Add(created);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("currency.rate.create", nameof(CurrencyRate), created.Id.ToString(),
            newValueJson: $"{code}={created.Rate}", cancellationToken: cancellationToken);
        return Result.Success(created);
    }

    /// <summary>سعر العملة في تاريخ المستند؛ العملة الأساسية سعرها ١ دايمًا.</summary>
    public async Task<Result<decimal>> RateAsync(string? code, DateOnly date,
        CancellationToken cancellationToken = default)
    {
        if (CurrencyCodes.IsBase(code)) return Result.Success(1m);

        var normalized = code!.Trim().ToUpperInvariant();
        var rate = await _db.CurrencyRates.AsNoTracking()
            .Where(r => r.Code == normalized && r.IsActive && r.EffectiveDate <= date)
            .OrderByDescending(r => r.EffectiveDate).ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return rate is null
            ? Result.Failure<decimal>(new Error("currency.missing",
                $"مفيش سعر صرف مسجل للعملة {normalized} قبل {date:dd/MM/yyyy}"))
            : Result.Success(rate.Rate);
    }

    /// <summary>تحويل مبلغ بعملة أجنبية للعملة الأساسية بسعر المستند.</summary>
    public static decimal ToBase(decimal amount, decimal fxRate) => RoundingPolicy.Money(amount * fxRate);

    /// <summary>
    /// مبلغ المستند بالعملة الأساسية: <paramref name="baseAmount"/> المخزّن لو موجود،
    /// وإلا المبلغ × سعر الصرف. **القاعدة الوحيدة** لكل تجميع فلوس في البرنامج — أي مكان
    /// بيجمع <c>Total</c> بعملة المستند من غير الدالة دي بيخلط عملات بصمت.
    /// </summary>
    public static decimal BaseOf(decimal baseAmount, decimal documentAmount, decimal fxRate) =>
        baseAmount > 0m
            ? RoundingPolicy.Money(baseAmount)
            : ToBase(documentAmount, fxRate <= 0m ? 1m : fxRate);
}
