using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>تخصيص مبلغ من دفعة على فاتورة محددة.</summary>
public sealed record AllocationRequest(int InvoiceId, decimal Amount);

/// <summary>نتيجة تحصيل بتخصيص يدوي: الموزّع على الفواتير والباقي رصيد دائن للعميل.</summary>
public sealed record ManualAllocationResult(int CustomerId, decimal Amount, decimal Allocated, decimal ToCreditBalance,
    IReadOnlyList<CollectionAllocation> Allocations, int? JournalEntryId);

/// <summary>سطر تذكير تحصيل جاهز للإرسال.</summary>
public sealed record CollectionReminderRow(int CustomerId, string Code, string Name, string? Phone, decimal Overdue,
    int WorstDays, string Bucket, string Message, DateOnly? LastContact, string? LastResult);

/// <summary>سطر كشف حساب شهري جاهز للإرسال.</summary>
public sealed record StatementBatchRow(int CustomerId, string Code, string Name, string? Phone, decimal Balance,
    int OpenInvoices, string Message, DateOnly? LastSentOn);

/// <summary>
/// القسم ٧ — بنود ١٢٦ و١٢٩ و١٣٨: توزيع الدفعة على فواتير محددة (والباقي رصيد دائن)،
/// تذكيرات التحصيل ٣٠/٦٠/٩٠ بمحتوى جاهز وسجل تواصل، وكشف الحساب الشهري بسجل إرسال.
/// </summary>
public sealed partial class SalesService
{
    // ===== ١٢٦: توزيع الدفعة على الفواتير =====

    /// <summary>اقتراح توزيع تلقائي (الأقدم أولًا) قبل التنفيذ — للمعاينة في الشاشة.</summary>
    public async Task<IReadOnlyList<CollectionAllocation>> SuggestAllocationAsync(int customerId, decimal amount,
        CancellationToken cancellationToken = default)
    {
        if (amount <= 0m) return Array.Empty<CollectionAllocation>();

        var open = await _db.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == customerId && !i.IsDeleted
                        && i.Status != InvoiceStatus.Cancelled && i.Status != InvoiceStatus.Paid)
            .OrderBy(i => i.InvoiceDate).ThenBy(i => i.Id)
            .Select(i => new { i.Id, i.InvoiceNumber, i.InvoiceDate, i.Total, i.PaidAmount })
            .ToListAsync(cancellationToken);

        var rows = new List<CollectionAllocation>();
        var remaining = RoundingPolicy.Money(amount);
        foreach (var invoice in open)
        {
            if (remaining <= 0m) break;
            var due = RoundingPolicy.Money(invoice.Total - invoice.PaidAmount);
            if (due <= 0m) continue;
            var part = Math.Min(due, remaining);
            remaining = RoundingPolicy.Money(remaining - part);
            rows.Add(new CollectionAllocation(invoice.Id, invoice.InvoiceNumber, invoice.InvoiceDate, part));
        }

        return rows;
    }

    /// <summary>
    /// تحصيل بتخصيص: كل مبلغ بيتحدد على فاتورته، والباقي بيفضل رصيد دائن للعميل،
    /// بقيد واحد: خزنة/بنك مقابل عملاء + دفعات مقدمة للباقي.
    /// </summary>
    public async Task<Result<ManualAllocationResult>> CollectAllocatedAsync(int customerId, decimal amount,
        DateOnly date, string method, int? cashBoxId, string? reference, string? notes,
        IReadOnlyList<AllocationRequest> allocations, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Sales, PermissionAction.Create))
            return Result.Failure<ManualAllocationResult>(new Error("sales.permission", "لا تملك صلاحية تسجيل تحصيل"));
        if (amount <= 0m)
            return Result.Failure<ManualAllocationResult>(new Error("sales.amount", "المبلغ يجب أن يكون أكبر من صفر"));
        if (allocations.Count == 0)
            return Result.Failure<ManualAllocationResult>(new Error("sales.allocations",
                "حدد الفواتير اللي هيتوزّع عليها المبلغ"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted,
            cancellationToken);
        if (customer is null)
            return Result.Failure<ManualAllocationResult>(new Error("sales.customer", "العميل غير موجود"));

        var ids = allocations.Select(a => a.InvoiceId).Distinct().ToList();
        var invoices = await _db.Invoices
            .Where(i => ids.Contains(i.Id) && !i.IsDeleted)
            .ToListAsync(cancellationToken);

        var requested = 0m;
        foreach (var allocation in allocations)
        {
            if (allocation.Amount <= 0m)
                return Result.Failure<ManualAllocationResult>(new Error("sales.allocation.amount",
                    "مبلغ التخصيص لازم يكون أكبر من صفر"));

            var invoice = invoices.FirstOrDefault(i => i.Id == allocation.InvoiceId);
            if (invoice is null)
                return Result.Failure<ManualAllocationResult>(new Error("sales.allocation.invoice",
                    $"الفاتورة {allocation.InvoiceId} غير موجودة"));
            if (invoice.CustomerId != customerId)
                return Result.Failure<ManualAllocationResult>(new Error("sales.allocation.customer",
                    $"الفاتورة {invoice.InvoiceNumber} لعميل تاني"));
            if (invoice.Status == InvoiceStatus.Cancelled)
                return Result.Failure<ManualAllocationResult>(new Error("sales.allocation.cancelled",
                    $"الفاتورة {invoice.InvoiceNumber} ملغاة"));

            var due = RoundingPolicy.Money(invoice.Total - invoice.PaidAmount);
            if (allocation.Amount > due)
                return Result.Failure<ManualAllocationResult>(new Error("sales.allocation.exceeds",
                    $"التخصيص على الفاتورة {invoice.InvoiceNumber} أكبر من المتبقي ({(due).ToString("N2", CultureInfo.InvariantCulture)})"));

            requested = RoundingPolicy.Money(requested + allocation.Amount);
        }

        if (requested > amount)
            return Result.Failure<ManualAllocationResult>(new Error("sales.allocation.over",
                $"مجموع التخصيص ({(requested).ToString("N2", CultureInfo.InvariantCulture)}) أكبر من المبلغ المحصّل ({(amount).ToString("N2", CultureInfo.InvariantCulture)})"));

        var leftover = RoundingPolicy.Money(amount - requested);

        if (cashBoxId is int requestedBox
            && !await _db.CashBoxes.AsNoTracking().AnyAsync(b => b.Id == requestedBox, cancellationToken))
            return Result.Failure<ManualAllocationResult>(new Error("sales.cashbox",
                "الخزنة دي مش موجودة، اختار خزنة تانية"));

        var cashAccountId = cashBoxId is int boxId
            ? await ResolveCashBoxAccountAsync(boxId, cancellationToken)
            : await _posting.ResolveAccountIdAsync(AccountKeys.Cash, cancellationToken);
        var receivableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        if (cashAccountId is null || receivableId is null)
            return Result.Failure<ManualAllocationResult>(new Error("sales.mapping", "ربط الحسابات غير مكتمل"));

        var advancesId = leftover > 0m
            ? await _posting.ResolveAccountIdAsync(AccountKeys.CustomerAdvances, cancellationToken)
            : null;
        if (leftover > 0m && advancesId is null)
            return Result.Failure<ManualAllocationResult>(new Error("sales.mapping",
                "حساب دفعات مقدمة العملاء غير مربوط — مش هينفع يتحفظ رصيد دائن"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var journalLines = new List<JournalLineRequest>
        {
            new(cashAccountId.Value, amount, 0m, null, $"تحصيل من {customer.Name}")
        };
        if (requested > 0m)
            journalLines.Add(new JournalLineRequest(receivableId.Value, 0m, requested, null, "تحصيل من عميل"));
        if (leftover > 0m)
            journalLines.Add(new JournalLineRequest(advancesId!.Value, 0m, leftover, null, "دفعة مقدمة من عميل"));

        var posted = await _posting.PostAsync(new PostJournalRequest(date, journalLines, "system",
            $"تحصيل بتخصيص من {customer.Name}", nameof(Customer), customer.Id), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<ManualAllocationResult>(posted.Error);
        }

        var rows = new List<CollectionAllocation>();
        foreach (var allocation in allocations)
        {
            var invoice = invoices.First(i => i.Id == allocation.InvoiceId);
            var part = RoundingPolicy.Money(allocation.Amount);

            invoice.PaidAmount = RoundingPolicy.Money(invoice.PaidAmount + part);
            invoice.Status = invoice.PaidAmount >= invoice.Total ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;

            _db.InvoicePayments.Add(new InvoicePayment
            {
                InvoiceId = invoice.Id,
                PaymentDate = date,
                Amount = part,
                Method = method,
                CashBoxId = cashBoxId,
                Reference = reference,
                Notes = notes,
                JournalEntryId = posted.Value.Id
            });

            await ApplyToInstallmentsAsync(invoice.Id, part, cancellationToken);

            rows.Add(new CollectionAllocation(invoice.Id, invoice.InvoiceNumber, invoice.InvoiceDate, part));
        }

        customer.Balance = RoundingPolicy.Money(customer.Balance - requested);
        if (leftover > 0m) customer.CreditBalance = RoundingPolicy.Money(customer.CreditBalance + leftover);

        if (cashBoxId is int cashId)
        {
            var box = await _db.CashBoxes.FirstOrDefaultAsync(b => b.Id == cashId, cancellationToken);
            if (box is not null) box.Balance = RoundingPolicy.Money(box.Balance + amount);
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("sales.collect.allocated", nameof(Customer), customer.Id.ToString(),
            newValueJson: $"amount={amount};allocated={requested};credit={leftover};invoices={rows.Count}",
            reason: notes, cancellationToken: cancellationToken);

        return Result.Success(new ManualAllocationResult(customerId, RoundingPolicy.Money(amount),
            RoundingPolicy.Money(requested), leftover, rows, posted.Value.Id));
    }

    // ===== ١٢٩: تذكيرات التحصيل =====

    private async Task<IReadOnlyList<int>> ReminderBucketsAsync(CancellationToken cancellationToken)
    {
        var raw = await _settings.GetAsync(SettingKeys.CollectionReminderDays, cancellationToken) ?? "30,60,90";
        var buckets = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => int.TryParse(part, out var value) ? value : 0)
            .Where(value => value > 0)
            .Distinct()
            .OrderBy(value => value)
            .ToList();

        return buckets.Count > 0 ? buckets : new List<int> { 30, 60, 90 };
    }

    /// <summary>تذكيرات التحصيل: عميل متأخر → رسالة جاهزة بالبريد/الواتساب مع آخر تواصل مسجّل.</summary>
    public async Task<IReadOnlyList<CollectionReminderRow>> CollectionRemindersAsync(DateOnly? asOf = null,
        CancellationToken cancellationToken = default)
    {
        var today = asOf ?? _clock.Today;
        var buckets = await ReminderBucketsAsync(cancellationToken);
        var board = await CreditBoardAsync(today, cancellationToken);

        // مفيش قايمة معرّفات في الاستعلام: على SQL Server الحد ٢١٠٠ متغير، فكانت القايمة الكبيرة
        // بتفشل الشاشة. بنقرا متابعات العملاء مرة واحدة ونجمّعها بالعميل في الذاكرة.
        var followUps = await _db.PartyFollowUps.AsNoTracking()
            .Where(f => f.PartyType == "customer")
            .OrderByDescending(f => f.ContactDate).ThenByDescending(f => f.Id)
            .ToListAsync(cancellationToken);

        var lastFollowUp = followUps.GroupBy(f => f.PartyId)
            .ToDictionary(g => g.Key, g => g.First());

        var rows = new List<CollectionReminderRow>();
        foreach (var customer in board.Where(r => r.Overdue > 0m))
        {
            var bucket = buckets.LastOrDefault(b => customer.WorstOverdueDays >= b);
            if (bucket == 0) continue;

            lastFollowUp.TryGetValue(customer.CustomerId, out var last);
            var message =
                $"الأستاذ/ة {customer.Name}، تحية طيبة من علام تكستايل.{Environment.NewLine}" +
                $"عليه/ا مستحقات بقيمة {(customer.Overdue).ToString("N2", CultureInfo.InvariantCulture)} ج.م، أقدمها متأخرة {customer.WorstOverdueDays} يوم.{Environment.NewLine}" +
                $"برجاء التنسيق للسداد في أقرب وقت، ولو فيه استفسار على كشف الحساب احنا تحت أمرك.{Environment.NewLine}" +
                "شاكرين تعاونكم.";

            rows.Add(new CollectionReminderRow(customer.CustomerId, customer.Code, customer.Name, customer.Phone,
                customer.Overdue, customer.WorstOverdueDays, $"تذكير {bucket} يوم", message, last?.ContactDate,
                last?.Result));
        }

        return rows.OrderByDescending(r => r.WorstDays).ToList();
    }

    /// <summary>تسجيل إن حد كلّم العميل: القناة والنتيجة والميعاد الجاي — أساس سجل المتابعة.</summary>
    public async Task<Result> RecordCollectionContactAsync(int customerId, string channel, string? result,
        string? notes, DateOnly? nextDate, CancellationToken cancellationToken = default)
    {
        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted,
            cancellationToken);
        if (customer is null) return Result.Failure(new Error("sales.customer", "العميل غير موجود"));

        _db.PartyFollowUps.Add(new PartyFollowUp
        {
            PartyType = "customer",
            PartyId = customerId,
            ContactDate = _clock.Today,
            NextDate = nextDate,
            Channel = string.IsNullOrWhiteSpace(channel) ? "call" : channel,
            Result = result,
            Notes = notes,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        });

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("sales.collection.contact", nameof(Customer), customerId.ToString(),
            newValueJson: $"channel={channel};result={result}", reason: notes, cancellationToken: cancellationToken);

        return Result.Success();
    }

    // ===== ١٣٨: كشف الحساب الشهري =====

    /// <summary>كشوف الحساب الشهرية: كل عميل عليه رصيد، برسالة جاهزة وسجل آخر إرسال.</summary>
    public async Task<IReadOnlyList<StatementBatchRow>> MonthlyStatementBatchAsync(int year, int month,
        CancellationToken cancellationToken = default)
    {
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);

        var customers = await _db.Customers.AsNoTracking()
            .Where(c => !c.IsDeleted && (c.Balance != 0m || c.CreditBalance != 0m))
            .OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Code, c.Name, c.Phone })
            .ToListAsync(cancellationToken);

        var ids = customers.Select(c => c.Id).ToList();
        var sent = await _db.PartyFollowUps.AsNoTracking()
            .Where(f => f.PartyType == "customer" && ids.Contains(f.PartyId) && f.Channel == "statement")
            .OrderByDescending(f => f.ContactDate).ThenByDescending(f => f.Id)
            .ToListAsync(cancellationToken);

        // عدد الفواتير المفتوحة لكل العملاء باستعلام واحد بدل استعلام لكل عميل.
        var customerIds = customers.Select(c => c.Id).ToList();
        var openInvoicesByCustomer = customerIds.Count == 0
            ? new Dictionary<int, int>()
            : (await _db.Invoices.AsNoTracking()
                    .Where(i => customerIds.Contains(i.CustomerId) && !i.IsDeleted
                                && i.Status != InvoiceStatus.Cancelled && i.Status != InvoiceStatus.Paid)
                    .GroupBy(i => i.CustomerId)
                    .Select(g => new { CustomerId = g.Key, Count = g.Count() })
                    .ToListAsync(cancellationToken))
                .ToDictionary(x => x.CustomerId, x => x.Count);

        var rows = new List<StatementBatchRow>();
        foreach (var customer in customers)
        {
            var statement = await StatementAsync("customer", customer.Id, from, to, cancellationToken);
            if (statement is null) continue;

            var openInvoices = openInvoicesByCustomer.TryGetValue(customer.Id, out var openCount) ? openCount : 0;

            var message =
                $"الأستاذ/ة {customer.Name}، مرفق كشف حساب شهر {month:00}/{year}.{Environment.NewLine}" +
                $"الرصيد في نهاية الشهر: {(statement.ClosingBalance).ToString("N2", CultureInfo.InvariantCulture)} ج.م، عدد الفواتير المفتوحة: {openInvoices}.{Environment.NewLine}" +
                "لو فيه أي فرق برجاء إبلاغنا خلال 7 أيام، وبعدها يعتبر الكشف مقبول.";

            var lastSent = sent.FirstOrDefault(f => f.PartyId == customer.Id);
            rows.Add(new StatementBatchRow(customer.Id, customer.Code, customer.Name, customer.Phone,
                statement.ClosingBalance, openInvoices, message, lastSent?.ContactDate));
        }

        return rows;
    }

    /// <summary>تسجيل إرسال كشف الحساب للعميل — بيمنع إرسال نفس الكشف مرتين في نفس اليوم.</summary>
    public async Task<Result> MarkStatementSentAsync(int customerId, DateOnly date, string channel,
        CancellationToken cancellationToken = default)
    {
        var already = await _db.PartyFollowUps.AnyAsync(
            f => f.PartyType == "customer" && f.PartyId == customerId && f.Channel == "statement"
                 && f.ContactDate == date, cancellationToken);

        if (already)
            return Result.Failure(new Error("sales.statement.sent",
                "كشف الحساب اتسجل إرساله للعميل في نفس اليوم بالفعل"));

        _db.PartyFollowUps.Add(new PartyFollowUp
        {
            PartyType = "customer",
            PartyId = customerId,
            ContactDate = date,
            Channel = "statement",
            Result = $"كشف حساب عبر {channel}",
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        });

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("sales.statement.sent", nameof(Customer), customerId.ToString(),
            newValueJson: $"date={date:yyyy-MM-dd};channel={channel}", cancellationToken: cancellationToken);

        return Result.Success();
    }
}
