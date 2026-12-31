using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services.Insights;

/// <summary>
/// تقارير القسم ٩: لوحة المالك، توقع الكاش، أعمار ديون الموردين، التكلفة الفعلية للقطعة،
/// الالتزام بالتسليم، استهلاك الخامات، الخطط مقابل التنفيذ، أداء الأقسام، الأصناف الأكثر ربحًا،
/// فقد المبيعات، الشراء مقابل الاستهلاك، مقارنة سنة بسنة، ومؤشرات الورشة اليومية.
/// كل الحسابات من الحركة الفعلية (فواتير، صرف خامات، سجل إنتاج، دفعات) مش من أرقام مكتوبة.
/// </summary>
public sealed partial class ReportsInsightsService
{
    private static readonly string[] ClosedOrderStatuses = { "completed", "delivered", "cancelled", "closed" };

    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public ReportsInsightsService(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    // ================= بند ١٥٥: لوحة المالك في صفحة واحدة =================

    /// <summary>
    /// أرقام التقرير الإداري الشهري بس (مبيعات/تحصيل/مخزون/ربح إجمالي) — بدون ما نبني
    /// لوحة المالك كاملة (١٠ تجميعات + أوامر متأخرة) عشان نستخدم منها أربع أرقام.
    /// </summary>
    public async Task<ManagementKpis> ManagementKpisAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var sales = await SumInvoicesAsync(from, to, cancellationToken);
        var collections = await SumCollectionsAsync(from, to, cancellationToken);
        var stock = await StockValueAsync(cancellationToken);
        // الربح على نفس أساس المبيعات (الفواتير) — مش من القيود، عشان الصفين ما يبقوش من مصدرين.
        var (profit, _) = await InvoiceProfitAsync(from, to, cancellationToken);
        return new ManagementKpis(sales, collections, stock, profit);
    }

    public async Task<OwnerDashboard> OwnerDashboardAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var prevMonthStart = monthStart.AddMonths(-1);
        var prevMonthEnd = monthStart.AddDays(-1);
        var daysIntoMonth = today.DayNumber - monthStart.DayNumber;
        var prevSameDay = prevMonthStart.AddDays(Math.Min(daysIntoMonth, prevMonthEnd.DayNumber - prevMonthStart.DayNumber));

        var sales = await SumInvoicesAsync(monthStart, today, cancellationToken);
        var prevSales = await SumInvoicesAsync(prevMonthStart, prevSameDay, cancellationToken);
        var collections = await SumCollectionsAsync(monthStart, today, cancellationToken);
        var prevCollections = await SumCollectionsAsync(prevMonthStart, prevSameDay, cancellationToken);


        // الاتنين من لقطة واحدة: تحميل ١٥٠ ألف فاتورة ودفعاتها مرتين كان بيكلف ١.٨ ثانية.
        var (receivables, prevReceivables) = await ReceivablesForTwoDatesAsync(today, prevMonthEnd, cancellationToken);
        var payables = await PayablesAsync(cancellationToken);
        var stockValue = await StockValueAsync(cancellationToken);

        var lateOrders = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.DueDate < today && !ClosedOrderStatuses.Contains(o.Status))
            .OrderBy(o => o.DueDate)
            .ToListAsync(cancellationToken);

        var (grossProfit, _) = await InvoiceProfitAsync(monthStart, today, cancellationToken);
        var (prevGrossProfit, _) = await InvoiceProfitAsync(prevMonthStart, prevSameDay, cancellationToken);

        var numbers = new List<OwnerNumber>
        {
            new("sales", "مبيعات الشهر", RoundingPolicy.Money(sales), RoundingPolicy.Money(prevSales)),
            new("collections", "التحصيل", RoundingPolicy.Money(collections), RoundingPolicy.Money(prevCollections)),
            new("receivables", "المستحق على العملاء", RoundingPolicy.Money(receivables), RoundingPolicy.Money(prevReceivables),
                "ج.م", HigherIsBetter: false),
            new("payables", "المستحق للموردين", RoundingPolicy.Money(payables), RoundingPolicy.Money(payables), "ج.م",
                HigherIsBetter: false),
            new("stock", "قيمة المخزون", RoundingPolicy.Money(stockValue), RoundingPolicy.Money(stockValue)),
            new("lateOrders", "أوامر متأخرة", lateOrders.Count, lateOrders.Count, "أمر", HigherIsBetter: false),
            new("profit", "ربح إجمالي", RoundingPolicy.Money(grossProfit), RoundingPolicy.Money(prevGrossProfit))
        };

        var lateRows = new List<OwnerOrderRow>();
        if (lateOrders.Count > 0)
        {
            var ids = lateOrders.Take(10).Select(o => o.CustomerId).Distinct().ToList();
            var names = await _db.Customers.Where(c => ids.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
            lateRows.AddRange(lateOrders.Take(10).Select(o => new OwnerOrderRow(o.OrderNumber,
                names.TryGetValue(o.CustomerId, out var name) ? name : "—", o.Qty, o.DueDate,
                today.DayNumber - o.DueDate.DayNumber)));
        }

        var alerts = new List<OwnerAlertRow>();
        if (lateOrders.Count > 0)
            alerts.Add(new OwnerAlertRow("late", "أوامر متأخرة", $"{lateOrders.Count} أمر عدّى تاريخ التسليم"));
        var negative = await _db.StockBalances.CountAsync(b => b.Qty < 0m, cancellationToken);
        if (negative > 0)
            alerts.Add(new OwnerAlertRow("stock", "مخزون سالب", $"{negative} رصيد صنف تحت الصفر"));
        if (receivables > 0m && collections < receivables * 0.1m)
            alerts.Add(new OwnerAlertRow("cash", "تحصيل ضعيف", "التحصيل الشهر ده أقل من ١٠٪ من المستحق"));

        // أسماء الشهور باللاتيني زي الأرقام — الـWPF بيعمل NumberSubstitution على ar-EG فيقلب السنة لأرقام عربية.
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        return new OwnerDashboard(today, monthStart.ToString("MMMM yyyy", culture),
            prevMonthStart.ToString("MMMM yyyy", culture), numbers, lateRows, alerts);
    }

    private async Task<decimal> SumInvoicesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await _db.Invoices.Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .SumAsync(i => (decimal?)i.Total, cancellationToken) ?? 0m;

    /// <summary>
    /// ربح الفواتير على نفس أساس صف «المبيعات»: صافي الفاتورة (بدون ضريبة) ناقص تكلفة البضاعة المرحّلة،
    /// وعدد الفواتير اللي تكلفتها مش مسجّلة عشان الشاشة تنبّه بدل ما تطلع ربح مضلل.
    /// </summary>
    private async Task<(decimal Profit, int MissingCost)> InvoiceProfitAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken)
    {
        var rows = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .Select(i => new { i.Subtotal, i.AdditionAmount, i.CogsAmount })
            .ToListAsync(cancellationToken);
        var profit = rows.Sum(r => (r.Subtotal + r.AdditionAmount) - r.CogsAmount);
        var missing = rows.Count(r => r.CogsAmount == 0m && r.Subtotal + r.AdditionAmount > 0m);
        return (RoundingPolicy.Money(profit), missing);
    }

    private async Task<decimal> SumCollectionsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var invoicePayments = await _db.InvoicePayments
            .Where(p => p.PaymentDate >= from && p.PaymentDate <= to)
            .SumAsync(p => (decimal?)p.Amount, cancellationToken) ?? 0m;
        var jobPayments = await _db.PrintingOrderPayments
            .Where(p => p.PaymentDate >= from && p.PaymentDate <= to)
            .SumAsync(p => (decimal?)p.Amount, cancellationToken) ?? 0m;
        return invoicePayments + jobPayments;
    }

    /// <summary>المستحق على العملاء: رصيد كل فاتورة غير مسددة، مش رصيد الطرف المكتوب.</summary>
    public async Task<decimal> ReceivablesAsync(DateOnly asOf, CancellationToken cancellationToken = default)
    {
        // نفس قاعدة الكشف: المتبقي وقت التاريخ = الإجمالي − تحصيلات تاريخها ≤ asOf
        // (PaidAmount الجاري بيتحدث لحظة التحصيل، فدفعة بتاريخ لاحق بتقلّل مستحق تاريخ قديم).
        var rows = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate <= asOf)
            .Select(i => new { i.Id, i.Total, i.PaidAmount })
            .ToListAsync(cancellationToken);
        var (paidAsOf, hasPayments) = await InvoicePaymentLedger.ForInvoicesUpToAsync(_db, asOf, asOf, cancellationToken);
        return RoundingPolicy.Money(rows.Sum(r => Math.Max(0m,
            r.Total - (hasPayments.Contains(r.Id) ? paidAsOf.GetValueOrDefault(r.Id) : r.PaidAmount))));
    }

    /// <summary>المستحق على العملاء في تاريخين من قراءة واحدة للفواتير والدفعات.</summary>
    private async Task<(decimal Today, decimal Previous)> ReceivablesForTwoDatesAsync(DateOnly first, DateOnly second,
        CancellationToken cancellationToken)
    {
        var upTo = first > second ? first : second;
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate <= upTo)
            .Select(i => new { i.Id, i.InvoiceDate, i.Total, i.PaidAmount })
            .ToListAsync(cancellationToken);
        var payments = await InvoicePaymentLedger.RowsUpToAsync(_db, upTo, cancellationToken);

        var hasPayments = payments.Select(p => p.InvoiceId).ToHashSet();
        decimal Balance(DateOnly asOf)
        {
            var paid = new Dictionary<int, decimal>();
            foreach (var payment in payments)
            {
                if (payment.Date > asOf) continue;
                paid[payment.InvoiceId] = paid.GetValueOrDefault(payment.InvoiceId) + payment.Amount;
            }

            return RoundingPolicy.Money(invoices
                .Where(i => i.InvoiceDate <= asOf)
                .Sum(i => Math.Max(0m, i.Total - (hasPayments.Contains(i.Id) ? paid.GetValueOrDefault(i.Id) : i.PaidAmount))));
        }

        return (Balance(first), Balance(second));
    }

    public async Task<decimal> PayablesAsync(CancellationToken cancellationToken = default)
    {
        var bills = await _db.SupplierBills
            .Select(b => new { b.Total, b.PaidAmount, b.Status })
            .ToListAsync(cancellationToken);
        var open = bills.Where(b => b.Status != "cancelled").Sum(b => Math.Max(0m, b.Total - b.PaidAmount));
        if (open > 0m) return RoundingPolicy.Money(open);
        var balances = await _db.Suppliers.Where(s => !s.IsDeleted)
            .SumAsync(s => (decimal?)s.Balance, cancellationToken) ?? 0m;
        return RoundingPolicy.Money(Math.Max(0m, balances));
    }

    public async Task<decimal> StockValueAsync(CancellationToken cancellationToken = default)
    {
        var rows = await (from balance in _db.StockBalances
                          join item in _db.Items on balance.ItemId equals item.Id
                          select new { balance.Qty, item.AvgCost }).ToListAsync(cancellationToken);
        return RoundingPolicy.Money(rows.Sum(r => r.Qty * r.AvgCost));
    }

    /// <summary>الربح الإجمالي من الدفاتر: إيراد − تكلفة البضاعة المباعة، من القيود المرحّلة.</summary>
    public async Task<decimal> JournalGrossProfitAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var keys = new[] { AccountKeys.SalesRevenue, AccountKeys.PrintingRevenue, AccountKeys.OtherRevenue,
            AccountKeys.CostOfGoodsSold };
        var codes = await _db.AccountMappings.Where(m => keys.Contains(m.MappingKey))
            .ToDictionaryAsync(m => m.MappingKey, m => m.AccountCode, cancellationToken);
        if (codes.Count == 0) return 0m;

        var accounts = await _db.Accounts.Where(a => codes.Values.Contains(a.Code))
            .Select(a => new { a.Id, a.Code }).ToListAsync(cancellationToken);
        if (accounts.Count == 0) return 0m;

        var ids = accounts.Select(a => a.Id).ToList();
        var lines = await _db.JournalLines
            .Where(l => ids.Contains(l.AccountId) && l.JournalEntry!.EntryDate >= from && l.JournalEntry.EntryDate <= to)
            .Select(l => new { l.AccountId, l.Debit, l.Credit }).ToListAsync(cancellationToken);

        var revenueCodes = new[] { codes.GetValueOrDefault(AccountKeys.SalesRevenue),
            codes.GetValueOrDefault(AccountKeys.PrintingRevenue), codes.GetValueOrDefault(AccountKeys.OtherRevenue) };
        var revenueIds = accounts.Where(a => revenueCodes.Contains(a.Code)).Select(a => a.Id).ToHashSet();
        var cogsCode = codes.GetValueOrDefault(AccountKeys.CostOfGoodsSold);
        var cogsIds = accounts.Where(a => a.Code == cogsCode).Select(a => a.Id).ToHashSet();

        var revenue = lines.Where(l => revenueIds.Contains(l.AccountId)).Sum(l => l.Credit - l.Debit);
        var cogs = lines.Where(l => cogsIds.Contains(l.AccountId)).Sum(l => l.Debit - l.Credit);
        return RoundingPolicy.Money(revenue - cogs);
    }

    // ================= بند ١٥٦: توقع الكاش ٣٠ يوم =================

    public async Task<CashForecast> CashForecastAsync(DateOnly? today = null, int weeks = 4,
        CancellationToken cancellationToken = default)
    {
        // التوقع دايمًا من النهاردة: التاريخ اللي فات بيتجاهل بدل ما يطلع أرقام غلط بصمت
        // (المدفوعات الجارية مش مربوطة بتاريخ، فحساب توقع بتاريخ قديم بيبقى تقدير كاذب).
        var start = today is { } requested && requested > _clock.Today ? requested : _clock.Today;

        var openInvoices = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.Total - i.PaidAmount > 0m)
            .Select(i => new { i.InvoiceDate, i.DueDate, i.Total, i.PaidAmount })
            .ToListAsync(cancellationToken);

        var openBills = await _db.SupplierBills
            .Where(b => b.Status != "cancelled")
            .Select(b => new { b.BillDate, b.DueDate, b.Total, b.PaidAmount })
            .ToListAsync(cancellationToken);

        var payroll = await _db.PayrollRuns
            .Where(r => r.Status != "cancelled")
            .OrderByDescending(r => r.Month)
            .Select(r => new { r.Month, r.TotalNet })
            .FirstOrDefaultAsync(cancellationToken);

        var rentAvg = await AverageMonthlyExpenseAsync(new[] { "إيجار", "rent" }, start, cancellationToken);
        var taxes = await DueVatAsync(start, cancellationToken);
        var cashBoxes = await _db.CashBoxes.SumAsync(c => (decimal?)c.Balance, cancellationToken) ?? 0m;

        var weekRows = new List<CashForecastWeek>();
        var overdueIn = openInvoices.Where(i => i.DueDate is { } due && due < start).Sum(i => i.Total - i.PaidAmount);
        var overdueOut = openBills.Where(b => b.DueDate is { } due && due < start).Sum(b => b.Total - b.PaidAmount);

        for (var w = 0; w < weeks; w++)
        {
            var from = start.AddDays(w * 7);
            var to = from.AddDays(6);
            var notes = new List<string>();

            var receivablesIn = openInvoices
                .Where(i => i.DueDate is { } due && due >= from && due <= to)
                .Sum(i => i.Total - i.PaidAmount);
            if (w == 0 && overdueIn > 0m)
            {
                receivablesIn += overdueIn;
                notes.Add($"{(overdueIn).ToString("N2", CultureInfo.InvariantCulture)} مستحق متأخر متوقع تحصيله");
            }

            var payablesOut = openBills
                .Where(b => b.DueDate is { } due && due >= from && due <= to)
                .Sum(b => b.Total - b.PaidAmount);
            if (w == 0 && overdueOut > 0m)
            {
                payablesOut += overdueOut;
                notes.Add($"{(overdueOut).ToString("N2", CultureInfo.InvariantCulture)} مستحق للموردين متأخر");
            }

            var payrollOut = w == 1 && payroll is not null ? payroll.TotalNet : 0m;
            if (payrollOut > 0m) notes.Add($"رواتب شهر {payroll!.Month}");

            var rentOut = w == 0 ? rentAvg : 0m;
            if (rentOut > 0m) notes.Add("إيجار الشهر (متوسط آخر ٣ شهور)");

            var taxesOut = w == 0 ? taxes : 0m;
            if (taxesOut > 0m) notes.Add("فرق ض.ق.م الشهر اللي فات");

            weekRows.Add(new CashForecastWeek(w + 1, from, to, $"{from:dd/MM} — {to:dd/MM}",
                RoundingPolicy.Money(receivablesIn), RoundingPolicy.Money(payablesOut), RoundingPolicy.Money(payrollOut),
                RoundingPolicy.Money(rentOut), RoundingPolicy.Money(taxesOut), notes));
        }

        return new CashForecast(start, RoundingPolicy.Money(cashBoxes), weekRows,
            RoundingPolicy.Money(weekRows.Sum(w => w.ReceivablesIn)), RoundingPolicy.Money(weekRows.Sum(w => w.TotalOut)));
    }

    private async Task<decimal> AverageMonthlyExpenseAsync(string[] categories, DateOnly today,
        CancellationToken cancellationToken)
    {
        var from = today.AddMonths(-3);
        var rows = await _db.Expenses
            .Where(e => e.ExpenseDate >= from && e.ExpenseDate <= today)
            .Select(e => new { e.Category, e.Amount }).ToListAsync(cancellationToken);
        var matched = rows.Where(r => categories.Any(c => r.Category.Contains(c, StringComparison.OrdinalIgnoreCase)))
            .Sum(r => r.Amount);
        return matched <= 0m ? 0m : RoundingPolicy.Money(matched / 3m);
    }

    /// <summary>ض.ق.م المستحقة: مخرجات آخر شهر مقفول − مدخلات، من الدفاتر.</summary>
    private async Task<decimal> DueVatAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var codes = await _db.AccountMappings
            .Where(m => m.MappingKey == AccountKeys.OutputVat || m.MappingKey == AccountKeys.InputVat)
            .ToDictionaryAsync(m => m.MappingKey, m => m.AccountCode, cancellationToken);
        if (codes.Count == 0) return 0m;

        var accounts = await _db.Accounts.Where(a => codes.Values.Contains(a.Code))
            .Select(a => new { a.Id, a.Code }).ToListAsync(cancellationToken);
        var ids = accounts.Select(a => a.Id).ToList();
        var lines = await _db.JournalLines
            .Where(l => ids.Contains(l.AccountId) && l.JournalEntry!.EntryDate >= monthStart
                        && l.JournalEntry.EntryDate <= monthEnd)
            .Select(l => new { l.AccountId, l.Debit, l.Credit }).ToListAsync(cancellationToken);

        var outputCode = codes.GetValueOrDefault(AccountKeys.OutputVat);
        var inputCode = codes.GetValueOrDefault(AccountKeys.InputVat);
        var outputIds = accounts.Where(a => a.Code == outputCode).Select(a => a.Id).ToHashSet();
        var inputIds = accounts.Where(a => a.Code == inputCode).Select(a => a.Id).ToHashSet();
        var output = lines.Where(l => outputIds.Contains(l.AccountId)).Sum(l => l.Credit - l.Debit);
        var input = lines.Where(l => inputIds.Contains(l.AccountId)).Sum(l => l.Debit - l.Credit);
        return RoundingPolicy.Money(Math.Max(0m, output - input));
    }

    // ================= بند ١٥٧: أعمار ديون الموردين =================

    public async Task<SupplierAgingReport> SupplierAgingAsync(DateOnly? today = null,
        CancellationToken cancellationToken = default)
    {
        var asOf = today ?? _clock.Today;
        var suppliers = await _db.Suppliers.Where(s => !s.IsDeleted)
            .Select(s => new { s.Id, s.Name, s.Phone, s.PaymentTermsDays, s.Balance }).ToListAsync(cancellationToken);
        var bills = await _db.SupplierBills.Where(b => b.Status != "cancelled")
            .Select(b => new { b.SupplierId, b.BillDate, b.DueDate, b.Total, b.PaidAmount }).ToListAsync(cancellationToken);

        var rows = new List<SupplierAgingRow>();
        foreach (var supplier in suppliers)
        {
            var open = bills.Where(b => b.SupplierId == supplier.Id)
                .Select(b => ((DateOnly?)(b.DueDate ?? b.BillDate.AddDays(supplier.PaymentTermsDays)),
                    RoundingPolicy.Money(b.Total - b.PaidAmount)))
                .Where(b => b.Item2 > 0m)
                .ToList();
            // رصيد مورد من غير فواتير مفتوحة (رصيد افتتاحي أو مُدخل يدوي) لازم يتحسب «غير مستحق».
            // قبل كده كان بيتحسب في الإجمالي بس ومن غير أي خانة، فالجدول كان بيقرا إجمالي 41,800
            // وكل الخانات صفر — وتقرير أعمار تاني (شاشة الحسابات) كان بيحط نفس الرصيد في «غير مستحق».
            if (open.Count == 0 && supplier.Balance > 0m)
                open.Add((null, RoundingPolicy.Money(supplier.Balance)));
            if (open.Count == 0) continue;

            var buckets = PartyAging.Bucket(open, asOf);
            var total = open.Sum(b => b.Item2);
            var late = buckets.Days31To60 + buckets.Days61To90 + buckets.Over90;
            var oldest = open.Count == 0
                ? 0
                : open.Max(b => b.Item1 is { } due ? Math.Max(0, asOf.DayNumber - due.DayNumber) : 0);
            var weekly = total <= 0m ? 0m : RoundingPolicy.Money(total / 4m);
            var plan = late > 0m
                ? $"سداد {(weekly).ToString("N2", CultureInfo.InvariantCulture)} أسبوعيًا لمدة ٤ أسابيع — فيه {(late).ToString("N2", CultureInfo.InvariantCulture)} متأخر"
                : total > 0m ? $"سداد {(weekly).ToString("N2", CultureInfo.InvariantCulture)} أسبوعيًا خلال الشهر" : "مفيش مستحق";

            rows.Add(new SupplierAgingRow(supplier.Id, supplier.Name, supplier.Phone, buckets.Current,
                buckets.Days1To30, RoundingPolicy.Money(late), buckets.Over90, RoundingPolicy.Money(total), weekly,
                oldest, plan));
        }

        var sorted = rows.OrderByDescending(r => r.Total).ToList();
        return new SupplierAgingReport(asOf, sorted, RoundingPolicy.Money(sorted.Sum(r => r.Total)),
            RoundingPolicy.Money(sorted.Sum(r => r.Late)), RoundingPolicy.Money(sorted.Sum(r => r.DueSoon)));
    }
}
