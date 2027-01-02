using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record InvoiceProfitRow(int InvoiceId, string Number, DateOnly Date, string Customer, decimal NetSales,
    decimal Cogs, decimal GrossProfit, bool CostRecorded = false)
{
    /// <summary>
    /// هامش الفاتورة. <c>null</c> لما التكلفة مش مرحّلة أو مفيش مبيعات صافية — مش صفر ومش ١٠٠٪:
    /// فاتورة تكلفتها ما اتسجلتش كانت بتطلع هامش ١٠٠٪ (ربح كامل) ودي كذبة.
    /// القاعدة في <see cref="MarginMath"/> ومحمد أقرّها في ٢ يناير ٢٠٢٧.
    /// </summary>
    public decimal? MarginPct => MarginMath.MarginPct(NetSales, Cogs, CostRecorded);
}

/// <summary>
/// تكلفة البضاعة المباعة على الفاتورة: كل سطر ليه صنف بيتكلّف بمتوسط التكلفة المرجّح (WAC)،
/// والمخزون بينقص بحركة بيع مربوطة بالفاتورة، والقيد بيتعمل مرة واحدة بس لكل فاتورة.
/// </summary>
public sealed class InvoiceCostingService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly SettingsService _settings;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public InvoiceCostingService(IAppDbContext db, JournalPostingService posting, SettingsService settings,
        IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _posting = posting;
        _settings = settings;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    /// <summary>هل الترحيل التلقائي للتكلفة مع الفاتورة مفعّل؟ (افتراضي: نعم)</summary>
    public Task<bool> AutoPostEnabledAsync(CancellationToken cancellationToken = default) =>
        _settings.GetBoolAsync(AdminSettingKeys.PostCogsOnInvoice, true, cancellationToken);

    /// <summary>ترحيل تكلفة فاتورة بيع من WAC. بيتنادى مع إصدار الفاتورة، ومأمون لو اتنادى مرتين.</summary>
    public async Task<Result<decimal>> PostSaleCostAsync(int invoiceId, CancellationToken cancellationToken = default)
    {
        var invoice = await _db.Invoices.Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null) return Result.Failure<decimal>(new Error("cogs.invoice", "الفاتورة غير موجودة"));
        if (invoice.IsDeleted || invoice.Status == InvoiceStatus.Cancelled)
            return Result.Failure<decimal>(new Error("cogs.cancelled", "الفاتورة ملغاة أو محذوفة"));
        if (invoice.CogsPosted) return Result.Success(invoice.CogsAmount);

        var itemLines = invoice.Lines.Where(l => l.ItemId is not null && l.Qty > 0m).ToList();
        if (itemLines.Count == 0) return Result.Success(0m);

        var itemIds = itemLines.Select(l => l.ItemId!.Value).Distinct().ToList();
        var items = await _db.Items.Where(i => itemIds.Contains(i.Id)).ToListAsync(cancellationToken);

        var cogsId = await _posting.ResolveAccountIdAsync(AccountKeys.CostOfGoodsSold, cancellationToken);
        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        if (cogsId is null || inventoryId is null)
            return Result.Failure<decimal>(new Error("cogs.mapping", "ربط حسابات التكلفة والمخزون غير مكتمل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var total = 0m;
        foreach (var line in itemLines)
        {
            var item = items.FirstOrDefault(i => i.Id == line.ItemId!.Value);
            if (item is null) continue;

            var unitCost = RoundingPolicy.Money(item.AvgCost);
            var cost = RoundingPolicy.Money(line.Qty * unitCost);
            if (cost <= 0m) continue;
            total = RoundingPolicy.Money(total + cost);

            // خروج البضاعة من المخزن: بيخصم من أول مخزن فيه رصيد كافي، ولو مفيش رصيد بيسجّل التكلفة بس.
            // الترتيب في الذاكرة: Qty مخزّن نص على SQLite فترتيب SQL بيطلع أبجدي.
            var balances = (await _db.StockBalances
                    .Where(b => b.ItemId == item.Id && b.Qty > 0m)
                    .ToListAsync(cancellationToken))
                .OrderByDescending(b => b.Qty).ThenBy(b => b.Id)
                .ToList();

            var remaining = line.Qty;
            foreach (var balance in balances)
            {
                if (remaining <= 0m) break;
                var take = Math.Min(balance.Qty, remaining);
                balance.Qty = RoundingPolicy.Quantity(balance.Qty - take);
                balance.UpdatedAt = _clock.UtcNow;
                remaining = RoundingPolicy.Quantity(remaining - take);

                _db.StockMovements.Add(new StockMovement
                {
                    ItemId = item.Id,
                    WarehouseId = balance.WarehouseId,
                    MovementType = "sale",
                    Qty = RoundingPolicy.Quantity(-take),
                    UnitCost = unitCost,
                    TotalCost = RoundingPolicy.Money(take * unitCost),
                    ReferenceType = nameof(Invoice),
                    ReferenceId = invoice.Id,
                    Reason = $"بيع على الفاتورة {invoice.InvoiceNumber}",
                    CreatedAt = _clock.UtcNow,
                    CreatedByUserId = _currentUser.UserId
                });
            }
        }

        if (total <= 0m)
        {
            // مفيش تكلفة اترحّلت: الفاتورة بتفضل «ناقصة تكلفة» لحد ما متوسط تكلفة الأصناف يتسجل.
            // قبل كده كانت بتتحط CogsPosted = true هنا، فبتختفي من MissingCostInvoicesAsync
            // ومحدش يقدر يصلّحها بعدين — صفر اتقفل بدل ما يفضل سؤال مفتوح.
            await transaction.RollbackAsync(cancellationToken);
            return Result.Success(0m);
        }

        // مركز تكلفة القسم: التكلفة تتسجل على قسم الفاتورة عشان أرباح الأقسام تتجمّع من المحاسبة.
        var lineJobId = invoice.Lines.Select(l => l.PrintingJobId).FirstOrDefault(id => id is not null);
        var lineOrderId = invoice.Lines.Select(l => l.ProductionOrderId).FirstOrDefault(id => id is not null);
        var departmentCostCenterId = await DepartmentCostCenters.ResolveAsync(_db,
            invoice.ProductionOrderId ?? lineOrderId, invoice.PrintingJobId ?? lineJobId,
            cancellationToken: cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(invoice.InvoiceDate, new[]
        {
            new JournalLineRequest(cogsId.Value, total, 0m, departmentCostCenterId, $"تكلفة فاتورة {invoice.InvoiceNumber}"),
            new JournalLineRequest(inventoryId.Value, 0m, total, null, $"خروج مخزون فاتورة {invoice.InvoiceNumber}")
        }, "system", $"تكلفة البضاعة المباعة - {invoice.InvoiceNumber}", nameof(Invoice), invoice.Id),
            cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<decimal>(posted.Error);
        }

        invoice.CogsAmount = total;
        invoice.CogsPosted = true;
        invoice.CogsJournalEntryId = posted.Value.Id;
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("invoice.cogs", nameof(Invoice), invoice.Id.ToString(),
            newValueJson: $"cogs={total}", cancellationToken: cancellationToken);

        return Result.Success(total);
    }

    /// <summary>ربح إجمالي بالفاتورة: صافي البيع ناقص التكلفة المرحّلة، والنسبة.</summary>
    public async Task<List<InvoiceProfitRow>> GrossProfitAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var rows = await (
            from invoice in _db.Invoices.AsNoTracking()
            join customer in _db.Customers.AsNoTracking() on invoice.CustomerId equals customer.Id
            where !invoice.IsDeleted && invoice.Status != InvoiceStatus.Cancelled
                  && invoice.InvoiceDate >= fromDate && invoice.InvoiceDate <= toDate
            orderby invoice.InvoiceDate, invoice.Id
            select new
            {
                invoice.Id, invoice.InvoiceNumber, invoice.InvoiceDate, customer.Name, invoice.Subtotal,
                invoice.DiscountAmount, invoice.AdditionAmount, invoice.CogsAmount, invoice.CogsPosted,
                invoice.BaseTotal, invoice.FxRate
            }).ToListAsync(cancellationToken);

        return rows.Select(r =>
        {
            // Subtotal صافي بعد الخصم؛ خصمه تاني كان بيقلّل إيراد الفاتورة في ربحية الفواتير.
            // والإيراد بالعملة الأساسية: تكلفة البضاعة (CogsAmount) جاية من WAC بالجنيه، فمقارنتها
            // بإيراد بعملة الفاتورة كانت بتطلّع ربح/خسارة مختلقة على أي فاتورة بعملة أجنبية.
            var net = RoundingPolicy.Money(CurrencyService.BaseOf(r.BaseTotal, r.Subtotal + r.AdditionAmount, r.FxRate));
            var cogs = RoundingPolicy.Money(r.CogsAmount);
            return new InvoiceProfitRow(r.Id, r.InvoiceNumber, r.InvoiceDate, r.Name, net, cogs,
                RoundingPolicy.Money(net - cogs), r.CogsPosted);
        }).ToList();
    }

    /// <summary>فواتير بيع من غير قيد تكلفة — للفحص قبل إقفال الشهر.</summary>
    public async Task<List<(int Id, string Number, DateOnly Date)>> MissingCostInvoicesAsync(DateOnly fromDate,
        DateOnly toDate, CancellationToken cancellationToken = default)
    {
        var rows = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != InvoiceStatus.Cancelled && !i.CogsPosted
                        && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate
                        && i.Lines.Any(l => l.ItemId != null && l.Qty > 0m))
            .OrderBy(i => i.InvoiceDate)
            .Select(i => new { i.Id, i.InvoiceNumber, i.InvoiceDate })
            .ToListAsync(cancellationToken);

        return rows.Select(r => (r.Id, r.InvoiceNumber, r.InvoiceDate)).ToList();
    }
}
