using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>حالة العميل الائتمانية: الحد، المتأخر بعد أيام السماح، وهل البيع متوقف عليه.</summary>
public sealed record CreditStanding(int CustomerId, string CustomerName, decimal Balance, decimal CreditLimit,
    decimal Overdue, int WorstOverdueDays, int GraceDays, bool IsOnHold, string? HoldReason, bool Blocked,
    string Reason)
{
    public decimal Headroom => CreditLimit <= 0m ? decimal.MaxValue : RoundingPolicy.Money(CreditLimit - Balance);
}

/// <summary>سطر شاشة متابعة الائتمان: كل عميل عنده رصيد أو تأخير.</summary>
public sealed record CreditBoardRow(int CustomerId, string Code, string Name, string? Phone, decimal Balance,
    decimal CreditLimit, decimal Overdue, int WorstOverdueDays, bool IsOnHold, string? HoldReason, string State);

/// <summary>
/// القسم ٧ — بنود ١٢٥ و١٢٧ و١٣٦: حد الائتمان وأيام السماح ووقف البيع، اعتماد الفاتورة قبل الترحيل،
/// والحد الأدنى لقيمة الفاتورة بسبب استثناء مسجّل.
/// </summary>
public sealed partial class SalesService
{
    /// <summary>حالة العميل الائتمانية في تاريخ: المتأخر بيتحسب بعد أيام السماح (سماح العميل ثم الإعداد).</summary>
    public async Task<CreditStanding?> CreditStandingAsync(int customerId, DateOnly? asOf = null,
        CancellationToken cancellationToken = default)
    {
        var customer = await _db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted, cancellationToken);
        if (customer is null) return null;

        var today = asOf ?? _clock.Today;
        var grace = customer.GraceDays > 0
            ? customer.GraceDays
            : (int)await _settings.GetDecimalAsync(SettingKeys.CreditGraceDays, 0m, cancellationToken);

        var open = await _db.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == customerId && !i.IsDeleted
                        && i.Status != InvoiceStatus.Cancelled && i.Status != InvoiceStatus.Paid)
            .Select(i => new { i.InvoiceNumber, i.DueDate, i.Total, i.PaidAmount, i.FxRate })
            .ToListAsync(cancellationToken);

        var overdueRows = open
            .Where(i => i.DueDate is not null && i.DueDate.Value.AddDays(grace) < today
                        && i.Total - i.PaidAmount > 0m)
            .ToList();

        // المتأخر بالعملة الأساسية: فاتورة ١٠٠ دولار (×٥٠) متأخرة بـ١٠٠ مش بـ٥٠٠٠ كانت بتخلي
        // البرنامج يفتح البيع لعميل متأخر فعلًا (أو يوقفه بالغلط في الحالة العكسية).
        var overdue = RoundingPolicy.Money(overdueRows.Sum(i =>
            CurrencyService.ToBase(i.Total - i.PaidAmount, i.FxRate)));
        var worstDays = overdueRows.Count == 0
            ? 0
            : overdueRows.Max(i => today.DayNumber - i.DueDate!.Value.DayNumber);

        var blockOverdue = await _settings.GetBoolAsync(SettingKeys.BlockOverdueCustomers, true, cancellationToken);
        var blocked = customer.IsOnHold || (blockOverdue && overdue > 0m);

        var reason = customer.IsOnHold
            ? $"العميل موقوف: {customer.HoldReason ?? "بطلب من الإدارة"}"
            : overdue > 0m
                ? $"العميل متأخر بمبلغ {(overdue).ToString("N2", CultureInfo.InvariantCulture)} وأقدم فاتورة متأخرة {worstDays} يوم بعد أيام السماح ({grace} يوم)"
                : "العميل منتظم في السداد";

        return new CreditStanding(customer.Id, customer.Name, RoundingPolicy.Money(customer.Balance),
            customer.CreditLimit, overdue, Math.Max(0, worstDays), grace, customer.IsOnHold, customer.HoldReason,
            blocked, reason);
    }

    /// <summary>شاشة متابعة الائتمان: كل عميل عنده رصيد، والأشد تأخيرًا الأول.</summary>
    public async Task<IReadOnlyList<CreditBoardRow>> CreditBoardAsync(DateOnly? asOf = null,
        CancellationToken cancellationToken = default)
    {
        var customers = await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted)
            .Select(c => new { c.Id, c.Code, c.Name, c.Phone, c.Balance, c.CreditLimit, c.GraceDays,
                c.IsOnHold, c.HoldReason })
            .ToListAsync(cancellationToken);

        var shown = customers
            .Where(c => !(c.Balance == 0m && !c.IsOnHold && c.CreditLimit == 0m)).ToList();
        var customerIds = shown.Select(c => c.Id).ToList();

        // فواتير كل العملاء المعروضين باستعلام واحد بدل CreditStandingAsync لكل عميل (N+1) —
        // نفس حساب المتأخر وأيام السماح اللي في CreditStandingAsync بالحرف.
        var today = asOf ?? _clock.Today;
        var defaultGrace = (int)await _settings.GetDecimalAsync(SettingKeys.CreditGraceDays, 0m, cancellationToken);
        var openByCustomer = customerIds.Count == 0
            ? new Dictionary<int, List<(DateOnly? DueDate, decimal Total, decimal PaidAmount)>>()
            : (await _db.Invoices.AsNoTracking()
                .Where(i => customerIds.Contains(i.CustomerId) && !i.IsDeleted
                            && i.Status != InvoiceStatus.Cancelled && i.Status != InvoiceStatus.Paid)
                .Select(i => new { i.CustomerId, i.DueDate, i.Total, i.PaidAmount, i.FxRate })
                .ToListAsync(cancellationToken))
            .GroupBy(i => i.CustomerId)
            .ToDictionary(g => g.Key, g => g
                .Select(i => (i.DueDate, Total: CurrencyService.ToBase(i.Total, i.FxRate),
                    PaidAmount: CurrencyService.ToBase(i.PaidAmount, i.FxRate)))
                .ToList());

        var rows = new List<CreditBoardRow>(shown.Count);
        foreach (var customer in shown)
        {
            var grace = customer.GraceDays > 0 ? customer.GraceDays : defaultGrace;
            var overdueRows = openByCustomer.GetValueOrDefault(customer.Id, new())
                .Where(i => i.DueDate is not null && i.DueDate.Value.AddDays(grace) < today
                            && i.Total - i.PaidAmount > 0m)
                .ToList();
            var overdue = RoundingPolicy.Money(overdueRows.Sum(i => i.Total - i.PaidAmount));
            var worstDays = overdueRows.Count == 0
                ? 0
                : Math.Max(0, overdueRows.Max(i => today.DayNumber - i.DueDate!.Value.DayNumber));

            var state = customer.IsOnHold
                ? "موقوف"
                : overdue > 0m
                    ? "متأخر"
                    : customer.CreditLimit > 0m && customer.Balance > customer.CreditLimit
                        ? "تعدّى الحد"
                        : "منتظم";

            rows.Add(new CreditBoardRow(customer.Id, customer.Code, customer.Name, customer.Phone,
                RoundingPolicy.Money(customer.Balance), customer.CreditLimit, overdue, worstDays,
                customer.IsOnHold, customer.HoldReason, state));
        }

        return rows.OrderByDescending(r => r.Overdue).ThenByDescending(r => r.Balance).ToList();
    }

    /// <summary>وقف أو فك وقف العميل بسبب مسجّل — الوقف بيمنع أي فاتورة جديدة.</summary>
    public async Task<Result> SetCustomerHoldAsync(int customerId, bool onHold, string? reason,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Edit))
            return Result.Failure(new Error("sales.permission", "لا تملك صلاحية تعديل العملاء"));
        if (onHold && string.IsNullOrWhiteSpace(reason))
            return Result.Failure(new Error("sales.holdReason", "سبب وقف العميل مطلوب"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted,
            cancellationToken);
        if (customer is null) return Result.Failure(new Error("sales.customer", "العميل غير موجود"));

        var was = customer.IsOnHold;
        customer.IsOnHold = onHold;
        customer.HoldReason = onHold ? reason?.Trim() : null;
        customer.HoldSince = onHold ? _clock.Today : null;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(onHold ? "customer.hold" : "customer.release", nameof(Customer),
            customerId.ToString(), oldValueJson: $"hold={was}", newValueJson: $"hold={onHold}",
            reason: reason, cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>موافقة مسجّلة على تجاوز وقف/تأخير العميل — بترجع رقم الموافقة اللي بيتحفظ على الفاتورة.</summary>
    public Task<Result<ApprovalRecord>> ApproveCreditHoldAsync(int customerId, string approvedByName, string reason,
        CancellationToken cancellationToken = default) =>
        ApproveAsync("sales", "credit_hold", nameof(Customer), customerId, null, null, approvedByName, reason,
            cancellationToken);

    /// <summary>بوابة الوقف والتأخير قبل إصدار الفاتورة — التجاوز بموافقة مسجّلة فقط.</summary>
    internal async Task<Result> CreditHoldGateAsync(int customerId, int? creditHoldApprovalId,
        CancellationToken cancellationToken = default)
    {
        var standing = await CreditStandingAsync(customerId, null, cancellationToken);
        if (standing is null) return Result.Failure(new Error("sales.customer", "العميل غير موجود"));
        if (!standing.Blocked) return Result.Success();

        if (creditHoldApprovalId is null)
            return Result.Failure(new Error("sales.creditHold",
                $"{standing.Reason} — البيع موقوف لحد التحصيل، أو محتاج موافقة تجاوز مسجّلة"));

        var approval = await _db.ApprovalRecords.AsNoTracking().FirstOrDefaultAsync(
            a => a.Id == creditHoldApprovalId.Value && a.Kind == "credit_hold"
                 && a.EntityType == nameof(Customer) && a.EntityId == customerId, cancellationToken);

        return approval is null
            ? Result.Failure(new Error("sales.creditHoldApproval", "موافقة تجاوز الوقف غير موجودة لهذا العميل"))
            : Result.Success();
    }

    /// <summary>
    /// بوابة اعتماد الفاتورة: فوق حد الاعتماد مفيش ترحيل غير بعد موافقة مدير مسجّلة،
    /// وأول مرة بيتسجل طلب موافقة وبيرجع للمستخدم إن الفاتورة مستنية الاعتماد.
    /// </summary>
    internal async Task<Result<int?>> InvoiceApprovalGateAsync(int customerId, decimal total,
        int? approvalRequestId, CancellationToken cancellationToken = default)
    {
        var threshold = await _settings.GetDecimalAsync(SettingKeys.InvoiceApprovalThreshold, 0m, cancellationToken);
        if (threshold <= 0m || total < threshold) return Result.Success<int?>(null);

        if (approvalRequestId is int requestId)
        {
            var request = await _db.ApprovalRequests.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
            if (request is null)
                return Result.Failure<int?>(new Error("sales.approval.missing", "طلب الموافقة غير موجود"));
            if (!string.Equals(request.Status, "approved", StringComparison.OrdinalIgnoreCase))
                return Result.Failure<int?>(new Error("sales.approval.pending",
                    $"الفاتورة مستنية اعتماد المدير — حالة الطلب «{request.Status}»"));

            // الاعتماد لمبلغ معيّن مايغطّيش مبلغ أكبر: المبلغ بيتقري من الطلب نفسه،
            // والطلب اللي اتصرف في فاتورة تانية مايتعدّدش (الاعتماد لفاتورة واحدة).
            var approvedTotal = ReadApprovedTotal(request.PayloadJson);
            if (approvedTotal is { } approved && approved + 0.01m < total)
                return Result.Failure<int?>(new Error("sales.approval.amount",
                    $"الاعتماد ده لمبلغ {(approved).ToString("N2", CultureInfo.InvariantCulture)} والفاتورة " +
                    $"{(total).ToString("N2", CultureInfo.InvariantCulture)} — محتاج اعتماد للمبلغ الأكبر"));

            if (await _db.Invoices.AsNoTracking()
                    .AnyAsync(i => i.ApprovalRequestId == requestId, cancellationToken))
                return Result.Failure<int?>(new Error("sales.approval.used",
                    "طلب الاعتماد ده اتصرف في فاتورة تانية — سجّل طلب اعتماد جديد للفاتورة دي"));

            return Result.Success<int?>(requestId);
        }

        var pending = await _db.ApprovalRequests.AsNoTracking().FirstOrDefaultAsync(
            r => r.EntityName == nameof(Invoice) && r.EntityId == customerId.ToString()
                 && r.ActionKey == SensitiveActions.InvoiceOverThreshold && r.Status == "pending",
            cancellationToken);

        if (pending is null)
        {
            _db.ApprovalRequests.Add(new ApprovalRequest
            {
                ActionKey = SensitiveActions.InvoiceOverThreshold,
                EntityName = nameof(Invoice),
                EntityId = customerId.ToString(),
                PayloadJson = $"total={total};customer={customerId}",
                Note = $"فاتورة بقيمة {(total).ToString("N2", CultureInfo.InvariantCulture)} فوق حد الاعتماد {(threshold).ToString("N2", CultureInfo.InvariantCulture)}",
                Status = "pending",
                RequestedByUserId = _currentUser.UserId,
                RequestedAt = _clock.UtcNow
            });
            await _db.SaveChangesAsync(cancellationToken);
        }

        return Result.Failure<int?>(new Error("sales.approval",
            $"الفاتورة ({(total).ToString("N2", CultureInfo.InvariantCulture)}) فوق حد الاعتماد ({(threshold).ToString("N2", CultureInfo.InvariantCulture)}) — اتسجل طلب موافقة للمدير، وبعد الاعتماد أعد الترحيل"));
    }

    /// <summary>قراءة المبلغ المعتمد من حمولة طلب الاعتماد («total=...;customer=...») — null لو مش مكتوب.</summary>
    private static decimal? ReadApprovedTotal(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return null;

        foreach (var part in payload.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!part.StartsWith("total=", StringComparison.OrdinalIgnoreCase)) continue;
            var text = part["total=".Length..];
            if (decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var total)) return total;
        }

        return null;
    }

    /// <summary>الحد الأدنى لقيمة الفاتورة — أقل منه لازم سبب استثناء مسجّل على الفاتورة.</summary>
    internal async Task<Result<string?>> MinInvoiceValueGateAsync(decimal total, string? exceptionReason,
        CancellationToken cancellationToken = default)
    {
        var minimum = await _settings.GetDecimalAsync(SettingKeys.MinInvoiceTotal, 0m, cancellationToken);
        if (minimum <= 0m || total >= minimum) return Result.Success<string?>(null);

        if (string.IsNullOrWhiteSpace(exceptionReason))
            return Result.Failure<string?>(new Error("sales.minTotal",
                $"أقل قيمة فاتورة مسموحة {(minimum).ToString("N2", CultureInfo.InvariantCulture)} — لو الفاتورة لازم تخرج، اكتب سبب الاستثناء"));

        return Result.Success<string?>(exceptionReason.Trim());
    }
}
