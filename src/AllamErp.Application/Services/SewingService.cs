using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر أمر في قائمة قسم الخياطة — كل اللي الشاشة محتاجاه من غير استعلام تاني.</summary>
public sealed record SewingOrderRow(int Id, int CustomerId, string OrderNumber, string CustomerName, string? ProductName, int Qty,
    OperationMode Mode, string ModeLabel, DateOnly OrderDate, DateOnly DueDate, string Status, string StatusLabel,
    decimal Revenue, decimal Cost, decimal Profit, decimal MarginPct, bool IsOverdue, string Progress);

/// <summary>مرحلة على أمر الخياطة زي ما الشاشة بتبعتها: مصنعية القطعة وأجر القطعة ووقت القطعة.</summary>
public sealed record SewingStageEntry(int StageId, int Qty, decimal FeePerPiece, decimal WagePerPiece,
    decimal MinutesPerPiece);

/// <summary>طلب حفظ أمر خياطة (جديد أو تعديل) — كل الأرقام جوه مدخلات من الشاشة.</summary>
public sealed record SewingOrderRequest(
    int CustomerId,
    string? ProductName,
    OperationMode Mode,
    bool MachineOwned,
    decimal WastePercent,
    int Qty,
    decimal SalePricePerPiece,
    decimal TargetMarginPct,
    decimal MachineRatePerHour,
    decimal MachineMinutes,
    decimal FabricCost,
    decimal OtherCost,
    DateOnly OrderDate,
    DateOnly DueDate,
    string? PaymentTermsNote,
    IReadOnlyList<SewingStageEntry> Stages);

/// <summary>مرحلة جاهزة للفورم: اسمها ووقتها المعياري وأجر القطعة اللي متسجل عند العمال.</summary>
public sealed record SewingStageDefault(int StageId, string StageName, decimal WagePerPiece, decimal MinutesPerPiece);

/// <summary>مرحلة على أمر محفوظ — بترجع للفورم زي ما اتكتبت.</summary>
public sealed record SewingStageValue(int StageId, string StageName, int Qty, decimal FeePerPiece,
    decimal WagePerPiece, decimal MinutesPerPiece);

/// <summary>ورقة أمر الخياطة كاملة: الرأس + الحساب + بنود التكلفة + المراحل.</summary>
public sealed record SewingOrderDetail(
    int Id,
    int CustomerId,
    string OrderNumber,
    string CustomerName,
    string? ProductName,
    int Qty,
    OperationMode Mode,
    bool MachineOwned,
    decimal WastePercent,
    decimal SalePricePerPiece,
    decimal TargetMarginPct,
    decimal MachineRatePerHour,
    decimal MachineMinutes,
    decimal FabricCost,
    decimal OtherCost,
    DateOnly OrderDate,
    DateOnly DueDate,
    string Status,
    string? PaymentTermsNote,
    string ModeLabel,
    SewingCostingResult Costing,
    IReadOnlyList<SewingCostLine> Lines,
    IReadOnlyList<SewingStageValue> Stages);

/// <summary>
/// قسم الخياطة كقسم مستقل: الأوامر بتتعمل من جوه القسم، وبتفضل مربوطة بيه من لحظة الإنشاء.
/// نوع التشغيل افتراضيه «تصنيع للغير» (CMT) وبيتغيّر على كل أمر، والقماش في CMT بضاعة العميل
/// فمش داخل في التكلفة. الأرقام كلها من الشاشة — مفيش سعر ولا نسبة ولا وقت ثابت في الكود.
/// </summary>
public sealed class SewingService
{
    /// <summary>بند تكلفة لكل مرحلة (أجر القطعة) — سطر باسم المرحلة.</summary>
    private static readonly string[] CostCategories =
    {
        SewingCostCategories.Fabric, SewingCostCategories.Stage, SewingCostCategories.Machine,
        SewingCostCategories.Waste, SewingCostCategories.Other
    };

    /// <summary>
    /// مصنعية المرحلة ووقتها بيتخزّنوا في مكونات الأمر (OrderComponent) — مش بنود تكلفة،
    /// عشان أي حساب تكلفة في النظام ما يعدّهمش تكلفة. الوحدة قطعة، والسعر للقطعة.
    /// </summary>
    private const string FeeKind = "sewing_fee";
    private const string TimeKind = "sewing_time";

    private readonly IAppDbContext _db;
    private readonly IDocumentSequenceService _numbers;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public SewingService(IAppDbContext db, IDocumentSequenceService numbers, IAuditWriter audit,
        ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _numbers = numbers;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    public static string StatusLabel(string? status) => Departments.Normalize(status) switch
    {
        "new" => "جديد",
        "pending" => "لم يبدأ",
        "in_progress" or "inprogress" => "شغّال",
        "done" or "completed" => "خلص",
        "delivered" => "اتسلّم",
        "cancelled" => "ملغي",
        "on_hold" => "موقوف",
        _ => string.IsNullOrWhiteSpace(status) ? "جديد" : status!
    };

    /// <summary>حالة الفلتر في الشاشة → حالات الأمر في قاعدة البيانات. فاضي = كل الحالات.</summary>
    private static string[] StatusesFor(string? filter) => Departments.Normalize(filter) switch
    {
        "new" => new[] { "new", "pending" },
        "running" => new[] { "in_progress", "inprogress" },
        "done" => new[] { "done", "completed" },
        "delivered" => new[] { "delivered" },
        "cancelled" => new[] { "cancelled" },
        _ => Array.Empty<string>()
    };

    /// <summary>قائمة أوامر الخياطة — البحث في رقم الأمر واسم الصنف واسم العميل.</summary>
    public async Task<IReadOnlyList<SewingOrderRow>> ListAsync(string? search = null, string? status = null,
        CancellationToken cancellationToken = default)
    {
        var query = _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.Department == Departments.Sewing);

        var statuses = StatusesFor(status);
        if (statuses.Length > 0) query = query.Where(o => statuses.Contains(o.Status));

        var term = (search ?? string.Empty).Trim();
        if (term.Length > 0)
        {
            var customerIds = await _db.Customers.AsNoTracking()
                .Where(c => c.Name.Contains(term))
                .Select(c => c.Id)
                .ToListAsync(cancellationToken);
            query = query.Where(o => o.OrderNumber.Contains(term)
                                     || (o.ProductName != null && o.ProductName.Contains(term))
                                     || customerIds.Contains(o.CustomerId));
        }

        var orders = await query.OrderByDescending(o => o.Id).Take(300).ToListAsync(cancellationToken);
        if (orders.Count == 0) return Array.Empty<SewingOrderRow>();

        var ids = orders.Select(o => o.Id).ToList();

        var lines = await _db.OrderCostLines.AsNoTracking()
            .Where(l => ids.Contains(l.ProductionOrderId) && CostCategories.Contains(l.Category))
            .Select(l => new { l.ProductionOrderId, l.Estimated })
            .ToListAsync(cancellationToken);
        var costByOrder = lines
            .GroupBy(l => l.ProductionOrderId)
            .ToDictionary(g => g.Key, g => RoundingPolicy.Money(g.Sum(x => x.Estimated)));

        var customerIdsUsed = orders.Select(o => o.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking()
            .Where(c => customerIdsUsed.Contains(c.Id))
            .Select(c => new { c.Id, c.Name })
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var progress = await _db.OrderStageProgress.AsNoTracking()
            .Where(p => ids.Contains(p.ProductionOrderId))
            .ToListAsync(cancellationToken);
        var stageNames = await _db.ProductionStages.AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);

        var today = _clock.Today;
        var rows = new List<SewingOrderRow>(orders.Count);
        foreach (var order in orders)
        {
            var customerName = customers.TryGetValue(order.CustomerId, out var name) ? name : "—";
            var revenue = RoundingPolicy.Money(order.Qty * order.SalePrice);
            var cost = costByOrder.TryGetValue(order.Id, out var stored) && stored != 0m
                ? stored
                : RoundingPolicy.Money(order.EstimatedCost);
            var profit = RoundingPolicy.Money(revenue - cost);
            var margin = revenue > 0m ? RoundingPolicy.Percent(profit / revenue * 100m) : 0m;

            var orderProgress = progress.Where(p => p.ProductionOrderId == order.Id).ToList();
            var doneStages = orderProgress.Count(p => p.Status is "done" or "completed" || p.QtyCompleted >= order.Qty);
            var currentStage = orderProgress
                .FirstOrDefault(p => p.Status is not ("done" or "completed") && p.QtyCompleted < order.Qty);
            var currentName = currentStage is not null && stageNames.TryGetValue(currentStage.StageId, out var stageName)
                ? stageName
                : "—";

            rows.Add(new SewingOrderRow(order.Id, order.CustomerId, order.OrderNumber, customerName, order.ProductName, order.Qty,
                order.Mode, OperationModes.TitleAr(order.Mode), order.OrderDate, order.DueDate, order.Status,
                StatusLabel(order.Status), revenue, cost, profit, margin,
                order.DueDate < today && order.Status is not ("delivered" or "cancelled"),
                $"{doneStages.ToString("N0", CultureInfo.InvariantCulture)}/{orderProgress.Count.ToString("N0", CultureInfo.InvariantCulture)} · {currentName}"));
        }

        return rows;
    }

    /// <summary>أمر واحد بكل تفاصيله: الحساب من مدخلات الأمر المخزّنة، وبنود التكلفة زي ما هي محفوظة.</summary>
    public async Task<SewingOrderDetail?> GetAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.ProductionOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted && o.Department == Departments.Sewing,
                cancellationToken);
        if (order is null) return null;

        var customerName = await _db.Customers.AsNoTracking()
            .Where(c => c.Id == order.CustomerId).Select(c => c.Name)
            .FirstOrDefaultAsync(cancellationToken) ?? "—";

        var lines = await _db.OrderCostLines.AsNoTracking()
            .Where(l => l.ProductionOrderId == orderId && CostCategories.Contains(l.Category))
            .OrderBy(l => l.Id)
            .ToListAsync(cancellationToken);

        var stages = await LoadStageValuesAsync(orderId, order.Qty, cancellationToken);

        var machineLine = lines.FirstOrDefault(l => l.Category == SewingCostCategories.Machine);
        var machineMinutes = machineLine?.Qty ?? 0m;
        var machineRate = machineLine is { Qty: > 0m }
            ? RoundingPolicy.Money(machineLine.Estimated / (machineLine.Qty / 60m))
            : 0m;

        var costing = SewingCosting.Compute(new SewingCostingInput(
            order.Mode,
            order.Qty,
            order.SalePrice,
            order.TargetMarginPct,
            order.MachineOwned,
            order.WastePercent,
            machineRate,
            machineMinutes,
            Amount(lines, SewingCostCategories.Fabric),
            Amount(lines, SewingCostCategories.Other),
            stages.Select(s => new SewingStageInput(s.StageName, s.Qty, s.FeePerPiece, s.WagePerPiece,
                s.MinutesPerPiece)).ToList()));

        var shown = lines
            .Select(l => new SewingCostLine(l.Category, SewingCostCategories.Label(l.Category),
                l.Description ?? "—", l.Qty, RoundingPolicy.Money(l.Estimated)))
            .ToList();

        return new SewingOrderDetail(order.Id, order.CustomerId, order.OrderNumber, customerName, order.ProductName, order.Qty,
            order.Mode, order.MachineOwned, order.WastePercent, order.SalePrice, order.TargetMarginPct,
            machineRate, machineMinutes, Amount(lines, SewingCostCategories.Fabric),
            Amount(lines, SewingCostCategories.Other), order.OrderDate, order.DueDate, order.Status,
            order.PaymentTermsNote, OperationModes.TitleAr(order.Mode), costing, shown, stages);
    }

    /// <summary>حفظ أمر خياطة: جديد أو تعديل — والحساب بيتخزّن في بنود التكلفة وفي رأس الأمر.</summary>
    public async Task<Result<int>> SaveAsync(int? orderId, SewingOrderRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Edit))
            return Result.Failure<int>(new Error("sewing.permission", "لا تملك صلاحية تعديل أوامر الخياطة"));
        if (request.Qty <= 0)
            return Result.Failure<int>(new Error("sewing.qty", "الكمية يجب أن تكون أكبر من صفر"));
        if (request.DueDate < request.OrderDate)
            return Result.Failure<int>(new Error("sewing.dates", "تاريخ التسليم قبل تاريخ الأمر"));
        if (request.WastePercent < 0m || request.WastePercent >= 100m)
            return Result.Failure<int>(new Error("sewing.waste", "نسبة الهالك لازم تكون بين صفر و١٠٠"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (customer is null) return Result.Failure<int>(new Error("sewing.customer", "العميل غير موجود"));

        var stages = await _db.ProductionStages.Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);
        if (stages.Count == 0)
            return Result.Failure<int>(new Error("sewing.stages", "مفيش مراحل معرّفة — أضف مراحل الخياطة الأول"));

        var stageInputs = new List<SewingStageInput>();
        foreach (var stage in stages)
        {
            var entry = request.Stages.FirstOrDefault(s => s.StageId == stage.Id);
            if (entry is null) continue;
            if (entry.FeePerPiece < 0m || entry.WagePerPiece < 0m || entry.MinutesPerPiece < 0m)
                return Result.Failure<int>(new Error("sewing.stage.values", "مصنعية أو أجر أو وقت المرحلة بالسالب"));
            stageInputs.Add(new SewingStageInput(stage.Name, entry.Qty > 0 ? entry.Qty : request.Qty,
                entry.FeePerPiece, entry.WagePerPiece, entry.MinutesPerPiece));
        }

        if (stageInputs.Count == 0)
            return Result.Failure<int>(new Error("sewing.stages", "اختار مرحلة واحدة على الأقل للأمر"));

        var costing = SewingCosting.Compute(new SewingCostingInput(request.Mode, request.Qty,
            request.SalePricePerPiece, request.TargetMarginPct, request.MachineOwned, request.WastePercent,
            request.MachineRatePerHour, request.MachineMinutes, request.FabricCost, request.OtherCost, stageInputs));

        ProductionOrder? order = null;
        if (orderId is int id)
        {
            order = await _db.ProductionOrders
                .FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted, cancellationToken);
            if (order is null) return Result.Failure<int>(new Error("sewing.order", "أمر الخياطة غير موجود"));
            if (order.Department != Departments.Sewing)
                return Result.Failure<int>(new Error("sewing.department", "الأمر ده مش تابع لقسم الخياطة"));
            // أمر مُسلَّم أو ملغي: تكلفته وربحه اتقفلوا — التعديل بيفتح أمر جديد بدل ما يغيّر التاريخ.
            if (order.Status is "delivered" or "cancelled")
                return Result.Failure<int>(new Error("sewing.closed",
                    "الأمر مُسلَّم أو ملغي — مش بيتعدّل. اعمل أمر جديد بنفس المواصفات."));
        }

        var created = order is null;
        if (order is null)
        {
            var number = await _numbers.NextAsync(DocumentNumber.ProductionOrder, request.OrderDate.Year,
                cancellationToken);
            order = new ProductionOrder
            {
                OrderNumber = number,
                Department = Departments.Sewing,
                Status = "new",
                CreatedAt = _clock.UtcNow
            };
            foreach (var stage in stages)
            {
                order.StageProgress.Add(new OrderStageProgress
                {
                    StageId = stage.Id, QtyCompleted = 0, Status = "pending"
                });
            }
            _db.ProductionOrders.Add(order);
        }

        order.CustomerId = request.CustomerId;
        order.Mode = request.Mode;
        order.ProductionMode = request.Mode switch
        {
            OperationMode.CmtForOthers => "cmt",
            OperationMode.OwnAccount => "own",
            _ => "print"
        };
        order.MachineOwned = request.MachineOwned;
        order.WastePercent = RoundingPolicy.Percent(request.WastePercent);
        order.TargetMarginPct = RoundingPolicy.Percent(request.TargetMarginPct);
        order.ProductName = string.IsNullOrWhiteSpace(request.ProductName) ? null : request.ProductName.Trim();
        order.PaymentTermsNote = request.PaymentTermsNote;
        order.OrderDate = request.OrderDate;
        order.DueDate = request.DueDate;
        order.Qty = request.Qty;
        // سعر القطعة المخزّن = إيراد القطعة المحسوب، عشان تقارير الأرباح (سعر × كمية) تفضل متسقة.
        order.SalePrice = costing.UnitRevenue;
        // مفتاح المكن وبضاعة العميل للوحدة — نفس اللي شاشة أوامر القسم بتقراه في تكلفة الأمر.
        var unitMachine = request.Qty > 0 ? RoundingPolicy.Money(costing.Machine / request.Qty) : 0m;
        order.MachineDepreciationPerUnit = request.MachineOwned ? unitMachine : 0m;
        order.MachineOutsourcePerUnit = request.MachineOwned ? 0m : unitMachine;
        order.CustomerGoodsPerUnit = request.Qty > 0 ? RoundingPolicy.Money(costing.Fabric / request.Qty) : 0m;
        order.EstimatedCost = costing.TotalCost;
        order.Profit = costing.Profit;
        order.MarginPct = costing.MarginPct;

        await _db.SaveChangesAsync(cancellationToken);

        // بنود التكلفة: بنود القسم بتتبدّل بالحساب الجديد، والباقي (أجور سجلات الإنتاج) بيتساب.
        var existingLines = await _db.OrderCostLines
            .Where(l => l.ProductionOrderId == order.Id && CostCategories.Contains(l.Category))
            .ToListAsync(cancellationToken);
        _db.OrderCostLines.RemoveRange(existingLines);

        foreach (var line in costing.Lines)
        {
            _db.OrderCostLines.Add(new OrderCostLine
            {
                ProductionOrderId = order.Id,
                Category = line.Category,
                Description = line.Description,
                Qty = RoundingPolicy.Quantity(line.Qty),
                Estimated = RoundingPolicy.Money(line.Amount),
                Actual = 0m
            });
        }

        // مصنعية المرحلة ووقتها: مكونات الأمر (مش تكلفة) — بترجع للفورم ولورقة المصنعية زي ما اتكتبت.
        var existingComponents = await _db.OrderComponents
            .Where(c => c.ProductionOrderId == order.Id && (c.Kind == FeeKind || c.Kind == TimeKind))
            .ToListAsync(cancellationToken);
        _db.OrderComponents.RemoveRange(existingComponents);

        foreach (var stage in stageInputs)
        {
            _db.OrderComponents.Add(new OrderComponent
            {
                ProductionOrderId = order.Id,
                Kind = FeeKind,
                Description = stage.StageName,
                Qty = stage.Qty,
                Unit = "قطعة",
                UnitCost = RoundingPolicy.Money(stage.FeePerPiece),
                Cost = RoundingPolicy.Money(stage.Qty * stage.FeePerPiece),
                SourceType = "manual",
                CreatedAt = _clock.UtcNow
            });
            _db.OrderComponents.Add(new OrderComponent
            {
                ProductionOrderId = order.Id,
                Kind = TimeKind,
                Description = stage.StageName,
                Qty = RoundingPolicy.Quantity(stage.Qty * stage.MinutesPerPiece),
                Unit = "دقيقة",
                UnitCost = RoundingPolicy.Quantity(stage.MinutesPerPiece),
                Cost = 0m,
                SourceType = "manual",
                CreatedAt = _clock.UtcNow
            });
        }

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(created ? "create" : "update", nameof(ProductionOrder),
            order.Id.ToString(CultureInfo.InvariantCulture),
            null,
            $"mode={order.Mode}; qty={order.Qty}; revenue={costing.Revenue}; cost={costing.TotalCost}; profit={costing.Profit}",
            "قسم الخياطة", cancellationToken);

        return Result.Success(order.Id);
    }

    /// <summary>عملاء القسم للفورم — الأسماء بس، والترتيب أبجدي.</summary>
    public async Task<IReadOnlyList<(int Id, string Name)>> CustomersAsync(
        CancellationToken cancellationToken = default)
    {
        var customers = await _db.Customers.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(cancellationToken);
        return customers.Select(c => (c.Id, c.Name)).ToList();
    }

    /// <summary>مراحل الفورم: الاسم ووقت القطعة المعياري وأجر القطعة المتسجل عند العمال (كلها بيانات المستخدم).</summary>
    public async Task<IReadOnlyList<SewingStageDefault>> StageDefaultsAsync(
        CancellationToken cancellationToken = default)
    {
        var stages = await _db.ProductionStages.AsNoTracking()
            .Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);
        var capacities = await _db.StageCapacities.AsNoTracking()
            .ToDictionaryAsync(c => c.StageId, c => c.StandardMinutesPerPiece, cancellationToken);
        var rates = await _db.EmployeeStageRates.AsNoTracking()
            .GroupBy(r => r.StageId)
            .Select(g => new { StageId = g.Key, Rate = g.Average(x => x.PieceRate) })
            .ToDictionaryAsync(x => x.StageId, x => x.Rate, cancellationToken);

        return stages.Select(s => new SewingStageDefault(s.Id, s.Name,
            rates.TryGetValue(s.Id, out var rate) ? RoundingPolicy.Money(rate) : 0m,
            capacities.TryGetValue(s.Id, out var minutes) ? RoundingPolicy.Quantity(minutes) : 0m)).ToList();
    }

    /// <summary>مراحل الأمر المحفوظة: المصنعية والوقت من مكونات الأمر، والأجر من بنود التكلفة.</summary>
    private async Task<IReadOnlyList<SewingStageValue>> LoadStageValuesAsync(int orderId, int orderQty,
        CancellationToken cancellationToken)
    {
        var stages = await _db.ProductionStages.AsNoTracking()
            .Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToListAsync(cancellationToken);
        var components = await _db.OrderComponents.AsNoTracking()
            .Where(c => c.ProductionOrderId == orderId && (c.Kind == FeeKind || c.Kind == TimeKind))
            .ToListAsync(cancellationToken);
        var costLines = await _db.OrderCostLines.AsNoTracking()
            .Where(l => l.ProductionOrderId == orderId && l.Category == SewingCostCategories.Stage)
            .ToListAsync(cancellationToken);

        var values = new List<SewingStageValue>();
        foreach (var stage in stages)
        {
            var fee = components.FirstOrDefault(c => c.Kind == FeeKind && c.Description == stage.Name);
            var time = components.FirstOrDefault(c => c.Kind == TimeKind && c.Description == stage.Name);
            var wage = costLines.FirstOrDefault(l => (l.Description ?? string.Empty).StartsWith(stage.Name, StringComparison.Ordinal));
            if (fee is null && time is null && wage is null) continue;

            var qty = fee is { Qty: > 0m } ? (int)Math.Round(fee.Qty) : orderQty;
            var wagePerPiece = wage is { Qty: > 0m }
                ? RoundingPolicy.Money(wage.Estimated / wage.Qty)
                : 0m;
            values.Add(new SewingStageValue(stage.Id, stage.Name, qty,
                fee is null ? 0m : RoundingPolicy.Money(fee.UnitCost),
                wagePerPiece,
                time is null ? 0m : RoundingPolicy.Quantity(time.UnitCost)));
        }

        return values;
    }

    private static decimal Amount(IReadOnlyCollection<OrderCostLine> lines, string category) =>
        RoundingPolicy.Money(lines.Where(l => l.Category == category).Sum(l => l.Estimated));
}
