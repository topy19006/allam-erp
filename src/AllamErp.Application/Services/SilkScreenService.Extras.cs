using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر في جدول الخلطة: اللون والشبلونة ونوع الحبر وترتيب الطباعة.</summary>
public sealed record SilkMixLine(int ColorNo, string ColorName, string? InkType, string? ScreenNo, int PrintOrder);

/// <summary>سطر في جدول السقوط: المقاس والمسافات من الرقبة والكم والعرض.</summary>
public sealed record SilkSizeDrop(string SizeName, int QtyRequired, decimal DropNeckCm, decimal DropSleeveCm,
    decimal DropWidthCm);

/// <summary>سطر في مصفوفة ألوان القماش: لون القماش والألوان المطبوعة عليه وترتيبه.</summary>
public sealed record SilkFabricRow(string FabricColorName, int PrintOrder, string? Notes,
    IReadOnlyList<string> ColorsPrinted);

/// <summary>المواصفات الفنية للأمر: الخلطة والسقوط ومصفوفة ألوان القماش.</summary>
public sealed record SilkTechSheet(int JobId, string JobNumber, string JobTitle, string CustomerName,
    IReadOnlyList<SilkMixLine> Mix, IReadOnlyList<SilkSizeDrop> Sizes, IReadOnlyList<SilkFabricRow> FabricColors);

public sealed record SilkMaterialRow(int Id, string IssueNumber, string Kind, string KindLabel, DateOnly IssueDate,
    int LinesCount, decimal TotalCost, string? Notes, string WarehouseName, string? JournalNumber);

public sealed record SilkMaterialLine(int ItemId, decimal Qty, decimal UnitCost, decimal TotalCost, string ItemName);

public sealed record SilkQualityRow(int Id, DateOnly IssueDate, string IssueType, int Qty, int ReprintQty,
    decimal Cost, decimal ReprintCost, string? Reason, string? Action);

public sealed record SilkQualityTypeStat(string IssueType, int Times, int Qty, int ReprintQty, decimal Cost);

public sealed record SilkProfitRow(int JobId, string JobNumber, string JobTitle, string CustomerName,
    int EffectiveQty, decimal Revenue, decimal Materials, decimal Labor, decimal Waste, decimal Profit,
    decimal? ProfitPct, decimal EstimatedCost, bool IsLoss, bool CostMissing = false,
    // false = مفيش أجر قطعة مسجّل على أي سطر مرحلة، يعني العمالة مش داخلة في التكلفة
    // والهامش محسوب على الخامات والهالك بس. الشاشة لازم تقول كده.
    bool LaborRecorded = true,
    // تكلفة الماكينة (كهرباء/إيجار/إهلاك) — جزء من التعريف الواحد مش رقم منفصل.
    decimal Machine = 0m,
    // false = الخامات اللي في الصف تقديرية، مفيش سند صرف فعلي على الأمر.
    bool MaterialsActual = false);

public sealed record SilkProductivity(int Jobs, int Pieces, int Defects, int ReprintPieces, decimal Hours,
    decimal PiecesPerHour, decimal DefectPct, decimal ReprintRate, decimal Revenue);

public sealed record SilkProductivityResult(SilkProductivity Current, SilkProductivity Previous,
    string PeriodLabel, string PreviousLabel);

public sealed record SilkSettlementResult(int JobId, decimal AmountDue, decimal Collected, decimal Discount,
    decimal Difference, bool IsClosed, DateTime? ClosedAt, string? ClosedByName, string PaymentStatus,
    decimal Remaining);

public sealed record SilkChangeLogRow(long Id, string EntityType, int EntityId, string FieldName, string? OldValue,
    string? NewValue, string? Reason, string? ChangedByName, DateTime ChangedAt);

public sealed record SilkApprovalRow(int Id, string Kind, string EntityType, int EntityId, decimal? Amount,
    decimal? Pct, string? Reason, string ApprovedByName, DateTime ApprovedAt);

/// <summary>
/// الجزء الثاني من قسم السلك سكرين: الخلطة والسقوط ومصفوفة ألوان القماش، صرف وإرجاع الخامات،
/// مشاكل الجودة وإعادة الطباعة، التسوية والإغلاق، التعديل بموافقة مع سجل تغييرات، الربحية والإنتاجية.
/// </summary>
public sealed partial class SilkScreenService
{
    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    // ===== ٢، ٣، ٤: جدول الخلطة + السقوط + مصفوفة ألوان القماش =====

    public async Task<SilkTechSheet?> GetTechSheetAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var job = await _db.PrintingJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is null) return null;

        var customerName = await _db.Customers.Where(c => c.Id == job.CustomerId).Select(c => c.Name)
            .FirstOrDefaultAsync(cancellationToken) ?? "—";

        var mix = await _db.PrintingJobColors.AsNoTracking().Where(c => c.JobId == jobId)
            .OrderBy(c => c.ColorNo)
            .Select(c => new SilkMixLine(c.ColorNo, c.ColorName, c.InkType, c.ScreenNo, c.PrintOrder))
            .ToListAsync(cancellationToken);

        var sizes = await _db.PrintingJobSizes.AsNoTracking().Where(s => s.JobId == jobId)
            .OrderBy(s => s.Id)
            .Select(s => new SilkSizeDrop(s.SizeName, s.QtyRequired, s.DropNeckCm, s.DropSleeveCm, s.DropWidthCm))
            .ToListAsync(cancellationToken);

        var fabrics = await _db.PrintingFabricColors.AsNoTracking().Where(f => f.JobId == jobId)
            .Include(f => f.Lines)
            .OrderBy(f => f.PrintOrder).ThenBy(f => f.Id)
            .ToListAsync(cancellationToken);

        var fabricRows = fabrics
            .Select(f => new SilkFabricRow(f.FabricColorName, f.PrintOrder, f.Notes,
                f.Lines.OrderBy(l => l.ColorNo).Select(l => l.ColorName).ToList()))
            .ToList();

        return new SilkTechSheet(job.Id, job.JobNumber, job.DesignName ?? "—", customerName, mix, sizes, fabricRows);
    }

    /// <summary>حفظ الخلطة والسقوط ومصفوفة ألوان القماش لأمر واحد — الجداول الثلاثة بتتبدل مع بعض.</summary>
    public async Task<Result<SilkTechSheet>> SaveTechSheetAsync(int jobId, IReadOnlyList<SilkMixLine> mix,
        IReadOnlyList<SilkSizeDrop> sizes, IReadOnlyList<SilkFabricRow> fabricColors,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Printing, PermissionAction.Edit))
            return Result.Failure<SilkTechSheet>(new Error("silk.permission", "لا تملك صلاحية تعديل أمر طباعة"));

        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null) return Result.Failure<SilkTechSheet>(new Error("silk.missing", "أمر الطباعة غير موجود"));
        if (job.ClosedAt is not null)
            return Result.Failure<SilkTechSheet>(new Error("silk.closed", "الأمر مقفول — افتحه قبل التعديل"));

        foreach (var line in mix)
        {
            if (string.IsNullOrWhiteSpace(line.ColorName))
                return Result.Failure<SilkTechSheet>(new Error("silk.mix", "اسم اللون مطلوب في كل سطر من الخلطة"));
        }

        foreach (var size in sizes)
        {
            if (string.IsNullOrWhiteSpace(size.SizeName))
                return Result.Failure<SilkTechSheet>(new Error("silk.size", "اسم المقاس مطلوب في جدول السقوط"));
        }

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        // قاعدة المصنع: الأسود آخر لون في البرس. بنعيد الترقيم قبل الحفظ عشان الترتيب
        // يفضل صح مهما كانت الإضافات، ولو الإعداد مقفول بنسيب ترتيب المستخدم زي ما هو.
        var blackLast = await _settings.GetBoolAsync(SettingKeys.SilkBlackLast, true, cancellationToken);
        var printOrders = blackLast
            ? AllamErp.Domain.Common.SilkPressOrder.Renumber(mix.Select(line => (string?)line.ColorName))
            : null;

        var oldMix = await _db.PrintingJobColors.Where(c => c.JobId == jobId).ToListAsync(cancellationToken);
        _db.PrintingJobColors.RemoveRange(oldMix);
        for (var index = 0; index < mix.Count; index++)
        {
            var line = mix[index];
            _db.PrintingJobColors.Add(new PrintingJobColor
            {
                JobId = jobId,
                ColorNo = line.ColorNo,
                ColorName = line.ColorName.Trim(),
                InkType = line.InkType,
                ScreenNo = line.ScreenNo,
                PrintOrder = printOrders is null ? line.PrintOrder : printOrders[index]
            });
        }

        var oldSizes = await _db.PrintingJobSizes.Where(s => s.JobId == jobId).ToListAsync(cancellationToken);
        var oldPrinted = oldSizes.ToDictionary(s => s.SizeName, s => (s.QtyPrinted, s.DefectQty));
        _db.PrintingJobSizes.RemoveRange(oldSizes);
        foreach (var size in sizes)
        {
            var carried = oldPrinted.TryGetValue(size.SizeName, out var previous) ? previous : (0, 0);
            _db.PrintingJobSizes.Add(new PrintingJobSize
            {
                JobId = jobId,
                SizeName = size.SizeName.Trim(),
                QtyRequired = size.QtyRequired,
                QtyPrinted = carried.Item1,
                DefectQty = carried.Item2,
                DropNeckCm = size.DropNeckCm,
                DropSleeveCm = size.DropSleeveCm,
                DropWidthCm = size.DropWidthCm
            });
        }

        var oldFabrics = await _db.PrintingFabricColors.Where(f => f.JobId == jobId).ToListAsync(cancellationToken);
        var oldFabricIds = oldFabrics.Select(f => f.Id).ToList();
        if (oldFabricIds.Count > 0)
        {
            var oldLines = await _db.PrintingFabricColorLines.Where(l => oldFabricIds.Contains(l.FabricColorId))
                .ToListAsync(cancellationToken);
            _db.PrintingFabricColorLines.RemoveRange(oldLines);
        }
        _db.PrintingFabricColors.RemoveRange(oldFabrics);

        var order = 1;
        foreach (var fabric in fabricColors)
        {
            if (string.IsNullOrWhiteSpace(fabric.FabricColorName))
                return Result.Failure<SilkTechSheet>(new Error("silk.fabric", "اسم لون القماش مطلوب"));

            var row = new PrintingFabricColor
            {
                JobId = jobId,
                FabricColorName = fabric.FabricColorName.Trim(),
                PrintOrder = fabric.PrintOrder > 0 ? fabric.PrintOrder : order,
                Notes = fabric.Notes
            };
            var colorNo = 1;
            foreach (var color in fabric.ColorsPrinted.Where(c => !string.IsNullOrWhiteSpace(c)))
            {
                row.Lines.Add(new PrintingFabricColorLine
                {
                    ColorNo = colorNo++,
                    ColorName = color.Trim()
                });
            }
            _db.PrintingFabricColors.Add(row);
            order++;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("silk.techsheet", nameof(PrintingJob), jobId.ToString(),
            newValueJson: $"mix={mix.Count};sizes={sizes.Count};fabrics={fabricColors.Count}",
            cancellationToken: cancellationToken);

        return Result.Success((await GetTechSheetAsync(jobId, cancellationToken))!);
    }

    // ===== ٥: صرف وإرجاع خامات الطباعة =====

    /// <summary>
    /// صرف خامات على أمر طباعة: بيخرج من المخزن بالتكلفة المتوسطة، ويعمل قيد تكلفة،
    /// ويزوّد التكلفة الفعلية للأمر لوحده.
    /// </summary>
    public async Task<Result<PrintingMaterialIssue>> IssueMaterialsAsync(int jobId, int warehouseId, DateOnly date,
        IReadOnlyList<(int ItemId, decimal Qty)> lines, string? notes = null,
        CancellationToken cancellationToken = default) =>
        await MoveMaterialsAsync(jobId, warehouseId, date, lines, "issue", notes, cancellationToken);

    /// <summary>إرجاع خامات من أمر طباعة للمخزن: بيرجّع الكمية بالتكلفة المتوسطة ويقلّل التكلفة الفعلية.</summary>
    public async Task<Result<PrintingMaterialIssue>> ReturnMaterialsAsync(int jobId, int warehouseId, DateOnly date,
        IReadOnlyList<(int ItemId, decimal Qty)> lines, string? notes = null,
        CancellationToken cancellationToken = default) =>
        await MoveMaterialsAsync(jobId, warehouseId, date, lines, "return", notes, cancellationToken);

    private async Task<Result<PrintingMaterialIssue>> MoveMaterialsAsync(int jobId, int warehouseId, DateOnly date,
        IReadOnlyList<(int ItemId, decimal Qty)> lines, string kind, string? notes,
        CancellationToken cancellationToken)
    {
        if (!_currentUser.HasPermission(Modules.Printing, PermissionAction.Create))
            return Result.Failure<PrintingMaterialIssue>(new Error("silk.permission", "لا تملك صلاحية صرف خامات"));
        if (lines.Count == 0)
            return Result.Failure<PrintingMaterialIssue>(new Error("silk.lines", "لا توجد سطور في السند"));

        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null)
            return Result.Failure<PrintingMaterialIssue>(new Error("silk.missing", "أمر الطباعة غير موجود"));
        if (job.ClosedAt is not null)
            return Result.Failure<PrintingMaterialIssue>(new Error("silk.closed", "الأمر مقفول — افتحه قبل الصرف"));

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId && !w.IsDeleted,
            cancellationToken);
        if (warehouse is null)
            return Result.Failure<PrintingMaterialIssue>(new Error("silk.warehouse", "المخزن غير موجود"));

        var allowNegative = await _settings.GetBoolAsync(SettingKeys.AllowNegativeStock, false, cancellationToken);
        var isReturn = kind == "return";

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var issue = new PrintingMaterialIssue
        {
            JobId = jobId,
            IssueNumber = await _numbers.NextAsync(DocumentNumber.MaterialIssue, date.Year, cancellationToken),
            Kind = isReturn ? "return" : "issue",
            WarehouseId = warehouseId,
            IssueDate = date,
            Notes = notes,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        var totalCost = 0m;
        var movements = new List<(PrintingMaterialIssueLine Line, StockMovement Movement)>();
        foreach (var (itemId, qty) in lines)
        {
            if (qty <= 0m)
                return Result.Failure<PrintingMaterialIssue>(new Error("silk.qty", "الكمية لازم تكون أكبر من صفر"));

            var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);
            if (item is null)
                return Result.Failure<PrintingMaterialIssue>(new Error("silk.item", "الصنف غير موجود"));

            var balance = await _db.StockBalances
                .FirstOrDefaultAsync(b => b.ItemId == itemId && b.WarehouseId == warehouseId, cancellationToken);
            var available = balance?.Qty ?? 0m;

            if (!isReturn && !allowNegative && available < qty)
                return Result.Failure<PrintingMaterialIssue>(new Error("silk.stock",
                    $"الرصيد غير كافٍ للصنف {item.Name}: المتاح {available} والمطلوب {qty}"));

            // منع الصرف من دفعة منتهية في صرف خامات الطباعة كمان (بند ٩٧).
            if (!isReturn)
            {
                var expiredQty = await _db.ItemBatches
                    .Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId && b.QtyRemaining > 0m
                                && b.ExpiryDate != null && b.ExpiryDate < date)
                    .SumAsync(b => (decimal?)b.QtyRemaining, cancellationToken) ?? 0m;
                var usable = RoundingPolicy.Quantity(available - expiredQty);
                if (!allowNegative && usable < qty)
                    return Result.Failure<PrintingMaterialIssue>(new Error("silk.expired",
                        $"الرصيد الصالح للصنف {item.Name} {usable} فقط، وفيه {expiredQty} منتهي الصلاحية لا يُصرف"));
            }

            if (isReturn)
            {
                var netIssued = await NetIssuedQtyAsync(jobId, itemId, cancellationToken);
                if (qty > netIssued)
                    return Result.Failure<PrintingMaterialIssue>(new Error("silk.return",
                        $"الإرجاع أكبر من الصافي المصروف للصنف {item.Name}: الصافي {netIssued}"));
            }

            var unitCost = item.AvgCost;
            var cost = RoundingPolicy.Money(qty * unitCost);
            totalCost += cost;

            if (balance is not null)
            {
                balance.Qty = RoundingPolicy.Quantity(balance.Qty + (isReturn ? qty : -qty));
                balance.UpdatedAt = _clock.UtcNow;
            }
            else if (isReturn)
            {
                _db.StockBalances.Add(new StockBalance
                {
                    ItemId = itemId, WarehouseId = warehouseId, Qty = RoundingPolicy.Quantity(qty),
                    UpdatedAt = _clock.UtcNow
                });
            }

            var movement = new StockMovement
            {
                ItemId = itemId,
                WarehouseId = warehouseId,
                MovementType = isReturn ? "return" : "issue",
                Qty = RoundingPolicy.Quantity(isReturn ? qty : -qty),
                UnitCost = unitCost,
                TotalCost = cost,
                PrintingJobId = jobId,
                ReferenceType = nameof(PrintingMaterialIssue),
                Reason = isReturn ? "إرجاع خامات طباعة" : "صرف خامات طباعة",
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            };
            _db.StockMovements.Add(movement);

            var issueLine = new PrintingMaterialIssueLine
            {
                ItemId = itemId, Qty = qty, UnitCost = unitCost, TotalCost = cost
            };
            issue.Lines.Add(issueLine);
            movements.Add((issueLine, movement));
        }

        issue.TotalCost = RoundingPolicy.Money(totalCost);

        // السند بيتحفظ قبل الترحيل عشان القيد ياخد رقمه كمرجع — القيد المرحّل مايتعدلش بعد كده.
        _db.PrintingMaterialIssues.Add(issue);
        await _db.SaveChangesAsync(cancellationToken);

        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        var cogsId = await _posting.ResolveAccountIdAsync(AccountKeys.CostOfGoodsSold, cancellationToken);
        if (inventoryId is null || cogsId is null)
            return Result.Failure<PrintingMaterialIssue>(new Error("silk.mapping", "ربط الحسابات غير مكتمل"));

        var description = $"{(isReturn ? "إرجاع" : "صرف")} خامات طباعة {issue.IssueNumber} — {job.JobNumber}";
        var posted = await _posting.PostAsync(new PostJournalRequest(date, isReturn
            ? new[]
            {
                new JournalLineRequest(inventoryId.Value, issue.TotalCost, 0m, null, description),
                new JournalLineRequest(cogsId.Value, 0m, issue.TotalCost, null, description)
            }
            : new[]
            {
                new JournalLineRequest(cogsId.Value, issue.TotalCost, 0m, null, description),
                new JournalLineRequest(inventoryId.Value, 0m, issue.TotalCost, null, description)
            }, "system", description, nameof(PrintingMaterialIssue), issue.Id), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            // السند رجع في القاعدة والكيان فاضل متتبَّع بالـId — بيتشال مع سطوره وحركاته.
            foreach (var (line, movement) in movements)
            {
                EntityTracker.Detach(_db, line);
                EntityTracker.Detach(_db, movement);
            }
            EntityTracker.Detach(_db, issue);
            return Result.Failure<PrintingMaterialIssue>(posted.Error);
        }

        issue.JournalEntryId = posted.Value.Id;
        job.MaterialActualCost = RoundingPolicy.Money(
            Math.Max(0m, job.MaterialActualCost + (isReturn ? -issue.TotalCost : issue.TotalCost)));

        await _db.SaveChangesAsync(cancellationToken);

        // بعد الحفظ الأول الأرقام بتتحدد، فبنربط كل سطر بحركته المخزنية.
        foreach (var (line, movement) in movements)
        {
            movement.ReferenceId = issue.Id;
            line.StockMovementId = movement.Id;
        }
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync(isReturn ? "silk.material.return" : "silk.material.issue",
            nameof(PrintingMaterialIssue), issue.Id.ToString(),
            newValueJson: $"cost={issue.TotalCost};actual={job.MaterialActualCost}",
            cancellationToken: cancellationToken);

        return Result.Success(issue);
    }

    private async Task<decimal> NetIssuedQtyAsync(int jobId, int itemId, CancellationToken cancellationToken)
    {
        var rows = await _db.PrintingMaterialIssues.Where(i => i.JobId == jobId)
            .Join(_db.PrintingMaterialIssueLines.Where(l => l.ItemId == itemId),
                issue => issue.Id, line => line.IssueId, (issue, line) => new { issue.Kind, line.Qty })
            .ToListAsync(cancellationToken);

        return rows.Sum(r => r.Kind == "return" ? -r.Qty : r.Qty);
    }

    public async Task<IReadOnlyList<SilkMaterialRow>> ListMaterialIssuesAsync(int? jobId,
        CancellationToken cancellationToken = default)
    {
        var query = _db.PrintingMaterialIssues.AsNoTracking().Where(i => jobId == null || i.JobId == jobId.Value);
        var rows = await query.OrderByDescending(i => i.Id).Take(200)
            .Select(i => new
            {
                i.Id, i.IssueNumber, i.Kind, i.IssueDate, i.TotalCost, i.Notes, i.WarehouseId, i.JournalEntryId,
                Lines = i.Lines.Count
            })
            .ToListAsync(cancellationToken);

        var warehouseIds = rows.Select(r => r.WarehouseId).Distinct().ToList();
        var warehouses = await _db.Warehouses.Where(w => warehouseIds.Contains(w.Id))
            .Select(w => new { w.Id, w.NameAr }).ToDictionaryAsync(w => w.Id, w => w.NameAr, cancellationToken);

        var journalIds = rows.Where(r => r.JournalEntryId != null).Select(r => r.JournalEntryId!.Value).ToList();
        var journals = await _db.JournalEntries.Where(j => journalIds.Contains(j.Id))
            .Select(j => new { j.Id, j.EntryNumber }).ToDictionaryAsync(j => j.Id, j => j.EntryNumber,
                cancellationToken);

        return rows.Select(r => new SilkMaterialRow(r.Id, r.IssueNumber, r.Kind,
            r.Kind == "return" ? "إرجاع" : "صرف", r.IssueDate, r.Lines, r.TotalCost, r.Notes,
            warehouses.TryGetValue(r.WarehouseId, out var name) ? name : "—",
            r.JournalEntryId is null ? null
                : journals.TryGetValue(r.JournalEntryId.Value, out var entry) ? entry : null)).ToList();
    }

    public async Task<IReadOnlyList<SilkMaterialLine>> GetMaterialIssueLinesAsync(int issueId,
        CancellationToken cancellationToken = default)
    {
        var lines = await _db.PrintingMaterialIssueLines.AsNoTracking().Where(l => l.IssueId == issueId)
            .ToListAsync(cancellationToken);
        var itemIds = lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await _db.Items.Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Name }).ToDictionaryAsync(i => i.Id, i => i.Name, cancellationToken);

        return lines.Select(l => new SilkMaterialLine(l.ItemId, l.Qty, l.UnitCost, l.TotalCost,
            items.TryGetValue(l.ItemId, out var name) ? name : "—")).ToList();
    }

    // ===== ٦: مشاكل الجودة وإعادة الطباعة =====

    public async Task<Result<PrintingQualityIssue>> RecordQualityIssueAsync(int jobId, DateOnly issueDate,
        string issueType, int qty, int reprintQty, decimal cost, decimal reprintCost, string? reason,
        string? action, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(issueType))
            return Result.Failure<PrintingQualityIssue>(new Error("silk.issueType", "نوع المشكلة مطلوب"));
        if (qty < 0 || reprintQty < 0 || cost < 0m || reprintCost < 0m)
            return Result.Failure<PrintingQualityIssue>(new Error("silk.issueValue", "القيم لا تكون سالبة"));

        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null)
            return Result.Failure<PrintingQualityIssue>(new Error("silk.missing", "أمر الطباعة غير موجود"));

        var issue = new PrintingQualityIssue
        {
            JobId = jobId,
            IssueDate = issueDate,
            IssueType = issueType.Trim(),
            Qty = qty,
            ReprintQty = reprintQty,
            Cost = RoundingPolicy.Money(cost),
            ReprintCost = RoundingPolicy.Money(reprintCost),
            Reason = reason,
            Action = action
        };

        _db.PrintingQualityIssues.Add(issue);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("silk.quality", nameof(PrintingQualityIssue), issue.Id.ToString(),
            newValueJson: $"type={issue.IssueType};qty={qty};reprint={reprintQty}", reason: reason,
            cancellationToken: cancellationToken);

        return Result.Success(issue);
    }

    public async Task<IReadOnlyList<SilkQualityRow>> ListQualityIssuesAsync(int? jobId, DateOnly? from,
        DateOnly? to, CancellationToken cancellationToken = default)
    {
        var query = _db.PrintingQualityIssues.AsNoTracking()
            .Where(i => jobId == null || i.JobId == jobId.Value);
        if (from is not null) query = query.Where(i => i.IssueDate >= from.Value);
        if (to is not null) query = query.Where(i => i.IssueDate <= to.Value);

        return await query.OrderByDescending(i => i.IssueDate).ThenByDescending(i => i.Id).Take(300)
            .Select(i => new SilkQualityRow(i.Id, i.IssueDate, i.IssueType, i.Qty, i.ReprintQty, i.Cost,
                i.ReprintCost, i.Reason, i.Action))
            .ToListAsync(cancellationToken);
    }

    /// <summary>أكتر مشكلة بتتكرر: عدد المرات والكمية وتكلفة الهالك وإعادة الطباعة لكل نوع.</summary>
    public async Task<IReadOnlyList<SilkQualityTypeStat>> QualityReportAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.PrintingQualityIssues.AsNoTracking()
            .Where(i => i.IssueDate >= from && i.IssueDate <= to)
            .GroupBy(i => i.IssueType)
            .Select(g => new SilkQualityTypeStat(g.Key, g.Count(), g.Sum(x => x.Qty), g.Sum(x => x.ReprintQty),
                g.Sum(x => x.Cost + x.ReprintCost)))
            .ToListAsync(cancellationToken);

        return rows.OrderByDescending(r => r.Times).ThenByDescending(r => r.Cost).ToList();
    }

    /// <summary>
    /// المدير = صاحب صلاحية تعديل الإعدادات (نفس تعريف باقي البوابات). الاعتماد على أمر طباعة
    /// صلاحية مش اسم بيتكتب في خانة — والسجل بيتكتب بعده كتوثيق للي حصل.
    /// </summary>
    private bool IsApprover() =>
        _currentUser.UserId is null
            ? !_currentUser.HasSignedOut
            : _currentUser.HasPermission(Modules.Settings, PermissionAction.Edit);

    // ===== ٧: التسوية والإغلاق =====

    /// <summary>
    /// تسوية الأمر: تحصيل كامل، خصم بموافقة مدير مسجّلة، فرق مبرّر، وبعدها قفل الأمر
    /// بسجل يوضح مين قفل وإمتى. المبلغ لازم يطابق المستحق: المحصّل + الخصم + الفرق = المستحق.
    /// </summary>
    public async Task<Result<SilkSettlementResult>> SettleAndCloseAsync(int jobId, decimal collected,
        decimal discount, decimal difference, DateOnly date, string method, string? notes,
        string? approvedByName, string? reason, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Printing, PermissionAction.Edit))
            return Result.Failure<SilkSettlementResult>(new Error("silk.permission", "لا تملك صلاحية تسوية أمر"));

        // الخصم أو الفرق على الأمر: صلاحية مدير، مش اسم في خانة. الاسم بيتسجل من الجلسة.
        if ((discount > 0m || difference > 0m) && !IsApprover())
            return Result.Failure<SilkSettlementResult>(new Error("silk.discountApproval",
                "خصم أو فرق في التسوية محتاج صلاحية مدير (تعديل الإعدادات) — اطلب من المدير يعمل التسوية أو يعدّل المبلغ"));

        if (collected < 0m || discount < 0m || difference < 0m)
            return Result.Failure<SilkSettlementResult>(new Error("silk.settleValue", "القيم لا تكون سالبة"));

        var job = await _db.PrintingJobs.FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted, cancellationToken);
        if (job is null) return Result.Failure<SilkSettlementResult>(new Error("silk.missing", "أمر الطباعة غير موجود"));
        if (job.ClosedAt is not null)
            return Result.Failure<SilkSettlementResult>(new Error("silk.closed", "الأمر مقفول بالفعل"));

        var paidBefore = await PaidAsync(jobId, cancellationToken);
        var figures = PrintingJobAccounting.Summarize(job.QtyRequired, job.QtyPrinted, job.CostPerPiece,
            job.SalePricePerPiece, paidBefore);

        var covered = RoundingPolicy.Money(collected + discount + difference);
        var due = figures.TotalDue;
        if (Math.Abs(covered - due) > 0.05m)
            return Result.Failure<SilkSettlementResult>(new Error("silk.settleTotal",
                $"المبلغ مش مطابق: المستحق {Money(due)} والمحصّل + الخصم + الفرق = {Money(covered)}"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        int? approvalId = null;
        if (discount > 0m || difference > 0m)
        {
            var approval = new ApprovalRecord
            {
                Scope = "printing",
                Kind = "settlement",
                EntityType = nameof(PrintingJob),
                EntityId = jobId,
                Amount = discount,
                Pct = due > 0m ? RoundingPolicy.Percent(discount / due * 100m) : 0m,
                Reason = reason ?? notes,
                RequestedByUserId = _currentUser.UserId,
                RequestedByName = _currentUser.FullName ?? _currentUser.UserName,
                ApprovedByName = _currentUser.FullName ?? _currentUser.UserName ?? (approvedByName ?? "—").Trim(),
                ApprovedByUserId = _currentUser.UserId,
                ApprovedAt = _clock.UtcNow
            };
            _db.ApprovalRecords.Add(approval);
            await _db.SaveChangesAsync(cancellationToken);
            approvalId = approval.Id;
        }

        if (collected > 0m)
        {
            _db.PrintingOrderPayments.Add(new PrintingOrderPayment
            {
                JobId = jobId,
                Amount = RoundingPolicy.Cash(collected),
                PaymentDate = date,
                Method = method,
                Notes = notes,
                CreatedAt = _clock.UtcNow
            });
        }

        var paidAfter = RoundingPolicy.Money(paidBefore + collected);
        job.SettlementDiscount = RoundingPolicy.Money(discount);
        job.SettlementDifference = RoundingPolicy.Money(difference);
        job.ClosedAt = _clock.UtcNow;
        job.ClosedByUserId = _currentUser.UserId;
        job.ClosedByName = _currentUser.FullName ?? _currentUser.UserName;
        job.CloseNotes = notes;
        job.SettledAmount = paidAfter;
        job.SettledDate = date;
        job.IsSettled = true;
        if (job.Status != SilkStatus.Cancelled) job.Status = SilkStatus.Completed;

        var settlement = new PrintingSettlement
        {
            JobId = jobId,
            SettleDate = date,
            AmountDue = due,
            Collected = RoundingPolicy.Money(collected),
            Discount = RoundingPolicy.Money(discount),
            Difference = RoundingPolicy.Money(difference),
            Method = method,
            Notes = notes,
            ApprovalId = approvalId,
            ClosedByUserId = _currentUser.UserId,
            ClosedByName = job.ClosedByName,
            CreatedAt = _clock.UtcNow
        };
        _db.PrintingSettlements.Add(settlement);

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var after = PrintingJobAccounting.Summarize(job.QtyRequired, job.QtyPrinted, job.CostPerPiece,
            job.SalePricePerPiece, paidAfter);

        await _audit.WriteAsync("silk.settle.close", nameof(PrintingJob), jobId.ToString(),
            newValueJson: $"collected={collected};discount={discount};difference={difference};by={job.ClosedByName}",
            reason: reason, cancellationToken: cancellationToken);

        return Result.Success(new SilkSettlementResult(jobId, due, collected, discount, difference, true,
            job.ClosedAt, job.ClosedByName, after.PaymentStatus, after.RemainingBalance));
    }

    // ===== ٨: تعديل أمر بعد الإنشاء بموافقة + سجل تغييرات =====

    /// <summary>
    /// تعديل أمر بعد الحفظ: لازم سبب وموافقة مسجّلة، وكل حقل بيتغير بيتكتب في سجل التغييرات
    /// بالقيمة القديمة والجديدة.
    /// </summary>
    public async Task<Result<PrintingJob>> UpdateWithApprovalAsync(int jobId, SilkJobRequest request,
        string reason, string approvedByName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<PrintingJob>(new Error("silk.reason", "سبب التعديل مطلوب"));
        // تعديل أمر بعد الحفظ: صلاحية مدير، مش اسم في خانة.
        if (!IsApprover())
            return Result.Failure<PrintingJob>(new Error("silk.approval",
                "تعديل أمر بعد الحفظ محتاج صلاحية مدير (تعديل الإعدادات) — اطلب من المدير يعدّل"));

        var job = await _db.PrintingJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId && !j.IsDeleted,
            cancellationToken);
        if (job is null) return Result.Failure<PrintingJob>(new Error("silk.missing", "أمر الطباعة غير موجود"));
        if (job.ClosedAt is not null)
            return Result.Failure<PrintingJob>(new Error("silk.closed", "الأمر مقفول — افتحه قبل التعديل"));

        var before = Snapshot(job);

        var approval = new ApprovalRecord
        {
            Scope = "printing",
            Kind = "edit",
            EntityType = nameof(PrintingJob),
            EntityId = jobId,
            Reason = reason,
            RequestedByUserId = _currentUser.UserId,
            RequestedByName = _currentUser.FullName ?? _currentUser.UserName,
            ApprovedByName = _currentUser.FullName ?? _currentUser.UserName ?? (approvedByName ?? string.Empty).Trim(),
            ApprovedByUserId = _currentUser.UserId,
            ApprovedAt = _clock.UtcNow
        };
        _db.ApprovalRecords.Add(approval);
        await _db.SaveChangesAsync(cancellationToken);

        var updated = await UpdateAsync(jobId, request, cancellationToken);
        if (updated.IsFailure) return updated;

        var after = Snapshot(updated.Value);
        var changed = 0;
        foreach (var (field, oldValue) in before)
        {
            var newValue = after.TryGetValue(field, out var value) ? value : string.Empty;
            if (string.Equals(oldValue, newValue, StringComparison.Ordinal)) continue;

            _db.ChangeLogEntries.Add(new ChangeLogEntry
            {
                EntityType = nameof(PrintingJob),
                EntityId = jobId,
                FieldName = field,
                OldValue = Trim(oldValue),
                NewValue = Trim(newValue),
                Reason = reason,
                ApprovalId = approval.Id,
                ChangedByUserId = _currentUser.UserId,
                ChangedByName = _currentUser.FullName ?? _currentUser.UserName,
                ChangedAt = _clock.UtcNow
            });
            changed++;
        }

        updated.Value.LastEditApprovalId = approval.Id;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("silk.update.approved", nameof(PrintingJob), jobId.ToString(),
            newValueJson: $"fields={changed};approval={approval.Id}", reason: reason,
            cancellationToken: cancellationToken);

        return updated;
    }

    private static Dictionary<string, string> Snapshot(PrintingJob job) => new(StringComparer.Ordinal)
    {
        ["اسم الرسمة"] = job.DesignName ?? string.Empty,
        ["العميل"] = job.CustomerId.ToString(CultureInfo.InvariantCulture),
        ["الأوردر"] = job.ProductionOrderId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
        ["الكمية المطلوبة"] = job.QtyRequired.ToString(CultureInfo.InvariantCulture),
        ["عدد الألوان"] = job.ColorsCount.ToString(CultureInfo.InvariantCulture),
        ["عدد الشبلونات"] = job.ScreensCount.ToString(CultureInfo.InvariantCulture),
        ["نوع الحبر"] = job.InkType ?? string.Empty,
        ["مكان الطباعة"] = job.PrintLocation ?? string.Empty,
        ["كثافة الحرير"] = job.MeshCount?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
        ["حرارة الفرن"] = job.DryerTemp?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
        ["تكلفة القطعة"] = Money(job.CostPerPiece),
        ["سعر بيع القطعة"] = Money(job.SalePricePerPiece),
        ["ملاحظات"] = job.Notes ?? string.Empty
    };

    private static string Trim(string value) => value.Length <= 200 ? value : value[..200];

    public async Task<IReadOnlyList<SilkChangeLogRow>> GetChangeLogAsync(string? entityType, int? entityId,
        int take = 200, CancellationToken cancellationToken = default)
    {
        var query = _db.ChangeLogEntries.AsNoTracking()
            .Where(c => (entityType == null || c.EntityType == entityType)
                        && (entityId == null || c.EntityId == entityId.Value));

        return await query.OrderByDescending(c => c.ChangedAt).ThenByDescending(c => c.Id).Take(take)
            .Select(c => new SilkChangeLogRow(c.Id, c.EntityType, c.EntityId, c.FieldName, c.OldValue, c.NewValue,
                c.Reason, c.ChangedByName, c.ChangedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SilkApprovalRow>> ListApprovalsAsync(string? scope,
        CancellationToken cancellationToken = default)
    {
        var query = _db.ApprovalRecords.AsNoTracking().Where(a => scope == null || a.Scope == scope);
        return await query.OrderByDescending(a => a.ApprovedAt).Take(200)
            .Select(a => new SilkApprovalRow(a.Id, a.Kind, a.EntityType, a.EntityId, a.Amount, a.Pct, a.Reason,
                a.ApprovedByName, a.ApprovedAt))
            .ToListAsync(cancellationToken);
    }

    // ===== ٩: ربحية أوامر الطباعة =====

    /// <summary>
    /// ربحية كل أمر: الإيراد ناقص الخامات والعمالة والهالك، ونسبة الربح، وترتيب الأوامر من الأكسب للأخسر.
    /// الخامات من التكلفة الفعلية المصروفة، والعمالة من سجل مراحل الطباعة، والهالك من مشاكل الجودة.
    /// </summary>
    public async Task<IReadOnlyList<SilkProfitRow>> ProfitabilityReportAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var utcRange1 = LocalDayRange.StartUtc(from);
        var utcRange2 = LocalDayRange.EndUtcInclusive(to);

        // الفلتر على تاريخ الأمر مش على تاريخ التسجيل: أمر تاريخه قديم واتسجل الشهر ده
        // كان بيظهر هنا ويغيب عن لوحة الأوامر اللي بتقرا تاريخ الأمر — نفس الفترة مجموعتين.
        // الأمر بقى له أمر إنتاج دايماً، فتاريخه هو تاريخ أمر الإنتاج.
        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.OrderDate >= from && j.OrderDate <= to)
            .ToListAsync(cancellationToken);

        if (jobs.Count == 0) return Array.Empty<SilkProfitRow>();

        var jobIds = jobs.Select(j => j.Id).ToList();
        var customerIds = jobs.Select(j => j.CustomerId).Distinct().ToList();

        var customers = await _db.Customers.Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name }).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var payments = await _db.PrintingOrderPayments.Where(p => jobIds.Contains(p.JobId))
            .GroupBy(p => p.JobId).Select(g => new { JobId = g.Key, Paid = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.JobId, x => x.Paid, cancellationToken);

        // التكلفة كلها من التعريف الواحد — نفس اللي شاشة ربحية الأمر بتقرا منه،
        // عشان أمر واحد ما يطلعش برقمين مختلفين على شاشتين.
        var costs = await new PrintingJobCostService(_db).ComputeAsync(jobIds, cancellationToken);

        var rows = new List<SilkProfitRow>(jobs.Count);
        foreach (var job in jobs)
        {
            var paid = payments.TryGetValue(job.Id, out var p) ? p : 0m;
            var figures = PrintingJobAccounting.Summarize(job.QtyRequired, job.QtyPrinted, job.CostPerPiece,
                job.SalePricePerPiece, paid);
            var cost = costs.TryGetValue(job.Id, out var c) ? c : null;
            var labor = cost?.Labour ?? 0m;
            var waste = cost?.Waste ?? 0m;
            var machine = cost?.Machine ?? 0m;
            var materials = cost is null ? figures.TotalCost : RoundingPolicy.Money(cost.Materials + cost.Other);
            var revenue = figures.TotalDue;
            // مفيش خامات ولا عمالة ولا هالك = التكلفة مش مسجّلة. مانطلعش ربح = إيراد وهامش ١٠٠٪.
            var costMissing = revenue > 0m && materials + labor + waste == 0m;
            var profit = costMissing
                ? 0m
                : RoundingPolicy.Money(revenue - (cost?.Total ?? materials + labor + waste));
            var pct = MarginMath.MarginPct(revenue, cost?.Total ?? materials + labor + waste, costRecorded: !costMissing);

            rows.Add(new SilkProfitRow(job.Id, job.JobNumber, job.DesignName ?? "—",
                customers.TryGetValue(job.CustomerId, out var name) ? name : "—", figures.EffectiveQty,
                revenue, RoundingPolicy.Money(materials), RoundingPolicy.Money(labor), RoundingPolicy.Money(waste),
                profit, pct, figures.TotalCost, profit < 0m, costMissing,
                cost?.LaborRecorded ?? false, machine, cost?.MaterialsActual ?? false));
        }

        return rows.OrderByDescending(r => r.Profit).ToList();
    }

    // ===== ١٠: إنتاجية الطباعة =====

    /// <summary>
    /// مؤشرات الفترة: قطعة في الساعة، نسبة الهالك، مرات إعادة الطباعة، ومقارنة بالفترة اللي قبلها.
    /// </summary>
    public async Task<SilkProductivityResult> ProductivityAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var length = to.DayNumber - from.DayNumber + 1;
        var previousTo = from.AddDays(-1);
        var previousFrom = previousTo.AddDays(-(Math.Max(1, length) - 1));

        var current = await ProductivityWindowAsync(from, to, cancellationToken);
        var previous = await ProductivityWindowAsync(previousFrom, previousTo, cancellationToken);

        static string Label(DateOnly a, DateOnly b) =>
            $"{a.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} - {b.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";

        return new SilkProductivityResult(current, previous, Label(from, to), Label(previousFrom, previousTo));
    }

    private async Task<SilkProductivity> ProductivityWindowAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken)
    {
        var utcRange3 = LocalDayRange.StartUtc(from);
        var utcRange4 = LocalDayRange.EndUtcInclusive(to);
        var jobs = await _db.PrintingJobs.AsNoTracking()
            .Where(j => !j.IsDeleted && j.CreatedAt >= utcRange3
                        && j.CreatedAt <= utcRange4)
            .Select(j => new { j.Id, j.QtyPrinted, j.DefectQty, j.ProductionOrderId })
            .ToListAsync(cancellationToken);

        var jobIds = jobs.Select(j => j.Id).ToList();
        if (jobIds.Count == 0)
            return new SilkProductivity(0, 0, 0, 0, 0m, 0m, 0m, 0m, 0m);

        // الدقايق من سجلات أمر الإنتاج المربوط — نفس مصدر الأجر.
        var linkedOrderIds = jobs.Where(j => j.ProductionOrderId is not null)
            .Select(j => j.ProductionOrderId!.Value)
            .Distinct()
            .ToList();
        // أمر الإنتاج اللي عليه أكتر من أمر سلك مالوش نسبة محددة — بنستثنيه بدل ما نعدّ دقايقه مرتين.
        var soleOrderIds = linkedOrderIds.Count == 0
            ? new List<int>()
            : (await _db.PrintingJobs.AsNoTracking()
                .Where(j => !j.IsDeleted && j.ProductionOrderId != null
                            && linkedOrderIds.Contains(j.ProductionOrderId.Value))
                .GroupBy(j => j.ProductionOrderId!.Value)
                .Select(g => new { OrderId = g.Key, Count = g.Count() })
                .ToListAsync(cancellationToken))
              .Where(x => x.Count == 1).Select(x => x.OrderId).ToList();
        var minutes = soleOrderIds.Count == 0
            ? 0
            : await _db.ProductionLogs.Where(l => soleOrderIds.Contains(l.ProductionOrderId))
                .SumAsync(l => (int?)l.MinutesWorked, cancellationToken) ?? 0;
        var reprintPieces = await _db.PrintingQualityIssues.Where(q => jobIds.Contains(q.JobId))
            .SumAsync(q => (int?)q.ReprintQty, cancellationToken) ?? 0;
        var reprintEvents = await _db.PrintingQualityIssues.CountAsync(q => jobIds.Contains(q.JobId),
            cancellationToken);

        var pieces = jobs.Sum(j => j.QtyPrinted);
        var defects = jobs.Sum(j => j.DefectQty);
        var hours = minutes / 60m;
        var piecesPerHour = hours > 0m ? RoundingPolicy.Quantity(pieces / hours) : 0m;
        var defectPct = pieces + defects > 0 ? RoundingPolicy.Percent(defects / (decimal)(pieces + defects) * 100m) : 0m;
        var reprintRate = pieces > 0 ? RoundingPolicy.Percent(reprintPieces / (decimal)pieces * 100m) : 0m;

        var revenue = await _db.PrintingOrderPayments
            .Where(p => jobIds.Contains(p.JobId) && p.PaymentDate >= from && p.PaymentDate <= to)
            .SumAsync(p => (decimal?)p.Amount, cancellationToken) ?? 0m;

        return new SilkProductivity(jobIds.Count, pieces, defects, reprintEvents, hours, piecesPerHour, defectPct,
            reprintRate, RoundingPolicy.Money(revenue));
    }
}
