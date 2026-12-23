using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record WhtCertificateRow(int Id, string Number, DateOnly Date, int SupplierId, string SupplierName,
    string? TaxNumber, decimal GrossAmount, decimal RatePct, decimal WhtAmount, string? VoucherNumber);

public sealed record WhtSummaryRow(int SupplierId, string SupplierName, decimal GrossAmount, decimal WhtAmount);

/// <summary>
/// ضريبة الخصم والإضافة على الموردين: نسبة لكل مورد، احتساب آلي عند السداد،
/// وشهادة خصم مرقّمة قابلة للطباعة، وملخص شهري للموردين.
/// </summary>
public sealed class WhtService
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;

    public WhtService(IAppDbContext db, IAuditWriter audit)
    {
        _db = db;
        _audit = audit;
    }

    /// <summary>نسبة الخصم المسجلة على المورد (صفر لو مش مطبقة).</summary>
    public async Task<decimal> RateAsync(int supplierId, CancellationToken cancellationToken = default)
    {
        var supplier = await _db.Suppliers.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == supplierId, cancellationToken);
        if (supplier is null || !supplier.WhtApplicable) return 0m;
        return Math.Clamp(supplier.WhtRatePct, 0m, 100m);
    }

    public async Task<decimal> AmountAsync(int supplierId, decimal grossAmount,
        CancellationToken cancellationToken = default)
    {
        var rate = await RateAsync(supplierId, cancellationToken);
        return rate <= 0m || grossAmount <= 0m ? 0m : RoundingPolicy.Money(grossAmount * rate / 100m);
    }

    public async Task<Result<Supplier>> SetSupplierRateAsync(int supplierId, decimal ratePct, bool applicable,
        CancellationToken cancellationToken = default)
    {
        if (ratePct < 0m || ratePct > 100m)
            return Result.Failure<Supplier>(new Error("wht.rate", "نسبة الخصم لازم تكون بين ٠ و١٠٠"));

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId, cancellationToken);
        if (supplier is null) return Result.Failure<Supplier>(new Error("wht.supplier", "المورد غير موجود"));

        var oldRate = supplier.WhtRatePct;
        var oldApplicable = supplier.WhtApplicable;
        supplier.WhtRatePct = RoundingPolicy.Percent(ratePct);
        supplier.WhtApplicable = applicable;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("wht.rate", nameof(Supplier), supplier.Id.ToString(),
            oldValueJson: $"{oldRate};{oldApplicable}", newValueJson: $"{supplier.WhtRatePct};{applicable}",
            cancellationToken: cancellationToken);
        return Result.Success(supplier);
    }

    public async Task<WhtCertificateRow?> CertificateAsync(int id, CancellationToken cancellationToken = default)
    {
        var rows = await (
            from certificate in _db.WhtCertificates.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on certificate.SupplierId equals supplier.Id
            join voucher in _db.Vouchers.AsNoTracking() on certificate.VoucherId equals (int?)voucher.Id into vouchers
            from voucher in vouchers.DefaultIfEmpty()
            where certificate.Id == id
            select new
            {
                certificate.Id, certificate.CertNumber, certificate.CertDate, certificate.SupplierId, supplier.Name,
                supplier.TaxRegNo, certificate.GrossAmount, certificate.RatePct, certificate.WhtAmount,
                VoucherNumber = voucher == null ? null : voucher.VoucherNumber
            }).ToListAsync(cancellationToken);

        return rows.Select(r => new WhtCertificateRow(r.Id, r.CertNumber, r.CertDate, r.SupplierId, r.Name,
            r.TaxRegNo, r.GrossAmount, r.RatePct, r.WhtAmount, r.VoucherNumber)).FirstOrDefault();
    }

    public async Task<List<WhtCertificateRow>> ListAsync(DateOnly fromDate, DateOnly toDate, int? supplierId,
        CancellationToken cancellationToken = default)
    {
        var query =
            from certificate in _db.WhtCertificates.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on certificate.SupplierId equals supplier.Id
            join voucher in _db.Vouchers.AsNoTracking() on certificate.VoucherId equals (int?)voucher.Id into vouchers
            from voucher in vouchers.DefaultIfEmpty()
            where certificate.CertDate >= fromDate && certificate.CertDate <= toDate
            select new
            {
                certificate.Id, certificate.CertNumber, certificate.CertDate, certificate.SupplierId, supplier.Name,
                supplier.TaxRegNo, certificate.GrossAmount, certificate.RatePct, certificate.WhtAmount,
                VoucherNumber = voucher == null ? null : voucher.VoucherNumber
            };

        if (supplierId is { } id) query = query.Where(r => r.SupplierId == id);

        var rows = await query.OrderBy(r => r.CertDate).ThenBy(r => r.Id).ToListAsync(cancellationToken);
        return rows.Select(r => new WhtCertificateRow(r.Id, r.CertNumber, r.CertDate, r.SupplierId, r.Name,
            r.TaxRegNo, r.GrossAmount, r.RatePct, r.WhtAmount, r.VoucherNumber)).ToList();
    }

    /// <summary>ملخص الخصم لكل مورد في فترة — الأساس اللي بيتقدم به إقرار الخصم.</summary>
    public async Task<List<WhtSummaryRow>> SummaryAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var rows = await (
            from certificate in _db.WhtCertificates.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on certificate.SupplierId equals supplier.Id
            where certificate.CertDate >= fromDate && certificate.CertDate <= toDate
            group certificate by new { supplier.Id, supplier.Name }
            into g
            select new
            {
                g.Key.Id, g.Key.Name,
                Gross = g.Sum(x => x.GrossAmount),
                Wht = g.Sum(x => x.WhtAmount)
            }).ToListAsync(cancellationToken);

        return rows.Select(r => new WhtSummaryRow(r.Id, r.Name, RoundingPolicy.Money(r.Gross),
            RoundingPolicy.Money(r.Wht))).ToList();
    }
}
