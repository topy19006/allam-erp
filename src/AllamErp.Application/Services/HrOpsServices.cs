using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record ContractRow(int Id, int EmployeeId, string EmployeeName, string ContractType, DateOnly StartDate,
    DateOnly? EndDate, decimal? Salary, string Status, int? DaysToExpiry);

/// <summary>
/// صف تقييم شهر. <paramref name="HasData"/> = الموظف عنده سجل إنتاج أو حضور في الشهر.
/// اللي مالوش أي حركة بياخد درجة افتراضية (٧٩) من معادلة التقييم، والدرجة دي **مش** أداء —
/// بتتعرض «بدون بيانات» وبتتستبعد من ترتيب أفضل/أضعف.
/// </summary>
public sealed record EvaluationRow(int Id, int EmployeeId, string EmployeeName, string Period, decimal Efficiency,
    decimal Punctuality, decimal Quality, decimal Total, string? Notes, bool HasData = true,
    bool EfficiencyEstimated = false, bool QualityEstimated = false, bool PunctualityEstimated = false)
{
    /// <summary>
    /// كل مكوّناته مقاسة من بيانات الشهر. رقم مش متقاس مينفعش يترتب ضد رقم متقاس:
    /// الترتيب ادعاء عن الجودة، والادعاء محتاج قياس.
    /// </summary>
    public bool Measured => !EfficiencyEstimated && !QualityEstimated && !PunctualityEstimated;
}

public sealed record DailyHrAlert(DateOnly Date, IReadOnlyList<string> Absent, IReadOnlyList<string> Late,
    IReadOnlyList<string> CustodyOverdue, IReadOnlyList<string> MissingCheckout, IReadOnlyList<string> ContractsExpiring);

public sealed record DepartmentLabourCost(string Department, decimal Wages, decimal Overtime, decimal Insurance,
    decimal TotalCost, decimal ProductionHours, decimal CostPerHour, int Employees);

public sealed record SettlementLine(string Description, decimal Amount, bool IsEarning);

/// <param name="AwardMonths">عدد شهور الأجر اللي المكافأة اتحسبت عليها — بيدي للقارئ إنه يتأكد: شهور × أجر = مكافأة.</param>
/// <param name="LeaveBalanceMissing">رصيد إجازات السنة مش مرحّل: قيمة الإجازات **مش معروفة**، مش صفر.</param>
public sealed record SettlementResult(int EmployeeId, string EmployeeName, DateOnly AsOf, decimal LastWage,
    decimal YearsOfService, decimal LeaveDays, decimal LeaveValue, decimal EndOfServiceAward, decimal Bonuses,
    decimal Penalties, decimal LoanRemaining, decimal CustodyValue, decimal NetSettlement,
    IReadOnlyList<SettlementLine> Lines, decimal AwardMonths = 0m, bool LeaveBalanceMissing = false,
    int LastWageDays = 0, int LastWageDaysInMonth = 0, bool LastWageFullMonth = false,
    decimal BonusesPaidInPayroll = 0m, IReadOnlyList<int>? BonusesPaidRunIds = null);

/// <summary>
/// القسم ٨ — بنود ١٤٨ و١٤٩ و١٥٠: العقود وتجديدها وتنبيه الانتهاء، تقييم الأداء وربطه بالمكافآت،
/// وتنبيه الغياب والتأخير اليومي للوحة التحكم.
/// </summary>
public sealed class ContractService
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;
    private readonly SettingsService _settings;

    public ContractService(IAppDbContext db, ICurrentUser currentUser, IAuditWriter audit, IClock clock,
        SettingsService settings)
    {
        _db = db;
        _currentUser = currentUser;
        _audit = audit;
        _clock = clock;
        _settings = settings;
    }

    public async Task<Result<EmployeeContract>> SaveAsync(int? id, int employeeId, string contractType,
        DateOnly startDate, DateOnly? endDate, decimal? salary, string? filePath, string? note,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure<EmployeeContract>(new Error("hr.permission", "لا تملك صلاحية إدارة العقود"));
        if (endDate is not null && endDate <= startDate)
            return Result.Failure<EmployeeContract>(new Error("hr.contract.dates",
                "نهاية العقد لازم تكون بعد بدايته"));

        var employee = await _db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted, cancellationToken);
        if (employee is null) return Result.Failure<EmployeeContract>(new Error("hr.employee", "الموظف غير موجود"));

        EmployeeContract contract;
        if (id is int contractId)
        {
            var existing = await _db.EmployeeContracts.FirstOrDefaultAsync(c => c.Id == contractId, cancellationToken);
            if (existing is null)
                return Result.Failure<EmployeeContract>(new Error("hr.contract.missing", "العقد غير موجود"));
            contract = existing;
        }
        else
        {
            contract = new EmployeeContract { EmployeeId = employeeId, CreatedAt = _clock.UtcNow };
            _db.EmployeeContracts.Add(contract);
        }

        contract.ContractType = string.IsNullOrWhiteSpace(contractType) ? "permanent" : contractType;
        contract.StartDate = startDate;
        contract.EndDate = endDate;
        contract.Salary = salary;
        contract.FilePath = filePath;
        contract.Note = note;
        contract.Status = endDate is not null && endDate < _clock.Today ? "expired" : "active";

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("hr.contract.save", nameof(EmployeeContract), contract.Id.ToString(),
            newValueJson: $"type={contract.ContractType};start={startDate:yyyy-MM-dd};end={endDate:yyyy-MM-dd}",
            cancellationToken: cancellationToken);

        return Result.Success(contract);
    }

    /// <summary>تجديد العقد: العقد القديم بيتقفل «مجدد»، والجديد بيتسجل بتاريخ بداية جديد.</summary>
    public async Task<Result<EmployeeContract>> RenewAsync(int contractId, DateOnly newStart, DateOnly? newEnd,
        decimal? newSalary, string? note, CancellationToken cancellationToken = default)
    {
        var old = await _db.EmployeeContracts.FirstOrDefaultAsync(c => c.Id == contractId, cancellationToken);
        if (old is null) return Result.Failure<EmployeeContract>(new Error("hr.contract.missing", "العقد غير موجود"));
        if (old.Status == "renewed")
            return Result.Failure<EmployeeContract>(new Error("hr.contract.renewed", "العقد ده اتجدد بالفعل"));
        if (newEnd is not null && newEnd <= newStart)
            return Result.Failure<EmployeeContract>(new Error("hr.contract.dates", "نهاية العقد الجديد قبل بدايته"));

        old.Status = "renewed";

        var renewal = new EmployeeContract
        {
            EmployeeId = old.EmployeeId,
            ContractType = old.ContractType,
            StartDate = newStart,
            EndDate = newEnd,
            Salary = newSalary ?? old.Salary,
            FilePath = old.FilePath,
            Status = "active",
            RenewedFromContractId = old.Id,
            Note = note,
            CreatedAt = _clock.UtcNow
        };

        _db.EmployeeContracts.Add(renewal);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("hr.contract.renew", nameof(EmployeeContract), renewal.Id.ToString(),
            newValueJson: $"from={old.Id};start={newStart:yyyy-MM-dd};end={newEnd:yyyy-MM-dd}",
            cancellationToken: cancellationToken);

        return Result.Success(renewal);
    }

    /// <summary>العقود اللي قربت تنتهي (افتراضي ٣٠ يوم) + اللي انتهت فعلاً.</summary>
    public async Task<IReadOnlyList<ContractRow>> ExpiringAsync(int? withinDays = null,
        CancellationToken cancellationToken = default)
    {
        var days = withinDays ?? (int)await _settings.GetDecimalAsync(SettingKeys.ContractAlertDays, 30m,
            cancellationToken);
        var until = _clock.Today.AddDays(Math.Max(0, days));

        var rows = await (
            from contract in _db.EmployeeContracts.AsNoTracking()
            join employee in _db.Employees on contract.EmployeeId equals employee.Id
            where contract.Status == "active" && contract.EndDate != null && contract.EndDate <= until
            orderby contract.EndDate
            select new { contract, employee.FullName }).ToListAsync(cancellationToken);

        return rows.Select(r => new ContractRow(r.contract.Id, r.contract.EmployeeId, r.FullName,
            r.contract.ContractType, r.contract.StartDate, r.contract.EndDate, r.contract.Salary, r.contract.Status,
            r.contract.EndDate is null ? null : r.contract.EndDate.Value.DayNumber - _clock.Today.DayNumber))
            .ToList();
    }

    public async Task<IReadOnlyList<ContractRow>> EmployeeContractsAsync(int employeeId,
        CancellationToken cancellationToken = default)
    {
        var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId,
            cancellationToken);
        var rows = await _db.EmployeeContracts.AsNoTracking().Where(c => c.EmployeeId == employeeId)
            .OrderByDescending(c => c.StartDate).ToListAsync(cancellationToken);

        return rows.Select(r => new ContractRow(r.Id, r.EmployeeId, employee?.FullName ?? "—", r.ContractType,
            r.StartDate, r.EndDate, r.Salary, r.Status,
            r.EndDate is null ? null : r.EndDate.Value.DayNumber - _clock.Today.DayNumber)).ToList();
    }
}

/// <summary>
/// تقييم الأداء (بند ١٤٩): درجات من بيانات فعلية (إنتاج، التزام، جودة) وتقرير أفضل/أضعف ١٠،
/// والتقييم العالي بيدعم المكافأة.
/// </summary>
/// <summary>
/// حساب مكوّنات التقييم — **دالة واحدة** يستخدمها حساب الشهر (`EvaluateMonthAsync`) وملف الموظف
/// (`TimelineAsync`)، فالشاشتين مايطلعوش رقمين لنفس الموظف.
///
/// الكفاءة: **الكمية المنتجة ÷ الكمية المخططة للأوامر اللي اشتغل عليها** (والهالك في الجودة).
/// قبل كده كانت `50 + عدد السجلات × 2` — بتقيس عدد الدفعات مش الإنتاج: ٥٠٠ قطعة في سجل واحد = ٥٢،
/// و٢٥ قطعة في ٢٥ سجل = ١٠٠. والكومنت كان بيقول «من الهالك» والكود مش بيعمل كده.
/// الأمر اللي مخططه صفر أو مش محدد مايتقسمش عليه: المكوّن يبقى **افتراضي ومعلّم**، مش ١٠٠ ومش صفر.
/// </summary>
public sealed record EvaluationScores(decimal Efficiency, decimal Punctuality, decimal Quality, decimal Total,
    bool EfficiencyEstimated, bool PunctualityEstimated, bool QualityEstimated, bool HasData,
    int MeasuredComponents = 0)
{
    /// <summary>الأوزان اللي بتولّد الإجمالي — بتتعرض على الشاشة عشان المستخدم مايحسبش غيرها.</summary>
    public const decimal EfficiencyWeight = 0.3m;
    public const decimal PunctualityWeight = 0.4m;
    public const decimal QualityWeight = 0.3m;

    /// <summary>نص العرض: «79.0 (كفاءة 60 × ٣٠٪ · التزام 100 × ٤٠٪ · جودة 70 × ٣٠٪)» + ⚠ للمكوّن الافتراضي.</summary>
    public string Explain()
    {
        // مفيش سجل إنتاج ولا حضور: الرقم ده افتراضات المعادلة (٦٠/١٠٠/٧٠) مش أداء.
        // عرضه كرقم مؤكد بيخلي المستخدم ياخده كتقييم — فبنعرض «—» بدل رقم مش موجود.
        if (!HasData)
            return "— (مش مقاس الشهر ده: مفيش سجل إنتاج ولا حضور)";

        var parts = new List<string>();
        if (!EfficiencyEstimated) parts.Add($"كفاءة {Efficiency.ToString("N1", CultureInfo.InvariantCulture)} × {Pct(EfficiencyWeight)}");
        if (!PunctualityEstimated) parts.Add($"التزام {Punctuality.ToString("N1", CultureInfo.InvariantCulture)} × {Pct(PunctualityWeight)}");
        if (!QualityEstimated) parts.Add($"جودة {Quality.ToString("N1", CultureInfo.InvariantCulture)} × {Pct(QualityWeight)}");

        var measured = $"{Total.ToString("N1", CultureInfo.InvariantCulture)} ({string.Join(" · ", parts)})";
        return MeasuredComponents switch
        {
            3 => measured,
            0 => "— (مش مقاس الشهر ده: مفيش سجل إنتاج ولا حضور)",
            _ => measured + $" — محسوبة من {MeasuredComponents.ToString(CultureInfo.InvariantCulture)} من ٣ مكوّنات"
        };
    }

    private static string Pct(decimal value) => (value * 100m).ToString("N0", CultureInfo.InvariantCulture) + "٪";

    public static EvaluationScores Compute(IEnumerable<ProductionLog> logs,
        IReadOnlyDictionary<int, int> plannedByOrder, IEnumerable<Attendance> attendance)
    {
        var ownLogs = logs as IList<ProductionLog> ?? logs.ToList();
        var ownAttendance = attendance as IList<Attendance> ?? attendance.ToList();

        var good = ownLogs.Sum(l => l.QtyGood);
        var defect = ownLogs.Sum(l => l.QtyDefect);
        var quality = good + defect == 0 ? 70m : RoundingPolicy.Round(good * 100m / (good + defect), 2);

        var lateCount = ownAttendance.Count(a => a.LateMinutes > 0);
        var absences = ownAttendance.Count(a => a.Status == "absent");
        var punctuality = Math.Max(0m, 100m - lateCount * 5m - absences * 15m);

        // الكفاءة: المنتج ÷ المخطط للأوامر اللي اشتغل عليها فعلًا.
        var planned = ownLogs.Select(l => l.ProductionOrderId).Distinct()
            .Sum(orderId => plannedByOrder.TryGetValue(orderId, out var qty) ? Math.Max(0, qty) : 0);
        var efficiencyMeasured = planned > 0 && good > 0;
        var efficiency = efficiencyMeasured ? Math.Min(100m, RoundingPolicy.Round(good * 100m / planned, 2)) : 0m;
        var qualityMeasured = good + defect > 0;
        var punctualityMeasured = ownAttendance.Count > 0;

        // المكوّن اللي مش مقاس **مش موجود** — مش رقم افتراضي. الدرجة بتتحسب من المكوّنات الموجودة
        // بإعادة توزيع الأوزان عليها، وبيبان جنبها كام مكوّن دخل الحساب. رقم افتراضي (٦٠/٧٠)
        // بيتحوّل في عين المستخدم لتقييم، والتقييم بيروح للمسير.
        var parts = new List<(decimal Value, decimal Weight)>();
        if (efficiencyMeasured) parts.Add((efficiency, EfficiencyWeight));
        if (punctualityMeasured) parts.Add((punctuality, PunctualityWeight));
        if (qualityMeasured) parts.Add((quality, QualityWeight));

        var weightSum = parts.Sum(p => p.Weight);
        var total = weightSum <= 0m ? 0m : RoundingPolicy.Round(parts.Sum(p => p.Value * p.Weight) / weightSum, 2);
        var hasData = parts.Count > 0;
        return new EvaluationScores(efficiency, punctuality, quality, total,
            !efficiencyMeasured, !punctualityMeasured, !qualityMeasured, hasData, parts.Count);
    }
}

public sealed class EvaluationService
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;

    public EvaluationService(IAppDbContext db, ICurrentUser currentUser, IAuditWriter audit, IClock clock)
    {
        _db = db;
        _currentUser = currentUser;
        _audit = audit;
        _clock = clock;
    }

    /// <summary>تقييم شهري محسوب: كفاءة الإنتاج من الهالك، الالتزام من التأخير، والجودة من نسبة العيوب.</summary>
    public async Task<Result<IReadOnlyList<EvaluationRow>>> EvaluateMonthAsync(string month,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure<IReadOnlyList<EvaluationRow>>(new Error("hr.permission",
                "لا تملك صلاحية تقييم الموظفين"));

        if (!DateTime.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var start))
            return Result.Failure<IReadOnlyList<EvaluationRow>>(new Error("payroll.month",
                "الشهر يجب أن يكون بصيغة YYYY-MM"));

        var from = DateOnly.FromDateTime(start);
        var to = from.AddMonths(1).AddDays(-1);

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted && e.Status == "active")
            .ToListAsync(cancellationToken);
        var logs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.EmployeeId != null && l.WorkDate >= from && l.WorkDate <= to)
            .ToListAsync(cancellationToken);
        var attendance = await _db.Attendance.AsNoTracking()
            .Where(a => a.WorkDate >= from && a.WorkDate <= to).ToListAsync(cancellationToken);
        var logsByEmployee = logs.Where(l => l.EmployeeId is not null).ToLookup(l => l.EmployeeId!.Value);

        // الكمية المخططة للأوامر اللي فيها سجلات في الشهر — أساس حساب الكفاءة.
        var orderIds = logs.Select(l => l.ProductionOrderId).Distinct().ToList();
        var plannedByOrder = await _db.ProductionOrders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.Qty })
            .ToDictionaryAsync(o => o.Id, o => o.Qty, cancellationToken);
        var attendanceByEmployee = attendance.ToLookup(a => a.EmployeeId);

        // تقييمات الشهر الموجودة باستعلام واحد بدل استعلام لكل موظف.
        var existingEvaluations = (await _db.EmployeeEvaluations
                .Where(e => e.Period == month).ToListAsync(cancellationToken))
            .GroupBy(e => e.EmployeeId)
            .ToDictionary(g => g.Key, g => g.First());

        var changeTracker = (_db as Microsoft.EntityFrameworkCore.DbContext)?.ChangeTracker;
        var autoDetect = changeTracker?.AutoDetectChangesEnabled;
        if (changeTracker is not null) changeTracker.AutoDetectChangesEnabled = false;

        var rows = new List<EvaluationRow>();
        foreach (var employee in employees)
        {
            // مكوّنات التقييم من دالة واحدة مشتركة مع ملف الموظف — نفس الرقم في الشاشتين.
            var scores = EvaluationScores.Compute(logsByEmployee[employee.Id], plannedByOrder,
                attendanceByEmployee[employee.Id]);
            var efficiency = scores.Efficiency;
            var punctuality = scores.Punctuality;
            var quality = scores.Quality;
            var efficiencyEstimated = scores.EfficiencyEstimated;
            var qualityEstimated = scores.QualityEstimated;
            var punctualityEstimated = scores.PunctualityEstimated;
            var total = scores.Total;
            var hasData = scores.HasData;

            if (!existingEvaluations.TryGetValue(employee.Id, out var existing))
            {
                existing = new EmployeeEvaluation { EmployeeId = employee.Id, Period = month, CreatedAt = _clock.UtcNow };
                _db.EmployeeEvaluations.Add(existing);
                existingEvaluations[employee.Id] = existing;
            }

            existing.EfficiencyScore = RoundingPolicy.Round(efficiency, 2);
            existing.PunctualityScore = RoundingPolicy.Round(punctuality, 2);
            existing.QualityScore = quality;
            existing.TotalScore = total;
            existing.EvaluatedByUserId = _currentUser.UserId;

            rows.Add(new EvaluationRow(existing.Id, employee.Id, employee.FullName, month,
                existing.EfficiencyScore, existing.PunctualityScore, existing.QualityScore, existing.TotalScore,
                existing.Notes, hasData, efficiencyEstimated, qualityEstimated, punctualityEstimated));
        }

        if (changeTracker is not null && autoDetect is not null)
            changeTracker.AutoDetectChangesEnabled = autoDetect.Value;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("hr.evaluation.month", nameof(EmployeeEvaluation), month,
            newValueJson: $"count={rows.Count}", cancellationToken: cancellationToken);

        return Result.Success<IReadOnlyList<EvaluationRow>>(rows);
    }

    /// <summary>أفضل وأضعف ١٠ عمال في شهر — قرار المكافأة على رقم.</summary>
    public async Task<(IReadOnlyList<EvaluationRow> Top, IReadOnlyList<EvaluationRow> Bottom,
        IReadOnlyList<EvaluationRow> Insufficient)> TopAndBottomAsync(
        string month, int count = 10, CancellationToken cancellationToken = default)
    {
        // الكويري بيرجّع الحقول الخام بس، وبناء الصف في الذاكرة.
        // قاعدة عامة في المشروع: شجرة تعبير EF مش بتنفّذ C# — هي بتتحوّل لـSQL، فأي حاجة مش قابلة
        // للترجمة (وسيط اختياري، pattern matching، نداء دالة) بترفض وقت البناء (CS0854). الفصل ده
        // بيسيب كل قواعد C# العادية شغالة في بناء الصف، وأي منطق حسابي (زي «مقاس ولا لأ») بيتكتب
        // C# عادي مش بيتترجم لـSQL.
        var raw = await (
            from evaluation in _db.EmployeeEvaluations.AsNoTracking()
            join employee in _db.Employees on evaluation.EmployeeId equals employee.Id
            where evaluation.Period == month
            select new
            {
                evaluation.Id, evaluation.EmployeeId, employee.FullName, evaluation.Period,
                evaluation.EfficiencyScore, evaluation.PunctualityScore, evaluation.QualityScore,
                evaluation.TotalScore, evaluation.Notes
            }).ToListAsync(cancellationToken);

        var rows = raw.Select(r => new EvaluationRow(r.Id, r.EmployeeId, r.FullName, r.Period,
            r.EfficiencyScore, r.PunctualityScore, r.QualityScore, r.TotalScore, r.Notes, true)).ToList();

        // الترتيب بيستبعد اللي مالوش سجلات ولا حضور في الشهر: درجة ٧٩ الافتراضية بتخليه يظهر
        // في «أفضل ١٠» على حساب موظف شغال فعلًا. الرقم نفسه مايتغيّرش — الترتيب بس.
        var from = DateOnly.ParseExact(month + "-01", "yyyy-MM-dd");
        var to = from.AddMonths(1).AddDays(-1);
        var workedIds = (await _db.ProductionLogs.AsNoTracking()
                .Where(l => l.EmployeeId != null && l.WorkDate >= from && l.WorkDate <= to)
                .Select(l => l.EmployeeId!.Value)
                .Distinct()
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var attendedIds = (await _db.Attendance.AsNoTracking()
                .Where(a => a.WorkDate >= from && a.WorkDate <= to)
                .Select(a => a.EmployeeId)
                .Distinct()
                .ToListAsync(cancellationToken))
            .ToHashSet();

        // «مقاس» = سجلات إنتاج (كفاءة وجودة) + حضور (التزام). موظف عنده حضور بس مفيش ليه
        // كفاءة ولا جودة (مش ٦٠/٧٠ افتراضي)، فدرجته محسوبة من مكوّن واحد بس — مش قياس كامل،
        // وماينفعش تترتب في «أفضل ١٠» ضد رقم متقاس على ٣ مكوّنات.
        var measuredIds = workedIds.Where(attendedIds.Contains).ToHashSet();
        // الترتيب بات Tie-break كامل (الدرجة ثم الاسم ثم الرقم): من غيره ترتيب المتساويين
        // بيتغيّر بين تشغيل وتشغيل، والاسم بيطلع في «أفضل» مرة و«أضعف» مرة.
        var measured = rows.Where(r => measuredIds.Contains(r.EmployeeId))
            .OrderByDescending(r => r.Total)
            .ThenBy(r => r.EmployeeName, StringComparer.CurrentCulture)
            .ThenBy(r => r.EmployeeId)
            .ToList();
        var insufficient = rows.Where(r => !measuredIds.Contains(r.EmployeeId))
            .OrderByDescending(r => r.Total)
            .ThenBy(r => r.EmployeeName, StringComparer.CurrentCulture)
            .ThenBy(r => r.EmployeeId)
            .ToList();

        var top = measured.Take(count).ToList();
        // «أقل ١٠» كان `measured.Reverse().Take(count)` — يعني نفس القايمة مقلوبة، فبـ١١ موظف
        // بيطلع ٩ أسماء في القايمتين. الأسوأ قايمة مستقلة، وبلا أي اسم موجود في «الأفضل».
        var topIds = top.Select(r => r.EmployeeId).ToHashSet();
        var bottom = measured.Where(r => !topIds.Contains(r.EmployeeId))
            .OrderBy(r => r.Total)
            .ThenBy(r => r.EmployeeName, StringComparer.CurrentCulture)
            .ThenBy(r => r.EmployeeId)
            .Take(count)
            .ToList();

        return (top, bottom, insufficient.Take(count).ToList());
    }

    /// <summary>ربط التقييم بالمكافأة: الموظف اللي عدّى الحد بيترشح لمكافأة (مقترح للمراجعة).</summary>
    public async Task<Result<IReadOnlyList<ProposedAdjustment>>> SuggestBonusesAsync(string month, decimal threshold,
        decimal bonusAmount, CancellationToken cancellationToken = default)
    {
        var rows = await _db.EmployeeEvaluations.AsNoTracking()
            // مقارنة بالفرق: SQLite بيخزّن decimal كنص، فـ«TotalScore >= threshold» بتقارن نص بنص.
            .Where(e => e.Period == month && e.TotalScore - threshold >= 0m).ToListAsync(cancellationToken);
        var employees = await _db.Employees.AsNoTracking()
            .ToDictionaryAsync(e => e.Id, e => e.FullName, cancellationToken);

        var last = DateOnly.ParseExact(month + "-01", "yyyy-MM-dd");
        var effective = last.AddMonths(1).AddDays(-1);

        return Result.Success<IReadOnlyList<ProposedAdjustment>>(rows
            .Select(r => new ProposedAdjustment(r.EmployeeId, employees.GetValueOrDefault(r.EmployeeId, "—"),
                "مكافأة تقييم الأداء", "bonus", RoundingPolicy.Money(bonusAmount),
                $"تقييم {month}: {(r.TotalScore).ToString("N1", CultureInfo.InvariantCulture)} ≥ {(threshold).ToString("N1", CultureInfo.InvariantCulture)}", effective))
            .ToList());
    }
}

/// <summary>
/// تنبيه الصباح (بند ١٥٠): مين غايب النهاردة، مين متأخر، مين نسي يبصم انصراف،
/// مين عليه عهدة متأخرة، وعقود قربت تنتهي — قبل بداية الوردية.
/// </summary>
public sealed class HrAlertsService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly ContractService _contracts;

    public HrAlertsService(IAppDbContext db, IClock clock, ContractService contracts)
    {
        _db = db;
        _clock = clock;
        _contracts = contracts;
    }

    public async Task<DailyHrAlert> DailyAsync(DateOnly? date = null, CancellationToken cancellationToken = default)
    {
        var day = date ?? _clock.Today;

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted && e.Status == "active")
            .Select(e => new { e.Id, e.FullName }).ToListAsync(cancellationToken);
        var names = employees.ToDictionary(e => e.Id, e => e.FullName);

        var attendance = await _db.Attendance.AsNoTracking().Where(a => a.WorkDate == day)
            .ToListAsync(cancellationToken);

        var absent = employees
            .Where(e => attendance.All(a => a.EmployeeId != e.Id || a.Status == "absent"))
            .Select(e => e.FullName).ToList();

        var late = attendance.Where(a => a.LateMinutes > 0)
            .Select(a => $"{names.GetValueOrDefault(a.EmployeeId, "—")} ({a.LateMinutes} دقيقة)")
            .ToList();

        var missingCheckout = attendance.Where(a => a.CheckIn is not null && a.CheckOut is null)
            .Select(a => names.GetValueOrDefault(a.EmployeeId, "—")).ToList();

        var overdueFrom = day.AddDays(-30);
        var custody = await _db.WorkshopCustodies.AsNoTracking()
            .Where(c => c.Status == "open" && c.IssueDate <= overdueFrom)
            .Select(c => $"{c.CustodianName} ({c.CustodyNumber} من {c.IssueDate:dd/MM/yyyy})")
            .ToListAsync(cancellationToken);

        var expiring = (await _contracts.ExpiringAsync(null, cancellationToken))
            .Select(c => $"{c.EmployeeName} ({c.EndDate:dd/MM/yyyy})").ToList();

        return new DailyHrAlert(day, absent, late, custody, missingCheckout, expiring);
    }
}

/// <summary>
/// تكلفة العمالة الحقيقية لكل قسم (بند ١٥١): أجور + إضافي + تأمينات ÷ ساعات الإنتاج،
/// وبتتغذى محرك التكلفة بدل رقم ثابت.
/// </summary>
public sealed class LabourCostService : IDepartmentLabourProvider
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public LabourCostService(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<IReadOnlyList<DepartmentLabourCost>> MonthlyAsync(string month,
        CancellationToken cancellationToken = default)
    {
        var start = DateOnly.ParseExact(month + "-01", "yyyy-MM-dd");
        var end = start.AddMonths(1).AddDays(-1);

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted)
            .Select(e => new { e.Id, e.Department, e.BaseSalaryOrRate, e.PayType }).ToListAsync(cancellationToken);
        var lines = await (
            from line in _db.PayrollLines.AsNoTracking()
            join run in _db.PayrollRuns.AsNoTracking() on line.PayrollRunId equals run.Id
            where run.Month == month
            select line).ToListAsync(cancellationToken);
        var logs = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.WorkDate >= start && l.WorkDate <= end)
            .ToListAsync(cancellationToken);

        var rows = new List<DepartmentLabourCost>();
        foreach (var department in employees.Select(e => e.Department).Distinct())
        {
            var employeeIds = employees.Where(e => e.Department == department).Select(e => e.Id).ToList();
            var ownLines = lines.Where(l => employeeIds.Contains(l.EmployeeId)).ToList();

            var wages = RoundingPolicy.Money(ownLines.Sum(l => l.BaseAmount + l.PieceworkAmount
                                                             + l.AllowanceAmount + l.BonusAmount));
            var overtime = RoundingPolicy.Money(ownLines.Sum(l => l.OvertimeAmount));
            var insurance = RoundingPolicy.Money(ownLines.Sum(l => l.EmployeeInsuranceAmount
                                                                + l.EmployerInsuranceAmount));

            var hours = RoundingPolicy.Round(logs.Where(l => l.EmployeeId != null
                                                            && employeeIds.Contains(l.EmployeeId.Value))
                .Sum(l => (decimal)l.MinutesWorked) / 60m, 2);

            var total = RoundingPolicy.Money(wages + overtime + insurance);
            rows.Add(new DepartmentLabourCost(string.IsNullOrWhiteSpace(department) ? "بدون قسم" : department,
                wages, overtime, insurance, total, hours,
                hours > 0m ? RoundingPolicy.Money(total / hours) : 0m, employeeIds.Count));
        }

        return rows.OrderByDescending(r => r.TotalCost).ToList();
    }

    /// <summary>تكلفة ساعة العمالة في قسم — الرقم اللي محرك التكلفة بيستخدمه بدل الثابت.</summary>
    public async Task<decimal> HourlyRateAsync(string department, string month,
        CancellationToken cancellationToken = default)
    {
        var rows = await MonthlyAsync(month, cancellationToken);
        return rows.FirstOrDefault(r => r.Department == department)?.CostPerHour ?? 0m;
    }

    /// <summary>
    /// تكلفة العمالة للقطعة: ساعات العمالة الفعلية × تكلفة الساعة ÷ عدد القطع،
    /// وبتتغذى حاسبة التكلفة بدل الرقم الثابت ٣.٥ (بند ١٥١).
    /// </summary>
    public async Task<decimal> PieceLabourAsync(string department, string month, CancellationToken cancellationToken = default)
    {
        var start = DateOnly.ParseExact(month + "-01", "yyyy-MM-dd");
        var end = start.AddMonths(1).AddDays(-1);

        var rows = await MonthlyAsync(month, cancellationToken);
        var row = rows.FirstOrDefault(r => r.Department == department);
        if (row is null || row.CostPerHour <= 0m) return 0m;

        var employeeIds = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && e.Department == department).Select(e => e.Id).ToListAsync(cancellationToken);

        var minutes = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.EmployeeId != null && employeeIds.Contains(l.EmployeeId.Value)
                        && l.WorkDate >= start && l.WorkDate <= end)
            .SumAsync(l => (decimal?)l.MinutesWorked, cancellationToken) ?? 0m;

        var pieces = await _db.ProductionLogs.AsNoTracking()
            .Where(l => l.EmployeeId != null && employeeIds.Contains(l.EmployeeId.Value)
                        && l.WorkDate >= start && l.WorkDate <= end)
            .SumAsync(l => (decimal?)l.QtyGood, cancellationToken) ?? 0m;

        if (minutes <= 0m || pieces <= 0m) return 0m;

        var labourCost = RoundingPolicy.Money(row.CostPerHour * minutes / 60m);
        return RoundingPolicy.Money(labourCost / pieces);
    }

    /// <summary>
    /// اقتراح تكلفة العمالة للقطعة لحاسبة السلك سكرين: من القسم المحدد في الإعدادات،
    /// ولو مفيش بيانات كفاية بيرجع القيمة الاحتياطية اللي المستخدم بيحددها.
    /// </summary>
    public async Task<(decimal CostPerPiece, decimal HourlyRate, string Source)> SuggestPieceLabourAsync(
        decimal fallbackPerPiece, CancellationToken cancellationToken = default)
    {
        var settings = new SettingsService(_db);
        var department = await settings.GetAsync(AllamErp.Shared.SettingKeys.LabourDepartment, cancellationToken)
                         ?? "طباعة";
        var month = $"{_clock.Today.Year}-{_clock.Today.Month:00}";

        var hourly = await HourlyRateAsync(department, month, cancellationToken);
        var piece = await PieceLabourAsync(department, month, cancellationToken);

        if (piece > 0m)
            return (piece, hourly, $"من تكلفة العمالة الفعلية لقسم {department} ({month})");

        return (fallbackPerPiece, hourly,
            $"مفيش ساعات إنتاج مسجلة لقسم {department} في {month} — القيمة الافتراضية مستخدمة");
    }

    /// <summary>
    /// عمالة كل قسم على مدى فترة، بمفاتيح العقد: بيلمّ شهور الفترة من نفس حساب
    /// <see cref="MonthlyAsync"/> (مفيش حساب عمالة تاني)، وبيحوّل اسم القسم لمفتاح القسم،
    /// فسطر القسم في تقرير الأرباح بياخد نفس رقم شاشة العمالة. عدد العمال بياخد أكبر رقم في
    /// الفترة مش مجموع الشهور — العامل الواحد مايتعدّش مرتين.
    /// </summary>
    public async Task<Result<IReadOnlyList<DepartmentLabourLine>>> GetLabourAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        if (toDate < fromDate)
            return Result.Failure<IReadOnlyList<DepartmentLabourLine>>(
                new Error("hr.labour.range", "نهاية الفترة قبل بدايتها"));

        var buckets = new Dictionary<string, (decimal Wages, decimal Overtime, decimal Insurance,
            decimal Total, decimal Hours)>(StringComparer.Ordinal);
        var months = new List<string>();

        for (var month = new DateOnly(fromDate.Year, fromDate.Month, 1); month <= toDate; month = month.AddMonths(1))
        {
            var monthKey = $"{month.Year:D4}-{month.Month:D2}";
            months.Add(monthKey);

            var rows = await MonthlyAsync(monthKey, cancellationToken);
            foreach (var row in rows)
            {
                var departmentKey = Departments.KeyFor(row.Department);
                buckets.TryGetValue(departmentKey, out var accumulated);
                buckets[departmentKey] = (
                    accumulated.Wages + row.Wages,
                    accumulated.Overtime + row.Overtime,
                    accumulated.Insurance + row.Insurance,
                    accumulated.Total + row.TotalCost,
                    accumulated.Hours + row.ProductionHours);
            }
        }

        // عدد العمال = عمال مختلفين فعلاً على الفترة: عامل اشتغل شهرين بيتعدّ مرة،
        // وعاملين على شهرين مختلفين بيتعدّوا اتنين.
        var employeeDepartments = await _db.Employees.AsNoTracking()
            .Select(e => new { e.Id, e.Department }).ToListAsync(cancellationToken);
        var payrollEmployees = await (
            from line in _db.PayrollLines.AsNoTracking()
            join run in _db.PayrollRuns.AsNoTracking() on line.PayrollRunId equals run.Id
            where months.Contains(run.Month)
            select line.EmployeeId).Distinct().ToListAsync(cancellationToken);

        var headcount = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        foreach (var employeeId in payrollEmployees)
        {
            var department = employeeDepartments.FirstOrDefault(e => e.Id == employeeId)?.Department;
            var departmentKey = Departments.KeyFor(department);
            if (!headcount.TryGetValue(departmentKey, out var set))
            {
                set = new HashSet<int>();
                headcount[departmentKey] = set;
            }

            set.Add(employeeId);
        }

        var lines = buckets
            .Select(pair =>
            {
                var hours = RoundingPolicy.Round(pair.Value.Hours, 2);
                var total = RoundingPolicy.Money(pair.Value.Total);
                return new DepartmentLabourLine(
                    pair.Key,
                    Departments.TitleAr(pair.Key),
                    RoundingPolicy.Money(pair.Value.Wages),
                    RoundingPolicy.Money(pair.Value.Overtime),
                    RoundingPolicy.Money(pair.Value.Insurance),
                    total,
                    hours,
                    hours > 0m ? RoundingPolicy.Money(total / hours) : 0m,
                    headcount.TryGetValue(pair.Key, out var people) ? people.Count : 0);
            })
            .OrderByDescending(line => line.TotalLabour)
            .ToList();

        return Result.Success<IReadOnlyList<DepartmentLabourLine>>(lines);
    }
}
