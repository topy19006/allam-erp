using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

public sealed record BarcodeHit(string Kind, int Id, string Code, string Title, string Detail, decimal? Price, decimal? OnHand)
{
    public string ScanMessage => $"{Title} — {Detail}";
}

/// <summary>
/// بند ١٨٨: قارئ الباركود (USB) — أي كود بيتحوّل لصنف أو أمر أو فاتورة أو موظف،
/// والقارئ بيبعت الكود + Enter زي الكيبورد، فالتحقق هنا مش في الشاشة.
/// </summary>
public sealed class BarcodeLookupService
{
    private readonly IAppDbContext _db;

    public BarcodeLookupService(IAppDbContext db) => _db = db;

    public async Task<BarcodeHit?> ResolveAsync(string code, string? context = null,
        CancellationToken cancellationToken = default)
    {
        var value = (code ?? string.Empty).Trim();
        if (value.Length == 0) return null;

        // الأصناف أولًا: الـSKU أو الباركود المطبوع عليه.
        var item = await _db.Items.AsNoTracking()
            .FirstOrDefaultAsync(i => !i.IsDeleted && (i.Sku == value || i.Name == value), cancellationToken);
        if (item is not null)
        {
            var onHand = await _db.StockBalances.Where(b => b.ItemId == item.Id)
                .SumAsync(b => (decimal?)b.Qty, cancellationToken) ?? 0m;
            return new BarcodeHit("item", item.Id, item.Sku, item.Name,
                $"متاح {onHand:0.##} {item.BaseUnit ?? "وحدة"} · سعر {(item.SalePrice).ToString("N2", CultureInfo.InvariantCulture)}", item.SalePrice, onHand);
        }

        if (context is "order" or null)
        {
            var order = await _db.ProductionOrders.AsNoTracking()
                .FirstOrDefaultAsync(o => !o.IsDeleted && o.OrderNumber == value, cancellationToken);
            if (order is not null)
                return new BarcodeHit("order", order.Id, order.OrderNumber, order.ProductName ?? "أمر إنتاج",
                    $"{order.Qty} قطعة · مستحق {order.DueDate:dd/MM/yyyy}", order.SalePrice, null);
        }

        if (context is "invoice" or null)
        {
            var invoice = await _db.Invoices.AsNoTracking()
                .FirstOrDefaultAsync(i => !i.IsDeleted && i.InvoiceNumber == value, cancellationToken);
            if (invoice is not null)
                return new BarcodeHit("invoice", invoice.Id, invoice.InvoiceNumber, "فاتورة",
                    $"{(invoice.Total).ToString("N2", CultureInfo.InvariantCulture)} ج.م · {invoice.InvoiceDate:dd/MM/yyyy}", invoice.Total, null);
        }

        if (context is "employee" or null)
        {
            var employee = await _db.Employees.AsNoTracking()
                .FirstOrDefaultAsync(e => !e.IsDeleted && (e.Code == value || e.NationalId == value), cancellationToken);
            if (employee is not null)
                return new BarcodeHit("employee", employee.Id, employee.Code, employee.FullName,
                    employee.JobTitle, null, null);
        }

        var job = await _db.PrintingJobs.AsNoTracking()
            .FirstOrDefaultAsync(j => !j.IsDeleted && j.JobNumber == value, cancellationToken);
        if (job is not null)
            return new BarcodeHit("job", job.Id, job.JobNumber, job.DesignName ?? "أمر طباعة",
                $"{job.QtyRequired} قطعة · {job.Status}", job.SalePricePerPiece, null);

        return null;
    }

    /// <summary>الكود اللي بيتطبع على الملصق: SKU الصنف نفسه.</summary>
    public async Task<string?> LabelCodeAsync(string kind, int id, CancellationToken cancellationToken = default) =>
        kind switch
        {
            "item" => await _db.Items.Where(i => i.Id == id).Select(i => i.Sku).FirstOrDefaultAsync(cancellationToken),
            "order" => await _db.ProductionOrders.Where(o => o.Id == id).Select(o => o.OrderNumber)
                .FirstOrDefaultAsync(cancellationToken),
            "invoice" => await _db.Invoices.Where(i => i.Id == id).Select(i => i.InvoiceNumber)
                .FirstOrDefaultAsync(cancellationToken),
            "job" => await _db.PrintingJobs.Where(j => j.Id == id).Select(j => j.JobNumber)
                .FirstOrDefaultAsync(cancellationToken),
            _ => null
        };
}
