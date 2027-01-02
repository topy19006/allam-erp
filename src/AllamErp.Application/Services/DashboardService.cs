using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record DashboardKpis(decimal StockValue, decimal MonthSales, int LateOrders, int OpenOrders,
    int ItemsBelowMinimum, IReadOnlyList<double> SalesSpark, IReadOnlyList<double> OrdersSpark);

public sealed record AttentionRow(string Document, string Party, string Issue, string? DueDate, string Status,
    string StatusTone);

public sealed record ProductionDay(string Day, int Qty, string DateLabel);

/// <summary>
/// صنف تحت الحد الأدنى في لوحة الرئيسية. <paramref name="Status"/> اسم الحالة من
/// <see cref="ItemStockStatus"/> نفسه (مش كلمة تانية للشاشة دي)، و<paramref name="Coverage"/>
/// نسبة الرصيد من الحد الأدنى — رقم، مش كلمة حالة.
/// </summary>
public sealed record ShortageRow(string Item, string Detail, string Status, string Tone, string Coverage);

/// <summary>صف رصيد مخزن بعد ربطه بصنفه: الكمية والحد الأدنى والاسم والتكلفة اللي بيتحسب بيها.</summary>
internal sealed record StockRow(decimal Qty, decimal MinQty, string Name, decimal UnitCost);

public sealed record ActiveOrderRow(string Document, string Customer, string Product, int Qty, string Stage,
    string Due, string Status, string Tone);

public sealed record OrderTotals(int Orders, int Customers, int Qty, decimal Value);

/// <summary>صف «أحدث الفواتير» في الرئيسية: رقم الفاتورة وعميلها ومبلغها وحالتها.</summary>
public sealed record RecentInvoiceRow(string Number, string Customer, string Amount, string Status, string Tone);

public sealed record DashboardSnapshot(DashboardKpis Kpis, IReadOnlyList<ActiveOrderRow> Orders,
    OrderTotals Totals, IReadOnlyList<ProductionDay> ProductionWeek, IReadOnlyList<ShortageRow> Shortages,
    int AttentionTotal, IReadOnlyList<RecentInvoiceRow> RecentInvoices, int InvoiceCount, decimal InvoiceTotal);

/// <summary>Read model for the dashboard: indicators, active orders, weekly production and shortages.</summary>
public sealed class DashboardService
{
    private readonly IAppDbContext _db;
    private readonly AllamErp.Shared.IClock _clock;

    public DashboardService(IAppDbContext db, AllamErp.Shared.IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <param name="openOverdueInvoices">
    /// عدد الفواتير المفتوحة المستحقة لو الشاشة حسبته بالفعل في نفس التحميل
    /// (<see cref="HomeInsightsService.LoadOverviewAsync"/> بترجّعه في HomeOverview.OpenOverdueInvoices).
    /// وقتها بنستخدمه بدل ما نعيد نفس حساب دفتر التحصيل — الرقم واحد بالحرف، والحساب
    /// ده لوحده بياخد ~٣٠٠ مللي على قاعدة مصنع.
    /// </param>
    public async Task<DashboardSnapshot> LoadAsync(int? openOverdueInvoices = null,
        CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var weekStart = today.AddDays(-6);

        // الأرصدة والأصناف في استعلامين خفيفين والربط في الذاكرة، بدل join بخمسة أعمدة على
        // كل صفوف المخازن (٢٠ ألف صنف × ٧ مخازن = ١٤٠ ألف صف، وكل decimal بيتفك من نص).
        // نفس الأعمدة ونفس الناتج بالحرف — بس الصفوف أخف والـjoin مش في القاعدة.
        var stockBalances = await _db.StockBalances
            .Select(b => new { b.ItemId, b.Qty, b.AvgCost })
            .ToListAsync(cancellationToken);
        var stockItems = await _db.Items
            .Select(i => new { i.Id, i.AvgCost, i.MinQty, i.Name })
            .ToListAsync(cancellationToken);
        var stockItemById = new Dictionary<int, (decimal AvgCost, decimal MinQty, string Name)>(stockItems.Count);
        foreach (var item in stockItems) stockItemById[item.Id] = (item.AvgCost, item.MinQty, item.Name);

        var stockRows = new List<StockRow>(stockBalances.Count);
        foreach (var balance in stockBalances)
        {
            // صنف مش موجود في القايمة (اتحذف) بيتخطى — نفس اللي الـjoin كان بيعمله.
            if (!stockItemById.TryGetValue(balance.ItemId, out var item)) continue;
            stockRows.Add(new StockRow(balance.Qty, item.MinQty, item.Name, balance.AvgCost ?? item.AvgCost));
        }

        var stockValue = RoundingPolicy.Money(stockRows.Sum(r => r.Qty * r.UnitCost));
        var belowMinimum = stockRows.Count(r => r.MinQty > 0 && r.Qty < r.MinQty);

        // «مبيعات الشهر» بنفس قاعدة القيد اللي بيرحّل الفاتورة: الأساس + الإضافات قبل الضريبة،
        // وبالعملة الأساسية (× سعر الصرف). قبل كده كان بيجمع `Total`، فكان بيشمل الضريبة
        // وفواتير العملة الأجنبية كانت بتتحسب بعملتها هي — يعني رقم الرئيسية غير رقم إيراد الدفتر.
        var monthInvoices = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= monthStart && i.InvoiceDate <= today)
            .Select(i => new { i.Subtotal, i.AdditionAmount, i.FxRate })
            .ToListAsync(cancellationToken);
        var monthSales = monthInvoices.Sum(i => RevenueBase(i.Subtotal, i.AdditionAmount, i.FxRate));

        // التعريف الوحيد لـ«الأمر المقفول» في ProductionLate — قبل كده كانت الشاشة دي بتعتبر
        // completed مقفول (فتخفي أوامر خلصت مراحلها ولسه متسلّمتش) ومش عارفة closed (فتعدّه مفتوح).
        // و«متأخر» مش «مقفول»: الأمر اللي الإنتاج خلص فيه (completed) لسه مفتوح — بيتسلّم ويتقفل —
        // بس مش متأخر. التعريفين منفصلين في ProductionLate.
        var openStatuses = AllamErp.Domain.Calculators.ProductionLate.ClosedStatuses;
        var doneStatuses = AllamErp.Domain.Calculators.ProductionLate.ProductionDoneStatuses;

        var openOrders = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && !openStatuses.Contains(o.Status), cancellationToken);

        var lateOrders = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && o.DueDate < today && !doneStatuses.Contains(o.Status), cancellationToken);

        var active = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && !openStatuses.Contains(o.Status))
            .OrderBy(o => o.DueDate)
            .Take(5)
            .ToListAsync(cancellationToken);

        // عميل واحد لكل أمر = ٥ رحلات لقاعدة البيانات في أول شاشة بتتفتح.
        // استعلام واحد لأسماء العملاء كلهم.
        var customerIds = active.Select(o => o.CustomerId).Distinct().ToList();
        var customerNames = await _db.Customers
            .Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name })
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var orders = new List<ActiveOrderRow>();
        foreach (var order in active)
        {
            customerNames.TryGetValue(order.CustomerId, out var customer);
            var stage = order.Department == "printing" ? "طباعة" : "خياطة";
            // الأمر اللي الإنتاج خلص فيه مش «متأخر» — هو «خلص» ومستني تسليم (ولسه مفتوح).
            var productionDone = AllamErp.Domain.Calculators.ProductionLate.IsProductionDone(order.Status);
            var late = order.DueDate < today && !productionDone;
            var tone = late ? "danger"
                : order.Status is "paused" or "onhold" ? "warning" : "info";
            var statusText = late ? "متأخر"
                : productionDone ? "خلص — مستني تسليم"
                : order.Status is "paused" or "onhold" ? "متوقف" : "قيد التنفيذ";
            orders.Add(new ActiveOrderRow(order.OrderNumber, customer ?? "-",
                string.IsNullOrWhiteSpace(order.ProductName) ? "—" : order.ProductName!,
                order.Qty, stage, order.DueDate.ToString("dd/MM/yyyy"), statusText, tone));
        }

        var allActive = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && !openStatuses.Contains(o.Status))
            .Select(o => new { o.CustomerId, o.Qty, o.SalePrice })
            .ToListAsync(cancellationToken);

        var totals = new OrderTotals(allActive.Count, allActive.Select(o => o.CustomerId).Distinct().Count(),
            allActive.Sum(o => o.Qty), RoundingPolicy.Money(allActive.Sum(o => o.Qty * o.SalePrice)));

        var logs = await _db.ProductionLogs
            .Where(l => l.WorkDate >= weekStart && l.WorkDate <= today)
            .GroupBy(l => l.WorkDate)
            .Select(g => new { Day = g.Key, Qty = g.Sum(x => x.QtyGood) })
            .ToListAsync(cancellationToken);

        var salesByDay = (await _db.Invoices
                .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= weekStart
                            && i.InvoiceDate <= today)
                .Select(i => new { i.InvoiceDate, i.Subtotal, i.AdditionAmount, i.FxRate })
                .ToListAsync(cancellationToken))
            .GroupBy(i => i.InvoiceDate)
            .Select(g => new
            {
                Day = g.Key,
                Total = g.Sum(x => RevenueBase(x.Subtotal, x.AdditionAmount, x.FxRate))
            })
            .ToList();

        var createdByDay = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.OrderDate >= weekStart && o.OrderDate <= today)
            .GroupBy(o => o.OrderDate)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var productionWeek = new List<ProductionDay>();
        var salesSpark = new List<double>();
        var ordersSpark = new List<double>();
        var culture = new System.Globalization.CultureInfo("ar-EG");
        for (var i = 6; i >= 0; i--)
        {
            var day = today.AddDays(-i);
            var qty = logs.FirstOrDefault(l => l.Day == day)?.Qty ?? 0;
            productionWeek.Add(new ProductionDay(day.ToString("dddd", culture), qty, day.ToString("dd/MM")));
            salesSpark.Add((double)(salesByDay.FirstOrDefault(x => x.Day == day)?.Total ?? 0m));
            ordersSpark.Add(createdByDay.FirstOrDefault(x => x.Day == day)?.Count ?? 0);
        }

        var shortages = stockRows
            .Where(r => r.MinQty > 0 && r.Qty < r.MinQty)
            .OrderBy(r => r.Qty / r.MinQty)
            .Take(5)
            .Select(r => new ShortageRow(r.Name,
                $"متاح {r.Qty:0.##} — الحد الأدنى {r.MinQty:0.##}",
                // الحالة من التعريف الواحد، ومستوى التنبيه من الحالة نفسها — مش كلمة حالة
                // تانية للرسم البياني، عشان الكارت والشاشة مايقولوش حاجتين مختلفين.
                ItemStockStatus.Label(r.Qty, r.MinQty),
                ItemStockStatus.Of(r.Qty, r.MinQty) == ItemStockState.OutOfStock ? "danger" : "warning",
                $"{Math.Round(r.Qty / r.MinQty * 100m, MidpointRounding.AwayFromZero):0}% من الحد الأدنى"))
            .ToList();

        // المتأخرات بنفس مصدر باقي الشاشات (`InvoicePaymentLedger`): المتبقي بعد الدفعات
        // وسندات القبض والإشعارات الدائنة. قبل كده كانت الرئيسية بتعدّ `Total - PaidAmount`،
        // فكانت بتعدّ فواتير مسددة بسند قبض أو بإشعار دائن على إنها متأخرة.
        // عدد بس — الرئيسية مش بتعرض الفواتير، فمش محتاجة يتبني لها ١٥٠ ألف كائن.
        var overdueCount = openOverdueInvoices ?? await InvoicePaymentLedger.CountOpenInvoicesAsync(_db, today,
            cancellationToken, dueBefore: today);
        var attentionTotal = lateOrders + belowMinimum + overdueCount;

        var kpis = new DashboardKpis(stockValue, RoundingPolicy.Money(monthSales), lateOrders, openOrders,
            belowMinimum, salesSpark, ordersSpark);

        // كارت «أحدث الفواتير»: فواتير فعلية (رقم INV-) مش أوامر تشغيل.
        // الملغية مستثناة — الفاتورة الملغية مش «أحدث فاتورة».
        var recentInvoiceSource = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled")
            .OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.Id)
            .Take(5)
            .GroupJoin(_db.Customers, i => i.CustomerId, c => c.Id, (i, cs) => new { Invoice = i, Customers = cs })
            .SelectMany(x => x.Customers.DefaultIfEmpty(), (x, c) => new
            {
                x.Invoice.InvoiceNumber,
                Customer = c != null ? c.Name : "—",
                x.Invoice.Total,
                x.Invoice.Status,
                x.Invoice.DueDate,
                x.Invoice.InvoiceDate
            })
            .ToListAsync(cancellationToken);

        var invoiceCount = await _db.Invoices
            .CountAsync(i => !i.IsDeleted && i.Status != "cancelled", cancellationToken);

        var recentInvoices = recentInvoiceSource.Select(x =>
        {
            var key = (x.Status ?? string.Empty).ToLowerInvariant();
            var status = key switch
            {
                "draft" => "مسودة",
                "issued" => "مُصدرة",
                "partially_paid" => "مدفوعة جزئيًا",
                "paid" => "مدفوعة",
                _ => "مفتوحة"
            };
            var tone = key switch
            {
                "draft" => "neutral",
                "issued" => "info",
                "partially_paid" => "warning",
                "paid" => "success",
                _ => (x.DueDate ?? x.InvoiceDate) < today ? "danger" : "info"
            };
            return new RecentInvoiceRow(x.InvoiceNumber,
                string.IsNullOrWhiteSpace(x.Customer) ? "—" : x.Customer!,
                RoundingPolicy.Money(x.Total).ToString("N2", System.Globalization.CultureInfo.InvariantCulture),
                status, tone);
        }).ToList();

        return new DashboardSnapshot(kpis, orders, totals, productionWeek, shortages, attentionTotal,
            recentInvoices, invoiceCount, RoundingPolicy.Money(recentInvoiceSource.Sum(x => x.Total)));
    }

    /// <summary>إيراد الفاتورة بالعملة الأساسية: (الأساس + الإضافات) × سعر الصرف — نفس حساب القيد.</summary>
    private static decimal RevenueBase(decimal subtotal, decimal addition, decimal fxRate)
    {
        var fx = fxRate <= 0m ? 1m : fxRate;
        return RoundingPolicy.Money((subtotal + addition) * fx);
    }
}
