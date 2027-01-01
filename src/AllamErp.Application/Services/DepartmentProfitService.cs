using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>صف قسم في تقرير أرباح الأقسام — بتفصيل البنود اللي الشاشة بتعرضها.</summary>
public sealed record DepartmentProfitRow(
    string Department,
    string Title,
    string ModeLabel,
    decimal Revenue,
    decimal Materials,
    decimal Labour,
    decimal Waste,
    decimal DirectExpenses,
    decimal TransferIn,
    decimal TransferOut,
    decimal DirectProfit,
    decimal DirectMarginPct,
    decimal SharedShare,
    decimal ProfitAfterDistribution,
    decimal MarginPct,
    bool IsLoss,
    string LabourSource = "",
    // التكلفة مسجّلة؟ لو لأ، الهامش مينفعش يظهر كرقم نهائي — الشاشة بتعرض «—».
    bool CostComplete = true)
{
    /// <summary>الإيراد بعد إضافة التحويلات الداخلية — الأساس اللي الهامش بيتحسب عليه.</summary>
    public decimal TotalRevenue => RoundingPolicy.Money(Revenue + TransferIn);
}

/// <summary>بند من بنود التكلفة المشتركة (إيجار / كهرباء / إدارة …) زي ما هو مسجَّل في المصروفات.</summary>
public sealed record SharedCostLine(string Category, string Title, decimal Amount);

/// <summary>نصيب قسم من التكلفة المشتركة وليه — القاعدة لازم تبان على الشاشة.</summary>
public sealed record DepartmentBasisShare(string Department, string Title, decimal BasisValue, decimal SharePct,
    decimal ShareAmount);

/// <summary>تحويل داخلي بين قسمين كما هو مسجَّل.</summary>
public sealed record DepartmentTransferRow(int Id, DateOnly TransferDate, string FromDepartment, string FromTitle,
    string ToDepartment, string ToTitle, decimal Amount, string? Reason);

/// <summary>تقرير أرباح الأقسام كامل — كل قسم مركز ربح قائم بذاته.</summary>
public sealed record DepartmentProfitReport(
    DateOnly FromDate,
    DateOnly ToDate,
    CostAllocationBasis Basis,
    string BasisTitle,
    IReadOnlyList<DepartmentProfitRow> Rows,
    DepartmentProfitRow Total,
    IReadOnlyList<SharedCostLine> SharedCosts,
    decimal SharedCostTotal,
    IReadOnlyList<DepartmentBasisShare> BasisShares,
    IReadOnlyList<DepartmentTransferRow> Transfers,
    decimal TransfersTotal,
    int LossCount,
    string? Note,
    decimal CompanyProfit = 0m,
    decimal Difference = 0m,
    string? DifferenceNote = null)
{
    /// <summary>الفرق مش صفر — يعني تقرير الأقسام والدفاتر مش متفقين ولازم يبان تنبيه.</summary>
    public bool HasDifference => Difference != 0m;
}

/// <summary>سطر أمر في شاشة أوامر القسم: تكلفته وربحه بنوع تشغيله.</summary>
public sealed record DepartmentOrderRow(int OrderId, string Source, string Number, string Customer,
    OperationMode Mode, string ModeTitle, int Qty, decimal PricePerUnit, decimal Revenue, decimal Cost,
    decimal Profit, decimal MarginPct, string Status, DateOnly? DueDate, bool MachineOwned, decimal WastePercent,
    decimal Materials = 0m, decimal Labour = 0m, decimal Waste = 0m, decimal MachineCost = 0m,
    decimal QtyMetres = 0m, string CostBasis = "actual",
    // الكمية اللي الإيراد اتحسب عليها (المطبوع فعليًا لو موجود) — عشان الصف يتحسب سعره × كميته،
    // والتكلفة مش مسجّلة يعني مفيش ربح ولا هامش يتعرضوا.
    int? QtyBilled = null, bool CostMissing = false);

/// <summary>
/// أرباح الأقسام: كل قسم مركز ربح قائم بذاته — إيراد ومواد وعمالة ومصروفات مباشرة،
/// وبعد كده نصيبه من التكلفة المشتركة بقاعدة مكتوبة على الشاشة (نسبة من الإيراد أو ساعات التشغيل).
/// التحويلات الداخلية بين الأقسام بتدّي إيراد للقسم اللي سلّم وتكلفة للقسم اللي استلم، ومجموعها صفر.
/// </summary>
public sealed class DepartmentProfitService : IDepartmentProfitService
{
    private readonly IAppDbContext _db;
    private readonly SettingsService _settings;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;
    private readonly IReadOnlyList<IDepartmentLedgerSource> _extraSources;
    private readonly IDepartmentLabourProvider? _labourProvider;

    public DepartmentProfitService(IAppDbContext db, SettingsService settings, IClock clock,
        ICurrentUser currentUser, IAuditWriter audit, IEnumerable<IDepartmentLedgerSource>? extraSources = null,
        IDepartmentLabourProvider? labourProvider = null)
    {
        _db = db;
        _settings = settings;
        _clock = clock;
        _currentUser = currentUser;
        _audit = audit;
        _extraSources = extraSources?.ToList() ?? new List<IDepartmentLedgerSource>();
        _labourProvider = labourProvider;
    }

    /// <summary>العقد المشترك: أسطر الأقسام بالربح المباشر وبعد التوزيع والهامش ونسبة المساهمة.</summary>
    public async Task<Result<IReadOnlyList<DepartmentProfitLine>>> GetProfitAsync(DateOnly fromDate, DateOnly toDate,
        CostAllocationBasis basis = CostAllocationBasis.Revenue, CancellationToken cancellationToken = default)
    {
        var report = await BuildAsync(fromDate, toDate, basis, cancellationToken);
        var sharePct = report.BasisShares.ToDictionary(s => s.Department, s => s.SharePct, StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<DepartmentProfitLine> lines = report.Rows
            .Select(row => new DepartmentProfitLine(
                row.Department,
                row.Title,
                row.Revenue,
                row.Materials,
                row.Labour,
                RoundingPolicy.Money(row.DirectExpenses + row.Waste),
                row.DirectProfit,
                row.SharedShare,
                row.ProfitAfterDistribution,
                row.MarginPct,
                sharePct.TryGetValue(row.Department, out var pct) ? pct : 0m,
                row.LabourSource))
            .ToList();

        return Result.Success(lines);
    }

    /// <summary>القاعدة المحفوظة — الشاشة بتقراها وبتغيّرها.</summary>
    public async Task<CostAllocationBasis> BasisAsync(CancellationToken cancellationToken = default) =>
        ParseBasis(await _settings.GetAsync(SettingKeys.DepartmentCostBasis, cancellationToken));

    public async Task SaveBasisAsync(CostAllocationBasis basis, CancellationToken cancellationToken = default)
    {
        await _settings.SetAsync(SettingKeys.DepartmentCostBasis, BasisCode(basis), cancellationToken);
        await _audit.WriteAsync("departmentProfit.basis", nameof(AppSetting), null,
            newValueJson: BasisCode(basis), cancellationToken: cancellationToken);
    }

    public async Task<DepartmentProfitReport> BuildAsync(DateOnly fromDate, DateOnly toDate,
        CostAllocationBasis? basis = null, CancellationToken cancellationToken = default)
    {
        if (toDate < fromDate) (fromDate, toDate) = (toDate, fromDate);
        var chosenBasis = basis ?? await BasisAsync(cancellationToken);

        // العمالة: المسير الأول (أجر مدفوع فعلًا)، وسجلات الإنتاج بديل بس لما مفيش مسير للقسم/الفترة.
        var payrollLabour = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (_labourProvider is not null)
        {
            var labour = await _labourProvider.GetLabourAsync(fromDate, toDate, cancellationToken);
            if (labour.IsSuccess)
            {
                foreach (var line in labour.Value!)
                {
                    if (line.TotalLabour <= 0m) continue;
                    var labourKey = NormalizeDepartment(line.Department);
                    payrollLabour[labourKey] = payrollLabour.TryGetValue(labourKey, out var currentLabour)
                        ? currentLabour + line.TotalLabour
                        : line.TotalLabour;
                }
            }
        }

        var ledgers = new Dictionary<string, DepartmentLedger>(StringComparer.OrdinalIgnoreCase);

        void Merge(DepartmentLedger ledger)
        {
            var key = NormalizeDepartment(ledger.Department);
            if (ledgers.TryGetValue(key, out var current))
            {
                ledgers[key] = current with
                {
                    Revenue = current.Revenue + ledger.Revenue,
                    Materials = current.Materials + ledger.Materials,
                    Labour = current.Labour + ledger.Labour,
                    Waste = current.Waste + ledger.Waste,
                    DirectExpenses = current.DirectExpenses + ledger.DirectExpenses,
                    OperatingMinutes = current.OperatingMinutes + ledger.OperatingMinutes,
                    // المصدر بيفضل من اللي جاله؛ التقديري بيغلب لو مصدرين اتجمعوا (أصدق وصف).
                    LabourSource = ledger.LabourSource == DtfLabourFigure.Estimated
                                   || current.LabourSource == DtfLabourFigure.Estimated
                        ? DtfLabourFigure.Estimated
                        : string.IsNullOrEmpty(ledger.LabourSource)
                            ? current.LabourSource
                            : ledger.LabourSource
                };
            }
            else
            {
                ledgers[key] = ledger with { Department = key };
            }
        }

        var (orders, deliveries, issueLines, productionLogs, printingLogs, wasteLogs) =
            await LoadActivityAsync(fromDate, toDate, cancellationToken);

        var deliveredByOrder = deliveries
            .GroupBy(d => d.ProductionOrderId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));

        var materialsByOrder = issueLines
            .Where(l => l.ProductionOrderId is not null)
            .GroupBy(l => l.ProductionOrderId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.TotalCost));
        var materialsByJob = issueLines
            .Where(l => l.PrintingJobId is not null)
            .GroupBy(l => l.PrintingJobId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.TotalCost));

        // صرف شاشة السلك بيتسجّل في PrintingMaterialIssues مش في MaterialIssues — بنضيفه
        // على نفس خريطة أوامر الطباعة، والإرجاع بيتخصم.
        var printingIssueLines = await _db.PrintingMaterialIssues.AsNoTracking()
            .Where(i => i.IssueDate >= fromDate && i.IssueDate <= toDate)
            .Select(i => new { i.JobId, i.Kind, i.TotalCost })
            .ToListAsync(cancellationToken);
        foreach (var printingIssue in printingIssueLines)
        {
            var signed = string.Equals(printingIssue.Kind, "return", StringComparison.OrdinalIgnoreCase)
                ? -printingIssue.TotalCost
                : printingIssue.TotalCost;
            materialsByJob[printingIssue.JobId] = materialsByJob.GetValueOrDefault(printingIssue.JobId) + signed;
        }

        var labourByOrder = productionLogs
            .GroupBy(l => l.ProductionOrderId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Wage));
        var minutesByOrder = productionLogs
            .GroupBy(l => l.ProductionOrderId)
            .ToDictionary(g => g.Key, g => (decimal)g.Sum(x => x.MinutesWorked));

        var wasteByOrder = wasteLogs
            .Where(w => w.ProductionOrderId is not null)
            .GroupBy(w => w.ProductionOrderId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.CostValue));
        var wasteByJob = wasteLogs
            .Where(w => w.PrintingJobId is not null)
            .GroupBy(w => w.PrintingJobId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.CostValue));

        var utcRange1 = LocalDayRange.StartUtc(fromDate);
        var utcRange2 = LocalDayRange.EndUtcInclusive(toDate);

        // ── أوامر التشغيل: القسم من الأمر نفسه، والإيراد بضاعة مسلَّمة × سعر البيع/الأجرة ──
        foreach (var order in orders)
        {
            var billedQty = deliveredByOrder.TryGetValue(order.Id, out var delivered) && delivered > 0
                ? delivered
                : order.Qty;
            var revenue = RoundingPolicy.Money(billedQty * order.SalePrice);
            var materials = materialsByOrder.TryGetValue(order.Id, out var m) ? m : 0m;
            var labour = labourByOrder.TryGetValue(order.Id, out var l) ? l : 0m;
            var minutes = minutesByOrder.TryGetValue(order.Id, out var min) ? min : 0m;
            var waste = wasteByOrder.TryGetValue(order.Id, out var w) ? w : 0m;

            Merge(new DepartmentLedger(order.Department, revenue, materials, labour, waste, 0m, minutes));
        }

        // ── أوامر الطباعة: قسم السلك سكرين. الأمر المرتبط بأمر خياطة إيراده جوه أمر الخياطة،
        //    فتكلفته بتفضل على قسم الطباعة لحد ما يتحوّل تحويل داخلي.
        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.Status != "cancelled"
                        && j.CreatedAt >= utcRange1
                        && j.CreatedAt <= utcRange2)
            .Select(j => new { j.Id, j.QtyRequired, j.QtyPrinted, j.SalePricePerPiece, j.ProductionOrderId })
            .ToListAsync(cancellationToken);

        var internalJobCost = 0m;
        foreach (var job in jobs)
        {
            var linked = job.ProductionOrderId is not null;
            var revenue = linked
                ? 0m
                : PrintingCostingService.AmountDue(job.SalePricePerPiece, job.QtyRequired, job.QtyPrinted);
            var materials = materialsByJob.TryGetValue(job.Id, out var m) ? m : 0m;
            var labour = printingLogs.Where(x => x.JobId == job.Id).Sum(x => x.Wage);
            var minutes = (decimal)printingLogs.Where(x => x.JobId == job.Id).Sum(x => x.MinutesWorked);
            var waste = wasteByJob.TryGetValue(job.Id, out var w) ? w : 0m;
            if (linked) internalJobCost += materials + labour + waste;

            Merge(new DepartmentLedger(Departments.Silk, revenue, materials, labour, waste, 0m, minutes));
        }

        // ── المصروفات: مربوطة بمركز تكلفة بيطابق قسم = مباشرة، غير كده = مشتركة ──
        var (directByDepartment, sharedLines) = await LoadExpensesAsync(fromDate, toDate, cancellationToken);
        foreach (var pair in directByDepartment)
            Merge(new DepartmentLedger(pair.Key, 0m, 0m, 0m, 0m, pair.Value, 0m));

        // مصادر المحاسبة: الإيراد والمواد والمصروفات بتيجي منها بدل المحسوبة من الأوامر.
        var accounting = new Dictionary<string, DepartmentLedger>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in _extraSources)
        {
            var extraRows = await source.ReadAsync(fromDate, toDate, cancellationToken);
            if (source.Kind != DepartmentLedgerSourceKind.Accounting)
            {
                foreach (var extra in extraRows) Merge(extra);
                continue;
            }

            foreach (var row in extraRows)
                accounting[NormalizeDepartment(row.Department)] = row;
        }

        // العمالة: من مصدر العمالة (مسير الرواتب) — مفيش حساب عمالة تاني في النظام.
        var payroll = new Dictionary<string, DepartmentLabourLine>(StringComparer.OrdinalIgnoreCase);
        if (_labourProvider is not null)
        {
            var labourResult = await _labourProvider.GetLabourAsync(fromDate, toDate, cancellationToken);
            if (labourResult.IsSuccess)
                foreach (var line in labourResult.Value)
                    payroll[NormalizeDepartment(line.Department)] = line;
        }

        // ── التحويلات الداخلية ──
        var transfers = await TransfersAsync(fromDate, toDate, cancellationToken);
        // «من» = القسم اللي سلّم الشغل → ليه إيراد. «إلى» = اللي استلمه → عليه تكلفة.
        var transferIn = transfers.GroupBy(t => NormalizeDepartment(t.FromDepartment))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount), StringComparer.OrdinalIgnoreCase);
        var transferOut = transfers.GroupBy(t => NormalizeDepartment(t.ToDepartment))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount), StringComparer.OrdinalIgnoreCase);

        var keys = ledgers.Keys
            .Concat(transferIn.Keys)
            .Concat(transferOut.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(DepartmentOrder)
            .ThenBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var pool = RoundingPolicy.Money(sharedLines.Sum(s => s.Amount));
        var weights = keys.ToDictionary(key => key, key => chosenBasis == CostAllocationBasis.OperatingHours
            ? (payroll.TryGetValue(key, out var hoursLine)
                ? hoursLine.ProductionHours * 60m
                : ledgers.TryGetValue(key, out var ledgerRow2) ? ledgerRow2.OperatingMinutes : 0m)
            : (accounting.TryGetValue(key, out var accountingRow)
                ? accountingRow.Revenue
                : ledgers.TryGetValue(key, out var revenueLedger) ? revenueLedger.Revenue : 0m),
            StringComparer.OrdinalIgnoreCase);

        var shares = Allocate(pool, keys, weights);

        // ── الدفاتر: إيراد كل قسم من القيود على مركز تكلفته، وربح الشركة من نفس القيود ──
        var gl = await LedgerAsync(fromDate, toDate, cancellationToken);

        var rows = new List<DepartmentProfitRow>();
        foreach (var key in keys)
        {
            var ledgerRow = ledgers.TryGetValue(key, out var found)
                ? found
                : new DepartmentLedger(key, 0m, 0m, 0m, 0m, 0m, 0m);
            var inAmount = transferIn.TryGetValue(key, out var ti) ? ti : 0m;
            var outAmount = transferOut.TryGetValue(key, out var to) ? to : 0m;
            var share = shares.TryGetValue(key, out var s) ? s : 0m;

            var accountingRow = accounting.TryGetValue(key, out var fromAccounting) ? fromAccounting : null;

            // الإيراد من القيود لما القسم له حركة في الدفاتر — الأوامر بقت تفسير مش مصدر.
            var revenue = gl.RevenueByDepartment.TryGetValue(key, out var glRevenue)
                ? RoundingPolicy.Money(glRevenue)
                : RoundingPolicy.Money(accountingRow?.Revenue ?? ledgerRow.Revenue);
            // المواد من قيود تكلفة المبيعات على مركز تكلفة القسم — والأوامر بديل لما مفيش قيد.
            var materials = gl.MaterialsByDepartment.TryGetValue(key, out var glMaterials)
                ? RoundingPolicy.Money(glMaterials)
                : RoundingPolicy.Money(accountingRow?.Materials ?? ledgerRow.Materials);
            // العمالة من المسير عبر IDepartmentLabourProvider، وبعدها سجلات الإنتاج كـfallback —
            // والمصدر بيظهر على الشاشة عشان يبان الفرق بين تقديري وفعلي.
            var payrollAmount = payrollLabour.TryGetValue(key, out var payrollValue) ? payrollValue : 0m;
            var labourValue = payrollAmount > 0m ? RoundingPolicy.Money(payrollAmount) : RoundingPolicy.Money(ledgerRow.Labour);
            // "" كانت بتطلع «—» في الشاشة، والفرق بين «مفيش عمالة» و«عمالة مش مسجلة» ضايع.
            // دلوقتي مفيش سجل = "missing" والشاشة تقول «مش مسجلة» — التكلفة ناقصة وبتقول إنها ناقصة.
            var labourSource = payrollAmount > 0m
                ? "payroll"
                : ledgerRow.LabourSource == DtfLabourFigure.Estimated
                    ? "estimated"
                    : ledgerRow.Labour > 0m ? "production" : "missing";
            var waste = RoundingPolicy.Money(ledgerRow.Waste);
            var expenses = RoundingPolicy.Money(accountingRow?.DirectExpenses ?? ledgerRow.DirectExpenses);
            var direct = RoundingPolicy.Money(revenue + inAmount - materials - labourValue - waste - expenses - outAmount);
            var totalRevenue = RoundingPolicy.Money(revenue + inAmount);
            var afterDistribution = RoundingPolicy.Money(direct - share);
            var directMargin = totalRevenue > 0m ? RoundingPolicy.Percent(direct / totalRevenue * 100m) : 0m;
            // الهامش من مكان واحد (MarginMath): تكلفة ناقصة = مفيش رقم، مش ١٠٠٪.
            var costComplete = MarginMath.CostRecorded(revenue, materials + labourValue + waste + expenses);
            var figure = MarginMath.Figure(totalRevenue, materials + labourValue + waste + expenses, costComplete);
            var margin = figure.Pct ?? 0m;

            rows.Add(new DepartmentProfitRow(key, Departments.TitleAr(key), ModeLabelOf(key),
                revenue, materials, labourValue, waste, expenses, inAmount, outAmount,
                direct, directMargin, share, afterDistribution, margin, afterDistribution < 0m, labourSource,
                costComplete));
        }

        var totalRevenueSum = RoundingPolicy.Money(rows.Sum(r => r.Revenue));
        var totalMaterials = RoundingPolicy.Money(rows.Sum(r => r.Materials));
        var totalLabour = RoundingPolicy.Money(rows.Sum(r => r.Labour));
        var totalWaste = RoundingPolicy.Money(rows.Sum(r => r.Waste));
        var totalExpenses = RoundingPolicy.Money(rows.Sum(r => r.DirectExpenses));
        var totalTransferIn = RoundingPolicy.Money(rows.Sum(r => r.TransferIn));
        var totalTransferOut = RoundingPolicy.Money(rows.Sum(r => r.TransferOut));
        var totalDirect = RoundingPolicy.Money(rows.Sum(r => r.DirectProfit));
        var totalShare = RoundingPolicy.Money(rows.Sum(r => r.SharedShare));
        var totalAfter = RoundingPolicy.Money(rows.Sum(r => r.ProfitAfterDistribution));
        var totalBasisRevenue = RoundingPolicy.Money(totalRevenueSum + totalTransferIn);
        var total = new DepartmentProfitRow("total", "إجمالي الأقسام", "—",
            totalRevenueSum, totalMaterials, totalLabour, totalWaste, totalExpenses,
            totalTransferIn, totalTransferOut, totalDirect,
            totalBasisRevenue > 0m ? RoundingPolicy.Percent(totalDirect / totalBasisRevenue * 100m) : 0m,
            totalShare, totalAfter,
            totalBasisRevenue > 0m ? RoundingPolicy.Percent(totalAfter / totalBasisRevenue * 100m) : 0m,
            totalAfter < 0m);

        var basisTotal = BasisTotal(weights);
        var basisShares = keys.Select(key => new DepartmentBasisShare(key, Departments.TitleAr(key),
                weights.TryGetValue(key, out var value) ? value : 0m,
                basisTotal > 0m ? RoundingPolicy.Percent(value / basisTotal * 100m) : 0m,
                shares.TryGetValue(key, out var amount) ? amount : 0m))
            .ToList();

        var note = BuildNote(chosenBasis, internalJobCost, pool, basisTotal);

        // تسوية: مجموع أرباح الأقسام لازم يساوي ربح الشركة من الدفاتر لنفس الفترة.
        var difference = RoundingPolicy.Money(totalAfter - gl.CompanyProfit);
        var mismatched = rows
            .Where(r =>
            {
                var glRevenue = gl.RevenueByDepartment.TryGetValue(r.Department, out var value) ? value : 0m;
                return Math.Abs(RoundingPolicy.Money(r.Revenue) - RoundingPolicy.Money(glRevenue)) > 0.01m;
            })
            .Select(r => r.Title)
            .ToList();
        var differenceNote = difference == 0m
            ? null
            : mismatched.Count > 0
                ? $"الفرق جاي من إيراد مش متسجل في الدفاتر على مركز تكلفة: {string.Join(" · ", mismatched)}"
                : "الفرق جاي من تكاليف أو مصروفات مش مربوطة بمركز تكلفة قسم";

        return new DepartmentProfitReport(fromDate, toDate, chosenBasis, BasisTitle(chosenBasis),
            rows, total, sharedLines, pool, basisShares, transfers,
            RoundingPolicy.Money(transfers.Sum(t => t.Amount)), rows.Count(r => r.IsLoss), note,
            gl.CompanyProfit, difference, differenceNote);
    }

    public async Task<IReadOnlyList<DepartmentTransferRow>> TransfersAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.DepartmentTransfers.AsNoTracking()
            .Where(t => !t.IsDeleted && t.TransferDate >= fromDate && t.TransferDate <= toDate)
            .OrderByDescending(t => t.TransferDate).ThenByDescending(t => t.Id)
            .ToListAsync(cancellationToken);

        return rows.Select(t => new DepartmentTransferRow(t.Id, t.TransferDate,
            NormalizeDepartment(t.FromDepartment), Departments.TitleAr(t.FromDepartment),
            NormalizeDepartment(t.ToDepartment), Departments.TitleAr(t.ToDepartment),
            RoundingPolicy.Money(t.Amount), t.Reason)).ToList();
    }

    /// <summary>تسجيل تحويل داخلي: إيراد للقسم اللي سلّم وتكلفة للقسم اللي استلم.</summary>
    public async Task<Result> AddTransferAsync(string fromDepartment, string toDepartment, DateOnly transferDate,
        decimal amount, string? reason = null, CancellationToken cancellationToken = default)
    {
        var from = NormalizeDepartment(fromDepartment);
        var to = NormalizeDepartment(toDepartment);
        if (from == to)
            return Result.Failure(new Error("departmentProfit.transfer.same", "القسم اللي سلّم هو القسم اللي استلم"));
        if (amount <= 0m)
            return Result.Failure(new Error("departmentProfit.transfer.amount", "قيمة التحويل يجب أن تكون أكبر من صفر"));

        _db.DepartmentTransfers.Add(new DepartmentTransfer
        {
            TransferDate = transferDate,
            FromDepartment = from,
            ToDepartment = to,
            Amount = RoundingPolicy.Money(amount),
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        });
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("departmentProfit.transfer.add", nameof(DepartmentTransfer), null,
            newValueJson: $"{from}->{to}={amount}", reason: reason, cancellationToken: cancellationToken);
        return Result.Success();
    }

    public async Task<Result> DeleteTransferAsync(int id, CancellationToken cancellationToken = default)
    {
        // DepartmentTransfer مش مربوط في EntityAccessMap — التحويل سجل مالي،
        // فحذفه محتاج صلاحية حذف في الحسابات صراحة.
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Delete))
            return Result.Failure(new Error("departmentProfit.transfer.permission",
                "حذف التحويل الداخلي يحتاج صلاحية حذف في الحسابات"));

        var transfer = await _db.DepartmentTransfers.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (transfer is null) return Result.Failure(new Error("departmentProfit.transfer.missing", "التحويل غير موجود"));

        transfer.IsDeleted = true;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("departmentProfit.transfer.delete", nameof(DepartmentTransfer), id.ToString(),
            oldValueJson: $"{transfer.FromDepartment}->{transfer.ToDepartment}={transfer.Amount}",
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>تسمية نوع التشغيل الغالب للقسم — بتظهر جنب اسم القسم في التقرير.</summary>
    private static string ModeLabelOf(string department) =>
        department == Departments.Sewing
            ? OperationModes.TitleAr(OperationMode.CmtForOthers)
            : OperationModes.TitleAr(OperationMode.PrintForOthers);

    /// <summary>
    /// تطبيع كود القسم مع الأسماء القديمة اللي في البيانات (printing / sublimation / فراغ = خياطة).
    /// العقد بيطبع بالاسم الحالي، والتحويل ده بيخلّي أوامر قديمة تفضل تحت قسمها الصح.
    /// </summary>
    private static string NormalizeDepartment(string? department) => Departments.Normalize(department) switch
    {
        "" => Departments.Sewing,
        "printing" or "silkscreen" => Departments.Silk,
        "sublimation" => Departments.Sub,
        var other => other
    };

    private static int DepartmentOrder(string department) =>
        Departments.ProfitCenters.ToList().IndexOf(NormalizeDepartment(department)) is var index && index >= 0
            ? index
            : 99;

    private static decimal BasisTotal(IReadOnlyDictionary<string, decimal> weights) =>
        weights.Values.Where(v => v > 0m).Sum();

    private static string BasisCode(CostAllocationBasis basis) =>
        basis == CostAllocationBasis.OperatingHours ? "hours" : "revenue";

    private static CostAllocationBasis ParseBasis(string? code) =>
        (code ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "hours" or "operatinghours" or "operating_hours" => CostAllocationBasis.OperatingHours,
            _ => CostAllocationBasis.Revenue
        };

    private static string BasisTitle(CostAllocationBasis basis) =>
        basis == CostAllocationBasis.OperatingHours ? "ساعات التشغيل" : "نسبة من الإيراد";

    /// <summary>
    /// توزيع المبلغ المشترك على الأقسام بأوزان، وباقي التقريب بيتحط على أكبر قسم
    /// عشان مجموع الأنصبة يساوي المبلغ المشترك بالقرش.
    /// </summary>
    private static Dictionary<string, decimal> Allocate(decimal pool, IReadOnlyList<string> keys,
        IReadOnlyDictionary<string, decimal> weights)
    {
        var result = keys.ToDictionary(k => k, _ => 0m, StringComparer.OrdinalIgnoreCase);
        if (keys.Count == 0 || pool == 0m) return result;

        var total = keys.Sum(k => Math.Max(0m, weights.TryGetValue(k, out var w) ? w : 0m));
        var positive = keys.Where(k => (weights.TryGetValue(k, out var w) ? w : 0m) > 0m).ToList();

        if (total <= 0m)
        {
            // مفيش بيانات كافية للتوزيع بالنسبة — بيتوزّع بالتساوي على الأقسام اللي ليها نشاط.
            var active = positive.Count > 0 ? positive : keys;
            var each = RoundingPolicy.Money(pool / active.Count);
            foreach (var key in active) result[key] = each;
        }
        else
        {
            foreach (var key in keys)
            {
                var weight = Math.Max(0m, weights.TryGetValue(key, out var w) ? w : 0m);
                result[key] = RoundingPolicy.Money(pool * weight / total);
            }
        }

        var difference = RoundingPolicy.Money(pool - result.Values.Sum());
        if (difference != 0m)
        {
            var target = result.Keys
                .OrderByDescending(k => Math.Max(0m, weights.TryGetValue(k, out var w) ? w : 0m))
                .ThenBy(k => k, StringComparer.Ordinal)
                .First();
            result[target] = RoundingPolicy.Money(result[target] + difference);
        }

        return result;
    }

    private static string? BuildNote(CostAllocationBasis basis, decimal internalJobCost, decimal pool, decimal basisTotal)
    {
        var parts = new List<string>();
        if (basisTotal <= 0m && pool != 0m)
            parts.Add("مفيش بيانات كافية للتوزيع بالنسبة، فالمشترك اتوزّع بالتساوي على الأقسام اللي ليها نشاط.");
        if (internalJobCost != 0m)
            parts.Add("أوامر الطباعة المرتبطة بأوامر خياطة إيرادها محسوب جوه أمر الخياطة، وتكلفتها على قسم السلك سكرين — سجّل تحويل داخلي لو عايز تحمّلها على الخياطة.");
        if (basis == CostAllocationBasis.OperatingHours)
            parts.Add("التوزيع بساعات التشغيل — من مسير الرواتب لو متاح، وإلا من سجلات الإنتاج والطباعة.");
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    private async Task<(List<OrderRow> Orders, List<DeliveryRow> Deliveries, List<IssueRow> IssueLines,
        List<ProductionLogRow2> ProductionLogs, List<PrintingLogRow> PrintingLogs, List<WasteRow> WasteLogs)>
        LoadActivityAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
    {
        // أوامر DTF والسبليميشن بيعملوا أمر إنتاج مربوط لما الأجر بيتسجل. أمر الإنتاج ده مالوش
        // أرقام لوحده — قسمه بياخد أرقامه من مصدره (DtfDepartmentLedgerSource / SublimationLedgerSource).
        // من غير الاستبعاد ده الإيراد والخامات والعمالة بيتحسبوا مرتين على نفس القسم.
        var linkedToDepartmentOrder = await _db.DtfOrders.AsNoTracking()
            .Where(d => !d.IsDeleted && d.ProductionOrderId != null)
            .Select(d => d.ProductionOrderId!.Value)
            .Concat(_db.SublimationOrders.AsNoTracking()
                .Where(x => !x.IsDeleted && x.ProductionOrderId != null)
                .Select(x => x.ProductionOrderId!.Value))
            .Distinct()
            .ToListAsync(cancellationToken);

        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && o.OrderDate >= fromDate && o.OrderDate <= toDate && o.Status != "cancelled"
                        && !linkedToDepartmentOrder.Contains(o.Id))
            .Select(o => new OrderRow(o.Id, o.OrderNumber, o.CustomerId, o.Department, o.Mode, o.Qty, o.SalePrice,
                o.Status, o.DueDate, o.MachineOwned, o.MachineDepreciationPerUnit, o.MachineOutsourcePerUnit,
                o.WastePercent))
            .ToListAsync(cancellationToken);

        var orderIds = orders.Select(o => o.Id).ToList();
        var deliveries = await _db.DeliveryNotes.AsNoTracking()
            .Where(d => orderIds.Contains(d.ProductionOrderId))
            .Select(d => new DeliveryRow(d.ProductionOrderId, d.Qty))
            .ToListAsync(cancellationToken);

        var issueLines = await (from issue in _db.MaterialIssues.AsNoTracking()
                                join line in _db.MaterialIssueLines.AsNoTracking() on issue.Id equals line.IssueId
                                where issue.Status == "posted" && issue.IssueDate >= fromDate && issue.IssueDate <= toDate
                                select new IssueRow(issue.ProductionOrderId, issue.PrintingJobId, line.TotalCost))
            .ToListAsync(cancellationToken);

        var productionLogs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate >= fromDate && l.WorkDate <= toDate)
            .Select(l => new ProductionLogRow2(l.ProductionOrderId, l.Wage, l.MinutesWorked))
            .ToListAsync(cancellationToken);

        var printingLogs = await _db.PrintingStageLogs.AsNoTracking()
            .Where(l => l.WorkDate >= fromDate && l.WorkDate <= toDate)
            .Select(l => new PrintingLogRow(l.JobId, l.Wage, l.MinutesWorked))
            .ToListAsync(cancellationToken);

        var wasteLogs = await _db.WasteLogs.AsNoTracking()
            .Where(w => w.WorkDate >= fromDate && w.WorkDate <= toDate)
            .Select(w => new WasteRow(w.ProductionOrderId, w.PrintingJobId, w.CostValue))
            .ToListAsync(cancellationToken);

        return (orders, deliveries, issueLines, productionLogs, printingLogs, wasteLogs);
    }

    /// <summary>
    /// المصروفات: اللي مربوطة بمركز تكلفة كوده بيطابق قسم بتتحسب مباشرة على القسم،
    /// والباقي بيتجمّع كتكلفة مشتركة ببنودها (إيجار / كهرباء / إدارة …) زي ما هي مسجّلة.
    /// </summary>
    private async Task<(Dictionary<string, decimal> Direct, List<SharedCostLine> Shared)> LoadExpensesAsync(
        DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
    {
        var expenses = await _db.Expenses.AsNoTracking()
            .Where(e => !e.IsDeleted && e.Status != "cancelled" && e.ExpenseDate >= fromDate && e.ExpenseDate <= toDate)
            .Select(e => new { e.Amount, e.Category, e.CostCenterId })
            .ToListAsync(cancellationToken);

        var centers = await _db.CostCenters.AsNoTracking()
            .Select(c => new { c.Id, c.Code, c.NameAr })
            .ToListAsync(cancellationToken);

        var departmentByCenter = new Dictionary<int, string>();
        foreach (var center in centers)
        {
            var byCode = NormalizeDepartment(center.Code);
            if (Departments.ProfitCenters.Contains(byCode, StringComparer.OrdinalIgnoreCase))
                departmentByCenter[center.Id] = byCode;
        }

        var direct = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var shared = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        foreach (var expense in expenses)
        {
            var amount = RoundingPolicy.Money(expense.Amount);
            if (expense.CostCenterId is int centerId && departmentByCenter.TryGetValue(centerId, out var department))
            {
                direct[department] = (direct.TryGetValue(department, out var current) ? current : 0m) + amount;
                continue;
            }

            var category = string.IsNullOrWhiteSpace(expense.Category) ? "other" : expense.Category.Trim();
            shared[category] = (shared.TryGetValue(category, out var sharedCurrent) ? sharedCurrent : 0m) + amount;
        }

        var sharedLines = shared
            .Select(pair => new SharedCostLine(pair.Key, pair.Key == "other" ? "بدون تصنيف" : pair.Key,
                RoundingPolicy.Money(pair.Value)))
            .OrderByDescending(line => line.Amount)
            .ToList();

        return (direct, sharedLines);
    }

    private sealed record OrderRow(int Id, string OrderNumber, int CustomerId, string Department, OperationMode Mode,
        int Qty, decimal SalePrice, string Status, DateOnly DueDate, bool MachineOwned,
        decimal MachineDepreciationPerUnit, decimal MachineOutsourcePerUnit, decimal WastePercent);

    private sealed record DeliveryRow(int ProductionOrderId, int Qty);

    private sealed record IssueRow(int? ProductionOrderId, int? PrintingJobId, decimal TotalCost);

    private sealed record ProductionLogRow2(int ProductionOrderId, decimal Wage, int MinutesWorked);

    private sealed record PrintingLogRow(int JobId, decimal Wage, int MinutesWorked);

    private sealed record WasteRow(int? ProductionOrderId, int? PrintingJobId, decimal CostValue);

    /// <summary>أرقام الدفاتر للفترة: إيراد كل قسم من مركز تكلفته، وربح الشركة من كل القيود.</summary>
    private sealed record GlFigures(IReadOnlyDictionary<string, decimal> RevenueByDepartment,
        IReadOnlyDictionary<string, decimal> MaterialsByDepartment, decimal CompanyProfit);

    private async Task<GlFigures> LedgerAsync(DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
    {
        var cogsCode = await _db.AccountMappings.AsNoTracking()
            .Where(m => m.MappingKey == AccountKeys.CostOfGoodsSold).Select(m => m.AccountCode)
            .FirstOrDefaultAsync(cancellationToken);

        var rows = await (
            from line in _db.JournalLines.AsNoTracking()
            join entry in _db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            join account in _db.Accounts.AsNoTracking() on line.AccountId equals account.Id
            where entry.EntryDate >= fromDate && entry.EntryDate <= toDate
            select new { line.CostCenterId, account.AccountType, account.Code, line.Debit, line.Credit })
            .ToListAsync(cancellationToken);

        var costCenters = await _db.CostCenters.AsNoTracking()
            .Select(c => new { c.Id, c.Code }).ToDictionaryAsync(c => c.Id, c => c.Code, cancellationToken);

        var revenueByDepartment = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var materialsByDepartment = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var revenue = 0m;
        var expenses = 0m;

        foreach (var row in rows)
        {
            var isRevenue = string.Equals(row.AccountType, "revenue", StringComparison.OrdinalIgnoreCase);
            var isExpense = string.Equals(row.AccountType, "expense", StringComparison.OrdinalIgnoreCase);
            if (!isRevenue && !isExpense) continue;

            var amount = isRevenue ? row.Credit - row.Debit : row.Debit - row.Credit;
            if (isRevenue) revenue += amount; else expenses += amount;

            if (row.CostCenterId is null || !costCenters.TryGetValue(row.CostCenterId.Value, out var centerCode))
                continue;

            var department = DepartmentOfCostCenter(centerCode);
            if (department is null) continue;

            if (isRevenue)
            {
                revenueByDepartment[department] = revenueByDepartment.TryGetValue(department, out var current)
                    ? current + amount
                    : amount;
            }
            else if (cogsCode is not null && row.Code == cogsCode)
            {
                materialsByDepartment[department] = materialsByDepartment.TryGetValue(department, out var currentMaterial)
                    ? currentMaterial + amount
                    : amount;
            }
        }

        return new GlFigures(revenueByDepartment, materialsByDepartment, RoundingPolicy.Money(revenue - expenses));
    }

    /// <summary>مركز التكلفة → مفتاح القسم. مركز مش معروف = مش قسم (زي الإداري).</summary>
    private static string? DepartmentOfCostCenter(string? code) => Departments.Normalize(code) switch
    {
        "sewing" => Departments.Sewing,
        "printing" or "silk" => Departments.Silk,
        "dtf" => Departments.Dtf,
        "sub" or "sublimation" => Departments.Sub,
        _ => null
    };
}
