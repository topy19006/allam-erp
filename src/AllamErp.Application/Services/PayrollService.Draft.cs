using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>نتيجة الاحتساب المبدئي: المسودة وعدد الموظفين والصافي.</summary>
public sealed record PayrollDraftResult(PayrollRun Run, int Employees, decimal TotalNet,
    IReadOnlyList<string> SkippedEmployees, int NoRecordDays);

/// <summary>سطر محسوب قبل الحفظ: السطر نفسه + سجلات الإنتاج والسلفة اللي اتحسب عليها.</summary>
/// <summary>موظف شغال ومش في المسير — الاسم وتاريخ التعيين بس، للعرض.</summary>
public sealed record NotInRunEmployee(string Name, DateOnly HireDate);

internal sealed record ComputedPayrollLine(Employee Employee, PayrollLine Line,
    IReadOnlyList<ProductionLog> Logs, Loan? Loan, LoanInstallment? DueInstallment);

/// <summary>حساب شهر كامل قبل أي كتابة: السطور والإجماليات وعدد السجلات المربوطة.</summary>
internal sealed record PayrollComputation(DateOnly Start, DateOnly End, int MonthDays,
    IReadOnlyList<ComputedPayrollLine> Lines, int LinkedLogs,
    IReadOnlyList<string> Skipped = null!, int NoRecordDays = 0,
    decimal InsuranceIncrease = 0m, decimal InsuranceIncreaseRate = 0m);

/// <summary>
/// دورة حياة المسير: احتساب مبدئي (مسودة للمراجعة) ← اعتماد (بيرحّل القيد ويقفل الشهر).
/// الاحتساب المبدئي مش بيكتب أي قيد ولا بيخصم أي سلفة — كل الآثار المالية بتحصل في الاعتماد،
/// فالمراجعة بتشوف نفس الأرقام اللي هتترحّل بالحرف.
/// </summary>
public sealed partial class PayrollService
{
    /// <summary>
    /// موظفين شغالين (نشط أو إجازة) ومش موجودين في مسير معيّن — اتعيّنوا بعد ما المسودة اتحسبت.
    /// المسير مش بيضمهم أوتوماتيك: الشاشة بتلفت النظر ليهم، والقرار للمحاسب.
    /// </summary>
    public async Task<IReadOnlyList<NotInRunEmployee>> EmployeesNotInRunAsync(int payrollRunId,
        CancellationToken cancellationToken = default)
    {
        var inRun = await _db.PayrollLines.AsNoTracking()
            .Where(l => l.PayrollRunId == payrollRunId)
            .Select(l => l.EmployeeId)
            .ToListAsync(cancellationToken);
        var ids = inRun.ToHashSet();

        var missing = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && (e.Status == "active" || e.Status == "leave") && !ids.Contains(e.Id))
            .OrderBy(e => e.HireDate).ThenBy(e => e.Code)
            .Select(e => new NotInRunEmployee(e.FullName, e.HireDate))
            .ToListAsync(cancellationToken);
        return missing;
    }

    /// <summary>اختيار الأيام اللي ملهاش سجل حضور: بدون خصم (افتراضي)، تخصم كغياب، أو تحسبها حضور.</summary>
    public const string NoRecordLeave = "leave";
    public const string NoRecordAbsent = "absent";
    public const string NoRecordPresent = "present";

    /// <summary>المستخدم لسه ما اختارش — الاعتماد بيقف ويطلب الاختيار.</summary>
    public const string NoRecordAsk = "ask";

    private const string NoRecordPolicyKeyPrefix = "Payroll.NoRecordPolicy.";

    public static string? NormalizeNoRecordPolicy(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        NoRecordAbsent => NoRecordAbsent,
        NoRecordPresent => NoRecordPresent,
        NoRecordLeave => NoRecordLeave,
        NoRecordAsk or null or "" => null,
        _ => null
    };

    /// <summary>«YYYY-MM» → أول يوم في الشهر.</summary>
    public static bool TryParseMonth(string month, out DateOnly start)
    {
        start = default;
        if (!DateTime.TryParseExact(month + "-01", "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var monthStart))
            return false;

        start = DateOnly.FromDateTime(monthStart);
        return true;
    }

    /// <summary>«YYYY-MM» → آخر يوم في الشهر.</summary>
    public static DateOnly MonthEnd(DateOnly start) => start.AddMonths(1).AddDays(-1);

    /// <summary>
    /// أيام العمل الفعلية في الشهر = أيام الشهر ناقص يوم الراحة الأسبوعية (HR.WeekendDay من الإعدادات،
    /// الافتراضي الجمعة). أساس «أيام العمل» في خصم الغياب كان بياخد صفر، والـPolicy بترجع لأيام الشهر
    /// كلها ساعتها — يعني الأساس ده كان بيطلع نفس «أيام الشهر» بالظبط.
    /// </summary>
    public async Task<int> WorkingDaysInMonthAsync(DateOnly start, DateOnly end,
        CancellationToken cancellationToken = default)
    {
        var raw = _settings is null ? null : await _settings.GetAsync(SettingKeys.WeekendDay, cancellationToken);
        var weekendDay = int.TryParse(raw, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed is >= 0 and <= 6
            ? parsed
            : 5;

        var working = 0;
        for (var day = start; day <= end; day = day.AddDays(1))
            if ((int)day.DayOfWeek != weekendDay) working++;

        return Math.Max(1, working);
    }

    /// <summary>
    /// قاموس أسس خصم الغياب: شاشة الإعدادات بتحفظ daily/hourly/none، وشاشة المسير بتحفظ
    /// fixed_26_days/fixed_30_days/calendar_days/working_days/no_deduction. الاتنين بيتقروا هنا
    /// بقيمة واحدة، وأي قيمة مش معروفة بترجع null — المسير بيفشل برسالة واضحة بدل ما يرجّع لأيام الشهر.
    /// </summary>
    public static string? NormalizeAbsenceBasis(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        return raw.Trim().ToLowerInvariant() switch
        {
            PayrollPolicy.Fixed26Days or "26" or "26_days" or "fixed26" => PayrollPolicy.Fixed26Days,
            PayrollPolicy.Fixed30Days or "30" or "30_days" or "fixed30" => PayrollPolicy.Fixed30Days,
            PayrollPolicy.CalendarDays or "calendar" or "daily" => PayrollPolicy.CalendarDays,
            PayrollPolicy.WorkingDays or "working" or "work_days" => PayrollPolicy.WorkingDays,
            PayrollPolicy.NoDeduction or "none" or "no" => PayrollPolicy.NoDeduction,
            _ => null
        };
    }

    /// <summary>
    /// الأساس اللي المسير بيمشي عليه: اللي المستخدم اختاره في الشاشة، ولو مش محدد بيقرا
    /// الإعداد المحفوظ (HR.AbsenceDeductionBasis) — والقيمة اللي المحرك مش فاهمها بترجع فشل.
    /// </summary>
    public async Task<Result<string>> ResolveAbsenceBasisAsync(string? requested,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeAbsenceBasis(requested);
        if (normalized is not null) return Result.Success(normalized);

        var stored = _settings is null
            ? null
            : await _settings.GetAsync(AdminSettingKeys.AbsenceDeductionBasis, cancellationToken);
        normalized = NormalizeAbsenceBasis(stored);
        if (normalized is not null) return Result.Success(normalized);

        // مفيش إعداد محفوظ: الافتراضي ٢٦ يوم (طلب محمد) — والأساس بيتغيّر من الإعدادات
        // (HR.AbsenceDeductionBasis) لـ٣٠ يوم أو أيام الشهر أو أيام العمل أو بدون خصم.
        if (string.IsNullOrWhiteSpace(stored))
            return Result.Success(AllamErp.Domain.Calculators.PayrollPolicy.Fixed26Days);

        return Result.Failure<string>(new Error("payroll.absence.basis",
            $"أساس خصم الغياب المحفوظ في الإعدادات («{stored}») مش معروف للمسير — " +
            "اختار 26 يوم أو 30 يوم أو أيام الشهر أو أيام العمل من شاشة تشغيل الرواتب"));
    }

    /// <summary>
    /// احتساب مبدئي للمراجعة: بيكتب سطور المسير كمسودة من غير قيد ومن غير خصم سلف،
    /// ولو فيه مسودة قديمة للشهر بتتبدل بأحدث الأرقام.
    /// </summary>
    public async Task<Result<PayrollDraftResult>> DraftAsync(string month,
        string? absenceBasis = null,
        string? noRecordPolicy = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
            return Result.Failure<PayrollDraftResult>(new Error("payroll.permission",
                "تشغيل الرواتب محتاج صلاحية تعديل على قسم الرواتب"));

        if (!TryParseMonth(month, out var start))
            return Result.Failure<PayrollDraftResult>(new Error("payroll.month",
                "الشهر يجب أن يكون بصيغة YYYY-MM"));

        var basis = await ResolveAbsenceBasisAsync(absenceBasis, cancellationToken);
        if (basis.IsFailure) return Result.Failure<PayrollDraftResult>(basis.Error);
        absenceBasis = basis.Value;

        var existing = await _db.PayrollRuns.Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Month == month, cancellationToken);
        if (existing is not null && existing.Status != "draft")
            return Result.Failure<PayrollDraftResult>(new Error("payroll.exists",
                existing.Status == "locked" || existing.LockedAt is not null
                    ? "المسير معتمد ومقفول — افتح الشهر الأول قبل إعادة الاحتساب"
                    : "تم احتساب هذا الشهر بالفعل"));

        var policy = NormalizeNoRecordPolicy(noRecordPolicy) ?? NoRecordLeave;
        var computation = await BuildComputationAsync(month, start, absenceBasis, policy, cancellationToken);
        if (computation.IsFailure) return Result.Failure<PayrollDraftResult>(computation.Error);

        var built = computation.Value!;
        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        if (existing is not null)
        {
            // السطور الأول: المسير مرتبط بيها ارتباط مطلوب، فحذف المسير لوحده بيرمي
            // «العلاقة اتقطعت» وإعادة الاحتساب كانت بتفشل على أي شهر ليه مسودة قديمة.
            if (existing.Lines.Count > 0) _db.PayrollLines.RemoveRange(existing.Lines);
            _db.PayrollRuns.Remove(existing);
            await _db.SaveChangesAsync(cancellationToken);
        }

        var run = NewRun(month, built, _clock.UtcNow, "draft");
        _db.PayrollRuns.Add(run);
        await _db.SaveChangesAsync(cancellationToken);

        // ربط سجلات الإنتاج بالسطور بعد الحفظ (الربط محتاج رقم السطر). من غير الربط ده الاعتماد
        // بيرفض المسودة بحجة «سجل إنتاج اتسجل بعد الاحتساب» — يعني أي شهر فيه إنتاج مش بيتعتمد
        // خالص من شاشة المسير — وسجل الإنتاج يفضل «غير مدفوع» ويتدفع تاني في مسير جاي.
        LinkProductionLogs(built);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("payroll.draft", nameof(PayrollRun), run.Id.ToString(),
            newValueJson: $"month={month};employees={run.Lines.Count};gross={run.GrossTotal};net={run.TotalNet}",
            cancellationToken: cancellationToken);

        // بنسجّل الاختيار مع المسودة عشان الاعتماد يتأكد إن الأرقام اللي المراجع شافها هي نفسها.
        if (_settings is not null)
        {
            await _settings.SetAsync(NoRecordPolicyKeyPrefix + run.Id, policy, cancellationToken);
            // بصمة الإعدادات اللي المسير ده اتحسب بيها — الشاشة بتقارنها بالحالية وتقول «قديم» لو اختلفت.
            await _settings.SetAsync(RuleStampKeyPrefix + run.Id, await RuleStampAsync(cancellationToken),
                cancellationToken);
        }

        return Result.Success(new PayrollDraftResult(run, run.Lines.Count, run.TotalNet,
            built.Skipped ?? Array.Empty<string>(), built.NoRecordDays));
    }

    /// <summary>
    /// اعتماد المسودة: بيخصم أقساط السلف، بيربط سجلات الإنتاج، بيرحّل قيد المسير،
    /// وبيقفل الشهر. مفيش أي تعديل بعد كده غير بفتح الشهر من جديد.
    /// </summary>
    public async Task<Result<PayrollResult>> ApproveAsync(int payrollRunId,
        string? noRecordPolicy = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
            return Result.Failure<PayrollResult>(new Error("payroll.permission",
                "اعتماد المسير محتاج صلاحية تعديل على قسم الرواتب"));

        var run = await _db.PayrollRuns.Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == payrollRunId, cancellationToken);
        if (run is null) return Result.Failure<PayrollResult>(new Error("payroll.missing", "المسير غير موجود"));

        if (run.Status == "locked" || run.LockedAt is not null)
            return Result.Failure<PayrollResult>(new Error("payroll.locked", "المسير معتمد ومقفول بالفعل"));

        if (run.JournalEntryId is not null)
            return Result.Failure<PayrollResult>(new Error("payroll.posted",
                "المسير مرحّل بقيد بالفعل — عكس القيد الأول"));

        if (run.Lines.Count == 0)
            return Result.Failure<PayrollResult>(new Error("payroll.empty",
                "المسير فاضي — احتسب الشهر الأول"));

        if (!TryParseMonth(run.Month, out var start))
            return Result.Failure<PayrollResult>(new Error("payroll.month", "شهر المسير غير صحيح"));

        var end = MonthEnd(start);

        // الأيام اللي ملهاش سجل حضور: مفيش خصم تلقائي — لازم اختيار صريح وقت الاعتماد،
        // والأرقام لازم تكون هي اللي اتحسبت في المسودة (وإلا يتعمل احتساب جديد بالاختيار ده).
        var noRecordDays = await NoRecordDaysAsync(start, end, cancellationToken);
        if (noRecordDays > 0)
        {
            var requested = NormalizeNoRecordPolicy(noRecordPolicy);
            if (requested is null)
                return Result.Failure<PayrollResult>(new Error("payroll.norecord.choice",
                    $"في {noRecordDays} يوم من غير سجل حضور لموظفين شهريين. اختار: تخصمهم كغياب، ولا تحسبهم حضور؟ " +
                    "مفيش خصم تلقائي."));

            var stored = _settings is null
                ? NoRecordLeave
                : NormalizeNoRecordPolicy(await _settings.GetAsync(NoRecordPolicyKeyPrefix + run.Id, cancellationToken))
                  ?? NoRecordLeave;
            if (requested != stored)
                return Result.Failure<PayrollResult>(new Error("payroll.norecord.stale",
                    "الاختيار ده مختلف عن اللي المسودة اتحسبت بيه — أعد الاحتساب بالاختيار الجديد قبل الاعتماد"));
        }

        // سجلات إنتاج اتسجلت بعد الاحتساب: أرقام المسودة بقت ناقصة، والاعتماد بيدفع ناقص.
        var freshLogs = await _db.ProductionLogs.CountAsync(l => l.EmployeeId != null && l.PayrollLineId == null
            && l.WorkDate >= start && l.WorkDate <= end, cancellationToken);
        if (freshLogs > 0)
            return Result.Failure<PayrollResult>(new Error("payroll.stale.logs",
                $"في {freshLogs} سجل إنتاج اتسجل بعد الاحتساب — أعد الاحتساب قبل الاعتماد"));

        // السلف: لو قسط اتغير أو اتضاف بعد الاحتساب، الخصم اللي في المسودة مش هو الصح.
        var drift = await LoanDriftAsync(run, end, cancellationToken);
        if (drift is not null)
            return Result.Failure<PayrollResult>(new Error("payroll.stale.loans", drift));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        await ApplyApprovedLoansAsync(run, end, cancellationToken);
        await ApplyPenaltyDeductionsAsync(run, end, cancellationToken);

        var logs = await _db.ProductionLogs
            .Where(l => l.EmployeeId != null && l.PayrollLineId == null
                        && l.WorkDate >= start && l.WorkDate <= end)
            .ToListAsync(cancellationToken);
        foreach (var log in logs)
        {
            var line = run.Lines.FirstOrDefault(l => l.EmployeeId == log.EmployeeId);
            if (line is not null) log.PayrollLineId = line.Id;
        }

        // نفس الزيادة بتتحسب من سطور المسير عشان سطر القيد يفضل ظاهر وقت الاعتماد كمان.
        var approvePolicy = await PolicyAsync(cancellationToken, start.Year);
        var (approveIncreaseEnabled, approveRate, approveMonth) =
            await InsuranceAnnualIncreaseSettingsAsync(cancellationToken);
        var approveIncrease = approveIncreaseEnabled && start.Month == approveMonth
            ? InsuranceAnnualIncreaseAmount(run.Lines.ToList(), approvePolicy, approveRate)
            : 0m;

        var posted = await PostPayrollEntryAsync(run, end, cancellationToken, approveIncrease);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<PayrollResult>(posted.Error);
        }

        // العلامة بتتحط **هنا**، بعد ما القيد اترحّل: الفلوس اتحركت. لو حطيناها عند اعتماد المسودة،
        // مسودة اتلغت بعد كده كانت هتفضل معلّمة «مدفوعة» والموظف يخسر مكافأته.
        var paidBonuses = await _db.EmployeeAdjustments
            .Where(a => a.Status == "approved" && a.Kind == "bonus" && a.EffectiveDate <= end
                        && a.PayrollRunId == null)
            .ToListAsync(cancellationToken);
        foreach (var bonus in paidBonuses)
        {
            bonus.PayrollRunId = run.Id;
            bonus.PayrollLineId = run.Lines.FirstOrDefault(l => l.EmployeeId == bonus.EmployeeId)?.Id;
        }

        run.JournalEntryId = posted.Value?.Id;
        run.Status = "locked";
        run.LockedAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("payroll.approve", nameof(PayrollRun), run.Id.ToString(),
            newValueJson: $"month={run.Month};gross={run.GrossTotal};tax={run.IncomeTaxTotal};" +
                          $"insurance={run.SocialInsuranceTotal};net={run.TotalNet};logs={logs.Count};" +
                          $"journal={run.JournalEntryId}",
            cancellationToken: cancellationToken);

        return Result.Success(new PayrollResult(run, run.Lines.Count, logs.Count, run.TotalNet));
    }

    /// <summary>حذف مسودة خالصة (لسه ما اترحّلش ولا اتقفلت) عشان الشهر يترجع فاضي.</summary>
    public async Task<Result> DiscardDraftAsync(int payrollRunId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Delete))
            return Result.Failure(new Error("payroll.permission",
                "حذف المسودة محتاج صلاحية حذف على قسم الرواتب"));

        var run = await _db.PayrollRuns.Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == payrollRunId, cancellationToken);
        if (run is null) return Result.Failure(new Error("payroll.missing", "المسير غير موجود"));

        if (run.Status != "draft" || run.JournalEntryId is not null || run.LockedAt is not null)
            return Result.Failure(new Error("payroll.notdraft",
                "المسير ده مش مسودة — المسودات بس هي اللي بتتحذف"));

        // السطور الأول: العلاقة مطلوبة، فحذف المسير لوحده بيرمي «العلاقة اتقطعت» وحذف المسودة يفشل.
        if (run.Lines.Count > 0) _db.PayrollLines.RemoveRange(run.Lines);
        _db.PayrollRuns.Remove(run);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("payroll.discard", nameof(PayrollRun), run.Id.ToString(),
            oldValueJson: $"month={run.Month};net={run.TotalNet}", reason: "حذف مسودة المسير",
            cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>
    /// فتح شهر مقفول: محتاج صلاحية تعديل وسبب مكتوب بيتسجل. المسير اللي عليه قيد مرحّل
    /// مابيتفتحش من هنا — القيد لازم يتعكس الأول عشان ما يبقاش فيه قيد بلا مسير.
    /// </summary>
    public async Task<Result> UnlockAsync(int payrollRunId, string reason,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
            return Result.Failure(new Error("payroll.permission",
                "فتح شهر مقفول محتاج صلاحية تعديل على قسم الرواتب"));

        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure(new Error("payroll.unlock.reason",
                "اكتب سبب فتح الشهر — بيتسجل في سجل التغييرات"));

        var run = await _db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == payrollRunId, cancellationToken);
        if (run is null) return Result.Failure(new Error("payroll.missing", "المسير غير موجود"));
        if (run.Status != "locked" && run.LockedAt is null)
            return Result.Failure(new Error("payroll.notlocked", "المسير مش مقفول"));

        if (run.JournalEntryId is not null)
            return Result.Failure(new Error("payroll.unlock.posted",
                "المسير مرحّل بقيد — اعكس القيد من شاشة القيود الأول وبعدها افتح الشهر"));

        run.Status = "draft";
        run.LockedAt = null;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("payroll.unlock", nameof(PayrollRun), run.Id.ToString(),
            oldValueJson: "locked", newValueJson: "draft", reason: reason.Trim(),
            cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>
    /// إجمالي الأيام اللي ملهاش سجل حضور لموظفين شهريين في الشهر — بترجع ٠ لو مفيش.
    /// </summary>
    public async Task<int> NoRecordDaysAsync(DateOnly start, DateOnly end, CancellationToken cancellationToken = default)
    {
        var employees = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && e.Status == "active" && e.PayType == "monthly")
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);
        if (employees.Count == 0) return 0;

        var attendance = await _db.Attendance.AsNoTracking()
            .Where(a => a.WorkDate >= start && a.WorkDate <= end && employees.Contains(a.EmployeeId))
            .Select(a => new { a.EmployeeId, a.WorkDate })
            .ToListAsync(cancellationToken);

        var weekendRaw = _settings is null ? null : await _settings.GetAsync(SettingKeys.WeekendDay, cancellationToken);
        var weekendDay = int.TryParse(weekendRaw, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed is >= 0 and <= 6 ? parsed : 5;

        // نفس عدّ الأيام اللي من غير سجل، بس بمجموعة مفهرسة بدل مسح الحضور لكل يوم لكل موظف.
        var recorded = attendance.Select(a => (a.EmployeeId, a.WorkDate)).ToHashSet();
        var total = 0;
        foreach (var employeeId in employees)
        {
            for (var day = start; day <= end; day = day.AddDays(1))
            {
                if ((int)day.DayOfWeek == weekendDay) continue;
                if (recorded.Contains((employeeId, day))) continue;
                total++;
            }
        }

        return total;
    }

    /// <summary>
    /// أيام المسير لموظف واحد: حضور/غياب/إجازة/بدون سجل — بنفس منطق <see cref="BuildComputationAsync"/>.
    /// الغياب هنا هو الغياب اللي الخصم اتحسب عليه فعلًا، يعني المسجّل + الأيام اللي ملهاش سجل
    /// لما يكون اختيار المسير «تخصمها كغياب». أي شاشة بتعرض أيام (المسير، تشغيل الرواتب، كشف الراتب)
    /// لازم تقرأ من هنا — قبل كده كل واحدة كانت بتعدّ سطور الحضور بنفسها، فكانت بتعرض ٢ يوم
    /// جنب خصم ٨ أيام من غير ما حد يفهم الفرق.
    /// </summary>
    public sealed record PayrollDayCounts(int Present, int Absent, int Leave, int NoRecord, int WorkingDays);

    public async Task<IReadOnlyDictionary<int, PayrollDayCounts>> DayCountsAsync(int payrollRunId,
        CancellationToken cancellationToken = default)
    {
        var month = await _db.PayrollRuns.AsNoTracking()
            .Where(r => r.Id == payrollRunId)
            .Select(r => r.Month)
            .FirstOrDefaultAsync(cancellationToken);
        return month is null
            ? new Dictionary<int, PayrollDayCounts>()
            : await DayCountsAsync(month, null, cancellationToken);
    }

    /// <summary>
    /// نفس العدّ لشهر من غير مسير محفوظ (شاشة الحضور بتعاين الشهر قبل ما المسير يتعمل):
    /// بيستخدم الاختيار المحفوظ مع مسير الشهر لو موجود، وإلا «بدون خصم».
    /// </summary>
    public async Task<IReadOnlyDictionary<int, PayrollDayCounts>> DayCountsAsync(string month,
        string? noRecordPolicy = null, CancellationToken cancellationToken = default)
    {
        var counts = new Dictionary<int, PayrollDayCounts>();
        if (!TryParseMonth(month, out var start)) return counts;

        var end = MonthEnd(start);
        string? stored = noRecordPolicy;
        if (stored is null && _settings is not null)
        {
            var runId = await _db.PayrollRuns.AsNoTracking()
                .Where(r => r.Month == month)
                .Select(r => (int?)r.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (runId is not null)
                stored = await _settings.GetAsync(NoRecordPolicyKeyPrefix + runId.Value, cancellationToken);
        }

        var policy = NormalizeNoRecordPolicy(stored) ?? NoRecordLeave;

        var employees = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && e.Status == "active")
            .Select(e => new { e.Id, e.PayType })
            .ToListAsync(cancellationToken);

        var attendance = await _db.Attendance.AsNoTracking()
            .Where(a => a.WorkDate >= start && a.WorkDate <= end)
            .Select(a => new { a.EmployeeId, a.WorkDate, a.Status })
            .ToListAsync(cancellationToken);

        var weekendRaw = _settings is null ? null : await _settings.GetAsync(SettingKeys.WeekendDay, cancellationToken);
        var weekendDay = int.TryParse(weekendRaw, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed is >= 0 and <= 6 ? parsed : 5;
        var workingDays = await WorkingDaysInMonthAsync(start, end, cancellationToken);

        var recorded = attendance.Select(a => (a.EmployeeId, a.WorkDate)).ToHashSet();
        foreach (var employee in employees)
        {
            var rows = attendance.Where(a => a.EmployeeId == employee.Id).ToList();
            var present = rows.Count(a => a.Status == "present");
            var absent = rows.Count(a => a.Status == "absent");
            var leave = rows.Count(a => a.Status == "leave");
            var noRecord = 0;

            if (employee.PayType == "monthly")
            {
                for (var day = start; day <= end; day = day.AddDays(1))
                {
                    if ((int)day.DayOfWeek == weekendDay) continue;
                    if (recorded.Contains((employee.Id, day))) continue;
                    noRecord++;
                }

                if (policy == NoRecordAbsent) absent += noRecord;
            }

            counts[employee.Id] = new PayrollDayCounts(present, absent, leave, noRecord, workingDays);
        }

        return counts;
    }

    /// <summary>حساب كل سطور الشهر قبل أي كتابة — نفس الحساب بيستخدمه الاحتساب المباشر والمسودة.</summary>
    private async Task<Result<PayrollComputation>> BuildComputationAsync(string month, DateOnly start,
        string absenceBasis, string noRecordPolicy, CancellationToken cancellationToken)
    {
        var end = MonthEnd(start);
        var monthDays = end.Day;

        // الموظف اللي حالته «إجازة» بيفضل على المسير: الإجازة مدفوعة افتراضيًا، واستبعاده كان
        // بيخلي ١١ موظف ياخدوا رواتبهم وواحد يختفي. اللي بيقرر الخصم هو **نوع الإجازة** مش الحالة.
        var employees = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && (e.Status == "active" || e.Status == "leave"))
            .ToListAsync(cancellationToken);
        if (employees.Count == 0)
            return Result.Failure<PayrollComputation>(new Error("payroll.employees", "لا يوجد موظفون نشطون"));

        // متتبَّعة مش AsNoTracking: الربط (PayrollLineId) بيتكتب على الكيانات دي في LinkProductionLogs،
        // والقراءة بدون تتبّع كانت بتخلي الربط في الذاكرة بس — سجل الإنتاج يفضل «غير مدفوع» في القاعدة
        // ويتدفع تاني. الاختبار Production_log_is_paid_only_once هو اللي كشفها.
        var unpaidLogs = await _db.ProductionLogs
            .Where(l => l.EmployeeId != null && l.PayrollLineId == null
                        && l.WorkDate >= start && l.WorkDate <= end)
            .ToListAsync(cancellationToken);

        // الحضور بيتقرأ كشرائح خفيفة: المسير محتاج ٥ أعمدة بس من كل سطر، وقراءة الكيان كامل
        // على ١.٥ مليون سجل بتضيع وقت في تحميل أعمدة مش مستخدمة.
        var attendance = await _db.Attendance.AsNoTracking()
            .Where(a => a.WorkDate >= start && a.WorkDate <= end)
            .Select(a => new AttendanceSlice(a.EmployeeId, a.WorkDate, a.Status, a.OvertimeHours, a.OvertimeKind))
            .ToListAsync(cancellationToken);

        // الإجازات المعتمدة اللي بتقع في الشهر: أيامها مش غياب، واللي نوعها «بدون أجر» بس هي
        // اللي بتتخصم — وبتتخصم كسطر ظاهر في المسير (UnpaidLeaveDeduction) مش في صمت.
        var approvedLeaves = await _db.LeaveRequests.AsNoTracking()
            .Where(l => l.Status == "approved" && l.FromDate <= end && l.ToDate >= start)
            .ToListAsync(cancellationToken);

        // متتبَّعة: ApplyLoanDeductions بيخصم من المتبقي ويكتب حالة القسط، والتغيير لازم يتسجل.
        // (الربط اليدوي لكيانات بدون تتبّع اتجرّب ووقّع في تعارض «نفس المفتاح متتبَّع بالفعل»
        // في مسار الاعتماد — فالصح هنا تتبّع عادي.)
        var activeLoans = await _db.Loans
            .Where(l => l.Status == "active").ToListAsync(cancellationToken);

        // المكافآت والجزاءات المعتمدة في الشهر — كانت مش داخلة في المسير خالص.
        // الجزاءات المعتمدة لحد آخر الشهر، والمتبقي منها بس: الجزاء اللي أكبر من الراتب بيتخصم
        // اللي يتغطى في شهره والباقي يترحّل لشهور جاية (قرار محمد). المكافآت شهرها بس.
        var adjustments = await _db.EmployeeAdjustments.AsNoTracking()
            .Where(a => a.Status == "approved" && a.EffectiveDate <= end
                        && (a.Kind != "penalty" || a.Amount - a.DeductedAmount > 0))
            .ToListAsync(cancellationToken);

        // المكافأة اللي اتدفعت في مسير مرحّل مابتدخلش مسير تاني. قبل كده الشرط كان «معتمدة و
        // EffectiveDate ≤ آخر الشهر» بلا أي حد أدنى، فمكافأة يونيو كانت بتتدفع كل شهر بعده.
        var paidRunIds = await PayrollPaidAdjustments.PostedRunIdsAsync(_db, cancellationToken);
        adjustments = adjustments
            .Where(a => a.Kind != "bonus" || !PayrollPaidAdjustments.IsPaid(a, paidRunIds))
            .ToList();

        // سياسة خصم/مكافأة نهاية الخدمة (القسم ٢) — منفصلة عن سياسة صافي المسير القديمة.
        var taxPolicy = await PolicyAsync(cancellationToken, start.Year);

        // الزيادة السنوية لأجر الاشتراك التأميني: إعداد مقفول افتراضيًا، وبتتطبق مرة واحدة في السنة
        // في الشهر اللي المحاسب اختاره (يناير افتراضيًا).
        var (increaseEnabled, increaseRatePct, increaseMonth) =
            await InsuranceAnnualIncreaseSettingsAsync(cancellationToken);
        var increaseApplies = increaseEnabled && start.Month == increaseMonth && increaseRatePct > 0m;

        // الورديات ومدخلات الضريبة والتأمينات: كلها من الإعدادات مش أرقام ثابتة في الكود.
        var shifts = await _db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var statutory = await LoadStatutoryAsync(cancellationToken);

        // أقساط السلف غير المسددة — الخصم في المسير بيمشي على الجدول مش على رقم تقديري.
        var openInstallments = await _db.LoanInstallments
            .Where(i => i.Status != "paid")
            .OrderBy(i => i.LoanId).ThenBy(i => i.Seq)
            .ToListAsync(cancellationToken);

        // أيام العمل الفعلية للشهر — بتتحسب مرة واحدة وبتتستخدم كأساس خصم الغياب
        // وكمان لتحديد الأيام اللي ملهاش سجل حضور.
        var workingDaysInMonth = await WorkingDaysInMonthAsync(start, end, cancellationToken);
        var weekendRaw = _settings is null ? null : await _settings.GetAsync(SettingKeys.WeekendDay, cancellationToken);
        var weekendDay = int.TryParse(weekendRaw, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var parsedWeekend) && parsedWeekend is >= 0 and <= 6
            ? parsedWeekend
            : 5;

        // فهرسة مرة واحدة: كل سطر مسير كان بيدوّر في الحضور والسلف والأقساط والجزاءات بمسح كامل،
        // فالمسير على ٥٠٠٠ موظف بقى O(موظفين × سجلات) — ١٩.٧ ثانية. الفهرسة بتحوّله لمسح واحد.
        var attendanceByEmployee = attendance.ToLookup(a => a.EmployeeId);
        var leavesByEmployee = approvedLeaves.ToLookup(l => l.EmployeeId);
        var attendanceDaysByEmployee = attendance
            .GroupBy(a => a.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Select(a => a.WorkDate).ToHashSet());
        var logsByEmployee = unpaidLogs
            .Where(l => l.EmployeeId is not null)
            .ToLookup(l => l.EmployeeId!.Value);
        var adjustmentsByEmployee = adjustments.ToLookup(a => a.EmployeeId);
        var loanByEmployee = activeLoans
            .GroupBy(l => l.EmployeeId)
            .ToDictionary(g => g.Key, g => g.First());
        var dueInstallmentByLoan = openInstallments
            .Where(i => i.DueDate <= end)
            .GroupBy(i => i.LoanId)
            .ToDictionary(g => g.Key, g => g.OrderBy(i => i.Seq).FirstOrDefault());

        var lines = new List<ComputedPayrollLine>();
        var linked = 0;
        var totalNoRecord = 0;
        var skipped = new List<string>();

        foreach (var employee in employees)
        {
            var baseAmount = employee.PayType == "monthly" ? employee.BaseSalaryOrRate : 0m;

            var logs = logsByEmployee[employee.Id].ToList();
            var piecework = RoundingPolicy.Money(logs.Sum(l => l.Wage));

            var employeeAttendance = attendanceByEmployee[employee.Id].ToList();
            var attendanceDays = attendanceDaysByEmployee.TryGetValue(employee.Id, out var days)
                ? days
                : new HashSet<DateOnly>();
            var overtime = OvertimeAmountFor(employee, employeeAttendance, shifts, statutory.MonthlyHours);

            var absenceDays = employeeAttendance.Count(a => a.Status == "absent");

            // أيام الإجازة المعتمدة جوه الشهر: المدفوعة مش غياب ومش بتتخصم، والبدون أجر بتتخصم لوحدها.
            var leaveDays = new HashSet<DateOnly>();
            var unpaidLeaveDays = 0;
            foreach (var leave in leavesByEmployee[employee.Id])
            {
                var from = leave.FromDate > start ? leave.FromDate : start;
                var to = leave.ToDate < end ? leave.ToDate : end;
                for (var day = from; day <= to; day = day.AddDays(1))
                {
                    if ((int)day.DayOfWeek == weekendDay) continue;
                    leaveDays.Add(day);
                    if (leave.LeaveType == LeaveTypes.Unpaid) unpaidLeaveDays++;
                }
            }

            // الأيام اللي ملهاش سجل حضور خالص (مش غياب مسجل، مفيش سطر). مفيش خصم تلقائي؛
            // الاختيار بيتم في شاشة المسير: بدون خصم / تخصم كغياب / تحسبها حضور.
            var noRecordDays = 0;
            if (employee.PayType == "monthly")
            {
                for (var day = start; day <= end; day = day.AddDays(1))
                {
                    if ((int)day.DayOfWeek == weekendDay) continue;
                    if (attendanceDays.Contains(day)) continue;
                    if (leaveDays.Contains(day)) continue;   // يوم إجازة معتمدة مش يوم بلا سجل
                    noRecordDays++;
                }

                if (noRecordPolicy == NoRecordAbsent) absenceDays += noRecordDays;
                totalNoRecord += noRecordDays;
            }

            var employeeAdjustments = adjustmentsByEmployee[employee.Id].ToList();
            var bonusAdjustments = RoundingPolicy.Money(employeeAdjustments
                .Where(a => a.Kind == "bonus").Sum(a => a.Amount));
            var penaltyAdjustments = RoundingPolicy.Money(employeeAdjustments
                .Where(a => a.Kind == "penalty")
                .Sum(a => Math.Max(0m, a.Amount - a.DeductedAmount)));

            var loan = loanByEmployee.GetValueOrDefault(employee.Id);
            var dueInstallment = loan is null ? null : dueInstallmentByLoan.GetValueOrDefault(loan.Id);
            var loanDeduction = loan is null
                ? 0m
                : Math.Min(dueInstallment?.Amount ?? loan.InstallmentAmount, loan.Remaining);

            // سياسة القديم بالحرف: أساس الغياب (٢٦/٣٠/أيام الشهر/أيام العمل) وترحيل المديونية.
            var legacy = AllamErp.Domain.Calculators.PayrollPolicy.CalculateNet(
                employee.PayType == "monthly" ? "monthly" : "piece",
                baseAmount, absenceDays, monthDays, workingDaysInMonth, absenceBasis,
                pieceEarnings: piecework,
                bonus: RoundingPolicy.Money(overtime + employee.FixedAllowance + bonusAdjustments),
                otherDeductions: RoundingPolicy.Money(loanDeduction + penaltyAdjustments),
                previousDebt: 0m);

            // الضريبة والتأمينات: الأساس سياسة الإعدادات (نفس حساب القسم ٢ اللي التستات بتقيسه)،
            // ولو المستخدم ظبّط جداول التشريع (شرائح متسجلة) بتمشي عليها هي.
            var absence = legacy.AbsenceDeduction;
            baseAmount = legacy.BaseSalary;

            // «بدون أجر» بنفس أساس خصم الغياب بالحرف (PayrollPolicy) — عشان الرقم يبقى مفهوم ومتسق.
            var unpaidLeave = unpaidLeaveDays == 0
                ? 0m
                : AllamErp.Domain.Calculators.PayrollPolicy.CalculateNet(
                    employee.PayType == "monthly" ? "monthly" : "piece",
                    baseAmount, unpaidLeaveDays, monthDays, workingDaysInMonth, absenceBasis,
                    pieceEarnings: 0m, bonus: 0m, otherDeductions: 0m, previousDebt: 0m).AbsenceDeduction;

            var gross = RoundingPolicy.Money(baseAmount + piecework + overtime + employee.FixedAllowance
                                             + bonusAdjustments);
            var taxable = Math.Max(0m, RoundingPolicy.Money(gross - absence - unpaidLeave));

            // الضريبة والتأمينات من سياسة الإعدادات (نفس مفاتيح القسم ٢ اللي شاشات الإعدادات بتكتبها).
            // جداول التشريع (PayrollTaxBrackets) بتتقرأ للساعات الشهرية وحدود الأجر بس،
            // عشان مفيش مصدرين بيحسبوا نفس الرقم.
            var incomeBrackets = taxPolicy.Brackets
                .Select(b => new TaxBracket(b.To ?? decimal.MaxValue, b.RatePct))
                .ToList();

            // التأمينات بحساب الدومين اللي بيطبّق الحد الأدنى والحد الأقصى مع بعض؛ الحساب اليدوي
            // هنا كان بيطبّق الحد الأقصى بس، فأي أجر تحت الحد الأدنى كان بيتأمّن على أقل من القانون.
            // أجر الاشتراك التأميني بيزيد سنويًا بنسبة الإعداد في الشهر المحدد — الأساس بس،
            // والوعاء الخاضع للضريبة بيفضل زي ما هو.
            var insurableWage = taxable;
            if (increaseApplies)
                insurableWage = RoundingPolicy.Money(taxable * (1m + increaseRatePct / 100m));

            var insurance = taxPolicy.SocialInsuranceEnabled
                ? PayrollTaxCalculator.SocialInsurance(insurableWage, taxPolicy.EmployeePct, taxPolicy.EmployerPct,
                    taxPolicy.MinInsurableWage, taxPolicy.MaxInsurableWage)
                : (InsurableWage: 0m, EmployeeShare: 0m, EmployerShare: 0m);
            // حصة العامل مقيدة بأجره: أجر ٣٠٠ على حد أدنى ٢٧٠٠ كان بيدّي حصة ٣٥٢ أكبر من الأجر،
            // فالصافي بيتقفل على صفر والقيد بيطلع غير متوازن والمسير كله يترجع. الفرق بتتحمله الشركة
            // (شوف CapEmployeeShareToWage) — الاشتراك اللي بيتورّد للتأمينات ما بيقلّش.
            var cappedInsurance = PayrollTaxCalculator.CapEmployeeShareToWage(
                insurance.EmployeeShare, insurance.EmployerShare, taxable);
            var employeeInsurance = cappedInsurance.EmployeeShare;
            var employerInsurance = cappedInsurance.EmployerShare;

            // وعاء الضريبة = الإجمالي ناقص الغياب (المكافأة والبدلات جزء من الأجر الشهري الخاضع)،
            // وناقص حصة العامل في التأمينات — ده اللي المادة ١٣ من قانون ٩١ لسنة ٢٠٠٥ بتمشي عليه.
            // الافتراضي مفتوح (الخصم قبل الضريبة)، والمحاسب يقفله من شاشة المسير لو عايز.
            var taxBase = taxPolicy.TaxBaseDeductsInsurance
                ? Math.Max(0m, RoundingPolicy.Money(taxable - employeeInsurance))
                : taxable;

            var incomeTax = taxPolicy.IncomeTaxEnabled
                ? IncomeTaxCalculator.MonthlyTax(taxBase, taxPolicy.AnnualExemption, incomeBrackets)
                : 0m;
            if (incomeTax > taxBase) incomeTax = taxBase;

            var endOfService = taxPolicy.EndOfServiceEnabled && baseAmount > 0m
                ? RoundingPolicy.Money(baseAmount * taxPolicy.EndOfServiceMonthsPerYear / 12m)
                : 0m;

            // الصافي = الوعاء الخاضع − الضريبة − حصة العامل − السلف − الجزاءات (بحد أدنى صفر).
            // الصافي من سياسة الصافي القديمة (بتخصم الغياب والسلف والجزاءات مرة واحدة) ناقص الضريبة
            // وحصة العامل في التأمينات — عشان مفيش خصم بيتحسب مرتين.
            var net = RoundingPolicy.Money(legacy.NetPay - incomeTax - employeeInsurance - unpaidLeave);

            // الجزاء: بنخصم اللي الصافي يغطيه بس. الباقي يفضل مستحق على الموظف ويترحّل لشهور جاية،
            // عشان جزاء أكبر من الراتب ما يوقّعش المسير بقيد غير متوازن ولا يطلّع صافي سالب.
            var maxPenalty = Math.Max(0m, RoundingPolicy.Money(taxable - loanDeduction - incomeTax - employeeInsurance));
            if (penaltyAdjustments > maxPenalty)
            {
                penaltyAdjustments = maxPenalty;
                legacy = AllamErp.Domain.Calculators.PayrollPolicy.CalculateNet(
                    employee.PayType == "monthly" ? "monthly" : "piece",
                    baseAmount, absenceDays, monthDays, workingDaysInMonth, absenceBasis,
                    pieceEarnings: piecework,
                    bonus: RoundingPolicy.Money(overtime + employee.FixedAllowance + bonusAdjustments),
                    otherDeductions: RoundingPolicy.Money(loanDeduction + penaltyAdjustments),
                    previousDebt: 0m);
                net = RoundingPolicy.Money(legacy.NetPay - incomeTax - employeeInsurance - unpaidLeave);
            }

            if (net < 0m)
            {
                // قسط السلفة أكبر من اللي الراتب يقدر يغطيه: بنخصم اللي يتغطى بس، والباقي
                // بيفضل على القسط ويتخصم الشهر الجاي. قبل كده القسط الكامل كان بيتكتب على
                // السلفة والموظف بياخد صفر — والقيد كان بيطلع غير متوازن والمسير كله يفشل.
                var maxLoan = Math.Max(0m, RoundingPolicy.Money(taxable - penaltyAdjustments - incomeTax - employeeInsurance));
                if (loanDeduction > maxLoan)
                {
                    loanDeduction = maxLoan;
                    legacy = AllamErp.Domain.Calculators.PayrollPolicy.CalculateNet(
                        employee.PayType == "monthly" ? "monthly" : "piece",
                        baseAmount, absenceDays, monthDays, workingDaysInMonth, absenceBasis,
                        pieceEarnings: piecework,
                        bonus: RoundingPolicy.Money(overtime + employee.FixedAllowance + bonusAdjustments),
                        otherDeductions: RoundingPolicy.Money(loanDeduction + penaltyAdjustments),
                        previousDebt: 0m);
                    net = Math.Max(0m, RoundingPolicy.Money(legacy.NetPay - incomeTax - employeeInsurance - unpaidLeave));
                }
            }

            if (net < 0m) net = 0m;

            if (baseAmount == 0m && piecework == 0m && net == 0m)
            {
                // موظف براتب صفر: ما يختفيش بصمت — بيتسجل بالاسم ويتعرض كتحذير قبل الاعتماد.
                skipped.Add(employee.FullName);
                continue;
            }

            var line = new PayrollLine
            {
                EmployeeId = employee.Id,
                BaseAmount = baseAmount,
                PieceworkAmount = piecework,
                OvertimeAmount = overtime,
                AllowanceAmount = employee.FixedAllowance,
                BonusAmount = bonusAdjustments,
                OtherDeductions = penaltyAdjustments,
                UnpaidLeaveDays = unpaidLeaveDays,
                UnpaidLeaveDeduction = RoundingPolicy.Money(unpaidLeave),
                LoanDeduction = RoundingPolicy.Money(loanDeduction),
                AbsenceDeduction = absence,
                GrossAmount = gross,
                IncomeTaxAmount = incomeTax,
                EmployeeInsuranceAmount = employeeInsurance,
                EmployerInsuranceAmount = employerInsurance,
                SocialInsuranceEmployee = employeeInsurance,
                SocialInsuranceEmployer = employerInsurance,
                EndOfServiceProvision = endOfService,
                NetPay = net
            };

            lines.Add(new ComputedPayrollLine(employee, line, logs, loan, dueInstallment));
            linked += logs.Count;
        }

        var increaseAmount = increaseApplies
            ? InsuranceAnnualIncreaseAmount(lines.Select(item => item.Line).ToList(), taxPolicy, increaseRatePct)
            : 0m;
        return Result.Success(new PayrollComputation(start, end, monthDays, lines, linked, skipped, totalNoRecord,
            increaseAmount, increaseApplies ? increaseRatePct : 0m));
    }

    /// <summary>سطور المسير + إجمالياته قبل الحفظ.</summary>
    private static PayrollRun NewRun(string month, PayrollComputation computation, DateTime createdAt, string status)
    {
        var run = new PayrollRun { Month = month, Status = status, CreatedAt = createdAt };
        foreach (var item in computation.Lines) run.Lines.Add(item.Line);

        run.TotalGross = RoundingPolicy.Money(run.Lines.Sum(l => l.GrossAmount));
        run.TotalNet = RoundingPolicy.Money(run.Lines.Sum(l => l.NetPay));
        run.GrossTotal = RoundingPolicy.Money(run.Lines.Sum(l => l.GrossAmount));
        run.IncomeTaxTotal = RoundingPolicy.Money(run.Lines.Sum(l => l.IncomeTaxAmount));
        run.SocialInsuranceTotal = RoundingPolicy.Money(run.Lines.Sum(l =>
            l.SocialInsuranceEmployee + l.SocialInsuranceEmployer));
        run.EndOfServiceTotal = RoundingPolicy.Money(run.Lines.Sum(l => l.EndOfServiceProvision));

        run.TotalTax = RoundingPolicy.Money(run.Lines.Sum(l => l.IncomeTaxAmount));
        run.TotalEmployeeInsurance = RoundingPolicy.Money(run.Lines.Sum(l => l.EmployeeInsuranceAmount));
        run.TotalEmployerInsurance = RoundingPolicy.Money(run.Lines.Sum(l => l.EmployerInsuranceAmount));
        return run;
    }

    /// <summary>إعدادات الزيادة السنوية لأجر الاشتراك التأميني — مقفولة افتراضيًا.</summary>
    private async Task<(bool Enabled, decimal RatePct, int Month)> InsuranceAnnualIncreaseSettingsAsync(
        CancellationToken cancellationToken)
    {
        // زي LoadStatutoryAsync: القراءة من SettingsService على نفس القاعدة. المسارات اللي بتبني
        // PayrollService من غير settings (منها اختبارات التكامل) كانت بتشوف المفتاح «مقفول» دايمًا،
        // فالزيادة ماكانتش بتتطبق على SQL Server رغم إنها شغالة على SQLite.
        var settings = _settings ?? new SettingsService(_db);

        var enabled = await settings.GetBoolAsync(AdminSettingKeys.InsuranceAnnualIncreaseEnabled, false,
            cancellationToken);
        var rate = await settings.GetDecimalAsync(AdminSettingKeys.InsuranceAnnualIncreaseRate, 3m,
            cancellationToken);
        var month = (int)await settings.GetDecimalAsync(AdminSettingKeys.InsuranceIncreaseMonth, 1m,
            cancellationToken);
        return (enabled, rate, month is >= 1 and <= 12 ? month : 1);
    }

    /// <summary>
    /// نصيب الشركة من الزيادة السنوية = فرق حصة الشركة في التأمينات بين الأجر المرفوع والأجر الأصلي
    /// لكل سطر. بيتحسب من سطور المسير نفسها عشان يطلع نفس الرقم وقت الاحتساب ووقت الاعتماد.
    /// </summary>
    private static decimal InsuranceAnnualIncreaseAmount(IReadOnlyList<PayrollLine> lines,
        PayrollDeductionPolicy policy, decimal ratePct)
    {
        if (!policy.SocialInsuranceEnabled || ratePct <= 0m) return 0m;

        var total = 0m;
        foreach (var line in lines)
        {
            var taxable = Math.Max(0m, RoundingPolicy.Money(line.GrossAmount - line.AbsenceDeduction));
            if (taxable <= 0m) continue;

            var before = PayrollTaxCalculator.SocialInsurance(taxable, policy.EmployeePct, policy.EmployerPct,
                policy.MinInsurableWage, policy.MaxInsurableWage).EmployerShare;
            var after = PayrollTaxCalculator.SocialInsurance(
                RoundingPolicy.Money(taxable * (1m + ratePct / 100m)), policy.EmployeePct, policy.EmployerPct,
                policy.MinInsurableWage, policy.MaxInsurableWage).EmployerShare;
            total += after - before;
        }

        return RoundingPolicy.Money(total);
    }

    /// <summary>خصم السلف والأقساط — بيتنفّذ وقت الاعتماد بس، مش وقت الاحتساب المبدئي.</summary>
    private void ApplyLoanDeductions(PayrollComputation computation, int payrollRunId)
    {
        foreach (var item in computation.Lines)
        {
            var loan = item.Loan;
            var deduction = item.Line.LoanDeduction;
            if (loan is null || deduction <= 0m) continue;

            loan.Remaining = RoundingPolicy.Money(loan.Remaining - deduction);
            if (loan.Remaining <= 0m)
            {
                loan.Remaining = 0m;
                loan.Status = "closed";
                loan.ClosedAt = _clock.Today;
            }

            if (item.DueInstallment is { } installment)
            {
                installment.PaidAmount = RoundingPolicy.Money(installment.PaidAmount + deduction);
                if (installment.PaidAmount >= installment.Amount) installment.Status = "paid";
                installment.PayrollRunId = payrollRunId;
            }
        }
    }

    /// <summary>خصم السلف وقت الاعتماد: بيعيد قراءة الأقساط من القاعدة وبيخصم من سطور المسير.</summary>
    private async Task ApplyApprovedLoansAsync(PayrollRun run, DateOnly end, CancellationToken cancellationToken)
    {
        var loans = await _db.Loans.Where(l => l.Status == "active").ToListAsync(cancellationToken);
        var installments = await _db.LoanInstallments.Where(i => i.Status != "paid")
            .OrderBy(i => i.LoanId).ThenBy(i => i.Seq).ToListAsync(cancellationToken);

        foreach (var line in run.Lines.Where(l => l.LoanDeduction > 0m))
        {
            var loan = loans.FirstOrDefault(l => l.EmployeeId == line.EmployeeId);
            if (loan is null) continue;

            loan.Remaining = RoundingPolicy.Money(loan.Remaining - line.LoanDeduction);
            if (loan.Remaining <= 0m)
            {
                loan.Remaining = 0m;
                loan.Status = "closed";
                loan.ClosedAt = _clock.Today;
            }

            var installment = installments.FirstOrDefault(i =>
                i.LoanId == loan.Id && i.Status != "paid" && i.DueDate <= end);
            if (installment is null) continue;

            installment.PaidAmount = RoundingPolicy.Money(installment.PaidAmount + line.LoanDeduction);
            if (installment.PaidAmount >= installment.Amount) installment.Status = "paid";
            installment.PayrollRunId = run.Id;
        }
    }

    /// <summary>
    /// تثبيت الجزاء المخصوم على سطور الجزاءات (الأقدم أولًا) وقت الاعتماد — مش وقت المسودة،
    /// عشان إعادة الاحتساب ما تضاعفش الخصم. اللي ما اتخصمش بيفضل متبقي على الموظف.
    /// </summary>
    private async Task ApplyPenaltyDeductionsAsync(PayrollRun run, DateOnly end,
        CancellationToken cancellationToken)
    {
        if (!run.Lines.Any(l => l.OtherDeductions > 0m)) return;

        var penalties = await _db.EmployeeAdjustments
            .Where(a => a.Kind == "penalty" && a.Status == "approved" && a.EffectiveDate <= end
                        && a.Amount - a.DeductedAmount > 0)
            .OrderBy(a => a.EffectiveDate).ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);
        if (penalties.Count == 0) return;

        var byEmployee = penalties.GroupBy(a => a.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var line in run.Lines.Where(l => l.OtherDeductions > 0m))
        {
            if (!byEmployee.TryGetValue(line.EmployeeId, out var employeePenalties)) continue;

            var remaining = line.OtherDeductions;
            foreach (var penalty in employeePenalties)
            {
                if (remaining <= 0m) break;
                var applied = Math.Min(remaining, RoundingPolicy.Money(penalty.Amount - penalty.DeductedAmount));
                if (applied <= 0m) continue;
                penalty.DeductedAmount = RoundingPolicy.Money(penalty.DeductedAmount + applied);
                remaining = RoundingPolicy.Money(remaining - applied);
            }
        }
    }

    /// <summary>مقارنة خصم السلف في المسودة بالوضع الحالي — أي فرق معناه المسودة بايتة.</summary>
    private async Task<string?> LoanDriftAsync(PayrollRun run, DateOnly end,
        CancellationToken cancellationToken)
    {
        var loans = await _db.Loans.AsNoTracking().Where(l => l.Status == "active")
            .ToListAsync(cancellationToken);
        var installments = await _db.LoanInstallments.AsNoTracking().Where(i => i.Status != "paid")
            .OrderBy(i => i.LoanId).ThenBy(i => i.Seq).ToListAsync(cancellationToken);

        var changed = new List<int>();
        foreach (var line in run.Lines)
        {
            var loan = loans.FirstOrDefault(l => l.EmployeeId == line.EmployeeId);
            var installment = loan is null
                ? null
                : installments.FirstOrDefault(i => i.LoanId == loan.Id && i.DueDate <= end);
            var expected = loan is null ? 0m : Math.Min(installment?.Amount ?? loan.InstallmentAmount, loan.Remaining);
            if (RoundingPolicy.Money(expected) != RoundingPolicy.Money(line.LoanDeduction))
                changed.Add(line.EmployeeId);
        }

        if (changed.Count == 0) return null;

        var names = await _db.Employees.AsNoTracking().Where(e => changed.Contains(e.Id))
            .Select(e => e.FullName).ToListAsync(cancellationToken);
        return $"خصم السلف اتغير بعد الاحتساب لـ{changed.Count} موظف ({string.Join("، ", names.Take(5))}) — أعد الاحتساب قبل الاعتماد";
    }

    /// <summary>ربط سجلات الإنتاج بسطور المسير — السجل بيتدفع مرة واحدة بس.</summary>
    private static void LinkProductionLogs(PayrollComputation computation)
    {
        foreach (var item in computation.Lines)
            foreach (var log in item.Logs)
                log.PayrollLineId = item.Line.Id;
    }
}
