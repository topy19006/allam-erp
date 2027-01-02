using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>مقارنة رقم الشهر الحالي بالشهر اللي فات — سطر تحت كل كارت في الرئيسية.</summary>
public sealed record KpiComparison(decimal Current, decimal Previous, string CurrentLabel, string PreviousLabel)
{
    public bool IsUp => Current >= Previous;
    public bool IsFlat => Current == Previous;
    /// مفيش فترة سابقة نقارن بيها — دي قسمة على صفر، مش نمو ١٠٠٪.
    public bool HasPrevious => Previous != 0m;
    public decimal DeltaPct => Previous == 0m ? 0m
        : Math.Round((Current - Previous) / Math.Abs(Previous) * 100m, 1, MidpointRounding.AwayFromZero);
}

/// <summary>أكبر ٥ عملاء عليهم فلوس وعدد أيام التأخير.</summary>
public sealed record OverdueCustomerRow(int CustomerId, string Customer, decimal Due, int DaysLate, string OldestInvoice);

/// <summary>حركة خزنة واحدة في كارت الخزنة.</summary>
public sealed record TreasuryMovementRow(DateOnly Date, string Document, string Kind, string Party, decimal Amount, bool IsIn);

public sealed record TreasuryCard(decimal TodayIn, decimal TodayOut, decimal Balance,
    IReadOnlyList<TreasuryMovementRow> LastMovements);

/// <summary>هدف الشهر والنسبة المتحققة والمتبقي والأيام الباقية.</summary>
public sealed record GoalProgress(bool HasGoal, decimal SalesTarget, decimal SalesActual, decimal ProductionTarget,
    decimal ProductionActual, int DaysInMonth, int DaysLeft)
{
    public decimal SalesPct => SalesTarget > 0m ? Math.Round(SalesActual / SalesTarget * 100m, 1, MidpointRounding.AwayFromZero) : 0m;
    public decimal ProductionPct => ProductionTarget > 0m ? Math.Round(ProductionActual / ProductionTarget * 100m, 1, MidpointRounding.AwayFromZero) : 0m;
    public decimal SalesRemaining => Math.Max(0m, SalesTarget - SalesActual);
    public decimal ProductionRemaining => Math.Max(0m, ProductionTarget - ProductionActual);
}

/// <summary>سطر في «آخر العمليات» — مين عمل إيه وإمتى.</summary>
public sealed record OperationRow(string Who, string What, string Entity, string When);

/// <summary>خامة حرجة: حبر أو إيمولشن أو فيلم أو شبلونة قربت تخلص.</summary>
public sealed record MaterialAlertRow(int ItemId, string Item, string Unit, decimal OnHand, decimal DailyUse,
    int DaysLeft, int LeadTimeDays, decimal SuggestedQty, int? SupplierId, string Supplier);

/// <summary>أمر مستحق النهاردة في خطة اليوم.</summary>
public sealed record TodayOrderRow(int OrderId, string Document, string Customer, string Product, int Qty,
    string Stage, string Status);

public sealed record TodayStageRow(string Stage, int Orders, int QtyRemaining);

public sealed record NeededWorkerRow(string Stage, string Worker, decimal PieceRate);

/// <summary>تنبيه واحد في مركز التنبيهات.</summary>
public sealed record HomeAlert(string Key, string Kind, string Title, string Detail, string Severity,
    string ActionLabel, string? ScreenKey, int? TargetId, bool IsDone, string? DoneAt);

public sealed record HomeOverview(
    DashboardKpis Kpis,
    KpiComparison OrdersComparison,
    KpiComparison LateComparison,
    KpiComparison SalesComparison,
    KpiComparison StockComparison,
    IReadOnlyList<OverdueCustomerRow> Overdue,
    TreasuryCard Treasury,
    GoalProgress Goal,
    IReadOnlyList<OperationRow> Operations,
    IReadOnlyList<MaterialAlertRow> Materials,
    int OpenAlerts,
    IReadOnlyList<CardPreferenceRow> Cards)
{
    /// <summary>
    /// عدد الفواتير المفتوحة المستحقة قبل النهاردة — نفس الرقم اللي الرئيسية بتستخدمه في
    /// «يحتاج قرارك». بيتحسب هنا مرة واحدة مع المتأخرات، عشان مايتحسبش تاني في DashboardService
    /// على نفس التحميل (كان بياخد ~٣٠٠ مللي لوحده).
    /// </summary>
    public int OpenOverdueInvoices { get; init; }
}

public sealed record CardPreferenceRow(string Key, string Title, int SortOrder, bool IsHidden)
{
    public bool IsVisible => !IsHidden;

    public string VisibilityLabel => IsHidden ? "مخفي" : "ظاهر";
}

/// <summary>عدّادات الشل بس: تنبيهات معلّقة وأوامر شغّالة ومتأخرة ومستحقة النهاردة.</summary>
public sealed record ShellBadges(int OpenAlerts, int OpenOrders, int LateOrders, int TodayOrders);

public sealed record TodayPlan(IReadOnlyList<TodayOrderRow> Orders, IReadOnlyList<TodayStageRow> Stages,
    IReadOnlyList<NeededWorkerRow> Workers, string DateLabel);

/// <summary>
/// أرقام الرئيسية: المقارنة بالفترة السابقة، أكبر المتأخرات، الخزنة، هدف الشهر، آخر العمليات،
/// الخامات الحرجة، ومركز التنبيهات الكامل.
/// </summary>
public sealed class HomeInsightsService
{
    /// <summary>الكروت اللي المستخدم يقدر يرتّبها أو يخفيها — كل مفتاح له عنوان عربي ثابت.</summary>
    /// <remarks>
    /// الترتيب هنا هو **ترتيب الأماكن على الشاشة** (من فوق لتحت، ومن اليمين للشمال): صف أول فيه
    /// كروت الأرقام و«يحتاج قرارك»، صف تاني حركة الإنتاج وأوامر التشغيل، وبعدهم المتأخرات،
    /// وتحتهم الخزنة والهدف والتشغيل والمواد. أي كارت جديد لازم يتزاد في آخر الترتيب ده —
    /// أو في مكانه الطبيعي مع مكان جديد في <c>DashboardCardSlots.Slots</c>.
    /// </remarks>
    public static readonly IReadOnlyList<(string Key, string Title)> CardCatalog = new[]
    {
        ("kpis", "كروت الأرقام"),
        ("decisions", "يحتاج قرارك"),
        ("production", "حركة الإنتاج 7 أيام"),
        ("orders", "أوامر التشغيل النشطة"),
        ("overdue", "أكبر 5 متأخرات"),
        ("treasury", "كارت الخزنة"),
        ("goal", "هدف الشهر"),
        ("operations", "آخر العمليات"),
        ("materials", "تنبيه الخامات الحرجة")
    };

    /// <summary>أسماء الخامات اللي بيتنبّه عليها قبل ما تخلص.</summary>
    private static readonly string[] CriticalKeywords =
    {
        "حبر", "إيمولشن", "ايمولشن", "استحلاب", "فيلم", "شبلون", "شبلونة", "شبلونات", "سكرين"
    };

    private readonly IInsightsDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;
    private readonly ILicenseService? _license;
    private readonly IDocumentSequenceService? _sequences;

    public HomeInsightsService(IInsightsDbContext db, IClock clock, ICurrentUser user, ILicenseService? license = null,
        IDocumentSequenceService? sequences = null)
    {
        _db = db;
        _clock = clock;
        _user = user;
        _license = license;
        _sequences = sequences;
    }

    // التعريف الوحيد لـ«الأمر المقفول» في ProductionLate. التعريف القديم هنا كان بيخالف
    // باقي البرنامج في حالتين: completed كان بيتعدّ مقفول (وهو لسه في الورشة)، وclosed مكانش
    // معروف أصلًا (فكان بيتعدّ مفتوح).
    private static readonly string[] ClosedStatuses = AllamErp.Domain.Calculators.ProductionLate.ClosedStatuses;

    // «متأخر» مش «مقفول»: المكتمل لسه مفتوح (بيتسلّم ويتقفل) بس الإنتاج خلص — مش متأخر.
    private static readonly string[] ProductionDoneStatuses =
        AllamErp.Domain.Calculators.ProductionLate.ProductionDoneStatuses;

    public async Task<HomeOverview> LoadOverviewAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var prevStart = monthStart.AddMonths(-1);
        var prevEnd = monthStart.AddDays(-1);
        var weekAgo = today.AddDays(-7);

        var kpis = await LoadKpisAsync(today, monthStart, cancellationToken);

        // المقارنة: نفس الفترة من الشهر اللي فات (من أول الشهر لآخر يوم).
        var ordersThisMonth = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && o.OrderDate >= monthStart && o.OrderDate <= today, cancellationToken);
        var ordersPrevMonth = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && o.OrderDate >= prevStart && o.OrderDate <= prevEnd, cancellationToken);

        var latePrevMonth = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && o.DueDate >= prevStart && o.DueDate <= prevEnd
                             && !ProductionDoneStatuses.Contains(o.Status), cancellationToken);

        var salesPrevMonthRows = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= prevStart && i.InvoiceDate <= prevEnd)
            .Select(i => new { i.Subtotal, i.AdditionAmount, i.FxRate })
            .ToListAsync(cancellationToken);
        var salesPrevMonth = salesPrevMonthRows.Sum(i => RoundingPolicy.Money((i.Subtotal + i.AdditionAmount) * (i.FxRate <= 0m ? 1m : i.FxRate)));

        var stockThisMonth = await NetStockMovementValueAsync(monthStart, today, cancellationToken);
        var stockPrevMonth = await NetStockMovementValueAsync(prevStart, prevEnd, cancellationToken);

        var (overdue, openOverdueInvoices) = await LoadOverdueWithCountAsync(today, cancellationToken);
        var treasury = await LoadTreasuryAsync(today, cancellationToken);
        var goal = await LoadGoalAsync(today, cancellationToken);
        var operations = await LoadOperationsAsync(cancellationToken);
        var materials = await LoadCriticalMaterialsAsync(today, cancellationToken);
        var alerts = await LoadAlertsAsync(overdue, cancellationToken);
        var cards = await LoadCardPreferencesAsync(cancellationToken);

        return new HomeOverview(
            kpis,
            new KpiComparison(ordersThisMonth, ordersPrevMonth, "أمر اتفتح الشهر ده", "الشهر اللي فات"),
            new KpiComparison(kpis.LateOrders, latePrevMonth, "متأخر دلوقتي", "تأخر الشهر اللي فات"),
            new KpiComparison(kpis.MonthSales, salesPrevMonth, "مبيعات الشهر", "الشهر اللي فات"),
            new KpiComparison(stockThisMonth, stockPrevMonth, "صافي حركة المخزن الشهر ده", "الشهر اللي فات"),
            overdue,
            treasury,
            goal,
            operations,
            materials,
            alerts.Count(a => !a.IsDone),
            cards) { OpenOverdueInvoices = openOverdueInvoices };
    }


    /// <summary>
    /// عدّادات الشل الخفيفة: نفس أرقام LoadOverviewAsync + LoadTodayPlanAsync اللي الشل
    /// كان بيحمّلهم كاملين (~١٥ استعلام وقواميس أسماء كل العملاء والموردين) عشان ٤ أعداد.
    /// هنا استعلامات عدّ ومعرّفات بس، ونفس قواعد توليد التنبيهات في LoadAlertsAsync
    /// (أمر متأخر، صنف خلص، أكبر ٥ متأخرات، ترخيص قرب يخلص، ناقص اللي اتعلّم «تم»).
    /// </summary>
    public async Task<ShellBadges> LoadShellBadgesAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;

        var openOrders = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && !ClosedStatuses.Contains(o.Status), cancellationToken);
        var lateOrderIds = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.DueDate < today && !ProductionDoneStatuses.Contains(o.Status))
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);
        var todayOrders = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && o.DueDate == today && !ClosedStatuses.Contains(o.Status),
                cancellationToken);

        var keys = lateOrderIds.Select(id => $"late-order:{id}").ToList();

        var stock = await (
            from balance in _db.StockBalances
            join item in _db.Items on balance.ItemId equals item.Id
            where !item.IsDeleted
            select new { item.Id, item.MinQty, balance.Qty }).ToListAsync(cancellationToken);
        keys.AddRange(stock.GroupBy(r => r.Id)
            .Select(g => new { Id = g.Key, Qty = g.Sum(x => x.Qty), MinQty = g.First().MinQty })
            .Where(x => x.MinQty > 0m && x.Qty <= x.MinQty)
            .Select(x => x.Qty <= 0m ? $"out-of-stock:{x.Id}" : $"below-min:{x.Id}"));

        var openInvoices = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.Total - i.PaidAmount > 0m)
            .GroupJoin(_db.Customers, i => i.CustomerId, c => c.Id, (i, cs) => new { Invoice = i, Customers = cs })
            .SelectMany(x => x.Customers.DefaultIfEmpty(), (x, c) => new
            {
                Invoice = x.Invoice,
                DueDate = x.Invoice.DueDate ?? x.Invoice.InvoiceDate.AddDays(c == null ? 0 : c.PaymentTermsDays)
            })
            .Where(x => x.DueDate < today)
            .Select(x => new { x.Invoice.CustomerId, x.Invoice.Total, x.Invoice.PaidAmount })
            .ToListAsync(cancellationToken);
        keys.AddRange(openInvoices
            .GroupBy(i => i.CustomerId)
            .Select(g => new { CustomerId = g.Key, Due = g.Sum(x => x.Total - x.PaidAmount) })
            .Where(row => row.Due > 0m)
            .OrderByDescending(row => row.Due)
            .Take(5)
            .Select(row => $"late-customer:{row.CustomerId}"));

        var license = _license is null ? null : await _license.GetStoredLicenseAsync(cancellationToken);
        if (license is not null)
        {
            if ((license.ExpiresAt.Date - DateTime.Today).Days <= 30)
                keys.Add($"license:{license.LicenseKey}");
        }
        else
        {
            var soon = DateTime.Today.AddDays(30);
            var licenseKeys = await _db.Licenses
                .Where(l => l.Status == "active" && l.ExpiresAt <= soon)
                .Select(l => l.LicenseKey)
                .ToListAsync(cancellationToken);
            keys.AddRange(licenseKeys.Select(key => $"license:{key}"));
        }

        var acknowledged = await _db.AlertAcknowledgements
            .Select(a => a.AlertKey)
            .ToListAsync(cancellationToken);
        var done = acknowledged.ToHashSet(StringComparer.Ordinal);
        var openAlerts = keys.Count(key => !done.Contains(key));

        return new ShellBadges(openAlerts, openOrders, lateOrderIds.Count, todayOrders);
    }

    public async Task<DashboardKpis> LoadKpisAsync(DateOnly today, DateOnly monthStart, CancellationToken cancellationToken)
    {
        // الأرصدة لوحدها (٣ أعمدة) والأصناف لوحدها (٣ أعمدة) بدل join بيجيب ٥ أعمدة لكل صف:
        // قاعدة فيها ٢٠ ألف صنف × ٧ مخازن = ١٤٠ ألف صف، وكل عمود decimal بيتفك من نص،
        // فتقليل الأعمدة بينزل الوقت للنص تقريبًا. نفس الناتج بالظبط.
        var balances = await _db.StockBalances
            .Select(b => new { b.ItemId, b.Qty, b.AvgCost })
            .ToListAsync(cancellationToken);
        var items = await _db.Items
            .Where(i => !i.IsDeleted)
            .Select(i => new { i.Id, i.AvgCost, i.MinQty })
            .ToListAsync(cancellationToken);
        var itemById = items.ToDictionary(i => i.Id);

        decimal stockValue = 0m;
        var qtyByItem = new Dictionary<int, decimal>();
        foreach (var balance in balances)
        {
            if (!itemById.TryGetValue(balance.ItemId, out var item)) continue;
            stockValue += balance.Qty * (balance.AvgCost ?? item.AvgCost);
            qtyByItem[balance.ItemId] = qtyByItem.GetValueOrDefault(balance.ItemId) + balance.Qty;
        }

        // «تحت الحد» بنفس قاعدة التنبيهات بالظبط: إجمالي الصنف على كل المخازن ≤ الحد الأدنى.
        // العدّ بالمخزن كان بيطلّع رقم مختلف عن التنبيهات على نفس الشاشة، وسؤال المستخدم واحد:
        // أشتري تاني ولا لأ؟ والإجابة على إجمالي اللي عندي في كل المخازن، مش على توزيعه.
        var belowMinimum = itemById.Values.Count(item =>
            item.MinQty > 0m && qtyByItem.GetValueOrDefault(item.Id) <= item.MinQty);

        stockValue = RoundingPolicy.Money(stockValue);

        var monthSalesRows = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= monthStart && i.InvoiceDate <= today)
            .Select(i => new { i.Subtotal, i.AdditionAmount, i.FxRate })
            .ToListAsync(cancellationToken);
        var monthSales = monthSalesRows.Sum(i => RoundingPolicy.Money((i.Subtotal + i.AdditionAmount) * (i.FxRate <= 0m ? 1m : i.FxRate)));

        var openOrders = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && !ClosedStatuses.Contains(o.Status), cancellationToken);
        var lateOrders = await _db.ProductionOrders
            .CountAsync(o => !o.IsDeleted && o.DueDate < today && !ProductionDoneStatuses.Contains(o.Status), cancellationToken);

        return new DashboardKpis(stockValue, RoundingPolicy.Money(monthSales), lateOrders, openOrders,
            belowMinimum, Array.Empty<double>(), Array.Empty<double>());
    }

    /// <summary>صافي قيمة حركة المخزن في الفترة: الوارد ناقص المنصرف.</summary>
    private async Task<decimal> NetStockMovementValueAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var start = LocalDayRange.StartUtc(from);
        var end = LocalDayRange.EndUtcInclusive(to);
        // الجمع في القاعدة: تحميل كل حركات الفترة كان بيجيب عشرات الآلاف من الصفوف
        // عشان رقم واحد. القاعدة بترجع المجموع على طول.
        var value = await _db.StockMovements
            .Where(m => m.CreatedAt >= start && m.CreatedAt <= end)
            .Select(m => (double)m.TotalCost * (m.MovementType.ToLower() == "out" ? -1 : 1))
            .SumAsync(cancellationToken);

        return RoundingPolicy.Money((decimal)value);
    }

    public async Task<IReadOnlyList<OverdueCustomerRow>> LoadOverdueAsync(DateOnly today,
        CancellationToken cancellationToken = default)
        => (await LoadOverdueWithCountAsync(today, cancellationToken)).Rows;

    /// <summary>
    /// نفس <see cref="LoadOverdueAsync"/>، ومعاها عدد الفواتير المفتوحة المستحقة اللي الحساب
    /// ده اتبنى عليها — من غير استعلام زيادة. الرئيسية كانت بتسأل السؤال ده مرتين في نفس
    /// التحميل: مرة هنا ومرة في DashboardService.
    /// </summary>
    public async Task<(IReadOnlyList<OverdueCustomerRow> Rows, int OpenCount)> LoadOverdueWithCountAsync(
        DateOnly today, CancellationToken cancellationToken = default)
    {
        // مصدر واحد للمستحق: InvoicePaymentLedger (دفعات الفواتير + سندات القبض بتاريخ،
        // والإشعارات الدائنة، والتقييد عند صفر) — نفس اللي بيغذّي لوحة المالك وأعمار الديون.
        // قبل كده الكارت ده كان بيحسب Total − PaidAmount الجاري من غير تواريخ، فكان بيطلع
        // رقم تالت لنفس العميل.
        var open = await InvoicePaymentLedger.OpenInvoicesAsync(_db, today, cancellationToken, dueBefore: today);
        var openCount = open.Count;
        var overdue = open.Where(i => i.DueDate < today).ToList();
        if (overdue.Count == 0) return (Array.Empty<OverdueCustomerRow>(), openCount);

        var top = overdue
            .GroupBy(i => i.CustomerId)
            .Select(g => new
            {
                CustomerId = g.Key,
                Due = g.Sum(x => x.Remaining),
                Oldest = g.OrderBy(x => x.DueDate).First()
            })
            .OrderByDescending(x => x.Due)
            .Take(5)
            .ToList();

        var customerIds = top.Select(x => x.CustomerId).ToList();
        var names = await _db.Customers
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        return (top.Select(x => new OverdueCustomerRow(x.CustomerId,
                names.TryGetValue(x.CustomerId, out var name) ? name : $"عميل #{x.CustomerId}",
                RoundingPolicy.Money(x.Due), today.DayNumber - x.Oldest.DueDate.DayNumber, x.Oldest.InvoiceNumber))
            .OrderByDescending(row => row.Due)
            .ThenByDescending(row => row.DaysLate)
            .ToList(), openCount);
    }

    public async Task<TreasuryCard> LoadTreasuryAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        var balance = await _db.CashBoxes.SumAsync(b => b.Balance, cancellationToken);

        var todayVouchers = await _db.Vouchers
            .Where(v => v.VoucherDate == today)
            .Select(v => new { v.VoucherType, v.Amount })
            .ToListAsync(cancellationToken);

        var cashIn = RoundingPolicy.Money(todayVouchers
            .Where(v => string.Equals(v.VoucherType, "receipt", StringComparison.OrdinalIgnoreCase)).Sum(v => v.Amount));
        var cashOut = RoundingPolicy.Money(todayVouchers
            .Where(v => string.Equals(v.VoucherType, "payment", StringComparison.OrdinalIgnoreCase)).Sum(v => v.Amount));

        var recent = await _db.Vouchers
            .OrderByDescending(v => v.VoucherDate).ThenByDescending(v => v.CreatedAt)
            .Take(5)
            .Select(v => new { v.VoucherNumber, v.VoucherType, v.Amount, v.VoucherDate, v.PartyType, v.PartyId, v.Notes })
            .ToListAsync(cancellationToken);

        var partyIds = recent.Where(v => v.PartyId is not null).Select(v => v.PartyId!.Value).Distinct().ToList();
        var customers = await _db.Customers
            .Where(c => partyIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var suppliers = await _db.Suppliers
            .Where(s => partyIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);

        var rows = recent.Select(v =>
        {
            var isIn = string.Equals(v.VoucherType, "receipt", StringComparison.OrdinalIgnoreCase);
            var party = v.PartyId is { } id
                ? string.Equals(v.PartyType, "supplier", StringComparison.OrdinalIgnoreCase)
                    ? suppliers.TryGetValue(id, out var s) ? s : "مورد"
                    : customers.TryGetValue(id, out var c) ? c : "عميل"
                : string.IsNullOrWhiteSpace(v.Notes) ? "حركة خزنة" : v.Notes!;
            return new TreasuryMovementRow(v.VoucherDate, v.VoucherNumber, isIn ? "تحصيل" : "صرف", party, v.Amount, isIn);
        }).ToList();

        return new TreasuryCard(cashIn, cashOut, RoundingPolicy.Money(balance), rows);
    }

    public async Task<GoalProgress> LoadGoalAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var daysInMonth = monthEnd.DayNumber - monthStart.DayNumber + 1;
        var daysLeft = Math.Max(0, monthEnd.DayNumber - today.DayNumber);

        var goal = await _db.MonthlyGoals
            .FirstOrDefaultAsync(g => g.Year == today.Year && g.Month == today.Month, cancellationToken);

        var salesActualRows = await _db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= monthStart && i.InvoiceDate <= today)
            .Select(i => new { i.Subtotal, i.AdditionAmount, i.FxRate })
            .ToListAsync(cancellationToken);
        var salesActual = salesActualRows.Sum(i => RoundingPolicy.Money((i.Subtotal + i.AdditionAmount) * (i.FxRate <= 0m ? 1m : i.FxRate)));

        var productionActual = await _db.ProductionLogs
            .Where(l => l.WorkDate >= monthStart && l.WorkDate <= today)
            .SumAsync(l => (decimal)l.QtyGood, cancellationToken);

        return new GoalProgress(goal is not null,
            goal?.SalesTarget ?? 0m, RoundingPolicy.Money(salesActual),
            goal?.ProductionTarget ?? 0m, productionActual, daysInMonth, daysLeft);
    }

    public async Task SaveGoalAsync(decimal salesTarget, decimal productionTarget, CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var goal = await _db.MonthlyGoals
            .FirstOrDefaultAsync(g => g.Year == today.Year && g.Month == today.Month, cancellationToken);
        if (goal is null)
        {
            goal = new Domain.Entities.MonthlyGoal
            {
                Year = today.Year,
                Month = today.Month,
                CreatedAt = _clock.UtcNow
            };
            _db.MonthlyGoals.Add(goal);
        }

        goal.SalesTarget = salesTarget;
        goal.ProductionTarget = productionTarget;
        goal.UpdatedAt = _clock.UtcNow;
        goal.UpdatedByUserId = _user.UserId;
        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>زر «اطلب» في تنبيه الخامات: بيعمل أمر شراء مسودة جاهز بالكمية المقترحة.</summary>
    public async Task<Result<string>> CreateDraftPurchaseAsync(int itemId, decimal qty, int? supplierId,
        CancellationToken cancellationToken = default)
    {
        if (qty <= 0m) return Result.Failure<string>(new Error("purchase.qty", "الكمية لازم تكون أكبر من صفر."));

        var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId, cancellationToken);
        if (item is null) return Result.Failure<string>(new Error("purchase.item", "الصنف مش موجود."));

        var supplier = supplierId is { } id
            ? await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == id && !s.IsDeleted, cancellationToken)
            : await _db.Suppliers.FirstOrDefaultAsync(s => !s.IsDeleted, cancellationToken);
        if (supplier is null)
            return Result.Failure<string>(new Error("purchase.supplier", "مفيش مورد مسجّل لربطه بأمر الشراء."));

        var today = _clock.Today;
        var number = _sequences is null
            ? $"PO-{today:yyyyMMdd}-{itemId}"
            : await _sequences.NextAsync("PO", today.Year, cancellationToken);

        var unitPrice = item.AvgCost > 0m ? item.AvgCost : item.SalePrice;
        var subtotal = RoundingPolicy.Money(unitPrice * qty);
        var order = new Domain.Entities.PurchaseOrder
        {
            PoNumber = number,
            SupplierId = supplier.Id,
            OrderDate = today,
            ExpectedDate = today.AddDays(Math.Max(supplier.LeadTimeDays ?? 7, 1)),
            Status = "draft",
            Subtotal = subtotal,
            VatAmount = 0m,
            Total = subtotal,
            CreatedAt = _clock.UtcNow
        };
        order.Lines.Add(new Domain.Entities.PurchaseOrderLine
        {
            ItemId = item.Id,
            Qty = qty,
            UnitPrice = unitPrice,
            VatRatePct = 0m
        });

        _db.PurchaseOrders.Add(order);
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success($"اتعمل أمر شراء مسودة {number} — {item.Name} × {qty:0.##} من {supplier.Name}");
    }

    public async Task<IReadOnlyList<OperationRow>> LoadOperationsAsync(CancellationToken cancellationToken = default)
    {
        var logs = await _db.AuditLogs
            .OrderByDescending(a => a.At)
            .Take(20)
            .Select(a => new { a.UserId, a.Action, a.EntityName, a.EntityId, a.At })
            .ToListAsync(cancellationToken);

        var users = await _db.Users.ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        return logs.Select(a => new OperationRow(
            a.UserId is { } id && users.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name)
                ? name
                : a.UserId is null ? "النظام" : $"مستخدم #{a.UserId}",
            TranslateAction(a.Action),
            a.EntityId is null ? a.EntityName : $"{a.EntityName} #{a.EntityId}",
            a.At.ToLocalTime().ToString("dd/MM HH:mm"))).ToList();
    }

    /// <summary>السجل الكامل: آخر العمليات بفلتر بحث — بيربط من كارت «آخر العمليات».</summary>
    public async Task<IReadOnlyList<OperationRow>> LoadAuditAsync(string? search, int take = 200,
        CancellationToken cancellationToken = default)
    {
        var query = _db.AuditLogs.AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(a => a.Action.Contains(term) || a.EntityName.Contains(term)
                                     || (a.EntityId != null && a.EntityId.Contains(term)));
        }

        var logs = await query
            .OrderByDescending(a => a.At)
            .Take(Math.Clamp(take, 1, 1000))
            .Select(a => new { a.UserId, a.Action, a.EntityName, a.EntityId, a.At })
            .ToListAsync(cancellationToken);

        var users = await _db.Users.ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        return logs.Select(a => new OperationRow(
            a.UserId is { } id && users.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name)
                ? name
                : a.UserId is null ? "النظام" : $"مستخدم #{a.UserId}",
            TranslateAction(a.Action),
            a.EntityId is null ? a.EntityName : $"{a.EntityName} #{a.EntityId}",
            a.At.ToLocalTime().ToString("dd/MM/yyyy HH:mm"))).ToList();
    }

    private static string TranslateAction(string action) => action switch
    {
        "create" or "add" or "insert" => "إضافة",
        "update" or "edit" => "تعديل",
        "delete" or "remove" => "حذف",
        "login" => "دخول",
        "post" => "ترحيل",
        _ => action
    };

    /// <summary>الخامات الحرجة: الحبر والإيمولشن والفيلم والشبلونات قبل ما تخلص بفترة تكفي الطلب.</summary>
    /// <summary>فلتر أسماء الخامات الحرجة كتعبير يترجم لـSQL (OR LIKE) بدل فلترة في الذاكرة.</summary>
    private static System.Linq.Expressions.Expression<Func<Domain.Entities.Item, bool>> CriticalNameFilter()
    {
        var parameter = System.Linq.Expressions.Expression.Parameter(typeof(Domain.Entities.Item), "i");
        var name = System.Linq.Expressions.Expression.Property(parameter, nameof(Domain.Entities.Item.Name));
        System.Linq.Expressions.Expression? body = null;
        foreach (var keyword in CriticalKeywords)
        {
            var call = System.Linq.Expressions.Expression.Call(name, nameof(string.Contains), Type.EmptyTypes,
                System.Linq.Expressions.Expression.Constant(keyword));
            body = body is null ? call : System.Linq.Expressions.Expression.OrElse(body, call);
        }

        return System.Linq.Expressions.Expression.Lambda<Func<Domain.Entities.Item, bool>>(body!, parameter);
    }

    public async Task<IReadOnlyList<MaterialAlertRow>> LoadCriticalMaterialsAsync(DateOnly today,
        CancellationToken cancellationToken = default)
    {
        // فلتر الأسماء في القاعدة الأول: الأصناف (آلاف) بدل ما نحمّل كل أرصدة المخازن
        // (مئات الآلاف) ونفلترها في الذاكرة عشان نطلع كام صنف.
        var critical = await _db.Items
            .Where(i => !i.IsDeleted)
            .Where(CriticalNameFilter())
            .Select(i => new { i.Id, i.Sku, i.Name, i.BaseUnit, i.AvgCost })
            .ToListAsync(cancellationToken);
        if (critical.Count == 0) return Array.Empty<MaterialAlertRow>();

        var criticalIds = critical.Select(c => c.Id).ToList();
        var stock = await _db.StockBalances
            .Where(b => criticalIds.Contains(b.ItemId))
            .Select(b => new { b.ItemId, b.Qty })
            .ToListAsync(cancellationToken);

        var since = LocalDayRange.StartUtc(today.AddDays(-30));
        var itemIds = critical.Select(c => c.Id).Distinct().ToList();
        var usage = await _db.StockMovements
            .Where(m => itemIds.Contains(m.ItemId) && m.CreatedAt >= since)
            .Select(m => new { m.ItemId, m.MovementType, m.Qty })
            .ToListAsync(cancellationToken);

        var usedByItem = usage
            .Where(m => string.Equals(m.MovementType, "out", StringComparison.OrdinalIgnoreCase))
            .GroupBy(m => m.ItemId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));

        var suppliers = await _db.Suppliers.Where(s => !s.IsDeleted)
            .Select(s => new { s.Id, s.Name, s.LeadTimeDays }).ToListAsync(cancellationToken);
        var defaultLead = 7;

        var rows = new List<MaterialAlertRow>();
        var onHandByItem = stock.GroupBy(x => x.ItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        foreach (var row in critical)
        {
            var onHand = onHandByItem.TryGetValue(row.Id, out var hand) ? hand : 0m;
            var monthlyUse = usedByItem.TryGetValue(row.Id, out var used) ? used : 0m;
            var daily = monthlyUse / 30m;
            var daysLeft = daily > 0m ? (int)Math.Floor(onHand / daily) : (onHand > 0m ? 999 : 0);
            var lead = suppliers.FirstOrDefault()?.LeadTimeDays ?? defaultLead;
            if (daily > 0m && daysLeft > Math.Max(lead, 1) * 2) continue;

            var supplier = suppliers.FirstOrDefault();
            var suggested = daily > 0m
                ? RoundingPolicy.Quantity(Math.Max(daily * Math.Max(lead, 1) * 2m - onHand, daily * 7m))
                : Math.Max(onHand, 1m);

            rows.Add(new MaterialAlertRow(row.Id, row.Name, row.BaseUnit ?? "—", onHand, Math.Round(daily, 2),
                Math.Min(daysLeft, 999), Math.Max(lead, 1), suggested, supplier?.Id, supplier?.Name ?? "بدون مورد"));
        }

        return rows.OrderBy(r => r.DaysLeft).ThenBy(r => r.Item).ToList();
    }

    /// <summary>مركز التنبيهات الكامل: أمر متأخر، صنف خلص، عميل متأخر، ترخيص قرب يخلص.</summary>
    public async Task<IReadOnlyList<HomeAlert>> LoadAlertsAsync(CancellationToken cancellationToken = default)
        => await LoadAlertsAsync(null, cancellationToken);

    /// <summary>
    /// نفس التنبيهات، ومعاها قايمة المتأخرات لو الشاشة حسبتها بالفعل — من غير ما نعمل
    /// نفس استعلام المتأخرات مرتين في نفس التحميل.
    /// </summary>
    public async Task<IReadOnlyList<HomeAlert>> LoadAlertsAsync(IReadOnlyList<OverdueCustomerRow>? overdueAlreadyLoaded,
        CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var alerts = new List<HomeAlert>();

        // مركز التنبيهات مش مكان لعرض كل أمر متأخر في المصنع: ١٠٠ كفاية، والباقي في شاشة الإنتاج.
        var lateOrders = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.DueDate < today && !ProductionDoneStatuses.Contains(o.Status))
            .OrderBy(o => o.DueDate)
            .Select(o => new { o.Id, o.OrderNumber, o.CustomerId, o.Qty, o.DueDate })
            .Take(100)
            .ToListAsync(cancellationToken);
        var lateCustomerIds = lateOrders.Select(o => o.CustomerId).Distinct().ToList();
        var customers = await _db.Customers
            .Where(c => lateCustomerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        foreach (var order in lateOrders)
        {
            var days = today.DayNumber - order.DueDate.DayNumber;
            alerts.Add(new HomeAlert($"late-order:{order.Id}", "أمر متأخر", $"أمر تشغيل {order.OrderNumber}",
                $"{(customers.TryGetValue(order.CustomerId, out var c) ? c : "عميل")} — متأخر {days} يوم، {(order.Qty).ToString("N0", CultureInfo.InvariantCulture)} قطعة",
                "danger", "فتح الأمر", "Production", order.Id, false, null));
        }

        // الأصناف اللي خلصت: تجميع في القاعدة وحد أقصى ٥٠ تنبيه — بدل تحميل كل أرصدة
        // المخازن (مئات الآلاف من الصفوف) وتجميعها في الذاكرة.
        // الأصناف اللي وصلت للحد الأدنى أو عدّته: التنبيه بيطلع عند الحد مش عند الصفر —
        // الصنف اللي الحد بتاعه ٥ وباقي منه ٣ لسه محتاج يتطلب، ولو استنينا لصفر يبقى استنينا متأخر.
        // المقارنة مع الحد في القاعدة على نفس وحدة التخزين للطرفين (الاتنين decimal بنفس المعامل)،
        // والحد الأقصى ٥٠ صنف عشان التنبيه مايتحوّلش لقايمة.
        var lowItems = await _db.StockBalances
            .Join(_db.Items, b => b.ItemId, i => i.Id, (b, i) => new { i.Id, i.Name, i.MinQty, i.IsDeleted, b.Qty })
            .Where(x => !x.IsDeleted && x.MinQty - 0m > 0m)
            .GroupBy(x => new { x.Id, x.Name, x.MinQty })
            .Select(g => new { g.Key.Id, g.Key.Name, g.Key.MinQty, Qty = g.Sum(x => (double)x.Qty) })
            .Where(x => x.Qty <= (double)x.MinQty)
            .OrderBy(x => x.Name)
            .Take(50)
            .ToListAsync(cancellationToken);

        // الرصيد اللي بيتعرض للمستخدم لازم يكون بالقيمة الحقيقية: الجمع اللي فوق بيحصل على
        // القيمة المخزّنة، فبنقرا أرصدة الأصناف دي بس (٥٠ صنف بالكتير) ونجمعها في الذاكرة.
        var lowIds = lowItems.Select(item => item.Id).ToList();
        var lowBalances = lowIds.Count == 0
            ? new List<(int ItemId, decimal Qty)>()
            : (await _db.StockBalances
                .Where(balance => lowIds.Contains(balance.ItemId))
                .Select(balance => new { balance.ItemId, balance.Qty })
                .ToListAsync(cancellationToken))
                .Select(row => (row.ItemId, row.Qty))
                .ToList();
        var qtyByItem = lowBalances
            .GroupBy(row => row.ItemId)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Qty));

        foreach (var item in lowItems)
        {
            var qty = qtyByItem.TryGetValue(item.Id, out var exact) ? exact : 0m;
            if (qty <= 0m)
            {
                alerts.Add(new HomeAlert($"out-of-stock:{item.Id}", "صنف خلص", item.Name,
                    $"الرصيد {qty:0.##} والحد الأدنى {item.MinQty:0.##}", "danger",
                    "فتح المخزون", "Items", item.Id, false, null));
            }
            else
            {
                alerts.Add(new HomeAlert($"below-min:{item.Id}", "صنف تحت الحد الأدنى", item.Name,
                    $"باقي {qty:0.##} والحد الأدنى {item.MinQty:0.##}", "warning",
                    "فتح المخزون", "Items", item.Id, false, null));
            }
        }

        var overdue = overdueAlreadyLoaded ?? await LoadOverdueAsync(today, cancellationToken);
        foreach (var row in overdue)
        {
            alerts.Add(new HomeAlert($"late-customer:{row.CustomerId}", "عميل متأخر", row.Customer,
                $"عليه {(row.Due).ToString("N0", CultureInfo.InvariantCulture)} ج.م — أقدم فاتورة {row.OldestInvoice} متأخرة {row.DaysLate} يوم", "warning",
                "كشف الحساب", "CustomerStatement", row.CustomerId, false, null));
        }

        // الترخيص: من الملف المخزّن، ولو مفيش بنقرا سجل الترخيص المحلي.
        var license = _license is null ? null : await _license.GetStoredLicenseAsync(cancellationToken);
        if (license is not null)
        {
            var days = (license.ExpiresAt.Date - DateTime.Today).Days;
            if (days <= 30)
            {
                alerts.Add(new HomeAlert($"license:{license.LicenseKey}", "ترخيص قرب يخلص", "ترخيص البرنامج",
                    days < 0 ? "الترخيص منتهي — البرنامج في وضع القراءة فقط"
                        : $"باقي {days} يوم على انتهاء الترخيص ({license.ExpiresAt:dd/MM/yyyy})",
                    days < 0 ? "danger" : "warning", "فتح الترخيص", "Settings", null, false, null));
            }
        }
        else
        {
            var soon = DateTime.Today.AddDays(30);
            var records = await _db.Licenses
                .Where(l => l.Status == "active" && l.ExpiresAt <= soon)
                .Select(l => new { l.Id, l.LicenseKey, l.ExpiresAt })
                .ToListAsync(cancellationToken);
            foreach (var record in records)
            {
                var days = (record.ExpiresAt.Date - DateTime.Today).Days;
                alerts.Add(new HomeAlert($"license:{record.LicenseKey}", "ترخيص قرب يخلص", "ترخيص البرنامج",
                    $"باقي {days} يوم ({record.ExpiresAt:dd/MM/yyyy})", days < 0 ? "danger" : "warning",
                    "فتح الترخيص", "Settings", null, false, null));
            }
        }

        var done = await _db.AlertAcknowledgements.ToDictionaryAsync(a => a.AlertKey, a => a.AcknowledgedAt, cancellationToken);
        return alerts.Select(a => done.TryGetValue(a.Key, out var at)
                ? a with { IsDone = true, DoneAt = at.ToLocalTime().ToString("dd/MM HH:mm") }
                : a)
            .OrderBy(a => a.IsDone)
            .ThenByDescending(a => a.Severity == "danger")
            .ToList();
    }

    public async Task AcknowledgeAlertAsync(string key, CancellationToken cancellationToken = default)
    {
        var existing = await _db.AlertAcknowledgements.FirstOrDefaultAsync(a => a.AlertKey == key, cancellationToken);
        if (existing is not null) return;

        _db.AlertAcknowledgements.Add(new Domain.Entities.AlertAcknowledgement
        {
            AlertKey = key,
            AcknowledgedAt = _clock.UtcNow,
            UserId = _user.UserId
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task UndoAcknowledgeAsync(string key, CancellationToken cancellationToken = default)
    {
        var existing = await _db.AlertAcknowledgements.FirstOrDefaultAsync(a => a.AlertKey == key, cancellationToken);
        if (existing is null) return;
        _db.AlertAcknowledgements.Remove(existing);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<CardPreferenceRow>> LoadCardPreferencesAsync(CancellationToken cancellationToken = default)
    {
        var userId = _user.UserId ?? 0;
        var saved = await _db.DashboardCardPreferences
            .Where(p => p.UserId == userId)
            .ToListAsync(cancellationToken);

        var rows = new List<CardPreferenceRow>();
        var order = 0;
        foreach (var card in CardCatalog)
        {
            var match = saved.FirstOrDefault(p => p.CardKey == card.Key);
            rows.Add(new CardPreferenceRow(card.Key, card.Title, match?.SortOrder ?? order, match?.IsHidden ?? false));
            order++;
        }

        return rows.OrderBy(r => r.SortOrder).ToList();
    }

    public async Task SaveCardPreferencesAsync(IReadOnlyList<(string Key, int SortOrder, bool IsHidden)> preferences,
        CancellationToken cancellationToken = default)
    {
        var userId = _user.UserId ?? 0;
        var saved = await _db.DashboardCardPreferences
            .Where(p => p.UserId == userId)
            .ToListAsync(cancellationToken);

        foreach (var preference in preferences)
        {
            var row = saved.FirstOrDefault(p => p.CardKey == preference.Key);
            if (row is null)
            {
                row = new Domain.Entities.DashboardCardPreference { UserId = userId, CardKey = preference.Key };
                _db.DashboardCardPreferences.Add(row);
            }

            row.SortOrder = preference.SortOrder;
            row.IsHidden = preference.IsHidden;
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>خطة اليوم: أوامر مستحقة النهاردة، مراحل مفتوحة، وعمال مطلوبين.</summary>
    public async Task<TodayPlan> LoadTodayPlanAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;

        var dueOrders = await _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.DueDate == today && !ClosedStatuses.Contains(o.Status))
            .OrderBy(o => o.OrderNumber)
            .Select(o => new { o.Id, o.OrderNumber, o.CustomerId, o.ProductName, o.Qty, o.Department, o.Status })
            .ToListAsync(cancellationToken);

        var todayCustomerIds = dueOrders.Select(o => o.CustomerId).Distinct().ToList();
        var customers = await _db.Customers
            .Where(c => todayCustomerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var orders = dueOrders.Select(o => new TodayOrderRow(o.Id, o.OrderNumber,
            customers.TryGetValue(o.CustomerId, out var name) ? name : "عميل",
            string.IsNullOrWhiteSpace(o.ProductName) ? "—" : o.ProductName!,
            o.Qty, o.Department == "printing" ? "طباعة" : "خياطة", TranslateStatus(o.Status))).ToList();

        var progress = await (
            from stage in _db.OrderStageProgress
            join order in _db.ProductionOrders on stage.ProductionOrderId equals order.Id
            join definition in _db.ProductionStages on stage.StageId equals definition.Id
            where !order.IsDeleted && !ClosedStatuses.Contains(order.Status)
                  && stage.Status != "done" && stage.Status != "completed"
            select new { stage.ProductionOrderId, definition.Name, stage.QtyCompleted, order.Qty }).ToListAsync(cancellationToken);

        var stages = progress
            .GroupBy(p => p.Name)
            .Select(g => new TodayStageRow(g.Key, g.Select(x => x.ProductionOrderId).Distinct().Count(),
                g.Sum(x => Math.Max(0, x.Qty - x.QtyCompleted))))
            .OrderByDescending(s => s.QtyRemaining)
            .ToList();

        var stageIds = progress.Select(p => p.Name).Distinct().ToList();
        var rates = await (
            from rate in _db.EmployeeStageRates
            join employee in _db.Employees on rate.EmployeeId equals employee.Id
            join stage in _db.ProductionStages on rate.StageId equals stage.Id
            where !employee.IsDeleted && stageIds.Contains(stage.Name)
            select new { stage.Name, employee.FullName, rate.PieceRate }).ToListAsync(cancellationToken);

        var workers = rates
            .OrderBy(r => r.Name).ThenByDescending(r => r.PieceRate)
            .Select(r => new NeededWorkerRow(r.Name, r.FullName, r.PieceRate))
            .ToList();

        var culture = new System.Globalization.CultureInfo("ar-EG");
        return new TodayPlan(orders, stages, workers, today.ToString("dddd d MMMM yyyy", culture));
    }

    private static string TranslateStatus(string status) => status switch
    {
        "new" => "جديد",
        "in_progress" or "inprogress" => "شغال",
        "paused" or "onhold" => "متوقف",
        "done" or "completed" => "خلص",
        "delivered" => "اتسلم",
        "cancelled" => "ملغي",
        _ => status
    };
}
