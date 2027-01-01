using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر سجل الشبلونة: رقمها ومقاسها وألوانها ومرات استخدامها وحالتها وتكلفتها.</summary>
public sealed record ScreenRegistryRow(int Id, string ScreenNo, string? SizeLabel, int ColorsCount, int? MeshCount,
    int UsageCount, int MaxUses, string State, string StateLabel, decimal Cost, int? JobId);

/// <summary>مقارنة الاستهلاك الفعلي بالمقدر لأمر طباعة.</summary>
public sealed record ConsumptionVariance(int JobId, string JobNumber, decimal EstimatedGrams, decimal ActualGrams,
    decimal VarianceGrams)
{
    public decimal VariancePct => EstimatedGrams <= 0m
        ? 0m
        : RoundingPolicy.Percent(VarianceGrams * 100m / EstimatedGrams);
    public bool NeedsAlert => VariancePct > 15m;
}

/// <summary>إجراء تصحيحي على مشكلة جودة.</summary>
public sealed record CorrectiveActionRow(int Id, int JobId, string JobNumber, int? IssueId, string Action,
    string ActionLabel, string? Details, string ResponsibleName, DateOnly DueDate, string Status, bool IsOverdue);

/// <summary>تكلفة إغلاق أمر طباعة: مقدر مقابل فعلي.</summary>
public sealed record JobCloseCost(int JobId, string JobNumber, decimal Estimated, decimal Materials, decimal Labour,
    decimal Quality, decimal Actual,
    // false = الخامات اللي في التكلفة الفعلية تقديرية (مفيش سند صرف فعلي على الأمر)،
    // وfalse على العمالة = مفيش أجر قطعة مسجّل. تقرير الإغلاق لازم يعلّم الرقمين دول.
    bool MaterialsActual = true,
    bool LaborRecorded = true,
    decimal Machine = 0m)
{
    public decimal Variance => RoundingPolicy.Money(Actual - Estimated);
    public decimal VariancePct => Estimated == 0m ? 0m : RoundingPolicy.Percent(Variance * 100m / Estimated);
    public bool CostIncomplete => !MaterialsActual || !LaborRecorded;
}

/// <summary>
/// السلك سكرين: سجل الشبلونات (١١٩)، الاستهلاك الفعلي مقابل المقدر (١٢٠)،
/// إغلاق الأمر بالتكلفة الفعلية (١٢١)، الإجراءات التصحيحية (١٢٢)، ورسالة حالة الطلب (١٢٣).
/// </summary>
public sealed partial class SilkScreenService
{
    // ── ١١٩ إدارة الشاشات ────────────────────────────────────────────────────
    public async Task<Result<SilkScreenRegistry>> SaveScreenAsync(int? screenId, string screenNo, string? sizeLabel,
        int colorsCount, int? meshCount, int maxUses, decimal cost, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Printing, PermissionAction.Edit))
            return Result.Failure<SilkScreenRegistry>(new Error("screen.permission", "لا تملك صلاحية إدارة الشبلونات"));
        if (string.IsNullOrWhiteSpace(screenNo))
            return Result.Failure<SilkScreenRegistry>(new Error("screen.number", "رقم الشبلونة مطلوب"));

        SilkScreenRegistry? screen = null;
        if (screenId is not null)
            screen = await _db.SilkScreenRegistries.FirstOrDefaultAsync(s => s.Id == screenId, cancellationToken);

        if (screen is null)
        {
            screen = await _db.SilkScreenRegistries.FirstOrDefaultAsync(s => s.ScreenNo == screenNo.Trim(), cancellationToken);
            if (screen is null)
            {
                screen = new SilkScreenRegistry { ScreenNo = screenNo.Trim(), CreatedAt = _clock.UtcNow };
                _db.SilkScreenRegistries.Add(screen);
            }
        }

        screen.SizeLabel = sizeLabel;
        screen.ColorsCount = colorsCount;
        screen.MeshCount = meshCount;
        screen.MaxUses = maxUses <= 0 ? 50 : maxUses;
        screen.Cost = RoundingPolicy.Money(cost);
        screen.Notes = notes;
        if (screen.State != "damaged")
            screen.State = screen.UsageCount >= screen.MaxUses ? "needs_refresh" : "ready";

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(screen);
    }

    public async Task<IReadOnlyList<ScreenRegistryRow>> ListScreensAsync(string? state = null,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.SilkScreenRegistries.AsNoTracking()
            .Where(s => state == null || s.State == state)
            .OrderBy(s => s.ScreenNo).ToListAsync(cancellationToken);

        return rows.Select(s => new ScreenRegistryRow(s.Id, s.ScreenNo, s.SizeLabel, s.ColorsCount, s.MeshCount,
            s.UsageCount, s.MaxUses, s.State, ScreenStateLabel(s.State), s.Cost, s.JobId)).ToList();
    }

    /// <summary>يسجّل استخدام الشبلونة على أمر: بيزوّد العداد وبيغيّر حالتها لو وصلت حد الاستخدام.</summary>
    public async Task<Result<SilkScreenRegistry>> RegisterScreenUseAsync(string screenNo, int? jobId = null,
        decimal? jobCostShare = null, CancellationToken cancellationToken = default)
    {
        var screen = await _db.SilkScreenRegistries.FirstOrDefaultAsync(s => s.ScreenNo == screenNo.Trim(), cancellationToken);
        if (screen is null)
            return Result.Failure<SilkScreenRegistry>(new Error("screen.missing", "الشبلونة غير مسجلة — سجّلها الأول"));

        screen.UsageCount++;
        screen.JobId = jobId ?? screen.JobId;
        if (screen.UsageCount >= screen.MaxUses) screen.State = "needs_refresh";

        if (jobId is not null && jobCostShare is > 0m)
        {
            var line = await _db.PrintingCostLines
                .FirstOrDefaultAsync(l => l.JobId == jobId && l.Category == "screen" && l.Description == screen.ScreenNo,
                    cancellationToken);
            if (line is null)
            {
                _db.PrintingCostLines.Add(new PrintingCostLine
                {
                    JobId = jobId.Value, Category = "screen", Description = screen.ScreenNo,
                    Amount = RoundingPolicy.Money(jobCostShare.Value), IsFixed = true, Basis = "شبلونة"
                });
            }
            else
            {
                line.Amount = RoundingPolicy.Money(jobCostShare.Value);
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(screen);
    }

    public async Task<Result> SetScreenStateAsync(int screenId, string state, CancellationToken cancellationToken = default)
    {
        if (state is not ("ready" or "needs_refresh" or "damaged"))
            return Result.Failure(new Error("screen.state", "حالة غير معروفة"));

        var screen = await _db.SilkScreenRegistries.FirstOrDefaultAsync(s => s.Id == screenId, cancellationToken);
        if (screen is null) return Result.Failure(new Error("screen.missing", "الشبلونة غير موجودة"));

        screen.State = state;
        if (state == "ready") screen.UsageCount = 0;
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private static string ScreenStateLabel(string state) => state switch
    {
        "ready" => "جاهزة",
        "needs_refresh" => "تحتاج تجديد",
        "damaged" => "تالفة",
        _ => state
    };

    // ── ١٢٠ استهلاك فعلي مقابل مقدر ──────────────────────────────────────────
    /// <summary>
    /// الحبر المقدر من حاسبة الأمر مقابل الحبر المصروف فعلاً من المخزن،
    /// والتنبيه لو الفرق أكبر من ١٥٪، ومتوسط الاستهلاك بيتحدث تلقائيًا.
    /// </summary>
    public async Task<ConsumptionVariance?> ConsumptionVarianceAsync(int jobId,
        CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.AsNoTracking().Include(j => j.Colors).Include(j => j.Sizes)
            .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return null;

        var estimatedGrams = RoundingPolicy.Quantity(job.Colors.Sum(color =>
        {
            var area = color.PrintAreaCm2 > 0m
                ? color.PrintAreaCm2
                : job.Sizes.Select(s => s.DropWidthCm * (s.DropNeckCm + s.DropSleeveCm)).DefaultIfEmpty(0m).Max();
            var gramsPerPiece = color.InkGramsPerPiece > 0m
                ? color.InkGramsPerPiece
                : area * color.GramsPerCm2 * (color.CoveragePct <= 0m ? 1m : color.CoveragePct / 100m);
            return gramsPerPiece * job.QtyRequired;
        }));

        var inkItemIds = await _db.Items.AsNoTracking()
            .Where(i => i.MaterialKind == "ink")
            .Select(i => i.Id).ToListAsync(cancellationToken);

        // ربط مباشر بدل SelectMany على التنقل — SQLite مايدعمش APPLY.
        var issuedLines = await (
            from issue in _db.PrintingMaterialIssues.AsNoTracking()
            join line in _db.PrintingMaterialIssueLines.AsNoTracking() on issue.Id equals line.IssueId
            where issue.JobId == jobId
            select new { issue.Kind, line.ItemId, line.Qty }).ToListAsync(cancellationToken);

        var actualGrams = 0m;
        foreach (var line in issuedLines.Where(l => inkItemIds.Contains(l.ItemId)))
        {
            var item = await _db.Items.AsNoTracking().Where(i => i.Id == line.ItemId)
                .Select(i => new { i.BaseUnit }).FirstOrDefaultAsync(cancellationToken);
            var qty = line.Kind == "return" ? -line.Qty : line.Qty;
            // الحبر بيتصرف بالكجم غالبًا، والاستهلاك بيتحسب بالجرام.
            actualGrams += (item?.BaseUnit ?? string.Empty).Contains("كجم", StringComparison.Ordinal)
                           || (item?.BaseUnit ?? string.Empty).Contains("kg", StringComparison.OrdinalIgnoreCase)
                ? qty * 1000m
                : qty;
        }

        return new ConsumptionVariance(job.Id, job.JobNumber, estimatedGrams, RoundingPolicy.Quantity(actualGrams),
            RoundingPolicy.Quantity(actualGrams - estimatedGrams));
    }

    /// <summary>تحديث متوسط الاستهلاك لكل سم² بعد الأمر عشان التقدير الجاي يبقى أدق.</summary>
    public async Task<Result> UpdateConsumptionAveragesAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.AsNoTracking().Include(j => j.Colors).Include(j => j.Sizes)
            .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return Result.Failure(new Error("silk.missing", "أمر الطباعة غير موجود"));

        var variance = await ConsumptionVarianceAsync(jobId, cancellationToken);
        if (variance is null || variance.ActualGrams <= 0m) return Result.Success();

        var area = job.Colors.Sum(color => color.PrintAreaCm2 > 0m
            ? color.PrintAreaCm2
            : job.Sizes.Select(s => s.DropWidthCm * (s.DropNeckCm + s.DropSleeveCm)).DefaultIfEmpty(0m).Max());
        var pieces = Math.Max(1, job.QtyRequired * Math.Max(1, job.Colors.Count));
        if (area <= 0m) return Result.Success();

        var gramsPerCm2 = variance.ActualGrams / (area * pieces);
        var average = await _db.SilkConsumptionAverages.FirstOrDefaultAsync(a => a.MaterialKind == "ink",
            cancellationToken);
        if (average is null)
        {
            average = new SilkConsumptionAverage { MaterialKind = "ink" };
            _db.SilkConsumptionAverages.Add(average);
        }

        var samples = average.Samples;
        average.GramsPerCm2 = RoundingPolicy.Round(
            (average.GramsPerCm2 * samples + gramsPerCm2) / (samples + 1), 6);
        average.Samples = samples + 1;
        average.UpdatedAt = _clock.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    // ── ١٢١ إغلاق الأمر بالتكلفة الفعلية ─────────────────────────────────────
    public async Task<JobCloseCost?> JobCostAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.AsNoTracking().Include(j => j.CostLines)
            .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return null;

        // الأجر من سجلات أمر الإنتاج المربوط — نفس المصدر اللي المسير والتكلفة بيقروا منه.
        // لو أكتر من أمر سلك مربوطين بنفس أمر الإنتاج مفيش نسبة محددة بينهم، فبنسيب الأجر صفر
        // بدل ما نعدّه مرتين على أمرين.
        var sharesOrder = job.ProductionOrderId is int sharedOrderId
            && await _db.PrintingJobs.AsNoTracking().AnyAsync(
                j => j.ProductionOrderId == sharedOrderId && j.Id != jobId && !j.IsDeleted, cancellationToken);
        var labour = job.ProductionOrderId is int linkedOrderId && !sharesOrder
            ? await _db.ProductionLogs.AsNoTracking()
                .Where(l => l.ProductionOrderId == linkedOrderId)
                .SumAsync(l => (decimal?)l.Wage, cancellationToken) ?? 0m
            : 0m;
        var quality = await _db.PrintingQualityIssues.AsNoTracking().Where(q => q.JobId == jobId)
            .SumAsync(q => (decimal?)(q.Cost + q.ReprintCost), cancellationToken) ?? 0m;

        var estimated = job.CostLines.Count > 0
            ? RoundingPolicy.Money(job.CostLines.Sum(l => l.Amount))
            : RoundingPolicy.Money(job.CostPerPiece * job.QtyRequired);
        if (estimated == 0m && job.EstimatedCostTotal > 0m) estimated = job.EstimatedCostTotal;

        // نفس التعريف الواحد اللي كل الشاشات بتقرا منه — والتكلفة الفعلية بتعلّم
        // لو فيها خامات تقديرية أو عمالة مش مسجّلة.
        var unified = await new PrintingJobCostService(_db).ComputeAsync(new[] { jobId }, cancellationToken);
        var figures = unified.TryGetValue(jobId, out var computed) ? computed : null;

        var materials = figures is null ? RoundingPolicy.Money(job.MaterialActualCost) : figures.Materials;
        // كل سطر في شاشة الإغلاق من نفس التعريف الموحّد، عشان الخامات + العمالة + الهالك + المكن
        // تساوي الإجمالي بالقرش. قبل كده العمالة كانت بتتقري من مصدر تاني (سجلات أمر الإنتاج)
        // والهالك من جدول تاني، فالسطور ما كانتش بتجمع على الإجمالي اللي جاي من التعريف الموحّد.
        labour = figures?.Labour ?? RoundingPolicy.Money(labour);
        quality = figures?.Waste ?? RoundingPolicy.Money(quality);
        var actual = figures?.Total ?? RoundingPolicy.Money(materials + labour + quality);
        return new JobCloseCost(job.Id, job.JobNumber, estimated, materials, RoundingPolicy.Money(labour),
            RoundingPolicy.Money(quality), actual,
            figures?.MaterialsActual ?? job.MaterialActualCost > 0m,
            figures?.LaborRecorded ?? labour > 0m,
            figures?.Machine ?? 0m);
    }

    /// <summary>إغلاق الأمر بتكلفته الفعلية (خامات + عمالة + هالك/جودة) ومقارنتها بالمقدر.</summary>
    public async Task<Result<PrintingJob>> CloseWithActualCostAsync(int jobId, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Printing, PermissionAction.Edit))
            return Result.Failure<PrintingJob>(new Error("silk.permission", "لا تملك صلاحية إغلاق أمر طباعة"));

        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null) return Result.Failure<PrintingJob>(new Error("silk.missing", "أمر الطباعة غير موجود"));
        if (job.ClosedAt is not null)
            return Result.Failure<PrintingJob>(new Error("silk.closed", "الأمر مقفول بالفعل"));

        var cost = await JobCostAsync(jobId, cancellationToken);
        if (cost is null) return Result.Failure<PrintingJob>(new Error("silk.missing", "أمر الطباعة غير موجود"));

        job.EstimatedCostTotal = cost.Estimated;
        job.ActualCost = cost.Actual;
        job.CostVariance = cost.Variance;
        job.CostVariancePct = cost.VariancePct;
        job.ClosedAt = _clock.UtcNow;
        job.ClosedByUserId = _currentUser.UserId;
        job.CloseNotes = notes;
        job.Status = PrintingJobStatus.Completed;

        await _db.SaveChangesAsync(cancellationToken);
        await UpdateConsumptionAveragesAsync(jobId, cancellationToken);

        await _audit.WriteAsync("silk.close.actualCost", nameof(PrintingJob), job.Id.ToString(),
            newValueJson: $"estimated={cost.Estimated};actual={cost.Actual};variance={cost.Variance};" +
                          $"materials={(cost.MaterialsActual ? "actual" : "estimated")};" +
                          $"labour={(cost.LaborRecorded ? "recorded" : "missing")}",
            reason: notes, cancellationToken: cancellationToken);

        return Result.Success(job);
    }

    // ── ١٢٢ إجراء تصحيحي ─────────────────────────────────────────────────────
    public async Task<Result<PrintingCorrectiveAction>> CreateCorrectiveActionAsync(int jobId, int? issueId,
        string action, string responsibleName, DateOnly dueDate, string? details = null,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Printing, PermissionAction.Create))
            return Result.Failure<PrintingCorrectiveAction>(new Error("silk.permission", "لا تملك صلاحية تسجيل إجراء تصحيحي"));
        if (action is not ("reprint" or "discount" or "repair" or "other"))
            return Result.Failure<PrintingCorrectiveAction>(new Error("quality.action", "الإجراء لازم يكون إعادة طباعة / خصم / إصلاح / أخرى"));
        if (string.IsNullOrWhiteSpace(responsibleName))
            return Result.Failure<PrintingCorrectiveAction>(new Error("quality.responsible", "المسؤول عن الإجراء مطلوب"));

        var job = await _db.PrintingJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return Result.Failure<PrintingCorrectiveAction>(new Error("silk.missing", "أمر الطباعة غير موجود"));

        var record = new PrintingCorrectiveAction
        {
            JobId = jobId,
            IssueId = issueId,
            Action = action,
            Details = details,
            ResponsibleName = responsibleName.Trim(),
            DueDate = dueDate,
            Status = "open",
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        _db.PrintingCorrectiveActions.Add(record);
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(record);
    }

    public async Task<Result> CloseCorrectiveActionAsync(int actionId, string? notes = null,
        CancellationToken cancellationToken = default)
    {
        var record = await _db.PrintingCorrectiveActions.FirstOrDefaultAsync(a => a.Id == actionId, cancellationToken);
        if (record is null) return Result.Failure(new Error("quality.missing", "الإجراء غير موجود"));
        if (record.Status != "open") return Result.Failure(new Error("quality.done", "الإجراء مقفول بالفعل"));

        record.Status = "done";
        record.ClosedAt = _clock.UtcNow;
        record.CloseNotes = notes;
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>تقرير الإجراءات المفتوحة: المتأخر منها الأول.</summary>
    public async Task<IReadOnlyList<CorrectiveActionRow>> OpenCorrectiveActionsAsync(CancellationToken cancellationToken = default)
    {
        var today = _clock.Today;
        var rows = await (from action in _db.PrintingCorrectiveActions.AsNoTracking()
                          join job in _db.PrintingJobs.AsNoTracking() on action.JobId equals job.Id
                          where action.Status == "open"
                          orderby action.DueDate
                          select new { action, job.JobNumber }).ToListAsync(cancellationToken);

        return rows.Select(row => new CorrectiveActionRow(row.action.Id, row.action.JobId, row.JobNumber,
            row.action.IssueId, row.action.Action, CorrectiveLabel(row.action.Action), row.action.Details,
            row.action.ResponsibleName, row.action.DueDate, row.action.Status, row.action.DueDate < today)).ToList();
    }

    private static string CorrectiveLabel(string action) => action switch
    {
        "reprint" => "إعادة طباعة",
        "discount" => "خصم",
        "repair" => "إصلاح",
        _ => "أخرى"
    };

    // ── ١٢٣ رسالة حالة الطلب ─────────────────────────────────────────────────
    /// <summary>
    /// رسالة واتساب جاهزة بحالة الطلب: رقم الأمر والمرحلة والتسليم المتوقع،
    /// بدل ما الموظف يكتبها كل مرة.
    /// </summary>
    public async Task<string?> BuildStatusMessageAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted,
            cancellationToken);
        if (job is null) return null;

        var customer = await _db.Customers.AsNoTracking().Where(c => c.Id == job.CustomerId)
            .Select(c => c.Name).FirstOrDefaultAsync(cancellationToken) ?? "عميلنا العزيز";
        var order = job.ProductionOrderId is null
            ? null
            : await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == job.ProductionOrderId,
                cancellationToken);

        var stage = job.Status switch
        {
            PrintingJobStatus.Prep => "تجهيز الشبلونات والأفلام",
            PrintingJobStatus.Printing => "جاري الطباعة",
            PrintingJobStatus.Dryer => "التجفيف",
            PrintingJobStatus.Quality => "مراجعة الجودة",
            PrintingJobStatus.Completed => "تم التسليم",
            PrintingJobStatus.Cancelled => "ملغي",
            _ => job.Status
        };

        var expected = order?.DueDate;
        var message = $"مرحبًا {customer}،\n" +
                      $"بنطمّنك على أمر {job.JobNumber}" +
                      (string.IsNullOrWhiteSpace(job.DesignName) ? string.Empty : $" — {job.DesignName}") +
                      $"\nالحالة: {stage}" +
                      $"\nالكمية: {job.QtyRequired} قطعة (تم طباعة {job.QtyPrinted})" +
                      (expected is null ? string.Empty : $"\nالتسليم المتوقع: {expected:yyyy-MM-dd}") +
                      "\nأي استفسار تحت أمرك.";

        job.StatusMessageSentAt = _clock.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        return message;
    }
}
