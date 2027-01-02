using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>طلب إنشاء أمر DTF — كل مدخلات النموذج في مكان واحد.</summary>
public sealed record DtfOrderRequest(
    int CustomerId,
    string JobName,
    int? ProductionOrderId,
    OperationMode Mode,
    bool MachineOwned,
    decimal WastePercent,
    int? PrinterId,
    int? PressProfileId,
    string QualityMode,
    bool WhiteInkMode,
    decimal? WhiteCoveragePct,
    bool IncludePressing,
    int QtyRequired,
    decimal SellingPriceTotal,
    DateOnly? DueDate,
    string? Notes,
    IReadOnlyList<DtfDesignRequest> Designs,
    bool ApproveImmediately = false,
    bool BlanksAreOurs = false,
    decimal BlankUnitCost = 0m,
    int? FilmConsumableId = null,
    // تاريخ الأمر (شغل العميل). null = النهارده.
    DateOnly? OrderDate = null);

/// <summary>صف أمر في اللوحة والجدول.</summary>
public sealed record DtfOrderRow(
    int Id,
    string OrderNumber,
    string JobName,
    string CustomerName,
    string ModeLabel,
    string Stage,
    string StageLabel,
    string Status,
    string StatusLabel,
    int QtyRequired,
    int QtyProduced,
    int DefectQty,
    decimal SellingPriceTotal,
    decimal EstimatedCostTotal,
    decimal CostPerPiece,
    decimal? MarginPct,
    DateOnly? DueDate,
    bool IsLate,
    string QualityLabel,
    bool MachineOwned,
    int DesignCount,
    decimal FilmLengthM)
{
    /// <summary>لون الهامش في الكارت: أحمر خسارة، برتقالي هامش ضعيف، أخضر تمام.</summary>
    public string MarginTone =>
        MarginPct < 0m ? "danger" : MarginPct < DtfCosting.LowMarginThresholdPct ? "warning" : "success";

    public bool IsOpen => DtfStatus.IsOpen(Status);
}

public sealed record DtfStageBucket(string Stage, string Label, int Count, IReadOnlyList<DtfOrderRow> Orders);

/// <summary>كارت مكنة/خامة في اللوحة — تحت الحد بيبان أحمر.</summary>
public sealed record DtfMachineCard(string Key, string Title, string Detail, string Value, string Tone,
    bool UnderThreshold);

/// <summary>بند في «مطلوب منك».</summary>
public sealed record DtfTodoItem(string Title, string Detail, string Tone, int? OrderId);

public sealed record DtfKpis(
    int OpenOrders,
    int AwaitingApproval,
    int InFilm,
    int InPowder,
    int InPress,
    decimal OpenRevenue,
    decimal OpenCost,
    decimal OpenProfit,
    decimal AverageMarginPct,
    int PressedPiecesToday,
    decimal MetersThisMonth,
    int UnderThreshold,
    /// <summary>هل فيه تكلفة مسجّلة على أوامر اللوحة؟ لو لأ، الهامش «—» مش رقم.</summary>
    bool CostRecorded = true);

public sealed record DtfBoard(
    IReadOnlyList<DtfStageBucket> Stages,
    IReadOnlyList<DtfMachineCard> Machines,
    IReadOnlyList<DtfTodoItem> Todo,
    DtfKpis Kpis,
    DtfDepartmentSettings Settings);

public sealed record DtfOrderDetail(
    DtfOrder Order,
    IReadOnlyList<DtfOrderCostLine> CostLines,
    IReadOnlyList<DtfStageEvent> StageEvents);

public sealed record DtfCustomerOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// قسم DTF: اللوحة بأربع مراحل، أوامر الشغل ومراحلها، تكلفة الأمر من محرك الـDomain،
/// ومخزن القسم وخاماته تحت الحد. مفيش أي حساب مالي هنا — كله من <see cref="DtfCostService"/>.
/// </summary>
public sealed partial class DtfService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;
    private readonly IDocumentSequenceService _numbers;
    private readonly DtfCostService _cost;
    private readonly DtfSettingsService _settings;
    private readonly InventoryService _inventory;
    private readonly SettingsService _appSettings;

    public DtfService(IAppDbContext db, IClock clock, ICurrentUser currentUser, IAuditWriter audit,
        IDocumentSequenceService numbers, DtfCostService cost, DtfSettingsService settings,
        InventoryService inventory, SettingsService appSettings)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
        _audit = audit;
        _numbers = numbers;
        _cost = cost;
        _settings = settings;
        _inventory = inventory;
        _appSettings = appSettings;
    }

    public async Task<IReadOnlyList<DtfCustomerOption>> ListCustomersAsync(
        CancellationToken cancellationToken = default) =>
        await _db.Customers
            .Where(c => !c.IsDeleted)
            .OrderBy(c => c.Name)
            .Take(500)
            .Select(c => new DtfCustomerOption(c.Id, c.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DtfPrinter>> ListPrintersAsync(CancellationToken cancellationToken = default) =>
        await _db.DtfPrinters.Where(p => !p.IsDeleted && p.IsActive).OrderBy(p => p.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DtfConsumable>> ListFilmConsumablesAsync(
        CancellationToken cancellationToken = default) =>
        await _db.DtfConsumables.Where(c => !c.IsDeleted && c.IsActive && c.Kind == DtfConsumableKind.Film)
            .OrderBy(c => c.Id).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DtfPressProfile>> ListPressProfilesAsync(
        CancellationToken cancellationToken = default) =>
        await _db.DtfPressProfiles.Where(p => !p.IsDeleted && p.IsActive).OrderBy(p => p.Id)
            .ToListAsync(cancellationToken);

    /// <summary>معاينة تكلفة من غير حفظ — الشاشة بتعرضها وأنت بتكتب.</summary>
    public Task<DtfCostPreview> PreviewAsync(DtfOrderRequest request, CancellationToken cancellationToken = default) =>
        _cost.PreviewAsync(ToCostRequest(request), "ORDER", cancellationToken);

    private static DtfCostRequest ToCostRequest(DtfOrderRequest request) => new(
        request.Designs, request.PrinterId, request.PressProfileId, request.QualityMode, request.WhiteInkMode,
        request.WhiteCoveragePct, request.IncludePressing, request.MachineOwned, request.WastePercent,
        request.SellingPriceTotal, request.BlanksAreOurs, request.BlankUnitCost, request.FilmConsumableId);

    public async Task<int> CreateAsync(DtfOrderRequest request, CancellationToken cancellationToken = default)
    {
        if (request.CustomerId <= 0) throw new DomainException("اختر العميل الأول.");
        if (request.Designs.Count == 0) throw new DomainException("أمر DTF لازم يكون فيه تصميم واحد على الأقل.");
        if (request.QtyRequired <= 0) throw new DomainException("كمية الأمر لازم تكون أكبر من صفر.");
        if (request.SellingPriceTotal < 0m) throw new DomainException("سعر البيع لا يكون سالب.");
        if (request.WastePercent < 0m) throw new DomainException("نسبة الهالك لا تكون سالبة.");

        // تكلفة القطعة بتتقسم على مجموع كميات التصميمات، فلو المجموع مش مطابق لكمية الأمر
        // الرقم اللي بيتعرض بيكون غلط من غير ما حد ياخد باله.
        var designQty = request.Designs.Sum(d => d.Qty);
        if (designQty <= 0)
            throw new DomainException("كمية التصميمات لازم تكون أكبر من صفر.");
        if (designQty != request.QtyRequired)
            throw new DomainException(
                $"مجموع كميات التصميمات ({designQty}) مش مطابق لكمية الأمر ({request.QtyRequired}) — " +
                "ظبط الكمية في التصميمات أو في الأمر عشان تكلفة القطعة تطلع صح.");

        var customerExists = await _db.Customers
            .AnyAsync(c => c.Id == request.CustomerId && !c.IsDeleted, cancellationToken);
        if (!customerExists) throw new DomainException("العميل المختار غير موجود.");

        var preview = await _cost.PreviewAsync(ToCostRequest(request), "ORDER", cancellationToken);

        var year = _clock.Today.Year;
        var number = await _numbers.NextAsync(DocumentNumber.DtfOrder, year, cancellationToken);

        var order = new DtfOrder
        {
            OrderNumber = number,
            OrderDate = request.OrderDate ?? _clock.Today,
            CustomerId = request.CustomerId,
            ProductionOrderId = request.ProductionOrderId,
            JobName = string.IsNullOrWhiteSpace(request.JobName) ? "أمر DTF" : request.JobName.Trim(),
            Department = Departments.Dtf,
            Mode = request.Mode,
            MachineOwned = request.MachineOwned,
            WastePercent = request.WastePercent,
            PrinterId = request.PrinterId,
            PressProfileId = request.PressProfileId,
            FilmConsumableId = request.FilmConsumableId,
            QualityMode = request.QualityMode,
            WhiteInkMode = request.WhiteInkMode,
            WhiteCoveragePct = preview.WhiteCoveragePct,
            QtyRequired = request.QtyRequired,
            SellingPriceTotal = preview.Cost.Revenue,
            EstimatedCostTotal = preview.Cost.TotalCost,
            CostPerPiece = preview.Cost.CostPerTransfer,
            FilmLengthM = preview.Nesting.TotalFilmLengthM,
            FilmAreaM2 = preview.Nesting.TotalFilmAreaUsedM2,
            PrintedAreaM2 = preview.Nesting.TotalPrintedDesignAreaM2,
            SheetsCount = preview.Nesting.Sheets.Count,
            PackingEfficiencyPct = preview.Nesting.OverallEfficiencyPct,
            DueDate = request.DueDate,
            Notes = request.Notes,
            ArtworkPath = request.Designs.FirstOrDefault(d => !string.IsNullOrWhiteSpace(d.ImagePath))?.ImagePath,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId,
            Designs = request.Designs.Select(d => new DtfOrderDesign
            {
                Name = d.Name,
                WidthCm = d.WidthCm,
                HeightCm = d.HeightCm,
                Qty = d.Qty,
                AllowRotation = d.AllowRotation,
                CustomerApproved = d.CustomerApproved || request.ApproveImmediately,
                ImagePath = d.ImagePath,
                Notes = d.Notes
            }).ToList(),
            CostLines = preview.Cost.Lines.Select(l => new DtfOrderCostLine
            {
                Category = l.Category,
                Description = l.Label,
                Basis = l.Basis,
                Amount = l.Amount,
                IsFixed = l.IsFixed
            }).ToList()
        };

        // العمود المخزّن decimal ومابيشيلش «مش معروف»، فبنكتب النسبة بس لما تكون معروفة.
        // الكتابة القديمة كانت بتحط ١٠٠٪ لما التكلفة مش مسجّلة — رقم مكدوب لأي قارئ قديم للعمود.
        if (preview.Cost.MarginPct is { } createdMargin) order.MarginPct = createdMargin;

        if (request.ApproveImmediately)
        {
            order.Status = DtfStatus.Approved;
            order.Stage = DtfStage.DesignApproved;
            order.DesignApprovedAt = _clock.UtcNow;
            order.StageEvents.Add(new DtfStageEvent
            {
                Stage = DtfStage.DesignApproved, At = _clock.UtcNow, UserId = _currentUser.UserId,
                Notes = "اعتماد التصميم مع إنشاء الأمر"
            });
        }

        _db.DtfOrders.Add(order);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("dtf.order.create", nameof(DtfOrder), order.Id.ToString(),
            null, $"{{\"number\":\"{order.OrderNumber}\",\"qty\":{order.QtyRequired}}}", null, cancellationToken);

        return order.Id;
    }

    /// <summary>اعتماد التصميم: الأمر يدخل المرحلة الأولى ويبقى قابل للطباعة.</summary>
    public async Task ApproveDesignAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.DtfOrders.Include(o => o.Designs)
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken)
            ?? throw new DomainException("الأمر غير موجود.");

        if (order.Status == DtfStatus.Cancelled) throw new DomainException("الأمر ملغي — مينفعش يتعتمد.");
        if (order.DesignApprovedAt is not null) throw new DomainException("التصميم معتمد بالفعل.");

        foreach (var design in order.Designs) design.CustomerApproved = true;

        order.DesignApprovedAt = _clock.UtcNow;
        order.Status = DtfStatus.Approved;
        order.Stage = DtfStage.DesignApproved;
        order.StageEvents.Add(new DtfStageEvent
        {
            Stage = DtfStage.DesignApproved, At = _clock.UtcNow, UserId = _currentUser.UserId,
            Notes = "اعتماد تصميم العميل"
        });

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("dtf.order.approve", nameof(DtfOrder), order.Id.ToString(), null, null,
            "اعتماد التصميم", cancellationToken);
    }

    /// <summary>نقل الأمر للمرحلة اللي بعدها، مع تسجيل الكمية السليمة والتالفة عند الكبس.</summary>
    public async Task<string> AdvanceStageAsync(int orderId, int? producedQty = null, int? defectQty = null,
        string? notes = null, int? employeeId = null, decimal pieceRate = 0m, int minutesWorked = 0,
        CancellationToken cancellationToken = default)
    {
        var order = await _db.DtfOrders.FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken)
            ?? throw new DomainException("الأمر غير موجود.");

        if (order.Status == DtfStatus.Cancelled) throw new DomainException("الأمر ملغي.");
        if (order.DesignApprovedAt is null) throw new DomainException("اعتمد التصميم الأول قبل ما تحرّك المرحلة.");

        if (producedQty is < 0 || defectQty is < 0)
            throw new DomainException("الكميات لا تكون سالبة.");

        var next = DtfStage.Next(order.Stage);
        if (next is null) throw new DomainException("الأمر خلص كل مراحله.");

        order.Stage = next;
        order.Status = DtfStatus.InProgress;

        if (next == DtfStage.Pressed)
        {
            order.Status = DtfStatus.Completed;
            order.CompletedAt = _clock.UtcNow;
            // الكمية السليمة بتيجي من سجلات الكبس على شيتات الأمر لو مفيش رقم متدخل،
            // بدل ما نفترض إن كل الكمية المطلوبة اتكبست.
            var logged = producedQty is null
                ? await PressedFromSheetLogsAsync(orderId, cancellationToken)
                : null;
            order.QtyProduced = producedQty ?? logged ?? order.QtyRequired;
            order.DefectQty = defectQty ?? 0;
        }
        else if (producedQty is { } qty)
        {
            order.QtyProduced = qty;
        }

        order.StageEvents.Add(new DtfStageEvent
        {
            Stage = next, At = _clock.UtcNow, UserId = _currentUser.UserId, Notes = notes
        });

        // العمالة: بتتسجل على أمر الإنتاج المربوط عن طريق ProductionService — نفس مسار السلك بالحرف.
        // قبل كده أجر DTF كان تقدير بالساعة في بنود التكلفة، مالوش سجل ولا صاحب، ومستحيل يوصل المسير.
        if (employeeId is int worker)
        {
            var linker = new DtfProductionOrderLinker(_db, _clock, _numbers);
            var productionOrder = await linker.EnsureAsync(order, cancellationToken);

            var stageName = DtfStage.Label(next);
            var stageEntity = await _db.ProductionStages
                .FirstOrDefaultAsync(s => s.Name == stageName && s.DepartmentKey == Departments.Dtf,
                    cancellationToken)
                ?? throw new DomainException($"مرحلة «{stageName}» مش مسجلة في مراحل الإنتاج — الأجر ماتسجلش.");

            var rate = pieceRate > 0m ? pieceRate : await StageRateAsync(worker, stageEntity.Id, cancellationToken);
            var good = producedQty ?? order.QtyProduced;
            if (good <= 0) good = order.QtyRequired;

            var production = new ProductionService(_db, _numbers, _appSettings, _audit, _currentUser, _clock);
            var batch = await production.LogBatchAsync(productionOrder.Id, _clock.Today,
                new[]
                {
                    new ProductionLogRow(worker, stageEntity.Id, good, defectQty ?? 0, 0, minutesWorked,
                        rate > 0m ? rate : null)
                },
                cancellationToken: cancellationToken);
            if (batch.IsFailure)
                throw new DomainException($"الأجر ماتسجلش: {batch.Error.Message}");
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("dtf.order.stage", nameof(DtfOrder), order.Id.ToString(), null,
            $"{{\"stage\":\"{next}\"}}", notes, cancellationToken);

        return next;
    }

    /// <summary>
    /// عمال المرحلة الجاية في أمر DTF بأسعارهم — للاختيار قبل تسجيل المرحلة.
    /// السعر بنفس قاعدة <see cref="StageRateAsync"/> عشان اللي بيتعرض هو اللي بيتسجل.
    /// </summary>
    public async Task<IReadOnlyList<(int EmployeeId, string Name, decimal PieceRate)>> StageWorkersAsync(
        int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.DtfOrders.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null) return Array.Empty<(int, string, decimal)>();

        var next = DtfStage.Next(order.Stage);
        if (next is null) return Array.Empty<(int, string, decimal)>();

        var stageName = DtfStage.Label(next);
        var stage = await _db.ProductionStages.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Name == stageName && s.DepartmentKey == Departments.Dtf, cancellationToken);
        if (stage is null) return Array.Empty<(int, string, decimal)>();

        var today = _clock.Today;
        var employees = await (
            from rate in _db.EmployeeStageRates.AsNoTracking()
            join employee in _db.Employees.AsNoTracking() on rate.EmployeeId equals employee.Id
            where rate.StageId == stage.Id && !employee.IsDeleted && employee.Status == "active"
            select new { employee.Id, employee.FullName, rate.PieceRate }).ToListAsync(cancellationToken);

        var dated = await _db.StagePieceRates.AsNoTracking()
            .Where(r => r.StageId == stage.Id && r.EffectiveFrom <= today)
            .Select(r => new { r.EmployeeId, r.PieceRate, r.EffectiveFrom })
            .ToListAsync(cancellationToken);

        return employees.Select(e =>
        {
            var latest = dated.Where(d => d.EmployeeId == e.Id)
                .OrderByDescending(d => d.EffectiveFrom)
                .Select(d => (decimal?)d.PieceRate)
                .FirstOrDefault();
            return (e.Id, e.FullName, latest ?? e.PieceRate);
        }).ToList();
    }

    /// <summary>
    /// سعر المرحلة للعامل: أحدث سعر بتاريخ سريان (StagePieceRates) وإلا سعر الإعداد (EmployeeStageRates).
    /// نفس قاعدة المسير والسلك — رقم واحد للأجر في النظام كله.
    /// </summary>
    private async Task<decimal> StageRateAsync(int employeeId, int stageId, CancellationToken cancellationToken)
    {
        var dated = await _db.StagePieceRates.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.StageId == stageId && r.EffectiveFrom <= _clock.Today)
            .OrderByDescending(r => r.EffectiveFrom)
            .Select(r => (decimal?)r.PieceRate)
            .FirstOrDefaultAsync(cancellationToken);
        if (dated is decimal rate && rate > 0m) return rate;

        var setting = await _db.EmployeeStageRates.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.StageId == stageId)
            .Select(r => (decimal?)r.PieceRate)
            .FirstOrDefaultAsync(cancellationToken);
        return setting ?? 0m;
    }

    /// <summary>
    /// تسليم الأمر للعميل: من completed لـdelivered. مش بنسلّم أمر لسه في مرحلة ولا أمر ملغي،
    /// والتسليم مش بيمسح التكلفة — هو بس بيقفل الأمر بعد ما خلص مراحله.
    /// </summary>
    public async Task<Result> MarkDeliveredAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.DtfOrders.FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null) return Result.Failure(new Error("dtf.deliver.missing", "الأمر غير موجود."));
        if (order.Status == DtfStatus.Cancelled)
            return Result.Failure(new Error("dtf.deliver.cancelled", "الأمر ملغي."));
        if (order.Status == DtfStatus.Delivered) return Result.Success();
        if (order.Status != DtfStatus.Completed)
            return Result.Failure(new Error("dtf.deliver.stage", "الأمر لسه ما خلصش مراحله — سلّمه بعد الكبس."));

        order.Status = DtfStatus.Delivered;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("dtf.order.delivered", nameof(DtfOrder), order.Id.ToString(),
            "completed", "delivered", null, cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// إلغاء أمر: أي خامات اتصرفت عليه بترجع للمخزن بسند إلغاء صرف قبل ما الأمر يتقفل،
    /// وإلا الخامة تتحرق من غير ما تتحسب على حد.
    /// </summary>
    public async Task CancelAsync(int orderId, string? reason, CancellationToken cancellationToken = default)
    {
        var order = await _db.DtfOrders.FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken)
            ?? throw new DomainException("الأمر غير موجود.");
        if (order.Status == DtfStatus.Completed) throw new DomainException("الأمر مكتمل — مينفعش يتلغي.");

        var cancelReason = string.IsNullOrWhiteSpace(reason) ? "إلغاء أمر DTF" : $"إلغاء أمر DTF: {reason}";

        var issues = await _db.MaterialIssues
            .Where(i => i.DtfOrderId == orderId && i.Status == "posted")
            .Select(i => i.Id)
            .ToListAsync(cancellationToken);

        foreach (var issueId in issues)
        {
            var reversed = await _inventory.CancelIssueAsync(issueId, cancelReason, cancellationToken);
            if (reversed.IsFailure)
                throw new DomainException($"الخامات ما رجعتش للمخزن: {reversed.Error.Message} — الأمر ما اتلغاش.");
        }

        if (issues.Count > 0)
        {
            // البنود التاريخية بتفضل زي ما هي، والرصيد الفعلي بيرجع صفر لأن الخامات رجعت.
            order.ActualMaterialsCost = 0m;
        }

        order.Status = DtfStatus.Cancelled;
        if (!string.IsNullOrWhiteSpace(reason))
            order.Notes = string.IsNullOrWhiteSpace(order.Notes) ? $"إلغاء: {reason}" : $"{order.Notes} | إلغاء: {reason}";

        order.StageEvents.Add(new DtfStageEvent
        {
            Stage = order.Stage, At = _clock.UtcNow, UserId = _currentUser.UserId,
            Notes = issues.Count > 0 ? $"{cancelReason} · رجع {issues.Count} سند صرف" : cancelReason
        });

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("dtf.order.cancel", nameof(DtfOrder), order.Id.ToString(), null,
            issues.Count > 0 ? "{\"reversedIssues\":" + issues.Count + "}" : null, reason,
            cancellationToken);
    }

    /// <summary>
    /// تعديل أمر محفوظ: التصميمات والكمية والسعر والهالك، مع إعادة حساب التكلفة والهامش.
    /// ممنوع لو الأمر اتحط على شيت أو اتصرف عليه خامات أو اتقفل — الأرقام المعتمدة ما تتغيّرش تحته.
    /// </summary>
    public async Task UpdateAsync(int orderId, DtfOrderRequest request, CancellationToken cancellationToken = default)
    {
        var order = await _db.DtfOrders.Include(o => o.Designs)
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken)
            ?? throw new DomainException("الأمر غير موجود.");

        if (order.Status is DtfStatus.Cancelled or DtfStatus.Completed or DtfStatus.Delivered)
            throw new DomainException("الأمر مقفول — مينفعش يتعدّل.");
        if (await _db.DtfSheetOrders.AnyAsync(so => so.OrderId == orderId, cancellationToken))
            throw new DomainException("الأمر اتحط على شيت — التعديل بيغيّر التعشيش، فاعمله من الأول.");
        if (await _db.MaterialIssues.AnyAsync(i => i.DtfOrderId == orderId, cancellationToken))
            throw new DomainException("الأمر اتصرف عليه خامات — كميته وتصميماته ما يتغيّروش.");

        if (request.CustomerId <= 0) throw new DomainException("اختر العميل الأول.");
        if (request.Designs.Count == 0) throw new DomainException("أمر DTF لازم يكون فيه تصميم واحد على الأقل.");
        if (request.SellingPriceTotal < 0m) throw new DomainException("سعر البيع لا يكون سالب.");
        if (request.WastePercent < 0m) throw new DomainException("نسبة الهالك لا تكون سالبة.");

        var designQty = request.Designs.Sum(d => d.Qty);
        if (designQty <= 0) throw new DomainException("كمية التصميمات لازم تكون أكبر من صفر.");
        if (designQty != request.QtyRequired)
            throw new DomainException(
                $"مجموع كميات التصميمات ({designQty}) مش مطابق لكمية الأمر ({request.QtyRequired}) — " +
                "ظبط الكمية في التصميمات أو في الأمر عشان تكلفة القطعة تطلع صح.");

        var preview = await _cost.PreviewAsync(ToCostRequest(request), "ORDER", cancellationToken);

        order.CustomerId = request.CustomerId;
        order.JobName = string.IsNullOrWhiteSpace(request.JobName) ? order.JobName : request.JobName.Trim();
        order.Mode = request.Mode;
        order.MachineOwned = request.MachineOwned;
        order.WastePercent = request.WastePercent;
        order.PrinterId = request.PrinterId;
        order.PressProfileId = request.PressProfileId;
        order.FilmConsumableId = request.FilmConsumableId;
        order.QualityMode = request.QualityMode;
        order.WhiteInkMode = request.WhiteInkMode;
        order.WhiteCoveragePct = preview.WhiteCoveragePct;
        order.QtyRequired = request.QtyRequired;
        order.SellingPriceTotal = preview.Cost.Revenue;
        order.EstimatedCostTotal = preview.Cost.TotalCost;
        order.CostPerPiece = preview.Cost.CostPerTransfer;
        // العمود المخزّن decimal ومابيشيلش «مش معروف» — بنكتبه بس لما النسبة تكون معروفة،
        // بدل ما نحط ١٠٠٪/٠٪ على العمياء. القراء بيستخدموا MarginMath.
        if (preview.Cost.MarginPct is { } updatedMargin) order.MarginPct = updatedMargin;
        order.FilmLengthM = preview.Nesting.TotalFilmLengthM;
        order.FilmAreaM2 = preview.Nesting.TotalFilmAreaUsedM2;
        order.PrintedAreaM2 = preview.Nesting.TotalPrintedDesignAreaM2;
        order.SheetsCount = preview.Nesting.Sheets.Count;
        order.PackingEfficiencyPct = preview.Nesting.OverallEfficiencyPct;
        order.DueDate = request.DueDate;
        order.Notes = request.Notes;

        _db.DtfOrderDesigns.RemoveRange(order.Designs);
        order.Designs.Clear();
        foreach (var design in request.Designs)
        {
            order.Designs.Add(new DtfOrderDesign
            {
                Name = design.Name,
                WidthCm = design.WidthCm,
                HeightCm = design.HeightCm,
                Qty = design.Qty,
                AllowRotation = design.AllowRotation,
                CustomerApproved = design.CustomerApproved || order.DesignApprovedAt is not null,
                ImagePath = design.ImagePath,
                Notes = design.Notes
            });
        }

        var oldLines = await _db.DtfOrderCostLines.Where(l => l.OrderId == orderId).ToListAsync(cancellationToken);
        _db.DtfOrderCostLines.RemoveRange(oldLines);
        foreach (var line in preview.Cost.Lines)
        {
            _db.DtfOrderCostLines.Add(new DtfOrderCostLine
            {
                OrderId = orderId,
                Category = line.Category,
                Description = line.Label,
                Basis = line.Basis,
                Amount = line.Amount,
                IsFixed = line.IsFixed
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("dtf.order.update", nameof(DtfOrder), order.Id.ToString(), null,
            "{\"qty\":" + order.QtyRequired + ",\"cost\":" + order.EstimatedCostTotal + "}", null, cancellationToken);
    }

    /// <summary>إجمالي القطع السليمة المسجلة على شيتات الأمر — مصدر رقم الكبس الحقيقي.</summary>
    private async Task<int?> PressedFromSheetLogsAsync(int orderId, CancellationToken cancellationToken)
    {
        var sheetIds = await _db.DtfSheetOrders.Where(o => o.OrderId == orderId)
            .Select(o => o.SheetId)
            .ToListAsync(cancellationToken);
        if (sheetIds.Count == 0) return null;

        var pressed = await _db.DtfSheetLogs
            .Where(l => sheetIds.Contains(l.SheetId))
            .SumAsync(l => (int?)l.PressedGoodQty, cancellationToken);
        return pressed is > 0 ? pressed : null;
    }

    public async Task<DtfOrderDetail?> GetAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _db.DtfOrders
            .Include(o => o.Designs)
            .FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null) return null;

        var lines = await _db.DtfOrderCostLines.Where(l => l.OrderId == orderId)
            .OrderBy(l => l.Id).ToListAsync(cancellationToken);
        var events = await _db.DtfStageEvents.Where(e => e.OrderId == orderId)
            .OrderBy(e => e.At).ToListAsync(cancellationToken);

        return new DtfOrderDetail(order, lines, events);
    }

    public async Task<IReadOnlyList<DtfOrderRow>> ListAsync(string? search = null, string? stage = null,
        string? status = null, int take = 200, CancellationToken cancellationToken = default)
    {
        var query = _db.DtfOrders.Where(o => !o.IsDeleted);
        if (!string.IsNullOrWhiteSpace(stage)) query = query.Where(o => o.Stage == stage);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(o => o.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(o => o.OrderNumber.Contains(term) || o.JobName.Contains(term));
        }

        var orders = await query
            .Include(o => o.Designs)
            .OrderByDescending(o => o.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        var names = await CustomerNamesAsync(orders.Select(o => o.CustomerId), cancellationToken);
        return orders.Select(o => ToRow(o, names.GetValueOrDefault(o.CustomerId, "—"))).ToList();
    }

    /// <summary>لوحة القسم: المراحل الأربعة + كروت المكن والخامات + «مطلوب منك» + المؤشرات.</summary>
    public async Task<DtfBoard> GetBoardAsync(CancellationToken cancellationToken = default)
    {
        await EnsureMasterDataAsync(cancellationToken);

        var settings = await _settings.ReadAsync(cancellationToken);
        var rows = await ListAsync(null, null, null, 300, cancellationToken);
        var openRows = rows.Where(r => r.IsOpen).ToList();

        var stages = DtfStage.All
            .Select(stage =>
            {
                // المسودة بتفضل في عمود «تصميم معتمد» عشان تبان في اللوحة ويتعمل لها اعتماد من الكارت —
                // كانت مستبعدة فالأمر الجاي من الشاشة الموحّدة كان بيختفي ومحدش يقدر يعتمده.
                var bucketRows = openRows.Where(r => r.Stage == stage).ToList();
                return new DtfStageBucket(stage, DtfStage.Label(stage), bucketRows.Count, bucketRows);
            })
            .ToList();

        var machines = new List<DtfMachineCard>();
        var todo = new List<DtfTodoItem>();
        var today = _clock.Today;

        var printers = await _db.DtfPrinters.Where(p => !p.IsDeleted && p.IsActive)
            .OrderBy(p => p.Id).ToListAsync(cancellationToken);

        // كروت المكن: الأرقام بتتجاب بثلاث استعلامات للقسم كله بدل استعلامين لكل طابعة.
        var printerIds = printers.Select(p => p.Id).ToList();
        var maintenanceRows = printerIds.Count == 0
            ? new List<DtfMaintenanceLog>()
            : await _db.DtfMaintenanceLogs
                .Where(m => printerIds.Contains(m.PrinterId))
                .OrderByDescending(m => m.MaintDate).ThenByDescending(m => m.Id)
                .ToListAsync(cancellationToken);

        var printerSheetRows = printerIds.Count == 0
            ? new List<(int Id, int PrinterId)>()
            : (await _db.DtfSheets
                    .Where(s => !s.IsDeleted && s.PrinterId != null && printerIds.Contains(s.PrinterId.Value))
                    .Select(s => new { s.Id, PrinterId = s.PrinterId!.Value })
                    .ToListAsync(cancellationToken))
                .Select(x => (x.Id, x.PrinterId)).ToList();

        var sheetIdList = printerSheetRows.Select(s => s.Id).ToList();
        var sheetLogRows = sheetIdList.Count == 0
            ? new List<DtfSheetLog>()
            : await _db.DtfSheetLogs.Where(l => sheetIdList.Contains(l.SheetId)).ToListAsync(cancellationToken);

        foreach (var printer in printers)
        {
            var lastMaintenance = maintenanceRows.FirstOrDefault(m => m.PrinterId == printer.Id);
            var printerSheetIds = printerSheetRows.Where(s => s.PrinterId == printer.Id).Select(s => s.Id).ToList();

            var logs = sheetLogRows.Where(l => printerSheetIds.Contains(l.SheetId));
            if (lastMaintenance is not null) logs = logs.Where(l => l.CreatedAt >= lastMaintenance.CreatedAt);
            var metersSince = logs.Sum(l => l.MetersPrinted);

            var due = printer.MaintenanceEveryMeters > 0m && metersSince >= printer.MaintenanceEveryMeters;
            machines.Add(new DtfMachineCard(
                $"printer-{printer.Id}",
                printer.Name,
                $"سرعة عادي {printer.SpeedNormalM2Hr:0.##} م²/س · كهرباء {printer.ElectricityPerHour:0.##} ج.م/س",
                printer.MaintenanceEveryMeters > 0m
                    ? $"{metersSince:0.#} / {printer.MaintenanceEveryMeters:0.#} م"
                    : $"{metersSince:0.#} م",
                due ? "danger" : "success",
                due));

            if (due)
            {
                todo.Add(new DtfTodoItem("الطابعة مستحقة صيانة",
                    $"{printer.Name}: {metersSince:0.#} م من آخر صيانة (الحد {printer.MaintenanceEveryMeters:0.#} م)",
                    "danger", null));
            }
        }

        var press = await _db.DtfPressProfiles.Where(p => !p.IsDeleted && p.IsActive)
            .OrderBy(p => p.Id).FirstOrDefaultAsync(cancellationToken);
        if (press is not null)
        {
            var pressedToday = await _db.DtfSheetLogs
                .Where(l => l.WorkDate == today)
                .SumAsync(l => (int?)l.PressedGoodQty, cancellationToken) ?? 0;
            machines.Add(new DtfMachineCard("press", "المكبس",
                $"{press.GarmentType} · {press.PressTempC:0}° · {press.PressSeconds:0} ثانية · {press.PiecesPerHour:0} قطعة/ساعة",
                $"{(pressedToday).ToString("N0", CultureInfo.InvariantCulture)} قطعة النهاردة", "success", false));
        }

        var consumables = await _db.DtfConsumables.Where(c => !c.IsDeleted && c.IsActive)
            .OrderBy(c => c.Id).ToListAsync(cancellationToken);

        var dtfWarehouseId = await _db.Warehouses
            .Where(w => !w.IsDeleted && w.Kind == WarehouseKinds.Dtf)
            .Select(w => (int?)w.Id)
            .FirstOrDefaultAsync(cancellationToken);

        // أرصدة الخامات والحدود الدنيا باستعلام واحد لكل نوع، مش استعلامين لكل خامة.
        var consumableItemIds = consumables.Where(c => c.ItemId is not null)
            .Select(c => c.ItemId!.Value).Distinct().ToList();

        var balancesByItem = dtfWarehouseId is { } warehouseIdForCards && consumableItemIds.Count > 0
            ? await _db.StockBalances
                .Where(b => b.WarehouseId == warehouseIdForCards && consumableItemIds.Contains(b.ItemId))
                .GroupBy(b => b.ItemId)
                .Select(g => new { ItemId = g.Key, Qty = g.Sum(x => x.Qty) })
                .ToDictionaryAsync(x => x.ItemId, x => x.Qty, cancellationToken)
            : new Dictionary<int, decimal>();

        var minimumsByItem = consumableItemIds.Count == 0
            ? new Dictionary<int, decimal>()
            : await _db.Items.Where(i => consumableItemIds.Contains(i.Id))
                .Select(i => new { i.Id, i.MinQty })
                .ToDictionaryAsync(x => x.Id, x => x.MinQty, cancellationToken);

        var underThreshold = 0;
        foreach (var consumable in consumables)
        {
            // الرصيد من مخزن القسم الحقيقي (أرصدة المخزون) — مفيش أرقام يدوية.
            decimal? remaining = null;
            if (consumable.ItemId is { } itemId && dtfWarehouseId is not null)
                remaining = balancesByItem.GetValueOrDefault(itemId);

            if (remaining is null)
            {
                machines.Add(new DtfMachineCard($"consumable-{consumable.Id}", consumable.Name,
                    $"{DtfConsumableKind.Label(consumable.Kind)} · الخامة مش مربوطة بصنف في المخزن",
                    "غير مربوط", "danger", true));
                todo.Add(new DtfTodoItem("خامة مش مربوطة بصنف",
                    $"{consumable.Name}: اربطها بصنف في مخزن DTF عشان الرصيد يتحسب", "danger", null));
                underThreshold++;
                continue;
            }

            var limit = consumable.MinQty;
            var itemMinimum = consumable.ItemId is { } minimumItemId
                ? minimumsByItem.GetValueOrDefault(minimumItemId)
                : 0m;
            if (itemMinimum > 0m) limit = itemMinimum;

            var qtyOnHand = remaining.Value;
            var below = qtyOnHand <= limit;
            if (below) underThreshold++;

            machines.Add(new DtfMachineCard(
                $"consumable-{consumable.Id}",
                consumable.Name,
                $"{DtfConsumableKind.Label(consumable.Kind)} · الحد الأدنى {limit:0.##} · سعر الوحدة {consumable.PricePerUnit:0.###}",
                $"{qtyOnHand:0.##}",
                below ? "danger" : "success",
                below));

            if (below)
            {
                todo.Add(new DtfTodoItem("خامة تحت الحد الأدنى",
                    $"{consumable.Name}: المتبقي في مخزن DTF {qtyOnHand:0.##} والحد {limit:0.##}",
                    "danger", null));
            }
        }

        foreach (var draft in openRows.Where(r => r.Status == DtfStatus.Draft).Take(5))
        {
            todo.Add(new DtfTodoItem("تصميم مستني موافقة", $"{draft.OrderNumber} · {draft.JobName}", "warning", draft.Id));
        }

        foreach (var waiting in openRows.Where(r => r.Stage == DtfStage.PowderCured).Take(5))
        {
            todo.Add(new DtfTodoItem("جاهز للكبس",
                $"{waiting.OrderNumber} · {waiting.JobName} · {(waiting.QtyRequired).ToString("N0", CultureInfo.InvariantCulture)} قطعة", "warning", waiting.Id));
        }

        foreach (var late in openRows.Where(r => r.IsLate).Take(5))
        {
            todo.Add(new DtfTodoItem("أمر متأخر", $"{late.OrderNumber} · {late.JobName}", "danger", late.Id));
        }

        if (!settings.IsComplete)
        {
            todo.Insert(0, new DtfTodoItem("إعدادات القسم ناقصة", string.Join("، ", settings.Missing), "danger", null));
        }

        var pressedTodayTotal = await _db.DtfSheetLogs.Where(l => l.WorkDate == today)
            .SumAsync(l => (int?)l.PressedGoodQty, cancellationToken) ?? 0;

        var monthStart = LocalDayRange.StartUtc(new DateOnly(today.Year, today.Month, 1));
        var sheetIdsThisMonth = await _db.DtfSheets
            .Where(s => !s.IsDeleted && s.CreatedAt >= monthStart)
            .Select(s => s.Id).ToListAsync(cancellationToken);
        var metersThisMonth = sheetIdsThisMonth.Count == 0
            ? 0m
            : await _db.DtfSheetLogs.Where(l => sheetIdsThisMonth.Contains(l.SheetId))
                .SumAsync(l => (decimal?)l.MetersPrinted, cancellationToken) ?? 0m;

        var revenue = openRows.Sum(r => r.SellingPriceTotal);
        var cost = openRows.Sum(r => r.EstimatedCostTotal);
        var profit = revenue - cost;

        var kpis = new DtfKpis(
            openRows.Count,
            openRows.Count(r => r.Status == DtfStatus.Draft),
            openRows.Count(r => r.Stage == DtfStage.FilmPrinted),
            openRows.Count(r => r.Stage == DtfStage.PowderCured),
            openRows.Count(r => r.Stage == DtfStage.Pressed),
            revenue, cost, profit,
            revenue > 0m ? Math.Round(profit / revenue * 100m, 2) : 0m,
            pressedTodayTotal, metersThisMonth, underThreshold,
            // تكلفة صفر معناها «مفيش تكلفة مسجّلة»، مش «بنتكلفش» — الشاشة بتعرض «—» في الحالة دي.
            CostRecorded: cost > 0m);

        return new DtfBoard(stages, machines, todo, kpis, settings);
    }

    private async Task<Dictionary<int, string>> CustomerNamesAsync(IEnumerable<int> ids,
        CancellationToken cancellationToken)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return new Dictionary<int, string>();
        return await _db.Customers.Where(c => list.Contains(c.Id))
            .Select(c => new { c.Id, c.Name })
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
    }

    private DtfOrderRow ToRow(DtfOrder order, string customerName)
    {
        var late = order.DueDate is { } due && due < _clock.Today && DtfStatus.IsOpen(order.Status);
        return new DtfOrderRow(order.Id, order.OrderNumber, order.JobName, customerName,
            OperationModes.TitleAr(order.Mode), order.Stage, DtfStage.Label(order.Stage),
            order.Status, DtfStatus.Label(order.Status), order.QtyRequired, order.QtyProduced,
            order.DefectQty, order.SellingPriceTotal, order.EstimatedCostTotal, order.CostPerPiece,
            MarginMath.MarginPct(order.SellingPriceTotal, order.EstimatedCostTotal,
                costRecorded: order.EstimatedCostTotal > 0m),
            order.DueDate, late, DtfQualityMode.Label(order.QualityMode),
            order.MachineOwned, order.Designs.Count, order.FilmLengthM);
    }
}
