using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record SalesRepRow(int Id, string Code, string Name, string? Phone, decimal CommissionPct, bool IsActive);

/// <summary>سطر تقرير العمولات: مبيعات المندوب وعمولته وحالة الترحيل والصرف.</summary>
public sealed record CommissionReportRow(int RepId, string Code, string Name, decimal CommissionPct, int Invoices,
    decimal NetSales, decimal Commission, decimal Posted, decimal Paid);

/// <summary>عرض مرفوض: قيمته وسبب الرفض.</summary>
public sealed record LostQuoteRow(int QuoteId, string Number, string Customer, DateOnly Date, decimal Total,
    string? Reason, DateOnly? FollowUp);

/// <summary>صنف مطلوب في عروض مرفوضة — مؤشر على طلب ماتخدمش.</summary>
public sealed record LostItemRow(int? ItemId, string Description, decimal Qty, decimal Value);

public sealed record LostSalesResult(decimal RejectedValue, decimal CancelledInvoicesValue,
    IReadOnlyList<LostQuoteRow> RejectedQuotes, IReadOnlyList<LostItemRow> LostItems, IReadOnlyList<string> Reasons);

/// <summary>ربحية عميل بعد خصم المرتجعات والتكلفة.</summary>
/// <summary>
/// ربحية عميل. <see cref="CostMissing"/> = مفيش أي سطر ليه تكلفة مسجّلة (كل الأصناف متوسط تكلفتها صفر)،
/// و<see cref="CostIncomplete"/> = بعض السطور بس بتكلفة مسجّلة. الأول بيتعرض «—» والتاني رقم + تحذير.
/// </summary>
public sealed record CustomerProfitRow(int CustomerId, string Code, string Name, decimal Revenue, decimal Returns,
    decimal Cost, decimal Profit, decimal? MarginPct, int InvoiceCount,
    bool CostMissing = false, bool CostIncomplete = false);

/// <summary>
/// القسم ٧ — بنود ١٣١ و١٣٥ و١٤٠: مندوبين وعمولات بترحيل وصرف، ربحية العميل والصنف بعد المرتجعات،
/// وتحليل فقد المبيعات بالأسباب.
/// </summary>
public sealed partial class SalesService
{
    // ===== ١٣١: مندوبين وعمولات =====

    public async Task<Result<SalesRepresentative>> SaveRepAsync(int? id, string code, string name, string? phone,
        decimal commissionPct, bool isActive = true, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Edit))
            return Result.Failure<SalesRepresentative>(new Error("sales.permission", "لا تملك صلاحية إدارة المندوبين"));
        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure<SalesRepresentative>(new Error("sales.rep.name", "اسم المندوب مطلوب"));
        if (commissionPct < 0m || commissionPct > 100m)
            return Result.Failure<SalesRepresentative>(new Error("sales.rep.pct", "نسبة العمولة بين 0 و100"));

        SalesRepresentative rep;
        if (id is int repId)
        {
            var existing = await _db.SalesRepresentatives.FirstOrDefaultAsync(r => r.Id == repId, cancellationToken);
            if (existing is null)
                return Result.Failure<SalesRepresentative>(new Error("sales.rep.missing", "المندوب غير موجود"));
            rep = existing;
        }
        else
        {
            rep = new SalesRepresentative { CreatedAt = _clock.UtcNow };
            _db.SalesRepresentatives.Add(rep);
        }

        rep.Code = code.Trim();
        rep.Name = name.Trim();
        rep.Phone = phone;
        rep.CommissionPct = RoundingPolicy.Percent(commissionPct);
        rep.IsActive = isActive;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("sales.rep.save", nameof(SalesRepresentative), rep.Id.ToString(),
            newValueJson: $"code={rep.Code};pct={rep.CommissionPct};active={rep.IsActive}",
            cancellationToken: cancellationToken);

        return Result.Success(rep);
    }

    public async Task<IReadOnlyList<SalesRepRow>> ListRepsAsync(CancellationToken cancellationToken = default) =>
        await _db.SalesRepresentatives.AsNoTracking().OrderBy(r => r.Name)
            .Select(r => new SalesRepRow(r.Id, r.Code, r.Name, r.Phone, r.CommissionPct, r.IsActive))
            .ToListAsync(cancellationToken);

    /// <summary>تقرير عمولات الشهر: لكل مندوب مبيعاته وعمولته المستحقة والمرحّلة والمصروفة.</summary>
    public async Task<IReadOnlyList<CommissionReportRow>> CommissionReportAsync(int year, int month,
        CancellationToken cancellationToken = default)
    {
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);

        var reps = await _db.SalesRepresentatives.AsNoTracking().ToListAsync(cancellationToken);
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => i.SalesRepId != null && !i.IsDeleted && i.Status != InvoiceStatus.Cancelled
                        && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .Select(i => new { i.SalesRepId, i.Total, i.VatAmount, i.CommissionAmount, i.CommissionPosted,
                i.CommissionPaidAt, i.FxRate })
            .ToListAsync(cancellationToken);

        var rows = new List<CommissionReportRow>();
        foreach (var rep in reps)
        {
            var own = invoices.Where(i => i.SalesRepId == rep.Id).ToList();
            if (own.Count == 0) continue;

            rows.Add(new CommissionReportRow(rep.Id, rep.Code, rep.Name, rep.CommissionPct, own.Count,
                RoundingPolicy.Money(own.Sum(i => CurrencyService.ToBase(i.Total - i.VatAmount, i.FxRate))),
                RoundingPolicy.Money(own.Sum(i => i.CommissionAmount)),
                RoundingPolicy.Money(own.Where(i => i.CommissionPosted).Sum(i => i.CommissionAmount)),
                RoundingPolicy.Money(own.Where(i => i.CommissionPaidAt is not null).Sum(i => i.CommissionAmount))));
        }

        return rows.OrderByDescending(r => r.Commission).ToList();
    }

    /// <summary>ترحيل عمولات الشهر: مصروف عمولات مقابل عمولات مستحقة، مرة واحدة لكل فاتورة.</summary>
    public async Task<Result<decimal>> PostCommissionsAsync(int year, int month, DateOnly postingDate,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Edit))
            return Result.Failure<decimal>(new Error("sales.permission", "لا تملك صلاحية ترحيل العمولات"));

        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);

        var invoices = await _db.Invoices
            .Where(i => i.SalesRepId != null && !i.IsDeleted && i.Status != InvoiceStatus.Cancelled
                        && !i.CommissionPosted && i.CommissionAmount > 0m
                        && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .ToListAsync(cancellationToken);

        if (invoices.Count == 0)
            return Result.Failure<decimal>(new Error("sales.commission.nothing",
                "مفيش عمولات غير مرحّلة في الشهر ده"));

        var total = RoundingPolicy.Money(invoices.Sum(i => i.CommissionAmount));

        var expenseId = await _posting.ResolveAccountIdOrAsync(AccountKeys.CommissionsExpense,
            AccountKeys.OperatingExpenses, cancellationToken);
        var payableId = await _posting.ResolveAccountIdOrAsync(AccountKeys.CommissionsPayable,
            AccountKeys.AccountsPayable, cancellationToken);
        if (expenseId is null || payableId is null)
            return Result.Failure<decimal>(new Error("sales.mapping", "ربط الحسابات غير مكتمل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(postingDate, new[]
        {
            new JournalLineRequest(expenseId.Value, total, 0m, null, $"عمولات مندوبين {month:00}/{year}"),
            new JournalLineRequest(payableId.Value, 0m, total, null, "عمولات مستحقة")
        }, "system", $"عمولات مندوبين {month:00}/{year}", "MonthlyCommissions"), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<decimal>(posted.Error);
        }

        foreach (var invoice in invoices) invoice.CommissionPosted = true;
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("sales.commission.post", nameof(Invoice), null,
            newValueJson: $"month={year}-{month:00};total={total};invoices={invoices.Count}",
            cancellationToken: cancellationToken);

        return Result.Success(total);
    }

    /// <summary>صرف عمولات الشهر من خزنة: عمولات مستحقة مقابل الخزنة.</summary>
    public async Task<Result<decimal>> PayCommissionsAsync(int year, int month, DateOnly paymentDate,
        int cashBoxId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Edit))
            return Result.Failure<decimal>(new Error("sales.permission", "لا تملك صلاحية صرف العمولات"));

        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);

        var invoices = await _db.Invoices
            .Where(i => i.SalesRepId != null && !i.IsDeleted && i.CommissionPosted && i.CommissionPaidAt == null
                        && i.CommissionAmount > 0m && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .ToListAsync(cancellationToken);

        if (invoices.Count == 0)
            return Result.Failure<decimal>(new Error("sales.commission.unposted",
                "مفيش عمولات مرحّلة وغير مصروفة في الشهر ده — رحّل العمولات الأول"));

        var total = RoundingPolicy.Money(invoices.Sum(i => i.CommissionAmount));

        var cashAccountId = await ResolveCashBoxAccountAsync(cashBoxId, cancellationToken);
        var payableId = await _posting.ResolveAccountIdOrAsync(AccountKeys.CommissionsPayable,
            AccountKeys.AccountsPayable, cancellationToken);
        if (cashAccountId is null || payableId is null)
            return Result.Failure<decimal>(new Error("sales.mapping", "ربط الحسابات غير مكتمل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(paymentDate, new[]
        {
            new JournalLineRequest(payableId.Value, total, 0m, null, $"صرف عمولات {month:00}/{year}"),
            new JournalLineRequest(cashAccountId.Value, 0m, total, null, "صرف عمولات مندوبين")
        }, "system", $"صرف عمولات {month:00}/{year}", "MonthlyCommissionsPayout"), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<decimal>(posted.Error);
        }

        var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == cashBoxId, cancellationToken);
        if (box is not null) box.Balance = RoundingPolicy.Money(box.Balance - total);

        foreach (var invoice in invoices) invoice.CommissionPaidAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("sales.commission.pay", nameof(SalesRepresentative), null,
            newValueJson: $"month={year}-{month:00};total={total};cashbox={cashBoxId}",
            cancellationToken: cancellationToken);

        return Result.Success(total);
    }

    // ===== ١٣٥: ربحية العميل =====

    /// <summary>
    /// ربحية كل عميل في الفترة: المبيعات ناقص المرتجعات ناقص تكلفة البضاعة (WAC)،
    /// والترتيب بالربح مش بالمبيعات.
    /// </summary>
    public async Task<IReadOnlyList<CustomerProfitRow>> CustomerProfitabilityAsync(DateOnly fromDate,
        DateOnly toDate, int top = 100, CancellationToken cancellationToken = default)
    {
        // كل حاجة بتيجي من القاعدة بجوين، ومفيش أي قايمة معرّفات في الذاكرة —
        // الطريقة القديمة كانت بتحط ١٥٠ ألف معرّف فاتورة في IN فتفشل على القواعد الكبيرة.
        var revenue = await (
            from invoice in _db.Invoices.AsNoTracking()
            join customer in _db.Customers.AsNoTracking() on invoice.CustomerId equals customer.Id
            where !invoice.IsDeleted && invoice.Status != InvoiceStatus.Cancelled
                  && invoice.InvoiceDate >= fromDate && invoice.InvoiceDate <= toDate
            select new
            {
                customer.Id, customer.Code, customer.Name,
                InvoiceId = invoice.Id, invoice.Total, invoice.VatAmount, invoice.FxRate
            }).ToListAsync(cancellationToken);

        var costs = await (
            from invoice in _db.Invoices.AsNoTracking()
            join line in _db.InvoiceLines.AsNoTracking() on invoice.Id equals line.InvoiceId
            join item in _db.Items.AsNoTracking() on line.ItemId equals (int?)item.Id into joined
            from item in joined.DefaultIfEmpty()
            where !invoice.IsDeleted && invoice.Status != InvoiceStatus.Cancelled
                  && invoice.InvoiceDate >= fromDate && invoice.InvoiceDate <= toDate
            // left join: السطر اللي مالوش صنف كان بيتشال من الجمع، فتكلفته بتختفي وربحه = إيراده.
            select new { invoice.CustomerId, line.Qty, AvgCost = item == null ? (decimal?)null : item.AvgCost })
            .ToListAsync(cancellationToken);

        // الإشعار الدائن مالهوش عملة: بياخد سعر صرف فاتورته.
        // بنقرا الإشعارات ككيانات (مش projection) وسعر الصرف من قاموس، والضرب في الذاكرة.
        var creditNotes = await _db.CreditNotes.AsNoTracking()
            .Where(c => c.IssueDate >= fromDate && c.IssueDate <= toDate)
            .ToListAsync(cancellationToken);
        var noteInvoiceIds = creditNotes.Select(c => c.InvoiceId).Distinct().ToList();
        var fxByInvoice = noteInvoiceIds.Count == 0
            ? new Dictionary<int, decimal>()
            : (await _db.Invoices.AsNoTracking()
                    .Where(i => noteInvoiceIds.Contains(i.Id))
                    .Select(i => new { i.Id, i.FxRate })
                    .ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id, i => i.FxRate <= 0m ? 1m : i.FxRate);

        var costByCustomer = new Dictionary<int, decimal>();
        // عدد السطور اللي تكلفتها مش مسجّلة وعدد اللي مسجّلة — بيهم بنفرّق بين «مفيش تكلفة خالص»
        // و«بعض التكلفة» و«كله مسجّل». من غيرهم الصفر كان بيعدّي كأنه تكلفة مقاسة.
        var uncostedLines = new Dictionary<int, int>();
        var costedLines = new Dictionary<int, int>();
        foreach (var line in costs)
        {
            if (line.AvgCost is not { } avgCost || avgCost <= 0m)
            {
                uncostedLines[line.CustomerId] = uncostedLines.TryGetValue(line.CustomerId, out var seen)
                    ? seen + 1
                    : 1;
                continue;
            }

            var value = line.Qty * avgCost;
            costByCustomer[line.CustomerId] = costByCustomer.TryGetValue(line.CustomerId, out var current)
                ? current + value
                : value;
            costedLines[line.CustomerId] = costedLines.TryGetValue(line.CustomerId, out var counted)
                ? counted + 1
                : 1;
        }

        var returnsByCustomer = new Dictionary<int, decimal>();
        foreach (var credit in creditNotes)
        {
            var value = CurrencyService.ToBase(credit.Total - credit.VatAmount,
                fxByInvoice.TryGetValue(credit.InvoiceId, out var noteFx) ? noteFx : 1m);
            returnsByCustomer[credit.CustomerId] = returnsByCustomer.TryGetValue(credit.CustomerId, out var current)
                ? current + value
                : value;
        }

        var rows = new List<CustomerProfitRow>();
        foreach (var group in revenue.GroupBy(i => new { i.Id, i.Code, i.Name }))
        {
            var customerRevenue = RoundingPolicy.Money(group
                .Sum(i => CurrencyService.ToBase(i.Total - i.VatAmount, i.FxRate)));
            var returned = RoundingPolicy.Money(returnsByCustomer.TryGetValue(group.Key.Id, out var credit)
                ? credit
                : 0m);
            var cost = RoundingPolicy.Money(costByCustomer.TryGetValue(group.Key.Id, out var lineCost) ? lineCost : 0m);
            var net = RoundingPolicy.Money(customerRevenue - returned);
            var profit = RoundingPolicy.Money(net - cost);
            var margin = MarginMath.MarginPct(net, cost, costRecorded: cost > 0m);

            var uncosted = uncostedLines.TryGetValue(group.Key.Id, out var missing) ? missing : 0;
            var costed = costedLines.TryGetValue(group.Key.Id, out var priced) ? priced : 0;
            rows.Add(new CustomerProfitRow(group.Key.Id, group.Key.Code, group.Key.Name, customerRevenue, returned,
                cost, profit, margin, group.Select(i => i.InvoiceId).Distinct().Count(),
                CostMissing: uncosted > 0 && costed == 0,
                CostIncomplete: uncosted > 0 && costed > 0));
        }

        return rows.OrderByDescending(r => r.Profit).Take(Math.Max(1, top)).ToList();
    }

    // ===== ١٤٠: تحليل فقد المبيعات =====

    /// <summary>
    /// فقد المبيعات: عروض مرفوضة بأسبابها، والكميات المطلوبة فيها (طلب ماتخدمش)،
    /// وفواتير ملغاة — أرقام تسعير وتشغيل مش إحساس.
    /// </summary>
    public async Task<LostSalesResult> LostSalesAnalysisAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var rejected = await (
            from quote in _db.Quotes.AsNoTracking()
            join customer in _db.Customers on quote.CustomerId equals customer.Id
            where !quote.IsDeleted && quote.FollowUpStatus == "rejected"
                  && quote.QuoteDate >= fromDate && quote.QuoteDate <= toDate
            orderby quote.QuoteDate descending
            select new { quote.Id, quote.QuoteNumber, customer.Name, quote.QuoteDate, quote.Total, quote.LostReason,
                quote.NextFollowUpDate }).ToListAsync(cancellationToken);

        var rejectedIds = rejected.Select(r => r.Id).ToList();
        var rejectedLines = await _db.QuoteLines.AsNoTracking()
            .Where(l => rejectedIds.Contains(l.QuoteId))
            .Select(l => new { l.QuoteId, l.ItemId, l.Description, l.Qty, l.Net })
            .ToListAsync(cancellationToken);

        var lostItems = rejectedLines
            .GroupBy(l => new { l.ItemId, l.Description })
            .Select(g => new LostItemRow(g.Key.ItemId, g.Key.Description ?? "بدون وصف",
                RoundingPolicy.Quantity(g.Sum(x => x.Qty)), RoundingPolicy.Money(g.Sum(x => x.Net))))
            .OrderByDescending(r => r.Value)
            .ToList();

        var cancelled = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status == InvoiceStatus.Cancelled
                        && i.InvoiceDate >= fromDate && i.InvoiceDate <= toDate)
            .Select(i => new { i.Id, i.Total }).ToListAsync(cancellationToken);

        var reasons = rejected
            .GroupBy(r => string.IsNullOrWhiteSpace(r.LostReason) ? "بدون سبب مسجّل" : r.LostReason!.Trim())
            .OrderByDescending(g => g.Sum(x => x.Total))
            .Select(g => $"{g.Key}: {g.Count()} عرض بقيمة {(RoundingPolicy.Money(g.Sum(x => x.Total))).ToString("N2", CultureInfo.InvariantCulture)}")
            .ToList();

        return new LostSalesResult(
            RoundingPolicy.Money(rejected.Sum(r => r.Total)),
            RoundingPolicy.Money(cancelled.Sum(c => c.Total)),
            rejected.Select(r => new LostQuoteRow(r.Id, r.QuoteNumber, r.Name, r.QuoteDate, r.Total, r.LostReason,
                r.NextFollowUpDate)).ToList(),
            lostItems,
            reasons);
    }
}
