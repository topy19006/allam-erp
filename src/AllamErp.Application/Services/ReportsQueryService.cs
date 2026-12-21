using AllamErp.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record ReportCard(string Key, string ScreenKey, string Title, string Description, string Icon,
    string Department, string Format, int Records, DateOnly? LastData);

public sealed record ReportsBoard(IReadOnlyList<ReportCard> Cards, DateTime DataAsOf);

/// <summary>
/// The reports hub: one card per module with the real number of records behind it and the date of the
/// newest one, so the screen never shows a figure that is not in the database.
/// </summary>
public sealed class ReportsQueryService
{
    private readonly IAppDbContext _db;
    private readonly AllamErp.Shared.IClock _clock;

    public ReportsQueryService(IAppDbContext db, AllamErp.Shared.IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<ReportsBoard> LoadAsync(CancellationToken cancellationToken = default)
    {
        var invoices = await _db.Invoices.Where(x => !x.IsDeleted).CountAsync(cancellationToken);
        var lastInvoice = await _db.Invoices.Where(x => !x.IsDeleted)
            .OrderByDescending(x => x.InvoiceDate).Select(x => (DateOnly?)x.InvoiceDate).FirstOrDefaultAsync(cancellationToken);

        var movements = await _db.StockMovements.CountAsync(cancellationToken);
        var lastMovement = await _db.StockMovements
            .OrderByDescending(x => x.CreatedAt).Select(x => (DateTime?)x.CreatedAt).FirstOrDefaultAsync(cancellationToken);

        var orders = await _db.ProductionOrders.Where(x => !x.IsDeleted).CountAsync(cancellationToken);
        var lastOrder = await _db.ProductionOrders.Where(x => !x.IsDeleted)
            .OrderByDescending(x => x.OrderDate).Select(x => (DateOnly?)x.OrderDate).FirstOrDefaultAsync(cancellationToken);

        var logs = await _db.ProductionLogs.CountAsync(cancellationToken);
        var lastLog = await _db.ProductionLogs
            .OrderByDescending(x => x.WorkDate).Select(x => (DateOnly?)x.WorkDate).FirstOrDefaultAsync(cancellationToken);

        var purchases = await _db.PurchaseOrders.Where(x => !x.IsDeleted).CountAsync(cancellationToken);
        var lastPurchase = await _db.PurchaseOrders.Where(x => !x.IsDeleted)
            .OrderByDescending(x => x.OrderDate).Select(x => (DateOnly?)x.OrderDate).FirstOrDefaultAsync(cancellationToken);

        var entries = await _db.JournalEntries.CountAsync(cancellationToken);
        var lastEntry = await _db.JournalEntries
            .OrderByDescending(x => x.EntryDate).Select(x => (DateOnly?)x.EntryDate).FirstOrDefaultAsync(cancellationToken);

        var cards = new List<ReportCard>
        {
            new("sales", "Sales", "المبيعات والعملاء", "فواتير الفترة وأعمار الديون لكل عميل", "\uE8A1",
                "المبيعات", "PDF", invoices, lastInvoice),
            new("stock", "Items", "حركة المخزون", "الوارد والمنصرف والرصيد لكل صنف ومخزن", "\uE7B8",
                "المخزون", "Excel", movements, lastMovement is { } m ? DateOnly.FromDateTime(m) : null),
            new("production", "Production", "تقرير الإنتاج", "الكميات المنتجة والتالف لكل مرحلة وخط إنتاج", "\uE9D2",
                "الإنتاج", "PDF", orders, lastOrder),
            new("cost", "ProductionLog", "تكلفة التشغيل", "تكلفة القطعة الواحدة لكل أمر وربحيته", "\uE9D9",
                "الإنتاج", "Excel", logs, lastLog),
            new("purchases", "Purchases", "المشتريات والموردين", "أوامر الشراء والمستحقات لكل مورد", "\uE7BF",
                "المشتريات", "PDF", purchases, lastPurchase),
            new("trial", "Accounting", "ميزان المراجعة", "أرصدة الحسابات مدين ودائن حتى تاريخ الإقفال", "\uE9F9",
                "الحسابات", "Excel", entries, lastEntry)
        };

        return new ReportsBoard(cards, DateTime.Now);
    }
}
