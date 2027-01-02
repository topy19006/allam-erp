using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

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
    IReadOnlyList<SewingStageValue> Stages,
    // التكلفة فيها بنود محسوبة بالتقديري (مفيش صرف فعلي مسجّل عليها) — الشاشة بتطلع تحذير.
    bool CostIsEstimated = false,
    // false = مفيش أجر قطعة مسجّل على أي مرحلة، فالعمالة صفر والهامش محسوب على باقي البنود بس.
    // الشاشة لازم تقول «التكلفة ناقصة» بدل ما تعرض هامش ٩٨٪ كأنه حقيقي.
    bool LaborRecorded = true);

/// <summary>
/// قسم الخياطة كقسم مستقل: الأوامر بتتعمل من جوه القسم، وبتفضل مربوطة بيه من لحظة الإنشاء.
/// نوع التشغيل افتراضيه «تصنيع للغير» (CMT) وبيتغيّر على كل أمر، والقماش في CMT خامة العميل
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

        // التكلفة: الفعلي لو موجود وإلا التقديري — نفس قاعدة ورقة التكلفة المطبوعة بالحرف.
        // قبل كده الشاشة كانت بتقرأ التقديري دايمًا وتقرير الأقسام بيقرأ الفعلي، فنفس الأمر
        // كان بيطلع برقمين. التحذير بيظهر على الشاشة لما يكون فيه بند بدون فعلي.
        var costIsEstimated = lines.Any(l => l.Actual <= 0m);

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
            CostAmount(lines, SewingCostCategories.Fabric),
            CostAmount(lines, SewingCostCategories.Other),
            stages.Select(s => new SewingStageInput(s.StageName, s.Qty, s.FeePerPiece, s.WagePerPiece,
                s.MinutesPerPiece)).ToList()));

        var shown = lines
            .Select(l => new SewingCostLine(l.Category, SewingCostCategories.Label(l.Category),
                l.Description ?? "—", l.Qty, RoundingPolicy.Money(l.Actual > 0m ? l.Actual : l.Estimated)))
            .ToList();

        return new SewingOrderDetail(order.Id, order.CustomerId, order.OrderNumber, customerName, order.ProductName, order.Qty,
            order.Mode, order.MachineOwned, order.WastePercent, order.SalePrice, order.TargetMarginPct,
            machineRate, machineMinutes, CostAmount(lines, SewingCostCategories.Fabric),
            CostAmount(lines, SewingCostCategories.Other), order.OrderDate, order.DueDate, order.Status,
            order.PaymentTermsNote, OperationModes.TitleAr(order.Mode), costing, shown, stages,
            costIsEstimated, costing.Labour > 0m);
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
            return Result.Failure<int>(new Error("sewing.waste", "نسبة الهالك لازم تكون بين صفر و100"));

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
        // مفتاح المكن وخامة العميل للوحدة — نفس اللي شاشة أوامر القسم بتقراه في تكلفة الأمر.
        var unitMachine = request.Qty > 0 ? RoundingPolicy.Money(costing.Machine / request.Qty) : 0m;
        order.MachineDepreciationPerUnit = request.MachineOwned ? unitMachine : 0m;
        order.MachineOutsourcePerUnit = request.MachineOwned ? 0m : unitMachine;
        order.CustomerGoodsPerUnit = request.Qty > 0 ? RoundingPolicy.Money(costing.Fabric / request.Qty) : 0m;
        order.EstimatedCost = costing.TotalCost;
        order.Profit = costing.Profit;
        // العمود المخزّن decimal ومابيشيلش «مش معروف» — بنكتبه بس لما النسبة تكون معروفة.
        // الكتابة القديمة كانت بتحط ١٠٠٪ لما التكلفة مش مسجّلة. القراء بيستخدموا MarginMath.
        if (costing.MarginPct is { } margin) order.MarginPct = margin;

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

    /// <summary>مبلغ البند بالفعلي لو موجود وإلا التقديري — نفس قاعدة ورقة التكلفة.</summary>
    private static decimal CostAmount(IReadOnlyCollection<OrderCostLine> lines, string category) =>
        RoundingPolicy.Money(lines.Where(l => l.Category == category)
            .Sum(l => l.Actual > 0m ? l.Actual : l.Estimated));
}
