using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>صف شيت تشغيل في شاشة الشيتات.</summary>
public sealed record DtfSheetRow(
    int Id,
    string SheetNumber,
    string PrinterName,
    string QualityLabel,
    string Status,
    string StatusLabel,
    decimal PlannedLengthM,
    decimal UsedLengthM,
    decimal SpoiledLengthM,
    string OrdersLabel,
    int PressedGoodQty,
    int PressedDefectQty,
    DateOnly? LastWorkDate);

public sealed record DtfSheetRequest(IReadOnlyList<int> OrderIds, int? PrinterId, string QualityMode);

/// <summary>تسجيل تشغيل شيت: الأمتار والحبر والبودر والكبس.</summary>
public sealed record DtfSheetLogRequest(
    DateOnly WorkDate,
    decimal MetersPrinted,
    decimal MetersSpoiled,
    decimal CmykMl,
    decimal WhiteMl,
    decimal PowderOutG,
    decimal PowderReturnedG,
    decimal CuringMinutes,
    int PressedGoodQty,
    int PressedDefectQty,
    string? SpoilReason = null,
    int? EmployeeId = null,
    bool IssueMaterials = true);

public sealed record DtfSheetLogResult(int SheetId, string Status, decimal IssuedCost, int IssuesCount,
    IReadOnlyList<string> IssueNumbers);

/// <summary>
/// شيتات تشغيل DTF: تعشيش أوامر معتمدة على رول واحد، تسجيل التشغيل الفعلي (أمتار · حبر · بودر · كبس)،
/// وصرف الخامات من مخزن القسم بسند صرف حقيقي بيتخصم من الرصيد ويدخل في تكلفة الأوامر.
/// </summary>
public sealed partial class DtfService
{
    public static string SheetStatusLabel(string status) => status switch
    {
        "planned" => "مخطط",
        "printed" => "مطبوع",
        "cured" => "متحرّض",
        "pressed" => "مكبوس",
        "done" => "خلص",
        _ => status
    };

    /// <summary>
    /// أول استخدام للقسم: كل خامة بتتربط بصنف حقيقي في المخزن (لو مش مربوطة)، عشان الرصيد
    /// يتقرأ من المخزن مش من رقم يدوي. الأصناف بتتعمل مرة واحدة وبعدها الربط بيفضل.
    /// </summary>
    public async Task EnsureMasterDataAsync(CancellationToken cancellationToken = default)
    {
        var consumables = await _db.DtfConsumables.Where(c => !c.IsDeleted && c.ItemId == null)
            .ToListAsync(cancellationToken);
        if (consumables.Count == 0) return;

        // كل الأصناف باستعلام واحد، وحفظ واحد في الآخر بدل حفظ لكل خامة.
        var codes = consumables.Select(c => c.Code).Distinct().ToList();
        var itemsByCode = (await _db.Items.Where(i => codes.Contains(i.Sku)).ToListAsync(cancellationToken))
            .GroupBy(i => i.Sku, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        foreach (var consumable in consumables)
        {
            var unit = consumable.Kind switch
            {
                DtfConsumableKind.Film => "متر",
                DtfConsumableKind.Powder => "جم",
                _ => "مل"
            };

            if (!itemsByCode.TryGetValue(consumable.Code, out var item))
            {
                item = new Item
                {
                    Sku = consumable.Code,
                    Name = consumable.Name,
                    BaseUnit = unit,
                    MinQty = 0m,
                    AvgCost = consumable.PricePerUnit,
                    SalePrice = 0m,
                    MaterialKind = "dtf",
                    CreatedAt = _clock.UtcNow
                };
                _db.Items.Add(item);
                itemsByCode[consumable.Code] = item;
            }

            // الصنف الجديد بياخد رقمه بعد الحفظ، فالربط بيتم في لفة تانية تحت.
            if (item.Id > 0) consumable.ItemId = item.Id;
        }

        await _db.SaveChangesAsync(cancellationToken);

        foreach (var consumable in consumables)
            if (consumable.ItemId is null && itemsByCode.TryGetValue(consumable.Code, out var created))
                consumable.ItemId = created.Id;

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DtfSheetRow>> ListSheetsAsync(CancellationToken cancellationToken = default)
    {
        var sheets = await _db.DtfSheets.Where(s => !s.IsDeleted)
            .Include(s => s.Orders)
            .OrderByDescending(s => s.Id)
            .Take(200)
            .ToListAsync(cancellationToken);

        if (sheets.Count == 0) return Array.Empty<DtfSheetRow>();

        var printers = await _db.DtfPrinters.Select(p => new { p.Id, p.Name })
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var orderIds = sheets.SelectMany(s => s.Orders.Select(o => o.OrderId)).Distinct().ToList();
        var orderNumbers = await _db.DtfOrders.Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.OrderNumber })
            .ToDictionaryAsync(o => o.Id, o => o.OrderNumber, cancellationToken);

        var logs = await _db.DtfSheetLogs
            .Where(l => sheets.Select(s => s.Id).Contains(l.SheetId))
            .ToListAsync(cancellationToken);

        return sheets.Select(sheet =>
        {
            var sheetLogs = logs.Where(l => l.SheetId == sheet.Id).ToList();
            var ordersLabel = string.Join(" · ", sheet.Orders
                .Select(o => orderNumbers.TryGetValue(o.OrderId, out var number) ? number : $"#{o.OrderId}"));
            return new DtfSheetRow(
                sheet.Id,
                sheet.SheetNumber,
                sheet.PrinterId is { } printerId && printers.TryGetValue(printerId, out var name) ? name : "—",
                DtfQualityMode.Label(sheet.QualityMode),
                sheet.Status,
                SheetStatusLabel(sheet.Status),
                sheet.PlannedLengthM,
                sheet.UsedLengthM,
                sheet.SpoiledLengthM,
                ordersLabel,
                sheetLogs.Sum(l => l.PressedGoodQty),
                sheetLogs.Sum(l => l.PressedDefectQty),
                sheetLogs.Count == 0 ? null : sheetLogs.Max(l => l.WorkDate));
        }).ToList();
    }

    /// <summary>تعشيش أوامر معتمدة على شيت واحد — الشيت ممكن يخدم أكتر من أمر وكل أمر بياخد نصيبه بالمساحة.</summary>
    public async Task<Result<int>> CreateSheetAsync(DtfSheetRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.OrderIds.Count == 0)
            return Result.Failure<int>(new Error("dtf.sheet.orders", "اختار أمر واحد على الأقل للشيت."));

        await EnsureMasterDataAsync(cancellationToken);

        var settings = await _settings.ReadAsync(cancellationToken);
        if (!settings.IsComplete)
            return Result.Failure<int>(new Error("dtf.sheet.settings",
                "إعدادات القسم ناقصة: " + string.Join("، ", settings.Missing)));

        var orders = await _db.DtfOrders.Where(o => request.OrderIds.Contains(o.Id) && !o.IsDeleted)
            .Include(o => o.Designs)
            .ToListAsync(cancellationToken);
        if (orders.Count != request.OrderIds.Distinct().Count())
            return Result.Failure<int>(new Error("dtf.sheet.missing", "فيه أمر مش موجود."));

        foreach (var order in orders)
        {
            if (order.Status == DtfStatus.Cancelled)
                return Result.Failure<int>(new Error("dtf.sheet.cancelled", $"الأمر {order.OrderNumber} ملغي."));
            if (order.DesignApprovedAt is null)
                return Result.Failure<int>(new Error("dtf.sheet.approval",
                    $"اعتمد تصميم الأمر {order.OrderNumber} قبل ما يتحط على شيت."));
            if (order.Designs.Count == 0)
                return Result.Failure<int>(new Error("dtf.sheet.designs",
                    $"الأمر {order.OrderNumber} مفيهوش تصميمات — دخّل مقاس التصميم الأول."));
        }

        // نفس الأمر مينفعش يتعشّش على شيتين مفتوحين — كان بيتعمل له فيلم وتكلفة مرتين.
        var orderIds = orders.Select(o => o.Id).ToList();
        var onSheet = await _db.DtfSheetOrders
            .Where(so => orderIds.Contains(so.OrderId) && so.Sheet != null && !so.Sheet.IsDeleted
                         && (so.Sheet.Status == "planned" || so.Sheet.Status == "printed"))
            .Select(so => new { so.OrderId, so.Sheet!.SheetNumber, so.Sheet.Status })
            .FirstOrDefaultAsync(cancellationToken);
        if (onSheet is not null)
            return Result.Failure<int>(new Error("dtf.sheet.duplicate",
                $"الأمر موجود على شيت {onSheet.SheetNumber} ({SheetStatusLabel(onSheet.Status)}) — " +
                "سجّل تشغيله أو اقفل الشيت الأول قبل ما تعمل شيت جديد."));

        // فيلم الشيت = فيلم الأوامر اللي عليه. أوامر محسوبة بأفلام مختلفة مينفعش تتعشّش على رول واحد.
        var filmIds = orders.Select(o => o.FilmConsumableId).Where(id => id is not null)
            .Select(id => id!.Value).Distinct().ToList();
        if (filmIds.Count > 1)
            return Result.Failure<int>(new Error("dtf.sheet.films",
                "الأوامر المختارة محسوبة بأكتر من فيلم — اعمل شيت لكل فيلم عشان عرض الرول والتكلفة يطلعوا صح."));

        var film = filmIds.Count == 1
            ? await _db.DtfConsumables.FirstOrDefaultAsync(
                c => c.Id == filmIds[0] && !c.IsDeleted && c.Kind == DtfConsumableKind.Film, cancellationToken)
            : null;
        film ??= await _db.DtfConsumables.Where(c => !c.IsDeleted && c.Kind == DtfConsumableKind.Film)
            .OrderBy(c => c.Id).FirstOrDefaultAsync(cancellationToken);
        if (film is null)
            return Result.Failure<int>(new Error("dtf.sheet.film", "خامة الفيلم مش مسجلة في القسم."));

        var printer = request.PrinterId is { } printerId
            ? await _db.DtfPrinters.FirstOrDefaultAsync(p => p.Id == printerId && !p.IsDeleted, cancellationToken)
            : await _db.DtfPrinters.Where(p => !p.IsDeleted && p.IsActive).OrderBy(p => p.Id)
                .FirstOrDefaultAsync(cancellationToken);
        if (printer is null)
            return Result.Failure<int>(new Error("dtf.sheet.printer", "مفيش طابعة DTF مسجلة."));

        var rollWidthCm = film.WidthCm > 0m ? film.WidthCm : printer.PrintableWidthCm;

        var designs = new List<DtfNestDesign>();
        foreach (var order in orders)
        {
            foreach (var design in order.Designs)
            {
                designs.Add(new DtfNestDesign($"O{order.Id}-D{design.Id}", order.Id.ToString(), design.Name,
                    design.WidthCm, design.HeightCm, design.Qty, design.AllowRotation));
            }
        }

        DtfNestingResult nesting;
        try
        {
            nesting = DtfNesting.Pack(designs, rollWidthCm, settings.SideMarginCm, settings.TopBottomMarginCm,
                settings.DesignGapCm, settings.MaxSheetLengthM);
        }
        catch (DomainException ex)
        {
            return Result.Failure<int>(new Error("dtf.sheet.nesting", ex.Message));
        }

        var created = new List<int>();
        var sheets = new List<DtfSheet>();
        var year = _clock.Today.Year;

        foreach (var gang in nesting.Sheets)
        {
            var number = await _numbers.NextAsync(DocumentNumber.DtfSheet, year, cancellationToken);
            var sheet = new DtfSheet
            {
                SheetNumber = number,
                PrinterId = printer.Id,
                QualityMode = request.QualityMode,
                RollWidthCm = rollWidthCm,
                PlannedLengthM = gang.FilmLengthM,
                Status = "planned",
                CreatedAt = _clock.UtcNow
            };

            foreach (var group in gang.Placements.GroupBy(p => p.OrderRef))
            {
                var orderId = int.Parse(group.Key, System.Globalization.CultureInfo.InvariantCulture);
                var area = RoundingPolicy.Round(
                    group.Sum(p => p.PlacedWidthCm * p.PlacedHeightCm) / 10000m, 4);
                var share = gang.PrintedDesignAreaM2 > 0m
                    ? RoundingPolicy.Round(area / gang.PrintedDesignAreaM2, 6)
                    : 0m;
                sheet.Orders.Add(new DtfSheetOrder
                {
                    OrderId = orderId, DesignAreaM2 = area, ShareFraction = share
                });
            }

            _db.DtfSheets.Add(sheet);
            sheets.Add(sheet);
        }

        // حفظ واحد بعد ما الشيتات كلها تتبني، بدل حفظ لكل شيت لوحده.
        await _db.SaveChangesAsync(cancellationToken);
        created.AddRange(sheets.Select(s => s.Id));

        await _audit.WriteAsync("dtf.sheet.create", nameof(DtfSheet), string.Join(",", created), null,
            $"{{\"orders\":\"{string.Join(",", request.OrderIds)}\",\"sheets\":{created.Count}}}", null,
            cancellationToken);

        return Result.Success(created.FirstOrDefault());
    }

    /// <summary>
    /// تسجيل تشغيل شيت: الأمتار والحبر والبودر والكبس، وصرف الخامات من مخزن القسم بسند صرف حقيقي
    /// بيتخصم من الرصيد، وتكلفته بتتوزّع على أوامر الشيت بنسبة مساحة كل أمر.
    /// </summary>
    public async Task<Result<DtfSheetLogResult>> RecordSheetLogAsync(int sheetId, DtfSheetLogRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.MetersPrinted < 0m || request.MetersSpoiled < 0m)
            return Result.Failure<DtfSheetLogResult>(new Error("dtf.log.negative", "الأمتار لا تكون سالبة."));
        if (request.PowderReturnedG > request.PowderOutG)
            return Result.Failure<DtfSheetLogResult>(new Error("dtf.log.powder",
                "البودر الراجع أكبر من البودر الخارج — راجع الأرقام قبل التسجيل."));
        if (request.CmykMl < 0m || request.WhiteMl < 0m || request.PowderOutG < 0m ||
            request.PowderReturnedG < 0m || request.CuringMinutes < 0m ||
            request.PressedGoodQty < 0 || request.PressedDefectQty < 0)
            return Result.Failure<DtfSheetLogResult>(new Error("dtf.log.negativeValues",
                "أرقام التشغيل لا تكون سالبة."));
        if (request.MetersPrinted == 0m && request.PressedGoodQty == 0 && request.CmykMl == 0m)
            return Result.Failure<DtfSheetLogResult>(new Error("dtf.log.empty",
                "سجّل أمتار مطبوعة أو كمية مكبوسة أو استهلاك حبر."));

        await EnsureMasterDataAsync(cancellationToken);

        var sheet = await _db.DtfSheets.Where(s => s.Id == sheetId && !s.IsDeleted)
            .Include(s => s.Orders)
            .FirstOrDefaultAsync(cancellationToken);
        if (sheet is null) return Result.Failure<DtfSheetLogResult>(new Error("dtf.log.missing", "الشيت غير موجود."));
        if (sheet.Orders.Count == 0)
            return Result.Failure<DtfSheetLogResult>(new Error("dtf.log.orders", "الشيت مش مربوط بأي أمر."));

        var warehouseId = await _db.Warehouses
            .Where(w => !w.IsDeleted && w.Kind == WarehouseKinds.Dtf)
            .Select(w => (int?)w.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (warehouseId is null)
            return Result.Failure<DtfSheetLogResult>(new Error("dtf.log.warehouse", "مخزن DTF مش موجود."));

        // الخامات اللي هتتصرف بتتحسب وتتراجع الأول: الصرف بيفتح ترانزاكشن لوحده،
        // فبنفحص الرصيد قبل أي كتابة عشان ما نسجّلش تشغيل والصرف يفشل بعده.
        // السجل وسندات الصرف ذرة واحدة: أي فشل في الصرف بيرجّع السجل والأمتار كمان.
        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var usage = new List<(int ItemId, decimal Qty)>();
        if (request.IssueMaterials)
        {
            var consumables = await _db.DtfConsumables
                .Where(c => !c.IsDeleted && c.IsActive && c.ItemId != null)
                .ToListAsync(cancellationToken);

            void AddUsage(string kind, decimal qty)
            {
                if (qty <= 0m) return;
                var consumable = consumables.FirstOrDefault(c => c.Kind == kind && c.ItemId is not null);
                if (consumable?.ItemId is { } itemId) usage.Add((itemId, RoundingPolicy.Quantity(qty)));
            }

            AddUsage(DtfConsumableKind.Film, request.MetersPrinted);
            AddUsage(DtfConsumableKind.CmykInk, request.CmykMl);
            AddUsage(DtfConsumableKind.WhiteInk, request.WhiteMl);
            AddUsage(DtfConsumableKind.Powder, request.PowderOutG - request.PowderReturnedG);

            if (usage.Count > 0 && !await _settings.AllowNegativeStockAsync(cancellationToken))
            {
                var itemIds = usage.Select(u => u.ItemId).Distinct().ToList();
                var balances = await _db.StockBalances
                    .Where(b => b.WarehouseId == warehouseId.Value && itemIds.Contains(b.ItemId))
                    .Select(b => new { b.ItemId, b.Qty })
                    .ToListAsync(cancellationToken);

                foreach (var line in usage)
                {
                    var available = balances.Where(b => b.ItemId == line.ItemId).Sum(b => b.Qty);
                    if (available >= line.Qty) continue;

                    var name = await _db.Items.Where(i => i.Id == line.ItemId)
                        .Select(i => i.Name).FirstOrDefaultAsync(cancellationToken) ?? $"#{line.ItemId}";
                    return Result.Failure<DtfSheetLogResult>(new Error("dtf.log.stock",
                        $"رصيد ({name}) في مخزن DTF {available:0.##} والناقص {line.Qty - available:0.##} — " +
                        "الشيت ما اتسجلش، راجع الخامات الأول."));
                }
            }
        }

        _db.DtfSheetLogs.Add(new DtfSheetLog
        {
            SheetId = sheet.Id,
            WorkDate = request.WorkDate,
            EmployeeId = request.EmployeeId,
            MetersPrinted = request.MetersPrinted,
            MetersSpoiled = request.MetersSpoiled,
            SpoilReason = request.SpoilReason,
            CmykMl = request.CmykMl,
            WhiteMl = request.WhiteMl,
            PowderOutG = request.PowderOutG,
            PowderReturnedG = request.PowderReturnedG,
            CuringMinutes = request.CuringMinutes,
            PressedGoodQty = request.PressedGoodQty,
            PressedDefectQty = request.PressedDefectQty,
            CreatedAt = _clock.UtcNow
        });

        sheet.UsedLengthM = RoundingPolicy.Round(sheet.UsedLengthM + request.MetersPrinted, 3);
        sheet.SpoiledLengthM = RoundingPolicy.Round(sheet.SpoiledLengthM + request.MetersSpoiled, 3);
        sheet.Status = NextSheetStatus(sheet.Status, request);

        await _db.SaveChangesAsync(cancellationToken);

        var issuedCost = 0m;
        var issueNumbers = new List<string>();

        if (usage.Count > 0)
        {
            var totalShares = sheet.Orders.Sum(o => o.ShareFraction);
            foreach (var sheetOrder in sheet.Orders)
            {
                var fraction = totalShares > 0m ? sheetOrder.ShareFraction / totalShares : 0m;
                if (fraction <= 0m) continue;

                var lines = usage
                    .Select(u => (u.ItemId, Qty: RoundingPolicy.Quantity(u.Qty * fraction)))
                    .Where(l => l.Qty > 0m)
                    .ToList();
                if (lines.Count == 0) continue;

                var issued = await _inventory.IssueAsync(warehouseId.Value, request.WorkDate, lines,
                    dtfOrderId: sheetOrder.OrderId, cancellationToken: cancellationToken);
                if (issued.IsFailure)
                {
                    return Result.Failure<DtfSheetLogResult>(new Error(issued.Error.Code,
                            "الصرف وقف — الشيت والأمتار ما اتسجلوش: " + issued.Error.Message));
                }

                issueNumbers.Add(issued.Value.IssueNumber);
                var cost = issued.Value.Lines.Sum(l => l.TotalCost);
                issuedCost += cost;
                await ApplyIssueCostAsync(sheetOrder.OrderId, cost, issued.Value.IssueNumber, cancellationToken);
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("dtf.sheet.log", nameof(DtfSheet), sheet.Id.ToString(), null,
            $"{{\"meters\":{request.MetersPrinted},\"pressed\":{request.PressedGoodQty},\"cost\":{issuedCost}}}",
            request.SpoilReason, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return Result.Success(new DtfSheetLogResult(sheet.Id, sheet.Status, RoundingPolicy.Money(issuedCost),
            issueNumbers.Count, issueNumbers));
    }

    /// <summary>حالة الشيت بتتقدم بس — تسجيل تشغيل جديد مش بيرجّعها لورا.</summary>
    private static string NextSheetStatus(string current, DtfSheetLogRequest request)
    {
        static int Rank(string status) => status switch
        {
            "printed" => 1,
            "cured" => 2,
            "pressed" => 3,
            "done" => 4,
            _ => 0
        };

        var next = request.PressedGoodQty > 0 ? "pressed"
            : request.CuringMinutes > 0 ? "cured"
            : "printed";
        return Rank(next) > Rank(current) ? next : current;
    }

    /// <summary>صرف خامات مباشر على أمر DTF (من غير شيت) — نفس السند ونفس التكلفة.</summary>
    public async Task<Result<decimal>> IssueMaterialsAsync(int orderId, IReadOnlyList<(int ItemId, decimal Qty)> lines,
        DateOnly? issueDate = null, CancellationToken cancellationToken = default)
    {
        if (lines.Count == 0) return Result.Failure<decimal>(new Error("dtf.issue.lines", "مفيش سطور صرف."));

        var order = await _db.DtfOrders.FirstOrDefaultAsync(o => o.Id == orderId && !o.IsDeleted, cancellationToken);
        if (order is null) return Result.Failure<decimal>(new Error("dtf.issue.missing", "الأمر غير موجود."));
        // الصرف على أمر ملغي أو مكتمل أو متسلّم بيغيّر تكلفته بعد ما قفلت — نفس قاعدة باقي الأقسام
        // (DtfStatus.IsOpen هو تعريف «الأمر لسه مفتوح» في القسم ده).
        if (!DtfStatus.IsOpen(order.Status))
            return Result.Failure<decimal>(new Error("dtf.issue.closed",
                $"الأمر {DtfStatus.Label(order.Status)} — مفيش صرف خامات عليه؛ افتحه الأول لو محتاج تصرف."));

        var warehouseId = await _db.Warehouses
            .Where(w => !w.IsDeleted && w.Kind == WarehouseKinds.Dtf)
            .Select(w => (int?)w.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (warehouseId is null)
            return Result.Failure<decimal>(new Error("dtf.issue.warehouse", "مخزن DTF مش موجود."));

        var issued = await _inventory.IssueAsync(warehouseId.Value, issueDate ?? _clock.Today, lines,
            dtfOrderId: orderId, cancellationToken: cancellationToken);
        if (issued.IsFailure) return Result.Failure<decimal>(issued.Error);

        var cost = issued.Value.Lines.Sum(l => l.TotalCost);
        await ApplyIssueCostAsync(orderId, cost, issued.Value.IssueNumber, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        return Result.Success(RoundingPolicy.Money(cost));
    }

    /// <summary>إضافة تكلفة سند الصرف على أمر DTF وإعادة حساب هامشه.</summary>
    private async Task ApplyIssueCostAsync(int orderId, decimal cost, string issueNumber,
        CancellationToken cancellationToken)
    {
        if (cost <= 0m) return;

        // نفس سند الصرف ما يتسجلش مرتين على نفس الأمر لو المستخدم عاد وحاول تاني.
        var alreadyApplied = await _db.DtfOrderCostLines.AnyAsync(
            l => l.OrderId == orderId && l.Category == DtfCostCategory.MaterialIssue
                 && l.Basis == "سند صرف " + issueNumber,
            cancellationToken);
        if (alreadyApplied) return;

        var order = await _db.DtfOrders.FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null) return;

        // الصرف الفعلي بيستبدل تقدير الخامات، مش بيتضاف عليه. قبل كده بنود الفيلم والحبر والبودر
        // التقديرية كانت بتفضل، وسند الصرف بيتزاد فوقها — فأمر تكلفته الحقيقية ٦٬٣٠٠ كان بيتحسب
        // ٧٬٧٣٠٫٩٠، وربح الشاشة غير ربح التقرير وأرباح الأقسام. نفس تعريف باقي التقارير:
        // صرف فعلي لو موجود، وإلا التقديري.
        await _db.DtfOrderCostLines
            .Where(l => l.OrderId == orderId && l.Category != DtfCostCategory.MaterialIssue
                        && DtfCostCategory.Materials.Contains(l.Category) && l.Amount > 0m)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(l => l.Amount, 0m)
                .SetProperty(l => l.Description, l => l.Description + " — اتستبدل بالصرف الفعلي"),
                cancellationToken);

        _db.DtfOrderCostLines.Add(new DtfOrderCostLine
        {
            OrderId = orderId,
            Category = DtfCostCategory.MaterialIssue,
            Description = DtfCostCategory.Label(DtfCostCategory.MaterialIssue),
            Basis = $"سند صرف {issueNumber}",
            Amount = RoundingPolicy.Money(cost),
            IsFixed = false
        });
        await _db.SaveChangesAsync(cancellationToken);

        // التحديث اللي فوق بيحصل في القاعدة مباشرة، فالسطور اللي متتبعة في الذاكرة بتفضل بأرقامها
        // القديمة — وأي قراءة على نفس الـcontext هترجّع التقدير القديم وتخلي الشاشة تخالف التقرير.
        if (_db is DbContext tracked)
        {
            foreach (var entry in tracked.ChangeTracker.Entries<DtfOrderCostLine>()
                         .Where(e => e.Entity.OrderId == orderId).ToList())
                entry.State = EntityState.Detached;
        }

        // الإجمالي بيتقرا من السطور اللي في القاعدة — عشان رقم الشاشة يبقى هو رقم التقرير بالحرف.
        var total = RoundingPolicy.Money(await _db.DtfOrderCostLines
            .Where(l => l.OrderId == orderId)
            .SumAsync(l => (decimal?)l.Amount, cancellationToken) ?? 0m);

        order.ActualMaterialsCost = RoundingPolicy.Money(order.ActualMaterialsCost + cost);
        order.EstimatedCostTotal = total;
        order.CostPerPiece = order.QtyRequired > 0
            ? RoundingPolicy.Money(total / order.QtyRequired)
            : 0m;
        order.MarginPct = order.SellingPriceTotal > 0m
            ? RoundingPolicy.Percent((order.SellingPriceTotal - total) / order.SellingPriceTotal * 100m)
            : 0m;
    }

    /// <summary>أمر DTF بيتعمل من الشاشة الموحّدة: بيتسجل بالقسم والعميل والكمية والسعر،
    /// ومقاس التصميم بيتدخل في شاشة القسم بعد كده لأن التعشيش والتكلفة محتاجينه.</summary>
    public async Task<Result<int>> CreateFromUnifiedDraftAsync(int customerId, string? jobName, int qty,
        decimal pricePerUnit, DateOnly dueDate, OperationMode mode, bool machineOwned, decimal wastePercent,
        CancellationToken cancellationToken = default)
    {
        if (customerId <= 0) return Result.Failure<int>(new Error("dtf.draft.customer", "اختر العميل."));
        if (qty <= 0) return Result.Failure<int>(new Error("dtf.draft.qty", "الكمية لازم تكون أكبر من صفر."));

        var exists = await _db.Customers.AnyAsync(c => c.Id == customerId && !c.IsDeleted, cancellationToken);
        if (!exists) return Result.Failure<int>(new Error("dtf.draft.customerMissing", "العميل غير موجود."));

        var number = await _numbers.NextAsync(DocumentNumber.DtfOrder, _clock.Today.Year, cancellationToken);

        var order = new DtfOrder
        {
            OrderNumber = number,
            CustomerId = customerId,
            Department = Departments.Dtf,
            JobName = string.IsNullOrWhiteSpace(jobName) ? "أمر DTF" : jobName!.Trim(),
            Mode = mode,
            MachineOwned = machineOwned,
            WastePercent = wastePercent,
            QtyRequired = qty,
            SellingPriceTotal = RoundingPolicy.Money(pricePerUnit * qty),
            DueDate = dueDate,
            Status = DtfStatus.Draft,
            Stage = DtfStage.DesignApproved,
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        };

        _db.DtfOrders.Add(order);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("dtf.order.create.unified", nameof(DtfOrder), order.Id.ToString(), null,
            $"{{\"number\":\"{order.OrderNumber}\",\"qty\":{qty}}}", "من الشاشة الموحّدة", cancellationToken);

        return Result.Success(order.Id);
    }
}
