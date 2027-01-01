using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر في جدول أمانة العملاء: العميل وقماشه ورصيده وحالة الرصيد بالنسبة للأمر.</summary>
public sealed record CustodyTableRow(int CustodyId, int CustomerId, string CustomerCode, string CustomerName,
    string FabricDesc, decimal RollWidthCm, int RollCount, decimal MetresIn, decimal MetresOut, decimal Balance,
    string? OrderNumber, decimal RequiredMetres, string Status, string StatusKind);

/// <summary>إجمالي تحت الجدول — بنفس أعمدة الجدول.</summary>
public sealed record CustodyTotals(int Records, int Customers, int Rolls, decimal MetresIn, decimal MetresOut,
    decimal Balance, int ShortCount);

/// <summary>سطر كشف حساب عميل في الأمانة: السند والرصيد بعده.</summary>
public sealed record CustodyStatementRow(int VoucherId, string Number, DateOnly Date, string Kind, string KindLabel,
    decimal Metres, decimal RunningBalance, string? OrderNumber, string? Notes);

/// <summary>تحذير: أمر شغال والرصيد مش كافي لقماشته.</summary>
public sealed record CustodyShortage(int CustomerId, string CustomerName, string OrderNumber, string OrderKind,
    decimal RequiredMetres, decimal Balance, decimal Shortfall);

/// <summary>طلب استلام قماش من عميل.</summary>
public sealed record ReceiveCustodyRequest(int CustomerId, string FabricDesc, decimal RollWidthCm, int RollCount,
    decimal Metres, DateOnly Date, int? WarehouseId, int? ProductionOrderId, string? Notes);

/// <summary>طلب صرف قماش أمانة للتشغيل — بيتقفل لو الرصيد مش كافي.</summary>
public sealed record IssueCustodyRequest(int CustodyId, decimal Metres, DateOnly Date, int? ProductionOrderId,
    string? Notes);

/// <summary>أمر شغال ممكن القماش يتصرف عليه.</summary>
public sealed record CustodyOrderOption(int OrderId, string OrderNumber, string OrderKind, int CustomerId) { public override string ToString() => OrderNumber; }

/// <summary>
/// أمانة قماش العملاء: القماش اللي بييجي من العميل بيتسجل باستلام، وبيتصرف للتشغيل بسند صرف،
/// وبيتسلّم للعميل بسند تسليم. الرصيد = المستلم − المصروف، والجرد بيتعمل لوحده وبيقارن بالسندات
/// والفرق بيتنسب للعميل كزيادة أو عجز. القماش ده باين في المخزن لكنه مش داخل قيمة المخزون.
/// </summary>
public sealed class CustomerCustodyService
{
    private readonly IAppDbContext _db;
    private readonly IDocumentSequenceService _numbers;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public CustomerCustodyService(IAppDbContext db, IDocumentSequenceService numbers, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _numbers = numbers;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    /// <summary>جدول الأمانة: سطر لكل سجل قماش، بحالة الرصيد بالنسبة لأمره.</summary>
    public async Task<IReadOnlyList<CustodyTableRow>> TableAsync(int? warehouseId = null, int? customerId = null,
        bool onlyShort = false, CancellationToken cancellationToken = default)
    {
        var query = _db.CustomerCustodies.AsNoTracking().Where(c => !c.IsDeleted);
        if (warehouseId is > 0) query = query.Where(c => c.WarehouseId == warehouseId);
        if (customerId is > 0) query = query.Where(c => c.CustomerId == customerId);

        var records = await query.OrderBy(c => c.CustomerId).ThenBy(c => c.Id).ToListAsync(cancellationToken);
        if (records.Count == 0) return Array.Empty<CustodyTableRow>();

        var customerIds = records.Select(r => r.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Code, c.Name })
            .ToListAsync(cancellationToken);

        var orderIds = records.Where(r => r.ProductionOrderId is > 0)
            .Select(r => r.ProductionOrderId!.Value).Distinct().ToList();
        var orders = await OrdersAsync(orderIds, cancellationToken);
        var required = await RequiredMetresAsync(orderIds, cancellationToken);

        var rows = new List<CustodyTableRow>();
        foreach (var record in records)
        {
            var customer = customers.FirstOrDefault(c => c.Id == record.CustomerId);
            var order = record.ProductionOrderId is int id
                ? orders.FirstOrDefault(o => o.OrderId == id)
                : null;
            var need = record.ProductionOrderId is int orderId && required.TryGetValue(orderId, out var metres)
                ? metres
                : 0m;
            var (status, kind) = StatusOf(record.Balance, need);

            rows.Add(new CustodyTableRow(record.Id, record.CustomerId, customer?.Code ?? "—",
                customer?.Name ?? "عميل محذوف", record.FabricDesc, record.RollWidthCm, record.RollCount,
                record.MetresIn, record.MetresOut, record.Balance, order?.OrderNumber, need, status, kind));
        }

        return onlyShort ? rows.Where(r => r.StatusKind != "ok").ToList() : rows;
    }

    /// <summary>إجمالي الجدول — نفس الأرقام اللي المستخدم شايفها، مش حساب تاني.</summary>
    public async Task<CustodyTotals> TotalsAsync(int? warehouseId = null, int? customerId = null,
        CancellationToken cancellationToken = default)
    {
        var rows = await TableAsync(warehouseId, customerId, cancellationToken: cancellationToken);
        return new CustodyTotals(rows.Count, rows.Select(r => r.CustomerId).Distinct().Count(),
            rows.Sum(r => r.RollCount), rows.Sum(r => r.MetresIn), rows.Sum(r => r.MetresOut),
            rows.Sum(r => r.Balance), rows.Count(r => r.StatusKind != "ok"));
    }

    /// <summary>إجمالي الأمتار اللي في الأمانة — بيظهر في شجرة المخازن تحت فرع السبلميشن.</summary>
    public async Task<decimal> TotalMetresAsync(int? warehouseId = null, CancellationToken cancellationToken = default)
    {
        var query = _db.CustomerCustodies.AsNoTracking().Where(c => !c.IsDeleted);
        if (warehouseId is > 0) query = query.Where(c => c.WarehouseId == warehouseId);
        var values = await query.Select(c => c.Balance).ToListAsync(cancellationToken);
        return RoundingPolicy.Quantity(values.Sum());
    }

    /// <summary>استلام قماش من العميل: سجل أمانة جديد + سند استلام.</summary>
    public async Task<Result<CustomerCustody>> ReceiveAsync(ReceiveCustodyRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<CustomerCustody>(new Error("custody.permission", "لا تملك صلاحية تسجيل أمانة"));
        if (string.IsNullOrWhiteSpace(request.FabricDesc))
            return Result.Failure<CustomerCustody>(new Error("custody.fabric", "وصف القماش مطلوب"));
        // الأمتار بتتخزن بـ٣ خانات عشرية؛ أقل من كده كان بيتحول لسجل أمانة بصفر متر وسند بقيمة صفر.
        if (RoundingPolicy.Quantity(request.Metres) <= 0m)
            return Result.Failure<CustomerCustody>(new Error("custody.metres",
                $"عدد الأمتار {request.Metres} أصغر من دقة القياس (3 خانات عشرية) — لازم أكبر من صفر"));
        if (request.RollCount < 0)
            return Result.Failure<CustomerCustody>(new Error("custody.rolls", "عدد الرولات لا يكون سالب"));
        if (request.RollWidthCm < 0m)
            return Result.Failure<CustomerCustody>(new Error("custody.width", "عرض الرول لا يكون سالب"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (customer is null)
            return Result.Failure<CustomerCustody>(new Error("custody.customer", "العميل غير موجود"));

        if (request.WarehouseId is int warehouseId)
        {
            var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId && !w.IsDeleted,
                cancellationToken);
            if (warehouse is null)
                return Result.Failure<CustomerCustody>(new Error("custody.warehouse", "المخزن غير موجود"));
            // أمانة القماش بتتحفظ في مخزن قسم — المخزن المركزي مش مكان قماش عميل.
            if (Departments.OfWarehouseKind(warehouse.Kind) == Departments.General)
                return Result.Failure<CustomerCustody>(new Error("custody.warehouseDepartment",
                    $"«{warehouse.NameAr}» مش مخزن قسم — أمانة القماش بتتحفظ في مخزن قسم (سبلميشن/خياطة/سلك/DTF)"));
        }

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var number = await _numbers.NextAsync(CustodyDocuments.Receipt, request.Date.Year, cancellationToken);

        var custody = new CustomerCustody
        {
            CustomerId = request.CustomerId,
            FabricDesc = request.FabricDesc.Trim(),
            RollWidthCm = RoundingPolicy.Quantity(request.RollWidthCm),
            RollCount = request.RollCount,
            MetresIn = RoundingPolicy.Quantity(request.Metres),
            MetresOut = 0m,
            WarehouseId = request.WarehouseId,
            ProductionOrderId = request.ProductionOrderId,
            Notes = request.Notes,
            CreatedAt = _clock.UtcNow
        };
        _db.CustomerCustodies.Add(custody);
        await _db.SaveChangesAsync(cancellationToken);

        _db.CustomerCustodyVouchers.Add(new CustomerCustodyVoucher
        {
            VoucherNumber = number,
            CustomerId = request.CustomerId,
            CustodyId = custody.Id,
            Kind = CustodyVoucherKind.Receipt,
            VoucherDate = request.Date,
            Metres = custody.MetresIn,
            RollCount = request.RollCount,
            RollWidthCm = custody.RollWidthCm,
            FabricDesc = custody.FabricDesc,
            ProductionOrderId = request.ProductionOrderId,
            Notes = request.Notes,
            CreatedByUserId = _currentUser.UserId,
            CreatedAt = _clock.UtcNow
        });

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("custody.receive", nameof(CustomerCustody), custody.Id.ToString(),
            newValueJson: $"customer={request.CustomerId};metres={custody.MetresIn}", cancellationToken: cancellationToken);

        return Result.Success(custody);
    }

    /// <summary>
    /// صرف قماش للتشغيل. الرصيد مش كافي = مفيش صرف، والرسالة بتقول الرصيد والمطلوب
    /// ولو فيه أمر مرتبط بتقول ناقص كام على الأمر.
    /// </summary>
    public async Task<Result<CustomerCustodyVoucher>> IssueAsync(IssueCustodyRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<CustomerCustodyVoucher>(new Error("custody.permission", "لا تملك صلاحية صرف أمانة"));
        if (RoundingPolicy.Quantity(request.Metres) <= 0m)
            return Result.Failure<CustomerCustodyVoucher>(new Error("custody.metres",
                $"عدد الأمتار {request.Metres} أصغر من دقة القياس (3 خانات عشرية) — لازم أكبر من صفر"));

        var custody = await _db.CustomerCustodies
            .FirstOrDefaultAsync(c => c.Id == request.CustodyId && !c.IsDeleted, cancellationToken);
        if (custody is null)
            return Result.Failure<CustomerCustodyVoucher>(new Error("custody.missing", "سجل الأمانة غير موجود"));

        if (RoundingPolicy.Quantity(request.Metres) > custody.Balance)
        {
            var shortfall = RoundingPolicy.Quantity(request.Metres - custody.Balance);
            return Result.Failure<CustomerCustodyVoucher>(new Error("custody.balance",
                $"رصيد أمانة العميل مش كافي: المتاح {custody.Balance:0.###} م والمطلوب {request.Metres:0.###} م " +
                $"(ناقص {shortfall:0.###} م)"));
        }

        var issueMetres = RoundingPolicy.Quantity(request.Metres);
        var orderId = request.ProductionOrderId ?? custody.ProductionOrderId;
        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var number = await _numbers.NextAsync(CustodyDocuments.Issue, request.Date.Year, cancellationToken);

        var voucher = new CustomerCustodyVoucher
        {
            VoucherNumber = number,
            CustomerId = custody.CustomerId,
            CustodyId = custody.Id,
            Kind = CustodyVoucherKind.Issue,
            VoucherDate = request.Date,
            Metres = issueMetres,
            RollCount = 0,
            RollWidthCm = custody.RollWidthCm,
            FabricDesc = custody.FabricDesc,
            ProductionOrderId = orderId,
            Notes = request.Notes,
            CreatedByUserId = _currentUser.UserId,
            CreatedAt = _clock.UtcNow
        };
        _db.CustomerCustodyVouchers.Add(voucher);

        ApplyMovement(custody, voucher);
        if (orderId is > 0 && custody.ProductionOrderId is null) custody.ProductionOrderId = orderId;

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("custody.issue", nameof(CustomerCustodyVoucher), number,
            newValueJson: $"custody={custody.Id};metres={voucher.Metres};balance={custody.Balance}",
            cancellationToken: cancellationToken);

        return Result.Success(voucher);
    }

    /// <summary>تسليم القماش الباقي للعميل: بيخرج من الأمانة ومش استهلاك.</summary>
    public async Task<Result<CustomerCustodyVoucher>> DeliverAsync(int custodyId, decimal metres, DateOnly date,
        string? notes = null, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<CustomerCustodyVoucher>(new Error("custody.permission", "لا تملك صلاحية تسليم أمانة"));
        if (RoundingPolicy.Quantity(metres) <= 0m)
            return Result.Failure<CustomerCustodyVoucher>(new Error("custody.metres",
                $"عدد الأمتار {metres} أصغر من دقة القياس (3 خانات عشرية) — لازم أكبر من صفر"));

        var custody = await _db.CustomerCustodies
            .FirstOrDefaultAsync(c => c.Id == custodyId && !c.IsDeleted, cancellationToken);
        if (custody is null)
            return Result.Failure<CustomerCustodyVoucher>(new Error("custody.missing", "سجل الأمانة غير موجود"));
        if (metres > custody.Balance)
            return Result.Failure<CustomerCustodyVoucher>(new Error("custody.balance",
                $"المسلَّم أكبر من الرصيد: المتاح {custody.Balance:0.###} م والمطلوب {metres:0.###} م"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var number = await _numbers.NextAsync(CustodyDocuments.Delivery, date.Year, cancellationToken);
        var deliveryMetres = RoundingPolicy.Quantity(metres);

        var voucher = new CustomerCustodyVoucher
        {
            VoucherNumber = number,
            CustomerId = custody.CustomerId,
            CustodyId = custody.Id,
            Kind = CustodyVoucherKind.Delivery,
            VoucherDate = date,
            Metres = deliveryMetres,
            RollWidthCm = custody.RollWidthCm,
            FabricDesc = custody.FabricDesc,
            Notes = notes,
            CreatedByUserId = _currentUser.UserId,
            CreatedAt = _clock.UtcNow
        };
        _db.CustomerCustodyVouchers.Add(voucher);
        ApplyMovement(custody, voucher);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("custody.deliver", nameof(CustomerCustodyVoucher), number,
            newValueJson: $"custody={custody.Id};metres={voucher.Metres}", cancellationToken: cancellationToken);

        return Result.Success(voucher);
    }

    /// <summary>كشف حساب العميل في الأمانة: سند ورا سند، والرصيد بعد كل سند.</summary>
    public async Task<IReadOnlyList<CustodyStatementRow>> StatementAsync(int customerId,
        CancellationToken cancellationToken = default)
    {
        var vouchers = await _db.CustomerCustodyVouchers.AsNoTracking()
            .Where(v => v.CustomerId == customerId)
            .OrderBy(v => v.VoucherDate).ThenBy(v => v.Id)
            .ToListAsync(cancellationToken);
        if (vouchers.Count == 0) return Array.Empty<CustodyStatementRow>();

        var orderIds = vouchers.Where(v => v.ProductionOrderId is > 0)
            .Select(v => v.ProductionOrderId!.Value).Distinct().ToList();
        var orders = await OrdersAsync(orderIds, cancellationToken);

        var rows = new List<CustodyStatementRow>(vouchers.Count);
        var running = 0m;
        foreach (var voucher in vouchers)
        {
            running = RoundingPolicy.Quantity(
                running + (CustodyVoucherKind.Increases(voucher.Kind) ? voucher.Metres : -voucher.Metres));
            var order = voucher.ProductionOrderId is int id
                ? orders.FirstOrDefault(o => o.OrderId == id)
                : null;
            rows.Add(new CustodyStatementRow(voucher.Id, voucher.VoucherNumber, voucher.VoucherDate, voucher.Kind,
                CustodyVoucherKind.Label(voucher.Kind), voucher.Metres, running, order?.OrderNumber, voucher.Notes));
        }

        return rows;
    }

    /// <summary>سندات العميل زي ما هي — شاشة أمانة القماش بتعرضها للطباعة والمراجعة.</summary>
    public async Task<IReadOnlyList<CustomerCustodyVoucher>> VouchersAsync(int? customerId = null, int take = 200,
        CancellationToken cancellationToken = default)
    {
        var query = _db.CustomerCustodyVouchers.AsNoTracking();
        if (customerId is > 0) query = query.Where(v => v.CustomerId == customerId);
        return await query.OrderByDescending(v => v.VoucherDate).ThenByDescending(v => v.Id)
            .Take(take).ToListAsync(cancellationToken);
    }

    /// <summary>تحذير: أمر شغال ومحتاج قماش أكتر من رصيد العميل.</summary>
    public async Task<IReadOnlyList<CustodyShortage>> ShortagesAsync(CancellationToken cancellationToken = default)
    {
        var records = await _db.CustomerCustodies.AsNoTracking()
            .Where(c => !c.IsDeleted && c.ProductionOrderId != null)
            .ToListAsync(cancellationToken);
        if (records.Count == 0) return Array.Empty<CustodyShortage>();

        var orderIds = records.Select(r => r.ProductionOrderId!.Value).Distinct().ToList();
        var orders = await OrdersAsync(orderIds, cancellationToken);
        var required = await RequiredMetresAsync(orderIds, cancellationToken);
        var customerIds = records.Select(r => r.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken);

        // رصيد الأمر بيتجمع مرة واحدة لكل أمر. قبل كده كان بيتجمع جوه اللوب لكل سجل (تكرار تربيعي)،
        // والسجل اللي على نفس الأمر كان بيطلع سطر تحذير مكرر بنفس الأرقام.
        var balanceByOrder = records
            .GroupBy(r => r.ProductionOrderId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Balance));

        var rows = new List<CustodyShortage>();
        var seenOrders = new HashSet<int>();
        foreach (var record in records)
        {
            var orderId = record.ProductionOrderId!.Value;
            if (!seenOrders.Add(orderId)) continue;
            var order = orders.FirstOrDefault(o => o.OrderId == orderId);
            if (order is null) continue;
            if (!required.TryGetValue(orderId, out var need) || need <= 0m) continue;

            var balance = balanceByOrder.TryGetValue(orderId, out var orderBalance) ? orderBalance : 0m;
            if (balance >= need) continue;

            rows.Add(new CustodyShortage(record.CustomerId,
                customers.FirstOrDefault(c => c.Id == record.CustomerId)?.Name ?? "عميل محذوف",
                order.OrderNumber, order.OrderKind, need, RoundingPolicy.Quantity(balance),
                RoundingPolicy.Quantity(need - balance)));
        }

        return rows.OrderByDescending(r => r.Shortfall).ToList();
    }

    /// <summary>الأوامر الشغالة اللي ممكن القماش يتصرف عليها.</summary>
    public async Task<IReadOnlyList<CustodyOrderOption>> RunningOrdersAsync(int? customerId = null,
        CancellationToken cancellationToken = default)
    {
        var sewing = _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.ClosedAt == null);
        var printing = _db.PrintingJobs.AsNoTracking().Where(j => j.ClosedAt == null);
        if (customerId is > 0)
        {
            sewing = sewing.Where(o => o.CustomerId == customerId);
            printing = printing.Where(j => j.CustomerId == customerId);
        }

        var rows = new List<CustodyOrderOption>();
        foreach (var order in await sewing.OrderByDescending(o => o.Id).Take(100).ToListAsync(cancellationToken))
        {
            rows.Add(new CustodyOrderOption(order.Id, order.OrderNumber, "خياطة", order.CustomerId));
        }

        foreach (var job in await printing.OrderByDescending(j => j.Id).Take(100).ToListAsync(cancellationToken))
        {
            rows.Add(new CustodyOrderOption(job.Id, job.JobNumber, "سلك سكرين", job.CustomerId));
        }

        return rows;
    }

    /// <summary>جرد الأمانة: ورقة جديدة على الأرصدة الحالية، والمعدود بيتسجل سطر سطر.</summary>
    public async Task<Result<CustomerCustodyCount>> StartCountAsync(int? customerId, DateOnly date,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<CustomerCustodyCount>(new Error("custody.permission", "لا تملك صلاحية جرد الأمانة"));

        var query = _db.CustomerCustodies.Where(c => !c.IsDeleted);
        if (customerId is > 0) query = query.Where(c => c.CustomerId == customerId);
        var all = await query.OrderBy(c => c.CustomerId).ThenBy(c => c.Id).ToListAsync(cancellationToken);
        // السجلات اللي رصيدها صفر مالهاش لازمة في ورقة الجرد — الورقة بتطلع مليانة سطور مفيش فيها كلام.
        var records = all.Where(c => c.Balance != 0m).ToList();
        if (records.Count == 0)
            return Result.Failure<CustomerCustodyCount>(new Error("custody.count.empty",
                all.Count == 0 ? "مفيش أمانة تتجرد" : "كل أرصدة الأمانة صفر — مفيش حاجة تتجرد"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var number = await _numbers.NextAsync(CustodyDocuments.Count, date.Year, cancellationToken);

        var session = new CustomerCustodyCount
        {
            SessionNumber = number,
            CustomerId = customerId,
            CountDate = date,
            Status = "draft",
            CreatedAt = _clock.UtcNow
        };
        foreach (var record in records)
        {
            session.Lines.Add(new CustomerCustodyCountLine
            {
                CustodyId = record.Id,
                SystemMetres = record.Balance,
                CountedMetres = record.Balance,
                VarianceMetres = 0m
            });
        }

        _db.CustomerCustodyCounts.Add(session);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(session);
    }

    /// <summary>تسجيل المعدود على ورقة الجرد — الفرق بيتحسب على طول.</summary>
    public async Task<Result<CustomerCustodyCount>> SaveCountAsync(int sessionId,
        IReadOnlyList<(int CustodyId, decimal CountedMetres)> lines, CancellationToken cancellationToken = default)
    {
        var session = await _db.CustomerCustodyCounts.Include(s => s.Lines)
            .FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is null)
            return Result.Failure<CustomerCustodyCount>(new Error("custody.count.missing", "ورقة الجرد غير موجودة"));
        if (session.Status == "approved")
            return Result.Failure<CustomerCustodyCount>(new Error("custody.count.approved",
                "الورقة معتمدة — الفرق اتنسب للعميل خلاص"));

        foreach (var (custodyId, counted) in lines)
        {
            var line = session.Lines.FirstOrDefault(l => l.CustodyId == custodyId);
            if (line is null) continue;
            if (counted < 0m)
                return Result.Failure<CustomerCustodyCount>(new Error("custody.count.negative",
                    "المعدود لا يكون سالب"));
            line.CountedMetres = RoundingPolicy.Quantity(counted);
            line.VarianceMetres = RoundingPolicy.Quantity(line.CountedMetres - line.SystemMetres);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(session);
    }

    /// <summary>
    /// اعتماد الجرد: كل فرق بيتحول لسند زيادة أو عجز منسوب للعميل، ورصيد الأمانة يتعدل بيه.
    /// الجرد بيقارن بالسندات، فمجموع السندات بعد الاعتماد بيساوي المعدود.
    /// </summary>
    public async Task<Result<CustomerCustodyCount>> ApproveCountAsync(int sessionId,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<CustomerCustodyCount>(new Error("custody.permission", "لا تملك صلاحية اعتماد جرد الأمانة"));

        var session = await _db.CustomerCustodyCounts.Include(s => s.Lines)
            .FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        if (session is null)
            return Result.Failure<CustomerCustodyCount>(new Error("custody.count.missing", "ورقة الجرد غير موجودة"));
        if (session.Status == "approved")
            return Result.Failure<CustomerCustodyCount>(new Error("custody.count.approved", "الورقة معتمدة بالفعل"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        // سطر في ورقة الجرد سجله مش موجود ممنوع يتخطى بصمت — الاعتماد بيوقف ويعرض السطور.
        var pending = new List<(CustomerCustodyCountLine Line, CustomerCustodyVoucher Voucher)>();
        var missingLines = new List<int>();
        foreach (var line in session.Lines.Where(l => l.VarianceMetres != 0m))
        {
            var custody = await _db.CustomerCustodies
                .FirstOrDefaultAsync(c => c.Id == line.CustodyId, cancellationToken);
            if (custody is null)
            {
                missingLines.Add(line.CustodyId);
                continue;
            }

            var kind = line.VarianceMetres > 0m ? CustodyVoucherKind.Surplus : CustodyVoucherKind.Deficit;
            var docType = line.VarianceMetres > 0m ? CustodyDocuments.Surplus : CustodyDocuments.Deficit;
            var number = await _numbers.NextAsync(docType, session.CountDate.Year, cancellationToken);

            var voucher = new CustomerCustodyVoucher
            {
                VoucherNumber = number,
                CustomerId = custody.CustomerId,
                CustodyId = custody.Id,
                Kind = kind,
                VoucherDate = session.CountDate,
                Metres = RoundingPolicy.Quantity(Math.Abs(line.VarianceMetres)),
                RollWidthCm = custody.RollWidthCm,
                FabricDesc = custody.FabricDesc,
                CountSessionId = session.Id,
                Notes = $"جرد أمانة {session.SessionNumber} — " +
                        (line.VarianceMetres > 0m ? "زيادة" : "عجز") + " منسوب للعميل",
                CreatedByUserId = _currentUser.UserId,
                CreatedAt = _clock.UtcNow
            };
            _db.CustomerCustodyVouchers.Add(voucher);
            ApplyMovement(custody, voucher);
            pending.Add((line, voucher));
        }

        if (missingLines.Count > 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<CustomerCustodyCount>(new Error("custody.count.missingRecords",
                $"الجرد فيه {missingLines.Count} سجل أمانة مش موجود (أرقام: {string.Join("، ", missingLines)}) — " +
                "الاعتماد اتوقف، شيل السطور دي أو رجّع السجلات"));
        }

        // السندات بتتسجل مرة واحدة عشان تاخد أرقامها، وبعديها السطور بتتربط بيها في نفس الحفظ
        // بتاع الاعتماد — بدل ما كل سطر يفتح كتابة على القاعدة لوحده (٢٠٠ سطر = ٢٠٠ قفل).
        if (pending.Count > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
            foreach (var (line, voucher) in pending) line.VoucherId = voucher.Id;
        }

        session.Status = "approved";
        session.ApprovedAt = _clock.UtcNow;
        session.ApprovedByUserId = _currentUser.UserId;

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("custody.count.approve", nameof(CustomerCustodyCount), session.SessionNumber,
            newValueJson: $"lines={session.Lines.Count};variances={session.Lines.Count(l => l.VarianceMetres != 0m)}",
            cancellationToken: cancellationToken);

        return Result.Success(session);
    }

    /// <summary>كل ورق الجرد السابقة وحالتها.</summary>
    public async Task<IReadOnlyList<CustomerCustodyCount>> CountsAsync(int take = 50,
        CancellationToken cancellationToken = default) =>
        await _db.CustomerCustodyCounts.AsNoTracking().Include(s => s.Lines)
            .OrderByDescending(s => s.Id).Take(take).ToListAsync(cancellationToken);

    /// <summary>
    /// تطبيق حركة السند على السجل: الزيادة بتزود المستلم، والنقص بيزود المصروف،
    /// والرصيد دايماً المستلم − المصروف.
    /// </summary>
    private static void ApplyMovement(CustomerCustody custody, CustomerCustodyVoucher voucher)
    {
        // الرصيد في الكيان محسوب (داخل − مصروف)، فبنحرك المستلم أو المصروف بس.
        if (CustodyVoucherKind.Increases(voucher.Kind))
        {
            custody.MetresIn = RoundingPolicy.Quantity(custody.MetresIn + voucher.Metres);
        }
        else
        {
            custody.MetresOut = RoundingPolicy.Quantity(custody.MetresOut + voucher.Metres);
        }
    }

    /// <summary>
    /// حالة الرصيد: «مش كافي» لو خلص أو بقى سالب، و«منخفض» لو مكفيش احتياج الأمر،
    /// و«كافي» لو غطّى الاحتياج أو مفيش أمر مرتبط.
    /// </summary>
    private static (string Status, string Kind) StatusOf(decimal balance, decimal required)
    {
        // فيه أمر محتاج: الرصيد بيتقارن باحتياجه. مفيش أمر: صفر معناه «خلص» مش مشكلة.
        if (required > 0m)
        {
            if (balance <= 0m) return ("مش كافي", "short");
            if (balance < required) return ("منخفض", "low");
            return ("كافي", "ok");
        }

        return balance > 0m ? ("كافي", "ok") : ("خلص", "empty");
    }

    private async Task<List<CustodyOrderOption>> OrdersAsync(IReadOnlyCollection<int> orderIds,
        CancellationToken cancellationToken)
    {
        if (orderIds.Count == 0) return new List<CustodyOrderOption>();

        var rows = new List<CustodyOrderOption>();
        foreach (var order in await _db.ProductionOrders.AsNoTracking()
                     .Where(o => orderIds.Contains(o.Id))
                     .Select(o => new { o.Id, o.OrderNumber, o.CustomerId })
                     .ToListAsync(cancellationToken))
        {
            rows.Add(new CustodyOrderOption(order.Id, order.OrderNumber, "خياطة", order.CustomerId));
        }

        foreach (var job in await _db.PrintingJobs.AsNoTracking()
                     .Where(j => orderIds.Contains(j.Id))
                     .Select(j => new { j.Id, j.JobNumber, j.CustomerId })
                     .ToListAsync(cancellationToken))
        {
            rows.Add(new CustodyOrderOption(job.Id, job.JobNumber, "سلك سكرين", job.CustomerId));
        }

        return rows;
    }

    /// <summary>
    /// الأمتار المطلوبة لكل أمر من مكونات الأمر (نوع fabric). المكونات اللي وحدتها مش متر
    /// مش بتتحسب — أحسن من رقم غلط.
    /// </summary>
    private async Task<Dictionary<int, decimal>> RequiredMetresAsync(IReadOnlyCollection<int> orderIds,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, decimal>();
        if (orderIds.Count == 0) return result;

        var components = await _db.OrderComponents.AsNoTracking()
            .Where(c => orderIds.Contains(c.ProductionOrderId) && c.Kind == "fabric")
            .Select(c => new { c.ProductionOrderId, c.Qty, c.Unit })
            .ToListAsync(cancellationToken);

        foreach (var component in components)
        {
            if (!IsMetreUnit(component.Unit)) continue;
            result[component.ProductionOrderId] = result.TryGetValue(component.ProductionOrderId, out var sum)
                ? sum + component.Qty
                : component.Qty;
        }

        foreach (var key in result.Keys.ToList()) result[key] = RoundingPolicy.Quantity(result[key]);
        return result;
    }

    private static bool IsMetreUnit(string? unit)
    {
        if (string.IsNullOrWhiteSpace(unit)) return true;
        var text = unit.Trim().ToLowerInvariant();
        return text is "م" or "متر" or "أمتار" or "m" or "mt" or "mtr" or "meter" or "metre" or "meters" or "metres";
    }
}

/// <summary>أنواع مستندات الأمانة في الترقيم — مستقلة عن باقي المستندات.</summary>
public static class CustodyDocuments
{
    public const string Receipt = "CFR";
    public const string Issue = "CFI";
    public const string Delivery = "CFT";
    public const string Surplus = "CFS";
    public const string Deficit = "CFO";
    public const string Count = "CFC";
}
