using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>حالات أمر الطباعة — نفس الحالات الست في المشروع القديم.</summary>
public static class SilkStatus
{
    public const string ScreensPrep = "screens_prep";   // تجهيز الشبلونات
    public const string Printing = "printing";          // قيد الطباعة
    public const string Dryer = "dryer";                // مرحلة التجفيف والفرن
    public const string Quality = "quality";            // فحص الجودة
    public const string Completed = "completed";        // مكتمل
    public const string Cancelled = "cancelled";        // ملغي

    public static readonly string[] All = { ScreensPrep, Printing, Dryer, Quality, Completed, Cancelled };

    public static string Label(string status) => status switch
    {
        ScreensPrep => "تجهيز الشبلونات",
        Printing => "قيد الطباعة",
        Dryer => "مرحلة التجفيف والفرن",
        Quality => "فحص الجودة",
        Completed => "مكتمل",
        Cancelled => "ملغي",
        _ => status
    };
}

/// <summary>طلب إنشاء/تعديل أمر طباعة — ١٧ حقل النموذج القديم.</summary>
public sealed record SilkJobRequest(
    int? ProductionOrderId,
    int CustomerId,
    string JobTitle,
    int QtyRequired,
    int ColorsCount,
    int ScreensCount,
    string InkType,
    string PrintLocation,
    string? MeshCount,
    string? DryerTemp,
    string? DesignImage,
    bool FilmReady,
    bool ScreensReady,
    string? Notes,
    decimal SellingPricePerPiece,
    SilkScreenCostingParams Costing,
    string? InitialStatus = null,
    // بيانات التشغيل ومدخلات التكلفة الحقيقية من شاشة أمر القسم. null = الشكل القديم.
    SilkOrderSetup? Setup = null,
    // سبب التجاوز الإداري لما الكمية تقل عن أقل كمية في الإعدادات.
    string? MinQtyOverrideReason = null,
    // تاريخ الأمر (شغل العميل). null = النهارده.
    DateOnly? OrderDate = null);

/// <summary>صف أمر طباعة في الجدول/البطاقات.</summary>
public sealed record SilkOrderOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>خيار في قايمة أوامر السلك — الاسم المعروض من رقم الأمر ووصف التصميم.</summary>
public sealed record SilkJobPick(int Id, string JobNumber, string? DesignName)
{
    public string Label => string.IsNullOrWhiteSpace(DesignName) ? JobNumber : $"{JobNumber} · {DesignName}";
}

/// <summary>قايمة أوامر للاختيار + العدد الكلي (عشان السقف يبان على الشاشة).</summary>
public sealed record SilkJobPicks(IReadOnlyList<SilkJobPick> Rows, int Total);

public sealed record SilkJobRow(
    int Id, string JobNumber, string JobTitle, string CustomerName, string? OrderNumber,
    int QtyRequired, int QtyPrinted, int DefectQty, int ColorsCount, int ScreensCount,
    string InkType, string PrintLocation, string MeshCount, string Status, string StatusLabel,
    decimal CostPerPiece, decimal SellingPricePerPiece, SavedPrintingJobFigures Figures);

public sealed record SilkKpis(int ActiveJobs, int ScreensPreparing, int PrintedPieces, int Defects,
    decimal SettledRevenue);

public sealed record SilkFilter(string? Search, string? Status, string? PaymentStatus, string? InkType,
    string Tab = "all", int Page = 1, int PageSize = 50);

public sealed record SilkListResult(IReadOnlyList<SilkJobRow> Rows, int Total, SilkKpis Kpis,
    // عدّاد كل تبويب من الاستعلام كله مش من الصفحة المعروضة — التبويب كان بيعدّ ٥٠ سطر بس.
    IReadOnlyDictionary<string, int>? TabCounts = null);

/// <summary>
/// قسم السلك سكرين: أوامر الطباعة، الحاسبة، تسجيل الإنتاج، التحصيل، والحذف الناعم —
/// منقول من printing/{mutations,queries}.rs في المشروع القديم.
/// </summary>
/// <summary>دفعة مسجّلة على أمر طباعة (للعرض في نافذة التحصيل).</summary>
public sealed record SilkPaymentLine(DateOnly PaymentDate, string Method, decimal Amount, string? Notes);

/// <summary>
/// حدود تعديل أمر الطباعة بعد ما اتحفظ. القاعدة: المقفول ما يتعدّلش، والكمية بتتقفل أول ما
/// يبدأ إنتاج (التقدّم والسعة اتحسبوا عليها)، والسعر بيتقفل أول ما يتحصّل منه (المتبقي اتحسب عليه).
/// </summary>
public sealed record SilkEditLimits(bool CanEdit, bool CanEditQty, bool CanEditPrice, string? Notice);

/// <summary>بيانات أمر الطباعة لما يتحمّل في فورم التعديل.</summary>
public sealed record SilkJobDetail(int Id, string JobNumber, int? ProductionOrderId, int CustomerId,
    DateOnly OrderDate, string JobTitle, int QtyRequired, int QtyPrinted, int DefectQty,
    int ColorsCount, int ScreensCount, string InkType, string PrintLocation, string MeshCount,
    string DryerTemp, string? DesignImage, bool FilmReady, bool ScreensReady, string? Notes,
    decimal SellingPricePerPiece, decimal CostPerPiece, string Status, SilkEditLimits Limits,
    SilkScreenCostingParams? Costing = null);

public sealed partial class SilkScreenService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;
    private readonly IDocumentSequenceService _numbers;
    private readonly JournalPostingService _posting;
    private readonly SettingsService _settings;

    public SilkScreenService(IAppDbContext db, IClock clock, ICurrentUser currentUser, IAuditWriter audit,
        IDocumentSequenceService numbers, JournalPostingService posting, SettingsService settings)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
        _audit = audit;
        _numbers = numbers;
        _posting = posting;
        _settings = settings;
    }

    /// <summary>أمر الإنتاج المربوط بأمر السلك — لازم لفاتورة الأمر. null = الأمر مش مربوط.</summary>
    public async Task<int?> ProductionOrderIdAsync(int jobId, CancellationToken cancellationToken = default) =>
        await _db.PrintingJobs.AsNoTracking()
            .Where(j => j.Id == jobId && !j.IsDeleted)
            .Select(j => j.ProductionOrderId)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// أوامر المصنع المفتوحة للربط الاختياري (زي dropdown «ربط بأوردر» في القديم).
    /// السقف ٢٠٠ لأنها قايمة اختيار مش تقرير — و<b>search</b> بيخلّي اللي بعد الـ٢٠٠ يوصل.
    /// </summary>
    public async Task<IReadOnlyList<SilkOrderOption>> ListOrderOptionsAsync(string? search = null,
        int take = 200, CancellationToken cancellationToken = default)
    {
        var term = search?.Trim();
        var query = _db.ProductionOrders
            .Where(o => !o.IsDeleted && o.Status != "completed" && o.Status != "cancelled");
        if (!string.IsNullOrWhiteSpace(term))
            query = query.Where(o => o.OrderNumber.Contains(term) || (o.ProductName != null && o.ProductName.Contains(term)));

        return await query
            .OrderByDescending(o => o.Id)
            .Take(Math.Max(1, take))
            .Select(o => new SilkOrderOption(o.Id, o.OrderNumber))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// قايمة أوامر السلك للاختيار (صرف خامات · جودة · شبلونات). كانت كل شاشة بتعمل
    /// استعلام مباشر على `_db` جوه الـViewModel — بقت من هنا، و<b>Total</b> بيوري إن فيه أكتر من السقف.
    /// </summary>
    public async Task<SilkJobPicks> ListJobOptionsAsync(string? search = null, int take = 200,
        CancellationToken cancellationToken = default)
    {
        var term = search?.Trim();
        var query = _db.PrintingJobs.AsNoTracking().Where(j => !j.IsDeleted);
        if (!string.IsNullOrWhiteSpace(term))
            query = query.Where(j => j.JobNumber.Contains(term) || (j.DesignName != null && j.DesignName.Contains(term)));

        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(j => j.Id).Take(Math.Max(1, take))
            .Select(j => new SilkJobPick(j.Id, j.JobNumber, j.DesignName))
            .ToListAsync(cancellationToken);
        return new SilkJobPicks(rows, total);
    }

    /// <summary>عدد الموافقات في النطاق — الاستعلام المستقل اللي بيخلي أي عدّاد صح مهما كان سقف القايمة.</summary>
    public Task<int> CountApprovalsAsync(string? scope, CancellationToken cancellationToken = default) =>
        _db.ApprovalRecords.AsNoTracking().CountAsync(a => scope == null || a.Scope == scope, cancellationToken);

    /// <summary>الرقم التلقائي اللي هيتحفظ بيه الأمر الجديد (للعرض في النموذج قبل الحفظ).</summary>
    public Task<string> NextJobNumberAsync(CancellationToken cancellationToken = default) =>
        UniqueNumberAsync(cancellationToken);

    /// <summary>رقم الأمر التلقائي: PRINT-YYYYMMDD-HHMMSS (وبيتزوّد بلاحقة لو اتكرر في نفس الثانية).</summary>
    public static string NextNumber(DateTime now) =>
        "PRINT-" + now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);

    private async Task<string> UniqueNumberAsync(CancellationToken cancellationToken)
    {
        var baseNumber = NextNumber(_clock.UtcNow);
        var candidate = baseNumber;
        var suffix = 2;
        while (await _db.PrintingJobs.AnyAsync(j => j.JobNumber == candidate, cancellationToken))
        {
            candidate = baseNumber + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            suffix++;
        }
        return candidate;
    }

    /// <summary>
    /// أقل كمية للطباعة من الإعدادات — إلزامية في الإنشاء والتعديل. التجاوز يحتاج سبب مكتوب وصلاحية تعديل.
    /// </summary>
    private async Task<(Error? Error, int Minimum)> MinimumQtyErrorAsync(int quantity, string? overrideReason,
        CancellationToken cancellationToken)
    {
        var minimum = await _settings.MinPrintingOrderQtyAsync(cancellationToken);
        if (minimum <= 0 || quantity >= minimum) return (null, minimum);

        if (string.IsNullOrWhiteSpace(overrideReason))
            return (new Error("silk.minimum", $"أقل كمية للطباعة {minimum} قطعة، أو اكتب سبب تجاوز إداري"), minimum);

        if (!_currentUser.HasPermission(Modules.Printing, PermissionAction.Edit))
            return (new Error("silk.override", "التجاوز الإداري للمدير فقط"), minimum);

        return (null, minimum);
    }

    /// <summary>تسجيل تجاوز أقل كمية في سجل النشاط — في الإنشاء والتعديل، وبغض النظر عن وجود Setup.</summary>
    private async Task AuditMinimumOverrideAsync(PrintingJob job, int minimum, string? overrideReason,
        CancellationToken cancellationToken)
    {
        if (minimum <= 0 || job.QtyRequired >= minimum || string.IsNullOrWhiteSpace(overrideReason)) return;

        await _audit.WriteAsync("silk.minimumOverride", nameof(PrintingJob), job.Id.ToString(),
            newValueJson: $"qty={job.QtyRequired};minimum={minimum}", reason: overrideReason,
            cancellationToken: cancellationToken);
    }

    /// <summary>مدى حرارة فرن السلك: ١٤٠–١٨٠°م عمليًا، والمسموح ٦٠–٣٠٠.</summary>
    public const int MinDryerTemp = 60;
    public const int MaxDryerTemp = 300;

    /// <summary>
    /// حرارة الفرن بتتكتب مرة على الأمر، والكارت بيتطبع ويروح الورشة ومحدش بيراجع الورقة تاني.
    /// غلطة رقم واحد (١٧٧ → ٧٧٧) بتتطبع على كارت العامل زي ما هي. الفاضي مسموح
    /// («تُكتب يدوي»)، وأي رقم بره ٦٠–٣٠٠ بيترفض قبل الحفظ.
    /// </summary>
    private static Error? ValidateDryerTemp(string? raw, out int? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var digits = raw.Trim().TrimEnd('C', 'c', '°').Trim();
        if (!int.TryParse(digits, out var temp))
            return new Error("silk.dryerTemp", "حرارة الفرن لازم تكون رقم بالدرجات المئوية — مثال: 160");

        if (temp < MinDryerTemp || temp > MaxDryerTemp)
            return new Error("silk.dryerTempRange",
                $"حرارة الفرن {temp}°م بره المدى المسموح ({MinDryerTemp}–{MaxDryerTemp}°م) — " +
                "راجع الرقم قبل ما الكارت يتطبع وتوديه الورشة");

        value = temp;
        return null;
    }

    public async Task<Result<PrintingJob>> CreateAsync(SilkJobRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.QtyRequired <= 0)
            return Result.Failure<PrintingJob>(new Error("silk.qty", "الكمية المطلوبة يجب أن تكون أكبر من صفر"));
        if (string.IsNullOrWhiteSpace(request.JobTitle))
            return Result.Failure<PrintingJob>(new Error("silk.title", "اسم الرسمة / تفاصيل التصميم مطلوب"));

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken);
        if (customer is null) return Result.Failure<PrintingJob>(new Error("silk.customer", "العميل غير موجود"));

        // أقل كمية: إدخال من الإعدادات (Printing.MinOrderQty) — إلزامي في كل المسارات،
        // والتجاوز الإداري بسبب مكتوب وصلاحية تعديل بس.
        var (minimumError, minimum) = await MinimumQtyErrorAsync(request.QtyRequired, request.MinQtyOverrideReason, cancellationToken);
        if (minimumError is not null) return Result.Failure<PrintingJob>(minimumError);

        // المدخلات الناقصة بتتكمل من إعدادات القسم (أسعار الفيلم والإيمولشن) — واللي يفضل
        // ناقص بعد كده بيطلع رسالة عربية واضحة بدل حساب برقم وهمي.
        var defaults = await DefaultsAsync(cancellationToken);
        var settingsCosting = request.Costing with
        {
            FilmCostPerColor = request.Costing.FilmCostPerColor
                               ?? (defaults.FilmCostPerColor > 0m ? defaults.FilmCostPerColor : null),
            EmulsionCostPerScreen = request.Costing.EmulsionCostPerScreen
                                    ?? (defaults.EmulsionCostPerScreen > 0m ? defaults.EmulsionCostPerScreen : null)
        };

        var dryerError = ValidateDryerTemp(request.DryerTemp, out var dryerTemp);
        if (dryerError is not null) return Result.Failure<PrintingJob>(dryerError);

        var cost = SilkScreenCosting.Calculate(settingsCosting with
        {
            Quantity = request.QtyRequired,
            ColorsCount = request.ColorsCount,
            ScreensCount = request.ScreensCount,
            SellingPricePerPiece = request.SellingPricePerPiece
        });

        var job = new PrintingJob
        {
            JobNumber = await UniqueNumberAsync(cancellationToken),
            ProductionOrderId = request.ProductionOrderId,
            CustomerId = request.CustomerId,
            DesignName = request.JobTitle.Trim(),
            QtyRequired = request.QtyRequired,
            ColorsCount = request.ColorsCount,
            ScreensCount = request.ScreensCount,
            InkType = request.InkType,
            PrintLocation = request.PrintLocation,
            MeshCount = int.TryParse(request.MeshCount?.TrimEnd('T', 't'), out var mesh) ? mesh : null,
            DryerTemp = dryerTemp,
            DesignImage = request.DesignImage,
            FilmReady = request.FilmReady,
            ScreensReady = request.ScreensReady,
            Notes = request.Notes,
            OrderDate = request.OrderDate ?? _clock.Today,
            CostPerPiece = cost.TotalUnitCost,
            SalePricePerPiece = request.SellingPricePerPiece,
            Status = string.IsNullOrWhiteSpace(request.InitialStatus) ? SilkStatus.ScreensPrep : request.InitialStatus,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        // نفس المدخلات اللي التكلفة اتحسبت بيها (بعد استكمال افتراضيات القسم) — مش اللي المستخدم
        // سابها فاضية، عشان «ليه التكلفة كذا؟» يبقى له جواب.
        ApplyCostingInputs(job, settingsCosting);

        _db.PrintingJobs.Add(job);
        await _db.SaveChangesAsync(cancellationToken);

        if (request.Setup is not null)
        {
            var setup = await ApplySetupAsync(job, request.Setup, cancellationToken);
            if (setup.IsFailure) return Result.Failure<PrintingJob>(setup.Error);
            await _db.SaveChangesAsync(cancellationToken);
        }

        await AuditMinimumOverrideAsync(job, minimum, request.MinQtyOverrideReason, cancellationToken);

        await SyncOrderPrintingCostAsync(job, cancellationToken);

        // كل أمر سلك له أمر إنتاج بأربع مراحل — سلسلة مراحل واحدة في النظام كله.
        if (job.ProductionOrderId is null)
            await new SilkProductionOrderLinker(_db, _clock, _numbers).EnsureAsync(job, cancellationToken);

        await _audit.WriteAsync("silk.create", nameof(PrintingJob), job.Id.ToString(),
            newValueJson: $"cost={job.CostPerPiece};price={job.SalePricePerPiece};order={job.ProductionOrderId}",
            cancellationToken: cancellationToken);

        return Result.Success(job);
    }

    /// <summary>أمر الطباعة كامل للتعديل — بيرجع null لو مش موجود.</summary>
    public async Task<SilkJobDetail?> GetAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null) return null;

        return new SilkJobDetail(job.Id, job.JobNumber, job.ProductionOrderId, job.CustomerId, job.OrderDate,
            job.DesignName ?? string.Empty, job.QtyRequired, job.QtyPrinted, job.DefectQty,
            job.ColorsCount, job.ScreensCount, job.InkType ?? string.Empty, job.PrintLocation ?? string.Empty,
            job.MeshCount is int mesh ? mesh.ToString(CultureInfo.InvariantCulture) + "T" : string.Empty,
            job.DryerTemp is int temp ? temp.ToString(CultureInfo.InvariantCulture) + "°C" : string.Empty,
            job.DesignImage, job.FilmReady, job.ScreensReady, job.Notes,
            job.SalePricePerPiece, job.CostPerPiece, job.Status, await EditLimitsAsync(job, cancellationToken),
            CostingOf(job));
    }

    /// <summary>مدخلات الحاسبة المحفوظة على الأمر — null لو الأمر قديم واتسجل قبل الأعمدة دي.</summary>
    private static SilkScreenCostingParams? CostingOf(PrintingJob job)
    {
        if (job.CostInkPerKg is null && job.CostInkGramsPerPrint is null && job.CostFilmPerColor is null
            && job.CostEmulsionPerScreen is null && job.CostLaborPerPiece is null
            && job.CostElectricityPerPiece is null && job.CostSolventsTotal is null)
            return null;

        return new SilkScreenCostingParams(
            Quantity: job.QtyRequired,
            ColorsCount: job.ColorsCount,
            ScreensCount: job.ScreensCount,
            InkCostPerKg: job.CostInkPerKg,
            InkGramsPerPrint: job.CostInkGramsPerPrint,
            FilmCostPerColor: job.CostFilmPerColor,
            EmulsionCostPerScreen: job.CostEmulsionPerScreen,
            LaborCostPerPiece: job.CostLaborPerPiece,
            ElectricityCostPerPiece: job.CostElectricityPerPiece,
            CleaningSolventsCostTotal: job.CostSolventsTotal,
            SellingPricePerPiece: job.SalePricePerPiece);
    }

    /// <summary>حفظ مدخلات الحاسبة اللي التكلفة اتحسبت بيها على الأمر.</summary>
    private static void ApplyCostingInputs(PrintingJob job, SilkScreenCostingParams costing)
    {
        job.CostInkPerKg = costing.InkCostPerKg;
        job.CostInkGramsPerPrint = costing.InkGramsPerPrint;
        job.CostFilmPerColor = costing.FilmCostPerColor;
        job.CostEmulsionPerScreen = costing.EmulsionCostPerScreen;
        job.CostLaborPerPiece = costing.LaborCostPerPiece;
        job.CostElectricityPerPiece = costing.ElectricityCostPerPiece;
        job.CostSolventsTotal = costing.CleaningSolventsCostTotal;
    }

    /// <summary>إيه اللي مسموح يتعدّل على الأمر دلوقتي — بيتحسب من الإنتاج والدفعات والإغلاق.</summary>
    public async Task<SilkEditLimits> EditLimitsAsync(PrintingJob job, CancellationToken cancellationToken = default)
    {
        if (job.ClosedAt is not null)
            return new SilkEditLimits(false, false, false, "الأمر اتقفل — مفيش تعديل بعد الإغلاق");
        if (job.Status is SilkStatus.Cancelled)
            return new SilkEditLimits(false, false, false, "الأمر ملغي — مفيش تعديل");

        var hasProduction = job.ProductionOrderId is int orderId
            && await _db.ProductionLogs.AnyAsync(l => l.ProductionOrderId == orderId, cancellationToken);
        var hasPayments = await _db.PrintingOrderPayments.AnyAsync(p => p.JobId == job.Id, cancellationToken);

        if (hasPayments)
            return new SilkEditLimits(true, false, false,
                "فيه دفعات محصّلة من الأمر — الكمية والسعر مقفولين، الباقي مسموح");
        if (hasProduction)
            return new SilkEditLimits(true, false, true,
                "بدأ الإنتاج على الأمر — الكمية مقفولة، السعر والمقاسات والملاحظات مسموحة");

        return new SilkEditLimits(true, true, true, null);
    }

    public async Task<Result<PrintingJob>> UpdateAsync(int jobId, SilkJobRequest request,
        CancellationToken cancellationToken = default, bool allowLockedFields = false)
    {
        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null) return Result.Failure<PrintingJob>(new Error("silk.missing", "أمر الطباعة غير موجود"));

        // حدود التعديل: المقفول ممنوع، والكمية/السعر بيتقفلوا حسب الإنتاج والتحصيل.
        // allowLockedFields للمسار اللي بيمر على موافقة إدارية مسجّلة (UpdateWithApprovalAsync).
        var limits = await EditLimitsAsync(job, cancellationToken);
        if (!limits.CanEdit)
            return Result.Failure<PrintingJob>(new Error("silk.locked", limits.Notice ?? "الأمر مقفول"));
        if (!allowLockedFields)
        {
            if (!limits.CanEditQty && request.QtyRequired != job.QtyRequired)
                return Result.Failure<PrintingJob>(new Error("silk.lockedQty",
                    "الكمية مقفولة بعد بدء الإنتاج أو التحصيل — التعديل يحتاج موافقة مسجّلة"));
            if (!limits.CanEditPrice && request.SellingPricePerPiece != job.SalePricePerPiece)
                return Result.Failure<PrintingJob>(new Error("silk.lockedPrice",
                    "سعر البيع مقفول بعد التحصيل — التعديل يحتاج موافقة مسجّلة"));
        }

        var (minimumError, minimum) = await MinimumQtyErrorAsync(request.QtyRequired, request.MinQtyOverrideReason, cancellationToken);
        if (minimumError is not null) return Result.Failure<PrintingJob>(minimumError);

        var updateDryerError = ValidateDryerTemp(request.DryerTemp, out var updatedDryerTemp);
        if (updateDryerError is not null) return Result.Failure<PrintingJob>(updateDryerError);

        var cost = SilkScreenCosting.Calculate(request.Costing with
        {
            Quantity = request.QtyRequired,
            ColorsCount = request.ColorsCount,
            ScreensCount = request.ScreensCount,
            SellingPricePerPiece = request.SellingPricePerPiece
        });

        job.ProductionOrderId = request.ProductionOrderId;
        job.CustomerId = request.CustomerId;
        job.DesignName = request.JobTitle.Trim();
        job.QtyRequired = request.QtyRequired;
        job.ColorsCount = request.ColorsCount;
        job.ScreensCount = request.ScreensCount;
        job.InkType = request.InkType;
        job.PrintLocation = request.PrintLocation;
        job.MeshCount = int.TryParse(request.MeshCount?.TrimEnd('T', 't'), out var mesh) ? mesh : job.MeshCount;
        if (!string.IsNullOrWhiteSpace(request.DryerTemp)) job.DryerTemp = updatedDryerTemp;
        job.DesignImage = request.DesignImage;
        job.FilmReady = request.FilmReady;
        job.ScreensReady = request.ScreensReady;
        job.Notes = request.Notes;
        job.CostPerPiece = cost.TotalUnitCost;
        job.SalePricePerPiece = request.SellingPricePerPiece;
        ApplyCostingInputs(job, request.Costing);

        await _db.SaveChangesAsync(cancellationToken);

        if (request.Setup is not null)
        {
            var setup = await ApplySetupAsync(job, request.Setup, cancellationToken);
            if (setup.IsFailure) return Result.Failure<PrintingJob>(setup.Error);
            await _db.SaveChangesAsync(cancellationToken);
        }

        await AuditMinimumOverrideAsync(job, minimum, request.MinQtyOverrideReason, cancellationToken);
        await SyncOrderPrintingCostAsync(job, cancellationToken);
        await _audit.WriteAsync("silk.update", nameof(PrintingJob), job.Id.ToString(),
            newValueJson: $"cost={job.CostPerPiece};price={job.SalePricePerPiece}", cancellationToken: cancellationToken);

        return Result.Success(job);
    }

    /// <summary>تغيير الحالة — نفس الحالات الست.</summary>
    public async Task<Result> ChangeStatusAsync(int jobId, string status,
        CancellationToken cancellationToken = default)
    {
        if (!SilkStatus.All.Contains(status))
            return Result.Failure(new Error("silk.status", "حالة غير معروفة"));

        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null) return Result.Failure(new Error("silk.missing", "أمر الطباعة غير موجود"));

        var previous = job.Status;
        job.Status = status;
        await _db.SaveChangesAsync(cancellationToken);

        // أمر اتلغى = أمر الإنتاج بتاعه يتلغى معاه.
        if (status == SilkStatus.Cancelled)
            await new SilkProductionOrderLinker(_db, _clock).CancelLinkedAsync(job.ProductionOrderId, cancellationToken);

        await _audit.WriteAsync("silk.status", nameof(PrintingJob), job.Id.ToString(),
            oldValueJson: previous, newValueJson: status, cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// تسجيل إنتاج: يضيف الكمية والهالك، ويحوّل الحالة إلى مكتمل لو المطبوع ≥ المطلوب وإلا قيد الطباعة.
    /// </summary>
    /// <summary>
    /// دفعات الأمر السابقة — القديم كان بيعرضها في نافذة التحصيل (تاريخ · طريقة · مبلغ · ملاحظة).
    /// الأرقام كانت موجودة في القاعدة والقايمة مش موجودة، فالمستخدم ماكانش بيشوف حصّل كام وامتى وبإيه.
    /// </summary>
    public async Task<IReadOnlyList<SilkPaymentLine>> PaymentsAsync(int jobId,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.PrintingOrderPayments.AsNoTracking()
            .Where(p => p.JobId == jobId)
            .OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.Id)
            .Select(p => new { p.PaymentDate, p.Method, p.Amount, p.Notes })
            .ToListAsync(cancellationToken);

        return rows.Select(p => new SilkPaymentLine(p.PaymentDate, p.Method, p.Amount, p.Notes)).ToList();
    }

    public async Task<Result<PrintingJob>> LogProductionAsync(int jobId, int produced, int defects,
        decimal pieceRate = 0m, int? employeeId = null, int minutesWorked = 0,
        string? notes = null, CancellationToken cancellationToken = default)
    {
        if (produced <= 0)
            return Result.Failure<PrintingJob>(new Error("silk.produced", "الكمية المنجزة يجب أن تكون أكبر من صفر"));
        if (defects < 0)
            return Result.Failure<PrintingJob>(new Error("silk.defects", "الهالك لا يكون سالبًا"));
        if (pieceRate < 0m)
            return Result.Failure<PrintingJob>(new Error("silk.pieceRate", "أجر القطعة لا يكون سالبًا"));

        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null) return Result.Failure<PrintingJob>(new Error("silk.missing", "أمر الطباعة غير موجود"));

        // الأجر بقى على ProductionLog — نفس مصدر المسير والتكلفة.
        // الجدول القديم (PrintingStageLogs) المسير مابيقراهوش، فأي أجر يتكتب فيه
        // يفضل في التكلفة لوحده من غير صاحب. التحويل ده بيوحّد المصدر.
        var order = await new SilkProductionOrderLinker(_db, _clock, _numbers).EnsureAsync(job, cancellationToken);
        var stageEntity = await _db.ProductionStages
            .FirstOrDefaultAsync(s => s.Name == "طباعة", cancellationToken);
        if (stageEntity is null)
            return Result.Failure<PrintingJob>(new Error("silk.stage", "مرحلة الطباعة مش مسجلة في مراحل الإنتاج"));

        var rate = pieceRate;
        if (rate <= 0m && employeeId is int rateWorker)
            rate = await ResolveStageRateAsync(rateWorker, "طباعة", cancellationToken);

        var production = new ProductionService(_db, _numbers, _settings, _audit, _currentUser, _clock);
        var batch = await production.LogBatchAsync(order.Id, WorkDateFor(job),
            new[]
            {
                new ProductionLogRow(employeeId, stageEntity.Id, produced, defects, 0, minutesWorked,
                    rate > 0m ? rate : null, Notes: notes)
            },
            // التشغيل السريع بلا سقف: المطابع بتطبع زيادة عن الأمر عشان الهالك بعدها،
            // والسطر بيتسجل فعلًا. السقف باقي في التسجيل بالمرحلة (LogStageProductionAsync).
            enforceCapacity: false,
            cancellationToken: cancellationToken);
        if (batch.IsFailure) return Result.Failure<PrintingJob>(batch.Error);
        if (batch.Value.Skipped.Count > 0)
            return Result.Failure<PrintingJob>(new Error("silk.capacity",
                string.Join(" · ", batch.Value.Skipped.Select(s => s.Reason))));

        // العدّاد بالمسجّل فعلًا وبعد ما الدفعة تنجح — مش بالكمية المطلوبة قبلها.
        // قبل كده كان بيزيد والسطر يتمرمرم، فيبقى رقم «المطبوع» على الأمر أكبر من سجلات الإنتاج.
        job.QtyPrinted += batch.Value.Accepted.Sum(l => l.QtyGood);
        job.DefectQty += batch.Value.Accepted.Sum(l => l.QtyDefect);
        job.Status = job.QtyPrinted >= job.QtyRequired ? SilkStatus.Completed : SilkStatus.Printing;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("silk.production", nameof(PrintingJob), job.Id.ToString(),
            newValueJson: $"produced={produced};defects={defects};status={job.Status};notes={notes}",
            cancellationToken: cancellationToken);

        return Result.Success(job);
    }

    /// <summary>
    /// تسجيل إنتاج على مرحلة من مراحل أمر السلك (تحضير · طباعة · تجفيف · تشطيب).
    /// الكمية الكلية للأمر = مخرج آخر مرحلة (أو أكبر مخرج لو لسه ماتسجلتش مرحلة نهائية) —
    /// مش مجموع المراحل، عشان ٦٠٠ طباعة + ٦٠٠ تشطيب ما يبقوش ١٢٠٠ مطبوع.
    /// الهالك بيتجمع مرة واحدة على الأمر من كل المراحل.
    /// </summary>
    public async Task<Result<PrintingJob>> LogStageProductionAsync(int jobId, string stage, int qtyIn, int qtyOut,
        int defects, decimal pieceRate = 0m, int? employeeId = null, int minutesWorked = 0,
        string? notes = null, CancellationToken cancellationToken = default)
    {
        if (!SilkProductionOrderLinker.StageNames.Contains(stage))
            return Result.Failure<PrintingJob>(new Error("silk.stage", "مرحلة غير معروفة"));
        if (qtyOut < 0 || qtyIn < 0 || defects < 0)
            return Result.Failure<PrintingJob>(new Error("silk.qty", "الكميات لا تكون سالبة"));
        if (qtyOut > qtyIn)
            return Result.Failure<PrintingJob>(new Error("silk.qtyOut", "الخارج أكبر من الداخل"));
        if (pieceRate < 0m)
            return Result.Failure<PrintingJob>(new Error("silk.pieceRate", "أجر القطعة لا يكون سالبًا"));

        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null) return Result.Failure<PrintingJob>(new Error("silk.missing", "أمر الطباعة غير موجود"));

        // مصدر واحد للتقدّم: بنسجل على أمر الإنتاج المربوط (ProductionService.LogBatchAsync)
        // اللي بيحدّث OrderStageProgress كمان — مش سطر لوحده في سجل السلك.
        var order = await new SilkProductionOrderLinker(_db, _clock, _numbers).EnsureAsync(job, cancellationToken);
        var stageEntity = await _db.ProductionStages.FirstOrDefaultAsync(s => s.Name == stage, cancellationToken);
        if (stageEntity is null)
            return Result.Failure<PrintingJob>(new Error("silk.stage", "مرحلة غير معروفة"));

        // الأجر: لو أجر القطعة اتساب صفر والمرحلة متسجلة على عامل، بنجيب سعر المرحلة بتاعه
        // (أحدث سعر بتاريخ سريان، وإلا سعر الإعداد) — نفس القاعدة اللي المسير بيعرضها.
        // من غير كده الأجر بيتسجل صفر والمرحلة بتتحسب أجور محدش استلمها.
        var effectiveRate = pieceRate > 0m ? pieceRate : 0m;
        if (effectiveRate <= 0m && employeeId is int rateEmployee)
            effectiveRate = await ResolveStageRateAsync(rateEmployee, stage, cancellationToken);

        var production = new ProductionService(_db, _numbers, _settings, _audit, _currentUser, _clock);
        var batch = await production.LogBatchAsync(order.Id, WorkDateFor(job),
            new[] { new ProductionLogRow(employeeId, stageEntity.Id, qtyOut, defects, 0, minutesWorked,
                effectiveRate > 0m ? effectiveRate : null, Notes: notes) },
            cancellationToken: cancellationToken);
        if (batch.IsFailure) return Result.Failure<PrintingJob>(batch.Error);

        // سطر اترمى في دفعة الإنتاج (زيادة عن سعة المرحلة) مش فشل في النتيجة، فالخدمة كانت
        // بترجّع نجاح والعامل يشوف «تم» والسطر مش موجود — أجر مش محسوب وتكلفة ناقصة بلا أثر.
        // بنحوّل السبب لرسالة فشل بتقول للعامل يعمل إيه.
        if (batch.Value.Skipped.Count > 0)
        {
            var reason = string.Join(" · ", batch.Value.Skipped.Select(s => s.Reason));
            return Result.Failure<PrintingJob>(new Error("silk.capacity",
                reason + " — قلّل الكمية أو راجع كمية الأمر"));
        }

        // الكمية الكلية = مخرج آخر مرحلة، والهالك مجموع المراحل — من نفس سجلات أمر الإنتاج.
        var logs = await _db.ProductionLogs.Where(l => l.ProductionOrderId == order.Id).ToListAsync(cancellationToken);
        var stageNames = await _db.ProductionStages.ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var finished = logs.Where(l => l.StageId is int id
                                       && stageNames.TryGetValue(id, out var name) && name == "تشطيب")
            .Sum(l => l.QtyGood);
        job.QtyPrinted = finished > 0
            ? finished
            : logs.GroupBy(l => l.StageId).Select(g => g.Sum(x => x.QtyGood)).DefaultIfEmpty(0).Max();
        job.DefectQty = logs.Sum(l => l.QtyDefect);
        job.Status = StatusAfterStage(stage, job.QtyPrinted >= job.QtyRequired);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("silk.stage.production", nameof(PrintingJob), job.Id.ToString(),
            newValueJson: $"stage={stage};in={qtyIn};out={qtyOut};defects={defects};rate={effectiveRate};" +
                          $"order={order.Id};printed={job.QtyPrinted};notes={notes}",
            cancellationToken: cancellationToken);

        // أجر من غير عامل: بيتحسب في تكلفة الأمر ومستحيل يوصل للمسير — مفيش اسم يتربط بيه. السطر ده
        // بيسجّله في الأودِت عشان يبان مرة، بدل ما يفضل فلوس محسوبة على الأمر ومحدش عارف إنها مش هتوصل
        // لحد. الأجر بيتقرا من السطر اللي اتسجل فعلًا، مش من إعادة حساب.
        if (employeeId is null)
        {
            var unattributedWage = logs
                .Where(l => l.EmployeeId is null && l.StageId == stageEntity.Id)
                .OrderByDescending(l => l.Id)
                .Select(l => l.Wage)
                .FirstOrDefault();
            if (unattributedWage > 0m)
                await _audit.WriteAsync("silk.stage.wage.unattributed", nameof(PrintingJob), job.Id.ToString(),
                    newValueJson: $"stage={stage};wage={unattributedWage};rate={effectiveRate};out={qtyOut};" +
                                  $"order={order.Id};no_employee_will_not_reach_payroll",
                    cancellationToken: cancellationToken);
        }

        return Result.Success(job);
    }

    /// <summary>
    /// الحالة بعد تسجيل مرحلة: كل مرحلة بتقدّم الأمر لخطوتها، والتشطيب بس هو اللي بيقفل الأمر.
    /// قبل كده كانت الحالة بتتحدد من الكمية لوحدها، فتسجيل ٢٠٠ قطعة على «تحضير» كان بيخلّي
    /// الأمر «مكتمل» قبل ما يتطبع أصلاً.
    /// </summary>
    /// <summary>
    /// تاريخ الأجر = **تاريخ أمر العميل** مش تاريخ تشغيل الكود: أمر يونيو اتسجل في يناير كان
    /// بيدخل مسير يناير. ولو تاريخ الأمر مش مسجّل بنرجع لتاريخ النهارده.
    /// </summary>
    private DateOnly WorkDateFor(PrintingJob job) => job.OrderDate.Year >= 1900 ? job.OrderDate : _clock.Today;

    private static string StatusAfterStage(string stage, bool reachedRequired) => stage switch
    {
        "تحضير" => SilkStatus.ScreensPrep,
        "طباعة" => SilkStatus.Printing,
        "تجفيف" => SilkStatus.Dryer,
        "تشطيب" => reachedRequired ? SilkStatus.Completed : SilkStatus.Quality,
        _ => SilkStatus.Printing
    };

    /// <summary>
    /// عمال المرحلة وسعر كل واحد فيها — للاختيار في ديالوج تسجيل الإنتاج.
    /// السعر بنفس قاعدة ResolveStageRateAsync عشان اللي بيتعرض هو اللي بيتسجل.
    /// </summary>
    public async Task<List<(int EmployeeId, string Name, decimal PieceRate)>> StageWorkersAsync(string stage,
        CancellationToken cancellationToken = default)
    {
        var stageEntity = await _db.ProductionStages.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Name == stage, cancellationToken);
        if (stageEntity is null) return new List<(int, string, decimal)>();

        var today = _clock.Today;
        var employees = await (
            from rate in _db.EmployeeStageRates.AsNoTracking()
            join employee in _db.Employees.AsNoTracking() on rate.EmployeeId equals employee.Id
            where rate.StageId == stageEntity.Id && !employee.IsDeleted && employee.Status == "active"
            select new { employee.Id, employee.FullName, rate.PieceRate }).ToListAsync(cancellationToken);

        var dated = await _db.StagePieceRates.AsNoTracking()
            .Where(r => r.StageId == stageEntity.Id && r.EffectiveFrom <= today)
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
    /// نفس قاعدة PayrollService.EligibleEmployeesAsync، عشان الأجر اللي بيتسجل على المرحلة
    /// يبقى هو نفسه اللي المسير بيحسبه — مش رقمين لنفس الشغل.
    /// </summary>
    public async Task<decimal> ResolveStageRateAsync(int employeeId, string stage,
        CancellationToken cancellationToken = default)
    {
        var stageEntity = await _db.ProductionStages.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Name == stage, cancellationToken);
        if (stageEntity is null) return 0m;

        var dated = await _db.StagePieceRates.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.StageId == stageEntity.Id && r.EffectiveFrom <= _clock.Today)
            .OrderByDescending(r => r.EffectiveFrom)
            .Select(r => (decimal?)r.PieceRate)
            .FirstOrDefaultAsync(cancellationToken);
        if (dated is decimal rate && rate > 0m) return rate;

        var setting = await _db.EmployeeStageRates.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.StageId == stageEntity.Id)
            .Select(r => (decimal?)r.PieceRate)
            .FirstOrDefaultAsync(cancellationToken);
        return setting ?? 0m;
    }

    /// <summary>تحصيل: يسجّل الدفعة ويعيد حساب المتبقي وحالة السداد.</summary>
    public async Task<Result<SavedPrintingJobFigures>> SettleAsync(int jobId, decimal amount, DateOnly date,
        string method, string? notes, CancellationToken cancellationToken = default)
    {
        if (amount <= 0m) return Result.Failure<SavedPrintingJobFigures>(new Error("silk.amount", "المبلغ يجب أن يكون أكبر من صفر"));

        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null) return Result.Failure<SavedPrintingJobFigures>(new Error("silk.missing", "أمر الطباعة غير موجود"));

        var paidBefore = await PaidAsync(jobId, cancellationToken);
        var figuresBefore = PrintingJobAccounting.Summarize(job.QtyRequired, job.QtyPrinted,
            job.CostPerPiece, job.SalePricePerPiece, paidBefore);

        _db.PrintingOrderPayments.Add(new PrintingOrderPayment
        {
            JobId = jobId,
            Amount = RoundingPolicy.Cash(amount),
            PaymentDate = date,
            Method = method,
            Notes = notes,
            CreatedAt = _clock.UtcNow
        });

        var paidAfter = paidBefore + RoundingPolicy.Cash(amount);
        var figures = PrintingJobAccounting.Summarize(job.QtyRequired, job.QtyPrinted,
            job.CostPerPiece, job.SalePricePerPiece, paidAfter);

        job.IsSettled = figures.IsSettled;
        job.SettledAmount = paidAfter;
        job.SettledDate = date;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("silk.settle", nameof(PrintingJob), jobId.ToString(),
            oldValueJson: figuresBefore.PaymentStatus, newValueJson: figures.PaymentStatus,
            cancellationToken: cancellationToken);

        return Result.Success(figures);
    }

    /// <summary>حذف ناعم: is_deleted + الحالة ملغي، والدفعات تبقى.</summary>
    public async Task<Result> DeleteAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null) return Result.Failure(new Error("silk.missing", "أمر الطباعة غير موجود"));

        job.IsDeleted = true;
        job.Status = SilkStatus.Cancelled;
        await _db.SaveChangesAsync(cancellationToken);
        await new SilkProductionOrderLinker(_db, _clock).CancelLinkedAsync(job.ProductionOrderId, cancellationToken);

        await _audit.WriteAsync("silk.delete", nameof(PrintingJob), jobId.ToString(), cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>بيانات كارت تشغيل الورشة (A4) لأمر طباعة واحد — أو لأحدث أمر لو مفيش رقم.</summary>
    public sealed record SilkTicketData(
        int Id, string JobNumber, string? OrderNumber, string CustomerName, string DesignName,
        int QtyRequired, int QtyPrinted, int DefectQty, int ColorsCount, int ScreensCount,
        string InkType, string PrintLocation, string MeshLabel, int? DryerTemp, string StatusLabel,
        decimal CostPerPiece, decimal SalePricePerPiece, bool FilmReady, bool ScreensReady,
        string? Notes, string? DesignImage, DateTime CreatedAt,
        // كارت الصنايعي: الألوان وتفاصيلها، والمقاسات وسقوط الطبعة، ولون القطعة والألوان المطبوعة عليه.
        IReadOnlyList<SilkTicketColorLine>? Colors = null,
        IReadOnlyList<SilkTicketSizeLine>? Sizes = null,
        IReadOnlyList<SilkTicketGarmentLine>? GarmentColors = null);

    /// <summary>سطر لون في كارت الصنايعي: اللون وترتيبه ونوع حبره وجراماته، وألوان القطع اللي بيتطبع عليها.</summary>
    public sealed record SilkTicketColorLine(int ColorNo, int PrintOrder, string Name, string InkType,
        decimal GramsPerPiece, string GarmentColors);

    /// <summary>سطر مقاس: الكمية وسقوط الطبعة من الرقبة وعرضها.</summary>
    public sealed record SilkTicketSizeLine(string SizeName, int Qty, decimal DropNeckCm, decimal DropWidthCm);

    /// <summary>لون قطعة والألوان المطبوعة عليه.</summary>
    public sealed record SilkTicketGarmentLine(string GarmentColor, string PrintedColors);

    /// <summary>بيانات سند التحصيل: نفس أرقام `PrintingJobAccounting` المستخدمة في شاشة القسم.</summary>
    public sealed record SilkReceiptData(int JobId, string JobNumber, string CustomerName, string DesignName,
        int QtyRequired, int QtyPrinted, decimal TotalDue, decimal Paid, decimal Remaining, string PaymentStatus,
        DateOnly? SettledDate, decimal? SettledAmount, string? Notes);

    /// <summary>سند التحصيل بياخد آخر أمر عليه تحصيل، أو أمر محدد بالرقم.</summary>
    public async Task<SilkReceiptData?> GetReceiptAsync(int? jobId, CancellationToken cancellationToken = default)
    {
        var query = _db.PrintingJobs.AsNoTracking().Where(j => !j.IsDeleted);
        var job = jobId is null
            ? await query.OrderByDescending(j => j.IsSettled).ThenByDescending(j => j.Id).FirstOrDefaultAsync(cancellationToken)
            : await query.FirstOrDefaultAsync(j => j.Id == jobId.Value, cancellationToken);
        if (job is null) return null;

        var customer = await _db.Customers.Where(c => c.Id == job.CustomerId)
            .Select(c => c.Name).FirstOrDefaultAsync(cancellationToken) ?? "—";
        var paid = await _db.PrintingOrderPayments.Where(p => p.JobId == job.Id)
            .SumAsync(p => (decimal?)p.Amount, cancellationToken) ?? 0m;

        var figures = PrintingJobAccounting.Summarize(job.QtyRequired, job.QtyPrinted, job.CostPerPiece,
            job.SalePricePerPiece, paid);

        return new SilkReceiptData(job.Id, job.JobNumber, customer, job.DesignName ?? "—",
            job.QtyRequired, job.QtyPrinted, figures.TotalDue, figures.TotalPaid, figures.RemainingBalance,
            figures.PaymentStatus, job.SettledDate, job.SettledAmount, job.Notes);
    }

    /// <summary>كارت التشغيل بياخد آخر أمر طباعة أو أمر محدد بالرقم.</summary>
    public async Task<SilkTicketData?> GetTicketAsync(int? jobId, CancellationToken cancellationToken = default)
    {
        var query = _db.PrintingJobs.AsNoTracking().Where(j => !j.IsDeleted);
        var job = jobId is null
            ? await query.OrderByDescending(j => j.Id).FirstOrDefaultAsync(cancellationToken)
            : await query.FirstOrDefaultAsync(j => j.Id == jobId.Value, cancellationToken);
        if (job is null) return null;

        var customer = await _db.Customers.Where(c => c.Id == job.CustomerId)
            .Select(c => c.Name).FirstOrDefaultAsync(cancellationToken) ?? "—";

        string? orderNumber = null;
        if (job.ProductionOrderId is not null)
        {
            orderNumber = await _db.ProductionOrders.Where(o => o.Id == job.ProductionOrderId.Value)
                .Select(o => o.OrderNumber).FirstOrDefaultAsync(cancellationToken);
        }

        // ألوان الشبلونة وألوان القطع — كارت الصنايعي محتاجهم سطر سطر.
        var jobColors = await _db.PrintingJobColors.AsNoTracking().Where(c => c.JobId == job.Id)
            .OrderBy(c => c.PrintOrder).ToListAsync(cancellationToken);
        var fabrics = await _db.PrintingFabricColors.AsNoTracking().Include(f => f.Lines)
            .Where(f => f.JobId == job.Id).OrderBy(f => f.PrintOrder).ToListAsync(cancellationToken);
        var sizes = await _db.PrintingJobSizes.AsNoTracking().Where(s => s.JobId == job.Id)
            .OrderBy(s => s.Id).ToListAsync(cancellationToken);

        var colors = jobColors.Select(c => new SilkTicketColorLine(c.ColorNo, c.PrintOrder, c.ColorName,
            c.InkType ?? "—", c.InkGramsPerPiece,
            string.Join("، ", fabrics.Where(f => f.Lines.Any(l => l.ColorNo == c.ColorNo))
                .Select(f => f.FabricColorName)))).ToList();

        var garmentColors = fabrics.Select(f => new SilkTicketGarmentLine(f.FabricColorName,
            string.Join("، ", f.Lines.OrderBy(l => l.ColorNo).Select(l => l.ColorName)))).ToList();

        var sizeLines = sizes.Select(x => new SilkTicketSizeLine(x.SizeName, x.QtyRequired, x.DropNeckCm,
            x.DropWidthCm)).ToList();

        return new SilkTicketData(job.Id, job.JobNumber, orderNumber, customer, job.DesignName ?? "—",
            job.QtyRequired, job.QtyPrinted, job.DefectQty, job.ColorsCount, job.ScreensCount,
            job.InkType ?? "—", job.PrintLocation ?? "—",
            job.MeshCount is null ? "—" : job.MeshCount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "T",
            job.DryerTemp, SilkStatus.Label(job.Status), job.CostPerPiece, job.SalePricePerPiece,
            job.FilmReady, job.ScreensReady, job.Notes, job.DesignImage, job.CreatedAt,
            colors, sizeLines, garmentColors);
    }

    public async Task<SilkListResult> ListAsync(SilkFilter filter, CancellationToken cancellationToken = default)
    {
        var query = _db.PrintingJobs.Where(j => !j.IsDeleted);

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(j => j.JobNumber.Contains(term)
                                     || (j.DesignName != null && j.DesignName.Contains(term)));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status)) query = query.Where(j => j.Status == filter.Status);
        if (!string.IsNullOrWhiteSpace(filter.InkType))
            query = query.Where(j => j.InkType != null && j.InkType.Contains(filter.InkType));

        var rows = await query.OrderByDescending(j => j.Id)
            .Select(j => new
            {
                j.Id, j.JobNumber, j.DesignName, j.CustomerId, j.ProductionOrderId,
                j.QtyRequired, j.QtyPrinted, j.DefectQty, j.ColorsCount, j.ScreensCount,
                j.InkType, j.PrintLocation, j.MeshCount, j.Status, j.CostPerPiece, j.SalePricePerPiece
            })
            .ToListAsync(cancellationToken);

        var customerIds = rows.Select(r => r.CustomerId).Distinct().ToList();
        var customers = await _db.Customers.Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name }).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var orderIds = rows.Where(r => r.ProductionOrderId != null).Select(r => r.ProductionOrderId!.Value).Distinct().ToList();
        var orders = await _db.ProductionOrders.Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.OrderNumber }).ToDictionaryAsync(o => o.Id, o => o.OrderNumber, cancellationToken);

        var jobIds = rows.Select(r => r.Id).ToList();
        var payments = await _db.PrintingOrderPayments.Where(p => jobIds.Contains(p.JobId))
            .GroupBy(p => p.JobId).Select(g => new { JobId = g.Key, Paid = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.JobId, x => x.Paid, cancellationToken);

        var mapped = rows.Select(r =>
        {
            var paid = payments.TryGetValue(r.Id, out var p) ? p : 0m;
            var figures = PrintingJobAccounting.Summarize(r.QtyRequired, r.QtyPrinted, r.CostPerPiece,
                r.SalePricePerPiece, paid);
            return new SilkJobRow(r.Id, r.JobNumber, r.DesignName ?? "—",
                customers.TryGetValue(r.CustomerId, out var name) ? name : "—",
                r.ProductionOrderId is null ? null : orders.TryGetValue(r.ProductionOrderId.Value, out var on) ? on : null,
                r.QtyRequired, r.QtyPrinted, r.DefectQty, r.ColorsCount, r.ScreensCount,
                r.InkType ?? "—", r.PrintLocation ?? "—",
                r.MeshCount is null ? "—" : r.MeshCount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "T",
                r.Status, SilkStatus.Label(r.Status), r.CostPerPiece, r.SalePricePerPiece, figures);
        }).ToList();

        // عدادات التبويبات من القايمة كلها قبل التقسيم لصفحات وقبل فلتر التبويب نفسه.
        var tabCounts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["all"] = mapped.Count,
            ["screens"] = mapped.Count(r => r.Status == SilkStatus.ScreensPrep),
            ["printing"] = mapped.Count(r => r.Status == SilkStatus.Printing),
            ["dryer"] = mapped.Count(r => r.Status == SilkStatus.Dryer),
            ["qc"] = mapped.Count(r => r.Status == SilkStatus.Quality || r.Status == SilkStatus.Completed),
            ["unpaid"] = mapped.Count(r => !r.Figures.IsFullyPaid),
            ["linked"] = mapped.Count(r => r.OrderNumber is not null)
        };

        mapped = filter.Tab switch
        {
            "screens" => mapped.Where(r => r.Status == SilkStatus.ScreensPrep).ToList(),
            "printing" => mapped.Where(r => r.Status == SilkStatus.Printing).ToList(),
            "dryer" => mapped.Where(r => r.Status == SilkStatus.Dryer).ToList(),
            "qc" => mapped.Where(r => r.Status == SilkStatus.Quality || r.Status == SilkStatus.Completed).ToList(),
            "unpaid" => mapped.Where(r => !r.Figures.IsFullyPaid
                                          && !r.Figures.PaymentStatus.StartsWith(PrintingJobAccounting.FullyPaid, StringComparison.Ordinal)).ToList(),
            "linked" => mapped.Where(r => r.OrderNumber is not null).ToList(),
            _ => mapped
        };

        if (!string.IsNullOrWhiteSpace(filter.PaymentStatus))
            mapped = mapped.Where(r => r.Figures.PaymentStatus.StartsWith(filter.PaymentStatus!, StringComparison.Ordinal)).ToList();

        var total = mapped.Count;
        var page = Math.Max(1, filter.Page);
        var size = Math.Max(1, filter.PageSize);
        var paged = mapped.Skip((page - 1) * size).Take(size).ToList();

        var all = await _db.PrintingJobs.Where(j => !j.IsDeleted).ToListAsync(cancellationToken);
        var settledRevenue = await _db.PrintingOrderPayments.SumAsync(p => p.Amount, cancellationToken);
        var kpis = new SilkKpis(
            all.Count(j => j.Status != SilkStatus.Completed && j.Status != SilkStatus.Cancelled),
            all.Count(j => j.Status == SilkStatus.ScreensPrep),
            all.Sum(j => j.QtyPrinted),
            all.Sum(j => j.DefectQty),
            settledRevenue);

        return new SilkListResult(paged, total, kpis, tabCounts);
    }

    private async Task<decimal> PaidAsync(int jobId, CancellationToken cancellationToken) =>
        await _db.PrintingOrderPayments.Where(p => p.JobId == jobId).SumAsync(p => p.Amount, cancellationToken);

    /// <summary>لو الأمر مرتبط بأوردر: تحديث تكلفة الطباعة للقطعة في الأوردر.</summary>
    private async Task SyncOrderPrintingCostAsync(PrintingJob job, CancellationToken cancellationToken)
    {
        if (job.ProductionOrderId is null || job.CostPerPiece <= 0m) return;
        var order = await _db.ProductionOrders.FirstOrDefaultAsync(o => o.Id == job.ProductionOrderId.Value, cancellationToken);
        if (order is null) return;
        order.PrintingCostPerPiece = job.CostPerPiece;
        await _db.SaveChangesAsync(cancellationToken);
    }
}
