using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>نتيجة مسح باركود: الصنف والدفعة (لو الملصق لدفعة) والرصيد والصلاحية.</summary>
public sealed record BarcodeLookup(int ItemId, string Sku, string Name, string Unit, int? BatchId, string? LotNo,
    DateOnly? ExpiryDate, decimal OnHand, decimal Available, decimal? LabelQty);

/// <summary>
/// باركود وملصقات (بند ١٠٤): كود لكل صنف وكود لكل دفعة، وملصق بالكمية والدفعة والانتهاء،
/// وقراءة الباركود في شاشات المخزون بترجّع الصنف والدفعة على طول.
/// </summary>
public sealed partial class InventoryService
{
    /// <summary>كود ثابت للصنف — لو مش موجود بيتولد ويتخزن.</summary>
    public async Task<Result<ItemBarcode>> EnsureItemBarcodeAsync(int itemId, CancellationToken cancellationToken = default)
    {
        var item = await _db.Items.FirstOrDefaultAsync(i => i.Id == itemId && !i.IsDeleted, cancellationToken);
        if (item is null) return Result.Failure<ItemBarcode>(new Error("barcode.item", "الصنف غير موجود"));

        var existing = await _db.ItemBarcodes
            .FirstOrDefaultAsync(b => b.ItemId == itemId && b.BatchId == null, cancellationToken);
        if (existing is not null) return Result.Success(existing);

        var barcode = new ItemBarcode
        {
            ItemId = itemId,
            Code = BuildItemCode(item.Sku, itemId),
            Symbology = "code128",
            CreatedAt = _clock.UtcNow
        };

        _db.ItemBarcodes.Add(barcode);
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(barcode);
    }

    /// <summary>كود للدفعة: بيحمل رقم الشحنة عشان المسح يرجّع الصلاحية على طول.</summary>
    public async Task<Result<ItemBarcode>> EnsureBatchBarcodeAsync(int batchId, CancellationToken cancellationToken = default)
    {
        var batch = await _db.ItemBatches.FirstOrDefaultAsync(b => b.Id == batchId, cancellationToken);
        if (batch is null) return Result.Failure<ItemBarcode>(new Error("barcode.batch", "الدفعة غير موجودة"));

        var existing = await _db.ItemBarcodes
            .FirstOrDefaultAsync(b => b.BatchId == batchId, cancellationToken);
        if (existing is not null) return Result.Success(existing);

        var item = await _db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == batch.ItemId, cancellationToken);
        var barcode = NewBatchBarcode(batch, item?.Sku ?? "ITM");

        _db.ItemBarcodes.Add(barcode);
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success(barcode);
    }

    /// <summary>باركود دفعة واحد بنفس القواعد المستخدمة في الملصقات المفردة.</summary>
    private ItemBarcode NewBatchBarcode(ItemBatch batch, string sku) => new()
    {
        ItemId = batch.ItemId,
        BatchId = batch.Id,
        Code = BuildBatchCode(sku, batch),
        Symbology = "code128",
        Qty = batch.QtyRemaining,
        CreatedAt = _clock.UtcNow
    };

    /// <summary>قراءة الباركود من الماسح: بيرجّع الصنف والدفعة والرصيد والمتاح.</summary>
    public async Task<BarcodeLookup?> ResolveBarcodeAsync(string code, int? warehouseId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var trimmed = code.Trim().ToUpperInvariant();

        var barcode = await _db.ItemBarcodes.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Code == trimmed, cancellationToken);

        Item? item = null;
        ItemBatch? batch = null;
        if (barcode is not null)
        {
            item = await _db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == barcode.ItemId, cancellationToken);
            if (barcode.BatchId is { } batchId)
                batch = await _db.ItemBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == batchId, cancellationToken);
        }
        else
        {
            // مسح SKU مباشرة من غير ملصق مطبوع.
            item = await _db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Sku == code.Trim(), cancellationToken);
            if (item is null)
            {
                var batchByLot = await _db.ItemBatches.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.LotNo == code.Trim(), cancellationToken);
                if (batchByLot is not null)
                {
                    batch = batchByLot;
                    item = await _db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == batchByLot.ItemId,
                        cancellationToken);
                }
            }
        }

        if (item is null) return null;

        var onHand = await _db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == item.Id && (warehouseId == null || b.WarehouseId == warehouseId))
            .SumAsync(b => (decimal?)b.Qty, cancellationToken) ?? 0m;
        var reserved = warehouseId is null
            ? await _db.StockReservations.AsNoTracking()
                .Where(r => r.ItemId == item.Id && r.Status == "held")
                .SumAsync(r => (decimal?)r.Qty, cancellationToken) ?? 0m
            : await ReservedQtyAsync(item.Id, warehouseId.Value, cancellationToken);

        return new BarcodeLookup(item.Id, item.Sku, item.Name, item.BaseUnit ?? "قطعة",
            batch?.Id, batch?.LotNo, batch?.ExpiryDate, RoundingPolicy.Quantity(onHand),
            RoundingPolicy.Quantity(onHand - reserved), barcode?.Qty);
    }

    /// <summary>ملصقات دفعة: كمية ورقم دفعة وتاريخ انتهاء على كل ملصق.</summary>
    public async Task<IReadOnlyList<(string Sku, string Name, string Unit, decimal Qty, string? LotNo,
        DateOnly? ExpiryDate, string Code)>> BatchLabelsAsync(int? batchId = null, int? itemId = null,
        CancellationToken cancellationToken = default)
    {
        var query = from batch in _db.ItemBatches.AsNoTracking()
                    join item in _db.Items.AsNoTracking() on batch.ItemId equals item.Id
                    where batchId == null || batch.Id == batchId
                    where itemId == null || batch.ItemId == itemId
                    orderby batch.Id descending
                    select new { batch, item };

        var rows = await query.Take(200).ToListAsync(cancellationToken);

        // ملصقات ٢٠٠ صف كانت بتعمل ٣ استعلامات + كتابة لكل صف (٦٠٠ استعلام و٢٠٠ كتابة).
        // بقى: باركودات الدفعات دي باستعلام واحد، والجديد بيتعمل في الذاكرة وحفظ واحد.
        var batchIds = rows.Select(r => r.batch.Id).Distinct().ToList();
        var existingBarcodes = batchIds.Count == 0
            ? new Dictionary<int, string>()
            : (await _db.ItemBarcodes.AsNoTracking().Where(b => b.BatchId != null && batchIds.Contains(b.BatchId!.Value))
                    .Select(b => new { b.BatchId, b.Code }).ToListAsync(cancellationToken))
                .GroupBy(b => b.BatchId!.Value)
                .ToDictionary(g => g.Key, g => g.First().Code);

        var created = 0;
        foreach (var row in rows)
        {
            if (existingBarcodes.ContainsKey(row.batch.Id)) continue;
            var barcode = new ItemBarcode
            {
                ItemId = row.batch.ItemId,
                BatchId = row.batch.Id,
                Code = BuildBatchCode(row.item.Sku ?? "ITM", row.batch),
                Symbology = "code128",
                Qty = row.batch.QtyRemaining,
                CreatedAt = _clock.UtcNow
            };
            _db.ItemBarcodes.Add(barcode);
            existingBarcodes[row.batch.Id] = barcode.Code;
            created++;
        }

        if (created > 0) await _db.SaveChangesAsync(cancellationToken);

        var result = new List<(string, string, string, decimal, string?, DateOnly?, string)>();
        foreach (var row in rows)
        {
            var code = existingBarcodes.TryGetValue(row.batch.Id, out var barcodeCode) ? barcodeCode : row.batch.LotNo;
            result.Add((row.item.Sku, row.item.Name, row.item.BaseUnit ?? "قطعة", row.batch.QtyRemaining,
                row.batch.LotNo, row.batch.ExpiryDate, code));
        }

        return result;
    }

    private static string BuildItemCode(string sku, int itemId)
    {
        var clean = new string((sku ?? string.Empty).ToUpperInvariant()
            .Where(c => char.IsLetterOrDigit(c) || c is '-' or '.').ToArray());
        if (clean.Length == 0) clean = "ITM";
        return $"ITM-{clean}-{itemId}";
    }

    private static string BuildBatchCode(string sku, ItemBatch batch)
    {
        var clean = new string((sku ?? string.Empty).ToUpperInvariant()
            .Where(c => char.IsLetterOrDigit(c) || c is '-' or '.').ToArray());
        if (clean.Length == 0) clean = "ITM";
        var lot = new string((batch.LotNo ?? string.Empty).ToUpperInvariant()
            .Where(c => char.IsLetterOrDigit(c) || c is '-' or '.').ToArray());
        return $"LOT-{clean}-{lot}-{batch.Id}";
    }
}
