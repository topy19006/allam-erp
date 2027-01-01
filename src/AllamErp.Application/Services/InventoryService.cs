using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record ReceiptLineRequest(int ItemId, decimal ReceivedQty, decimal AcceptedQty,
    decimal RejectedQty, decimal UnitPrice, string? RejectReason = null);

public sealed record ReceiptRequest(int SupplierId, int WarehouseId, DateOnly ReceiptDate,
    decimal LandedCostTotal, IReadOnlyList<ReceiptLineRequest> Lines, string? LotNo = null);

/// <summary>
/// Stock movements and weighted average cost. Movements are never edited or deleted: corrections are
/// reversing movements. Customer-owned blanks (CMT) never enter workshop stock value.
/// </summary>
public sealed partial class InventoryService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IDocumentSequenceService _numbers;
    private readonly SettingsService _settings;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly ApprovalService _approvals;

    private readonly WarehouseScopeService? _scope;

    public InventoryService(IAppDbContext db, JournalPostingService posting, IDocumentSequenceService numbers,
        SettingsService settings, IAuditWriter audit, ICurrentUser currentUser, IClock clock,
        ApprovalService approvals, WarehouseScopeService? scope = null)
    {
        _scope = scope;
        _db = db;
        _posting = posting;
        _numbers = numbers;
        _settings = settings;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
        _approvals = approvals;
    }

    /// <summary>Receives goods: accepted quantity only increases stock, landed cost is spread over the lines by value.</summary>
    public async Task<Result<GoodsReceipt>> ReceiveAsync(ReceiptRequest request, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<GoodsReceipt>(new Error("stock.permission", "لا تملك صلاحية تسجيل استلام"));
        if (request.Lines.Count == 0)
            return Result.Failure<GoodsReceipt>(new Error("stock.lines", "أمر الاستلام بلا سطور"));

        if (request.Lines.All(l => RoundingPolicy.Quantity(l.ReceivedQty) <= 0m))
            return Result.Failure<GoodsReceipt>(new Error("stock.empty",
                "السند مفيهوش كمية — اكتب كمية أو ألغِ السند"));

        foreach (var line in request.Lines)
        {
            if (line.AcceptedQty < 0m || line.RejectedQty < 0m || line.UnitPrice < 0m)
                return Result.Failure<GoodsReceipt>(new Error("stock.values", "الكميات والأسعار لا تكون سالبة"));
            if (RoundingPolicy.Quantity(line.AcceptedQty + line.RejectedQty) != RoundingPolicy.Quantity(line.ReceivedQty))
                return Result.Failure<GoodsReceipt>(new Error("stock.received", "الكمية المستلمة لا تساوي المقبول + المرفوض"));
        }

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == request.SupplierId, cancellationToken);
        if (supplier is null) return Result.Failure<GoodsReceipt>(new Error("stock.supplier", "المورد غير موجود"));

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == request.WarehouseId, cancellationToken);
        if (warehouse is null) return Result.Failure<GoodsReceipt>(new Error("stock.warehouse", "المخزن غير موجود"));
        if (await IsWarehouseLockedAsync(request.WarehouseId, cancellationToken))
            return Result.Failure<GoodsReceipt>(new Error("stock.locked",
                "المخزن مقفول لجرد جاري — اعتمد الجرد أو اقفله قبل الاستلام"));

        // بند ١٥: المستخدم المحدد له مخازن معينة مايستلمش في مخزن برّه نطاقه.
        if (_scope is not null)
        {
            var scopeCheck = await _scope.EnsureAccessAsync(request.WarehouseId, cancellationToken);
            if (scopeCheck.IsFailure) return Result.Failure<GoodsReceipt>(scopeCheck.Error);
        }

        var goodsValue = request.Lines.Sum(l => RoundingPolicy.Money(l.AcceptedQty * l.UnitPrice));

        // المتوسط المرجح على مستوى الصنف (Item.AvgCost) مش على مستوى المخزن، فالكمية القديمة في
        // معادلة المتوسط لازم تكون رصيد الصنف في كل المخازن. قبل كده كانت بتاخد رصيد المخزن اللي
        // بنستلم فيه بس، فصنف عنده ٩٠٠ في مخزن و١٠٠ في مخزن تاني كان متوسطه يطلع غلط بعد أي استلام.
        var receiptItemIds = request.Lines.Select(l => l.ItemId).Distinct().ToList();
        var itemOnHand = receiptItemIds.Count == 0
            ? new Dictionary<int, decimal>()
            : (await _db.StockBalances.AsNoTracking()
                    .Where(b => receiptItemIds.Contains(b.ItemId))
                    .GroupBy(b => b.ItemId)
                    .Select(g => new { ItemId = g.Key, Qty = g.Sum(x => x.Qty) })
                    .ToListAsync(cancellationToken))
                .ToDictionary(x => x.ItemId, x => x.Qty);
        if (request.LandedCostTotal < 0m)
            return Result.Failure<GoodsReceipt>(new Error("stock.landed", "التكلفة الإضافية لا تكون سالبة"));

        // بوابة الفيض: أي سطر قيمته أكبر من مدى التخزين بيترفض برسالة مفهومة قبل أي حفظ،
        // بدل ما يوصل للقاعدة ويطلع OverflowException من نص الحفظ.
        foreach (var line in request.Lines)
        {
            if (!RoundingPolicy.IsStorable(line.AcceptedQty * line.UnitPrice))
            {
                return Result.Failure<GoodsReceipt>(new Error("stock.range",
                    $"قيمة السطر ({line.AcceptedQty} × {line.UnitPrice}) أكبر من أقصى رقم يقدر النظام يخزنه " +
                    $"({RoundingPolicy.MaxStorable.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}). " +
                    "راجع الكمية أو السعر."));
            }
        }

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var number = await _numbers.NextAsync(DocumentNumber.GoodsReceipt, request.ReceiptDate.Year, cancellationToken);

        var receipt = new GoodsReceipt
        {
            ReceiptNumber = number,
            SupplierId = supplier.Id,
            ReceiptDate = request.ReceiptDate,
            LandedCostTotal = RoundingPolicy.Money(request.LandedCostTotal),
            Status = "posted",
            CreatedAt = _clock.UtcNow
        };

        var allocated = 0m;
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            var lineValue = RoundingPolicy.Money(line.AcceptedQty * line.UnitPrice);
            var share = goodsValue > 0m
                ? (i == request.Lines.Count - 1
                    ? RoundingPolicy.Money(request.LandedCostTotal - allocated)
                    : RoundingPolicy.Money(request.LandedCostTotal * lineValue / goodsValue))
                : 0m;
            allocated += share;

            receipt.Lines.Add(new GoodsReceiptLine
            {
                ItemId = line.ItemId,
                ReceivedQty = line.ReceivedQty,
                AcceptedQty = line.AcceptedQty,
                RejectedQty = line.RejectedQty,
                RejectReason = line.RejectReason,
                UnitPrice = line.UnitPrice,
                AllocatedLandedCost = share,
                LotNo = request.LotNo
            });

            if (RoundingPolicy.Quantity(line.AcceptedQty) <= 0m) continue;

            // نفس الكمية المقرّبة بتتستخدم في الرصيد وفي التكلفة وفي نصيب التكلفة الإضافية.
            var acceptedQty = RoundingPolicy.Quantity(line.AcceptedQty);
            var landedUnitCost = RoundingPolicy.Money(line.UnitPrice + (acceptedQty > 0m ? share / acceptedQty : 0m));
            var item = await _db.Items.FirstOrDefaultAsync(x => x.Id == line.ItemId, cancellationToken);
            if (item is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<GoodsReceipt>(new Error("stock.item", "أحد الأصناف غير موجود"));
            }

            var balance = await _db.StockBalances
                .FirstOrDefaultAsync(b => b.ItemId == item.Id && b.WarehouseId == warehouse.Id, cancellationToken);
            if (balance is null)
            {
                balance = new StockBalance { ItemId = item.Id, WarehouseId = warehouse.Id, Qty = 0m, UpdatedAt = _clock.UtcNow };
                _db.StockBalances.Add(balance);
            }

            // الرصيد السالب مابيدخلش في المعادلة بوزنه السالب — بيتعامل كأنه صفر،
            // وإلا متوسط الصنف كان ينزل لحد صفر أو يطلع رقم مش حقيقي.
            var onHandBefore = itemOnHand.TryGetValue(item.Id, out var onHand) ? onHand : 0m;
            var newAverage = WacCalculator.NewAverage(Math.Max(0m, onHandBefore), item.AvgCost, acceptedQty,
                landedUnitCost);
            itemOnHand[item.Id] = onHandBefore + acceptedQty;
            var movementCost = RoundingPolicy.Money(acceptedQty * landedUnitCost);

            // متوسط المخزن بيتحدّث هو كمان: قيمة المخزن = الرصيد × متوسطه هو، مش × متوسط الصنف
            // (صنف في مخزنين بقوا يتكلفوا بسعرين مختلفين لازم كل مخزن يظهر بتمن اللي اتدفع فيه).
            balance.AvgCost = WacCalculator.NewAverage(Math.Max(0m, balance.Qty),
                balance.AvgCost ?? item.AvgCost, acceptedQty, landedUnitCost);
            balance.Qty = RoundingPolicy.Quantity(balance.Qty + acceptedQty);
            balance.UpdatedAt = _clock.UtcNow;
            item.AvgCost = newAverage;

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = item.Id,
                WarehouseId = warehouse.Id,
                MovementType = "in",
                Qty = acceptedQty,
                UnitCost = landedUnitCost,
                TotalCost = movementCost,
                ReferenceType = nameof(GoodsReceipt),
                ReferenceId = receipt.Id,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }

        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
        if (inventoryId is null || payableId is null)
            return Result.Failure<GoodsReceipt>(new Error("stock.mapping", "ربط الحسابات غير مكتمل"));

        var totalValue = RoundingPolicy.Money(goodsValue + request.LandedCostTotal);
        // سند بقيمة صفر (كل الكميات مرفوضة) بيتسجل بالرفض من غير قيد — قبل كده كان بيرجع
        // برسالة إنجليزية من محرك القيود ويمنع تسجيل الرفض خالص.
        if (totalValue > 0m)
        {
            var posted = await _posting.PostAsync(new PostJournalRequest(request.ReceiptDate, new[]
            {
                new JournalLineRequest(inventoryId.Value, totalValue, 0m, null, $"استلام {number}"),
                new JournalLineRequest(payableId.Value, 0m, totalValue, null, $"مورد {supplier.Name}")
            }, "system", $"استلام خامات {number}", nameof(GoodsReceipt), receipt.Id), cancellationToken);

            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<GoodsReceipt>(posted.Error);
            }

            receipt.JournalEntryId = posted.Value.Id;
            supplier.Balance = RoundingPolicy.Money(supplier.Balance + totalValue);
        }

        _db.GoodsReceipts.Add(receipt);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("stock.receive", nameof(GoodsReceipt), receipt.Id.ToString(),
            newValueJson: $"value={totalValue}", cancellationToken: cancellationToken);

        return Result.Success(receipt);
    }

    /// <summary>Issues material at weighted average. Used by sewing orders and by printing jobs.</summary>
    public async Task<Result<MaterialIssue>> IssueAsync(int warehouseId, DateOnly issueDate,
        IReadOnlyList<(int ItemId, decimal Qty)> lines, int? productionOrderId = null, int? printingJobId = null,
        bool ignoreReservations = false, string? negativeReason = null, string? expiredOverrideReason = null,
        int? sublimationOrderId = null, int? dtfOrderId = null, CancellationToken cancellationToken = default)
    {
        if (lines.Count == 0) return Result.Failure<MaterialIssue>(new Error("issue.lines", "لا توجد سطور صرف"));
        if (productionOrderId is null && printingJobId is null && sublimationOrderId is null && dtfOrderId is null)
            return Result.Failure<MaterialIssue>(new Error("issue.target",
                "حدد أمر الإنتاج أو أمر الطباعة أو أمر السبليميشن أو أمر DTF"));

        if (productionOrderId is not null)
        {
            var closed = await _db.ProductionOrders.AsNoTracking()
                .AnyAsync(o => o.Id == productionOrderId.Value
                               && o.Status == ProductionService.ClosedStatus, cancellationToken);
            if (closed)
                return Result.Failure<MaterialIssue>(new Error("issue.orderClosed",
                    "أمر التشغيل مقفول — مينفعش يتصرف عليه خامات"));
        }

        if (await IsWarehouseLockedAsync(warehouseId, cancellationToken))
            return Result.Failure<MaterialIssue>(new Error("issue.locked",
                "المخزن مقفول لجرد جاري — اعتمد الجرد أو اقفله قبل الصرف"));

        var allowNegative = await _settings.GetBoolAsync(SettingKeys.AllowNegativeStock, false, cancellationToken);

        // لو المستدعي فاتح ترانزاكشن (زي سجل شيت DTF) بنمشي جواه، وإلا بنفتح واحد ونقفله إحنا.
        var ownsTransaction = _db.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await _db.BeginTransactionAsync(cancellationToken) : null;
        var number = await _numbers.NextAsync(DocumentNumber.MaterialIssue, issueDate.Year, cancellationToken);

        var issue = new MaterialIssue
        {
            IssueNumber = number,
            ProductionOrderId = productionOrderId ?? 0,
            PrintingJobId = printingJobId,
            SublimationOrderId = sublimationOrderId,
            DtfOrderId = dtfOrderId,
            WarehouseId = warehouseId,
            IssueDate = issueDate,
            Status = "posted",
            PostedAt = _clock.UtcNow,
            CreatedAt = _clock.UtcNow
        };

        // الأصناف وأرصدتها وشحناتها باستعلام لكل نوع بدل ٣ استعلامات لكل سطر:
        // سند صرف بـ٢٠ سطر كان بيعمل ٦٠+ استعلام جوه معاملة مفتوحة.
        var issueItemIds = lines.Select(l => l.ItemId).Distinct().ToList();
        var itemsById = issueItemIds.Count == 0
            ? new Dictionary<int, Item>()
            : (await _db.Items.Where(i => issueItemIds.Contains(i.Id)).ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id);
        var balancesByItem = issueItemIds.Count == 0
            ? new Dictionary<int, StockBalance>()
            : (await _db.StockBalances
                    .Where(b => issueItemIds.Contains(b.ItemId) && b.WarehouseId == warehouseId)
                    .ToListAsync(cancellationToken))
                .ToDictionary(b => b.ItemId);
        var batchesByItem = issueItemIds.Count == 0
            ? new Dictionary<int, List<ItemBatch>>()
            : (await _db.ItemBatches
                    .Where(b => issueItemIds.Contains(b.ItemId) && b.WarehouseId == warehouseId && b.QtyRemaining > 0m)
                    .OrderBy(b => b.ExpiryDate ?? DateOnly.MaxValue).ThenBy(b => b.Id)
                    .ToListAsync(cancellationToken))
                .GroupBy(b => b.ItemId)
                .ToDictionary(g => g.Key, g => g.ToList());

        // تمريرة تحقق أولاً والتعديل بعدها (مراجعة ٢٧/١٢): قبل كده لو سطر فشل بعد سطر ناجح،
        // تعديلات السطر الناجح كانت بتفضل في الـChangeTracker، والمستدعي لو حفظ بعد الفشل
        // كان الرصيد ينزل من غير سند صرف ولا قيد. وكمان سطرين لنفس الصنف كانوا بيتحققوا
        // كل واحد لوحده على نفس الرصيد الأصلي.
        var prepared = new List<(int ItemId, decimal Qty, Item Item, StockBalance? Balance,
            List<ItemBatch> Batches, bool NeedsExpiredOverride)>();
        var requestedSoFar = new Dictionary<int, decimal>();
        foreach (var (itemId, rawQty) in lines)
        {
            // الكمية بتتخزن بـ٣ خانات عشرية؛ كمية أصغر من دقة القياس كانت بتتحول لحركة بكمية صفر
            // وتخبط على قيد قاعدة البيانات (CHECK) برسالة إنجليزي بدل ما تترفض برسالة مفهومة.
            // التقريب مرة واحدة عند المدخل: الكمية اللي بتتحرك في الرصيد هي نفسها اللي بتتكلّف.
            // قبل كده الرصيد كان بينزل بالكمية المقرّبة (٣ خانات) والتكلفة بتتحسب بالخام (٤ خانات)،
            // فكل سطر بيسيب فرق صغير بيتجمع على آلاف السطور.
            var qty = RoundingPolicy.Quantity(rawQty);
            if (qty <= 0m)
                return Result.Failure<MaterialIssue>(new Error("issue.qty",
                    $"الكمية {rawQty} أصغر من دقة القياس (٣ خانات عشرية) — اكتب كمية أكبر من صفر"));

            if (!itemsById.TryGetValue(itemId, out var item))
                return Result.Failure<MaterialIssue>(new Error("issue.item", "الصنف غير موجود"));

            balancesByItem.TryGetValue(itemId, out var balance);
            var onHand = balance?.Qty ?? 0m;

            // المتاح الحقيقي = الرصيد − المحجوز لأوامر تانية (بند ٩١).
            var reservedByOthers = ignoreReservations
                ? 0m
                : await ReservedForOthersAsync(itemId, warehouseId, productionOrderId, printingJobId, cancellationToken);
            var alreadyRequested = requestedSoFar.TryGetValue(itemId, out var soFar) ? soFar : 0m;
            var available = RoundingPolicy.Quantity(onHand - reservedByOthers - alreadyRequested);
            if (!allowNegative && available < qty)
                return Result.Failure<MaterialIssue>(new Error("issue.stock",
                    $"المتاح من الصنف {item.Name} {available} فقط (الرصيد {onHand} والمحجوز لأوامر تانية {reservedByOthers})، والمطلوب {qty}"));

            if (allowNegative && RoundingPolicy.Quantity(onHand - alreadyRequested) < qty && string.IsNullOrWhiteSpace(negativeReason))
                return Result.Failure<MaterialIssue>(new Error("issue.negativeReason",
                    $"الرصيد لا يكفي والصنف {item.Name} هيتصرف بالسالب — لازم سبب استثناء مكتوب"));

            // الصرف بيمشي على الشحنات الأقرب انتهاءً الأول، والشحنة المنتهية ما بتتصرفش خالص.
            var batches = batchesByItem.TryGetValue(itemId, out var itemBatches)
                ? itemBatches
                : new List<ItemBatch>();
            var expiredQty = batches.Where(b => b.ExpiryDate is { } expiry && expiry < issueDate)
                .Sum(b => b.QtyRemaining);
            var usable = RoundingPolicy.Quantity(available - expiredQty);
            var needsExpiredOverride = false;
            if (usable < qty && !allowNegative)
            {
                if (string.IsNullOrWhiteSpace(expiredOverrideReason))
                    return Result.Failure<MaterialIssue>(new Error("issue.expired",
                        $"الرصيد الصالح للصنف {item.Name} {usable} فقط، وفيه {expiredQty} منتهي الصلاحية لا يُصرف — الصرف من المنتهي يحتاج موافقة بسبب"));

                if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Edit))
                    return Result.Failure<MaterialIssue>(new Error("issue.expiredPermission",
                        "الصرف من دفعة منتهية يحتاج صلاحية تعديل مخزون"));

                needsExpiredOverride = true;
            }

            requestedSoFar[itemId] = alreadyRequested + qty;
            prepared.Add((itemId, qty, item, balance, batches, needsExpiredOverride));
        }

        // السند بيتحفظ قبل الترحيل عشان القيد ياخد رقمه كمرجع — القيد المرحّل مايتعدلش بعد كده.
        // التحقق كله فوق خلص، فمفيش سند بيتكتب لصرف مرفوض.
        _db.MaterialIssues.Add(issue);
        await _db.SaveChangesAsync(cancellationToken);

        var totalCost = 0m;
        var appliedBalances = new Dictionary<int, StockBalance>();
        foreach (var (itemId, qty, item, storedBalance, batches, needsExpiredOverride) in prepared)
        {
            var balance = appliedBalances.TryGetValue(itemId, out var applied) ? applied : storedBalance;
            var onHand = balance?.Qty ?? 0m;

            if (needsExpiredOverride)
                await _audit.WriteAsync("stock.issue.expiredOverride", nameof(Item), itemId.ToString(),
                    oldValueJson: $"expiredQty={batches.Where(b => b.ExpiryDate is { } expiry && expiry < issueDate).Sum(b => b.QtyRemaining)}",
                    newValueJson: $"qty={qty}", reason: expiredOverrideReason, cancellationToken: cancellationToken);

            var batchAllocations = new List<int>();
            var stillToAllocate = qty;
            foreach (var batch in batches.Where(b => b.ExpiryDate is null || b.ExpiryDate >= issueDate))
            {
                if (stillToAllocate <= 0m) break;
                var take = Math.Min(batch.QtyRemaining, stillToAllocate);
                batch.QtyRemaining = RoundingPolicy.Quantity(batch.QtyRemaining - take);
                stillToAllocate -= take;
                batchAllocations.Add(batch.Id);
            }

            var unitCost = item.AvgCost;
            var cost = RoundingPolicy.Money(qty * unitCost);
            totalCost += cost;

            if (balance is null)
            {
                // صرف على رصيد مش موجود (مسموح بالسالب): لازم يتكتب صف رصيد بالسالب،
                // وإلا المخزن يفضل يبان صفر والصنف يتصرف بلا حد.
                balance = new StockBalance
                {
                    ItemId = itemId,
                    WarehouseId = warehouseId,
                    Qty = RoundingPolicy.Quantity(-qty),
                    UpdatedAt = _clock.UtcNow
                };
                _db.StockBalances.Add(balance);
            }
            else
            {
                balance.Qty = RoundingPolicy.Quantity(balance.Qty - qty);
                balance.UpdatedAt = _clock.UtcNow;
            }
            appliedBalances[itemId] = balance;

            issue.Lines.Add(new MaterialIssueLine
            {
                ItemId = itemId, Qty = qty, UnitCost = unitCost, TotalCost = cost
            });

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = itemId,
                WarehouseId = warehouseId,
                MovementType = "issue",
                Qty = RoundingPolicy.Quantity(-qty),
                UnitCost = unitCost,
                TotalCost = cost,
                BatchId = batchAllocations.Count == 1 ? batchAllocations[0] : null,
                ProductionOrderId = productionOrderId,
                PrintingJobId = printingJobId,
                DtfOrderId = dtfOrderId,
                ReferenceType = nameof(MaterialIssue),
                Reason = onHand < qty && !string.IsNullOrWhiteSpace(negativeReason)
                    ? $"مخزون سالب: {negativeReason}"
                    : null,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }
        var cogsId = await _posting.ResolveAccountIdAsync(AccountKeys.CostOfGoodsSold, cancellationToken);
        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        if (cogsId is null || inventoryId is null)
            return Result.Failure<MaterialIssue>(new Error("issue.mapping", "ربط الحسابات غير مكتمل"));

        // مركز تكلفة القسم: تكلفة الصرف على قسم الأمر اللي استهلك الخامة.
        var issueCostCenterId = await DepartmentCostCenters.ResolveAsync(_db, productionOrderId, printingJobId,
            dtfOrderId, cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(issueDate, new[]
        {
            new JournalLineRequest(cogsId.Value, RoundingPolicy.Money(totalCost), 0m, issueCostCenterId, $"صرف {number}"),
            new JournalLineRequest(inventoryId.Value, 0m, RoundingPolicy.Money(totalCost), null, "صرف مخزون")
        }, "system", $"صرف خامات {number}", nameof(MaterialIssue), issue.Id), cancellationToken);

        if (posted.IsFailure)
        {
            if (ownsTransaction) await transaction!.RollbackAsync(cancellationToken);
            // السند رجع في القاعدة والكيان فاضل متتبَّع بالـId — بيتشال مع سطوره.
            foreach (var issueLine in issue.Lines.ToList()) EntityTracker.Detach(_db, issueLine);
            EntityTracker.Detach(_db, issue);
            return Result.Failure<MaterialIssue>(posted.Error);
        }

        issue.JournalEntryId = posted.Value.Id;
        await _db.SaveChangesAsync(cancellationToken);

        // الحجز بيتحوّل لصرف: اللي اتصرف فعلاً بيتقفل مربوطًا بالسند.
        foreach (var line in issue.Lines)
            await ConsumeReservationsAsync(line.ItemId, warehouseId, line.Qty, productionOrderId, printingJobId,
                issue.Id, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        if (ownsTransaction) await transaction!.CommitAsync(cancellationToken);

        return Result.Success(issue);
    }

    /// <summary>
    /// إلغاء صرف خامات مرحّل: بيرجّع الكميات للمخزن، ويعمل حركة عكسية وقيد عكسي،
    /// ويسجّل سبب الإلغاء. سند الصرف الأصلي بيفضل في السجل بحالة «ملغي».
    /// </summary>
    public async Task<Result<MaterialIssue>> CancelIssueAsync(int issueId, string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<MaterialIssue>(new Error("issue.reason", "سبب الإلغاء مطلوب"));

        var issue = await _db.MaterialIssues.Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == issueId, cancellationToken);
        if (issue is null) return Result.Failure<MaterialIssue>(new Error("issue.missing", "سند الصرف غير موجود"));
        if (issue.Status == "cancelled")
            return Result.Failure<MaterialIssue>(new Error("issue.cancelled", "السند ملغي بالفعل"));
        if (issue.Status != "posted")
            return Result.Failure<MaterialIssue>(new Error("issue.draft", "لا يمكن إلغاء سند غير مرحّل"));
        if (issue.WarehouseId is null)
            return Result.Failure<MaterialIssue>(new Error("issue.warehouse", "سند الصرف مش مربوط بمخزن"));

        var warehouseId = issue.WarehouseId.Value;
        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        // أرصدة كل سطور السند باستعلام واحد بدل استعلام لكل سطر.
        var cancelItemIds = issue.Lines.Select(l => l.ItemId).Distinct().ToList();
        var cancelBalances = cancelItemIds.Count == 0
            ? new Dictionary<int, StockBalance>()
            : (await _db.StockBalances
                    .Where(b => cancelItemIds.Contains(b.ItemId) && b.WarehouseId == warehouseId)
                    .ToListAsync(cancellationToken))
                .ToDictionary(b => b.ItemId);

        var totalCost = 0m;
        foreach (var line in issue.Lines)
        {
            var cost = RoundingPolicy.Money(line.TotalCost);
            totalCost += cost;

            cancelBalances.TryGetValue(line.ItemId, out var balance);
            if (balance is null)
            {
                balance = new StockBalance
                {
                    ItemId = line.ItemId, WarehouseId = warehouseId, Qty = 0m, UpdatedAt = _clock.UtcNow
                };
                _db.StockBalances.Add(balance);
            }

            balance.Qty = RoundingPolicy.Quantity(balance.Qty + line.Qty);
            balance.UpdatedAt = _clock.UtcNow;

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = line.ItemId,
                WarehouseId = warehouseId,
                MovementType = "issue_cancel",
                Qty = RoundingPolicy.Quantity(line.Qty),
                UnitCost = line.UnitCost,
                TotalCost = cost,
                ProductionOrderId = issue.ProductionOrderId == 0 ? null : issue.ProductionOrderId,
                PrintingJobId = issue.PrintingJobId,
                ReferenceType = nameof(MaterialIssue),
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }

        var cogsId = await _posting.ResolveAccountIdAsync(AccountKeys.CostOfGoodsSold, cancellationToken);
        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        if (cogsId is null || inventoryId is null)
            return Result.Failure<MaterialIssue>(new Error("issue.mapping", "ربط الحسابات غير مكتمل"));

        var cancelCostCenterId = await DepartmentCostCenters.ResolveAsync(_db,
            issue.ProductionOrderId == 0 ? null : issue.ProductionOrderId, issue.PrintingJobId, issue.DtfOrderId,
            cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(_clock.Today, new[]
        {
            new JournalLineRequest(inventoryId.Value, RoundingPolicy.Money(totalCost), 0m, cancelCostCenterId,
                $"إلغاء صرف {issue.IssueNumber}"),
            new JournalLineRequest(cogsId.Value, 0m, RoundingPolicy.Money(totalCost), null, "إرجاع خامات للمخزن")
        }, "system", $"إلغاء صرف خامات {issue.IssueNumber}", nameof(MaterialIssue), issue.Id), cancellationToken);

        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<MaterialIssue>(posted.Error);
        }

        issue.Status = "cancelled";
        issue.CancelReason = reason;
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("stock.issue.cancel", nameof(MaterialIssue), issue.Id.ToString(),
            newValueJson: $"reason={reason};value={totalCost}", cancellationToken: cancellationToken);

        return Result.Success(issue);
    }

    /// <summary>Approves a stock count: variance becomes a movement and a non-cash P&amp;L line.</summary>
    public async Task<Result> ApproveCountAsync(int stockCountId, CancellationToken cancellationToken = default)
    {
        // اعتماد الجرد بيكتب أرصدة المخزن وحركات وقيد — لازم صلاحية تعديل مخزون،
        // زي ما التحويل والصرف بيطلبوها. قبل كده أي مستخدم شايف كان يقدر يعتمد.
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Edit))
            return Result.Failure(new Error("count.permission", "لا تملك صلاحية اعتماد الجرد"));

        var count = await _db.StockCounts.Include(c => c.Lines)
            .FirstOrDefaultAsync(c => c.Id == stockCountId, cancellationToken);
        if (count is null) return Result.Failure(new Error("count.missing", "الجرد غير موجود"));
        if (count.Status == "approved") return Result.Failure(new Error("count.approved", "الجرد معتمد بالفعل"));
        if (!string.Equals(count.Status, "draft", StringComparison.OrdinalIgnoreCase))
            return Result.Failure(new Error("count.status",
                $"حالة الجرد «{count.Status}» مش مسودة — مايتعمدش"));
        if (count.Lines.Count == 0)
            return Result.Failure(new Error("count.lines", "الجرد مفيهوش سطور — اعمل جرد فيه أصناف الأول"));

        // سطر مكرر لنفس الصنف كان بيتعمد مرتين على نفس رصيد النظام، فالفرق يتخصم مرتين.
        var duplicateLine = count.Lines.GroupBy(l => l.ItemId).FirstOrDefault(g => g.Count() > 1);
        if (duplicateLine is not null)
            return Result.Failure(new Error("count.duplicate",
                $"الصنف رقم {duplicateLine.Key} متكرر {duplicateLine.Count()} مرات في الجرد — الجرد ده مايتعمدش"));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var shortage = 0m;
        var surplus = 0m;

        // أصناف الجرد وأرصدتها باستعلامين بدل استعلامين لكل سطر.
        var countItemIds = count.Lines.Select(l => l.ItemId).Distinct().ToList();
        var countItemsById = countItemIds.Count == 0
            ? new Dictionary<int, Item>()
            : (await _db.Items.Where(i => countItemIds.Contains(i.Id)).ToListAsync(cancellationToken))
                .ToDictionary(i => i.Id);
        var countBalances = countItemIds.Count == 0
            ? new Dictionary<int, StockBalance>()
            : (await _db.StockBalances
                    .Where(b => countItemIds.Contains(b.ItemId) && b.WarehouseId == count.WarehouseId)
                    .ToListAsync(cancellationToken))
                .ToDictionary(b => b.ItemId);

        // سطر جرده صنف مش موجود ممنوع يتخطى بصمت — الاعتماد بيوقف ويعرض السطور الناقصة،
        // وإلا الجرد بيتعتمد والفرق بيضيع من غير أثر.
        var missingCountItems = count.Lines.Where(l => !countItemsById.ContainsKey(l.ItemId))
            .Select(l => l.ItemId).Distinct().ToList();
        if (missingCountItems.Count > 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure(new Error("count.missingItems",
                $"الجرد فيه {missingCountItems.Count} صنف مش موجود (أرقام: {string.Join("، ", missingCountItems)}) — " +
                "اشطب السطور دي أو رجّع الأصناف قبل الاعتماد"));
        }

        foreach (var line in count.Lines)
        {
            var variance = RoundingPolicy.Quantity(line.CountedQty - line.SystemQty);
            if (variance == 0m) continue;

            if (!countItemsById.TryGetValue(line.ItemId, out var item)) continue;

            countBalances.TryGetValue(item.Id, out var balance);
            if (balance is null)
            {
                balance = new StockBalance { ItemId = item.Id, WarehouseId = count.WarehouseId, Qty = 0m, UpdatedAt = _clock.UtcNow };
                _db.StockBalances.Add(balance);
            }

            var value = RoundingPolicy.Money(Math.Abs(variance) * item.AvgCost);
            if (variance < 0m) shortage += value; else surplus += value;

            balance.Qty = RoundingPolicy.Quantity(balance.Qty + variance);
            balance.UpdatedAt = _clock.UtcNow;
            line.VarianceQty = variance;

            _db.StockMovements.Add(new StockMovement
            {
                ItemId = item.Id,
                WarehouseId = count.WarehouseId,
                MovementType = "adjustment",
                Qty = variance,
                UnitCost = item.AvgCost,
                TotalCost = value,
                ReferenceType = nameof(StockCount),
                ReferenceId = count.Id,
                Reason = line.VarianceReason,
                CreatedAt = _clock.UtcNow,
                CreatedByUserId = _currentUser.UserId
            });
        }

        if (shortage > 0m || surplus > 0m)
        {
            var expenseId = await _posting.ResolveAccountIdAsync(AccountKeys.OperatingExpenses, cancellationToken);
            var otherRevenueId = await _posting.ResolveAccountIdAsync(AccountKeys.OtherRevenue, cancellationToken);
            var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
            if (expenseId is null || otherRevenueId is null || inventoryId is null)
                return Result.Failure(new Error("count.mapping", "ربط الحسابات غير مكتمل"));

            var lines = new List<JournalLineRequest>();
            if (shortage > 0m)
            {
                lines.Add(new JournalLineRequest(expenseId.Value, RoundingPolicy.Money(shortage), 0m, null, "عجز جرد"));
                lines.Add(new JournalLineRequest(inventoryId.Value, 0m, RoundingPolicy.Money(shortage), null, "عجز جرد"));
            }

            if (surplus > 0m)
            {
                lines.Add(new JournalLineRequest(inventoryId.Value, RoundingPolicy.Money(surplus), 0m, null, "فائض جرد"));
                lines.Add(new JournalLineRequest(otherRevenueId.Value, 0m, RoundingPolicy.Money(surplus), null, "فائض جرد"));
            }

            var posted = await _posting.PostAsync(new PostJournalRequest(count.CountDate, lines, "adjustment",
                $"تسوية جرد {count.SessionNumber}", nameof(StockCount), count.Id), cancellationToken);
            if (posted.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure(posted.Error);
            }
        }

        count.Status = "approved";
        count.ApprovedByUserId = _currentUser.UserId;
        count.ApprovedAt = _clock.UtcNow;
        // اعتماد التسوية بيفتح قفل المخزن اللي اتقفل مع بداية الجرد (بند ٩٥).
        count.LockWarehouse = false;
        count.UnlockedAt = _clock.UtcNow;

        var schedule = await _db.StockCountSchedules
            .FirstOrDefaultAsync(s => s.WarehouseId == count.WarehouseId, cancellationToken);
        if (schedule is not null)
        {
            schedule.LastCountDate = count.CountDate;
            schedule.NextDueDate = schedule.Frequency switch
            {
                "quarterly" => count.CountDate.AddMonths(3),
                "semiannual" => count.CountDate.AddMonths(6),
                _ => count.CountDate.AddMonths(1)
            };
        }

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<decimal> StockValueAsync(CancellationToken cancellationToken = default)
    {
        // الجمع في قاعدة البيانات بدل تحميل كل صفوف الأرصدة في الذاكرة وجمعها — نفس النتيجة
        // (الجمع خطي فترتيبه مايفرقش) وبسرعة ثابتة مهما كبر عدد الأصناف.
        // ضرب عمودين عشريين في SQL: الأعمدة مخزّنة ×١٠^٤ فالناتج بيطلع ×١٠^٨. القسمة على ١m
        // بتتترجم لـ/10000 في SQL، والقيمة الراجعة من الاستعلام (نوعها decimal) بتتقسم ×١٠^٤
        // تاني وقت القراءة — فالمجموع بيطلع صح. أي تغيير في الشكل ده لازم يتقاس على قاعدة حقيقية.
        var total = await (
            from balance in _db.StockBalances
            join item in _db.Items on balance.ItemId equals item.Id
            select (decimal?)(balance.Qty * (balance.AvgCost ?? item.AvgCost) / 1m)).SumAsync(cancellationToken);

        return RoundingPolicy.Money(total ?? 0m);
    }
}
