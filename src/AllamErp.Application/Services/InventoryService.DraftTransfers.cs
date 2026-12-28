using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// إلغاء سند تحويل لسه مسودة: المسودة مامسّتش أي رصيد، فبتتشال خالص
/// (مش حذف ناعم — الجدول مفيهوش IsDeleted، والمستند اللي مامسّش مخزون مالوش لازمة تفضل ورا).
/// </summary>
public sealed partial class InventoryService
{
    public async Task<Result> CancelDraftTransferAsync(int transferId, CancellationToken cancellationToken = default)
    {
        var transfer = await _db.StockTransfers.Include(t => t.Lines)
            .FirstOrDefaultAsync(t => t.Id == transferId, cancellationToken);
        if (transfer is null) return Result.Success();
        if (!string.Equals(transfer.Status, "draft", StringComparison.OrdinalIgnoreCase))
            return Result.Failure(new Error("transfer.notDraft",
                $"التحويل {transfer.TransferNumber} مش مسودة ({transfer.Status}) — مايتلغيش من المسار ده"));

        _db.StockTransferLines.RemoveRange(transfer.Lines);
        _db.StockTransfers.Remove(transfer);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("stock.transfer.cancelDraft", nameof(StockTransfer), transfer.TransferNumber,
            oldValueJson: $"status={transfer.Status};lines={transfer.Lines.Count}", cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>اسم حالة التحويل بالعربي — الرسائل والشاشة بتستعمل نفس التسميات.</summary>
    internal static string StatusLabel(string? status) => status switch
    {
        "draft" => "مسودة",
        "approved" => "معتمد",
        "sent" => "مرسل — في الطريق",
        "received" => "مستلم",
        "closed_unreceived" => "مقفول بدون استلام",
        "cancelled" or "canceled" => "ملغي",
        _ => status ?? "—"
    };
}
