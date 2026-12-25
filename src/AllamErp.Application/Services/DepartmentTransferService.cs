using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر في سند التحويل بين قسمين: الصنف والكمية.</summary>
public sealed record DepartmentTransferLine(int ItemId, decimal Qty);

/// <summary>طلب تحويل داخلي: من مخزن قسم لمخزن قسم تاني، بتاريخ وسبب.</summary>
public sealed record DepartmentTransferRequest(int FromWarehouseId, int ToWarehouseId, DateOnly Date,
    IReadOnlyList<DepartmentTransferLine> Lines, string? Reason);

/// <summary>نتيجة التحويل: رقم سند المخزن، وقيمته، والقسمين، وسطر الأرباح اللي اتسجل.</summary>
public sealed record DepartmentTransferResult(string TransferNumber, int TransferId, string FromDepartment,
    string ToDepartment, decimal Value, int LineCount);

/// <summary>
/// التحويل الداخلي بين الأقسام: سند تحويل مخزني بيخصم من مخزن القسم المرسل ويزوّد في مخزن القسم المستلم،
/// وفي نفس الوقت بيسجل تحويل داخلي في أرباح الأقسام — إيراد للقسم اللي سلّم وتكلفة للقسم اللي استلم،
/// فالأرباح مش بتتضاعف ولا بتضيع لما الشغل يعدّي على أكتر من قسم.
/// </summary>
public sealed class DepartmentTransferService
{
    private readonly IAppDbContext _db;
    private readonly InventoryService _inventory;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public DepartmentTransferService(IAppDbContext db, InventoryService inventory,
        IAuditWriter audit, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _inventory = inventory;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    /// <summary>بينفّذ التحويل: مخزون بيتحرك فعلاً + تحويل داخلي في الأرباح بنفس القيمة.</summary>
    public async Task<Result<DepartmentTransferResult>> CreateAsync(DepartmentTransferRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Stock, PermissionAction.Create))
            return Result.Failure<DepartmentTransferResult>(new Error("deptTransfer.permission",
                "لا تملك صلاحية تحويل بين الأقسام"));
        if (request.Lines.Count == 0)
            return Result.Failure<DepartmentTransferResult>(new Error("deptTransfer.lines", "التحويل بلا سطور"));
        if (request.FromWarehouseId == request.ToWarehouseId)
            return Result.Failure<DepartmentTransferResult>(new Error("deptTransfer.same",
                "مخزن القسم المرسل هو نفسه المستلم"));

        var from = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == request.FromWarehouseId, cancellationToken);
        var to = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == request.ToWarehouseId, cancellationToken);
        if (from is null || to is null)
            return Result.Failure<DepartmentTransferResult>(new Error("deptTransfer.warehouse", "المخزن غير موجود"));

        var fromDepartment = Departments.OfWarehouseKind(from.Kind);
        var toDepartment = Departments.OfWarehouseKind(to.Kind);
        if (fromDepartment == Departments.General || toDepartment == Departments.General)
            return Result.Failure<DepartmentTransferResult>(new Error("deptTransfer.department",
                "التحويل الداخلي بين مخازن الأقسام بس — اختار مخزن قسم للطرفين"));
        if (fromDepartment == toDepartment)
            return Result.Failure<DepartmentTransferResult>(new Error("deptTransfer.sameDepartment",
                "المخزنين تابعين لنفس القسم — التحويل الداخلي لازم يكون بين قسمين مختلفين"));

        // ١) سند التحويل المخزني: بيخصم من المرسل ويزوّد في المستلم بعد الاعتماد.
        var created = await _inventory.CreateTransferAsync(request.FromWarehouseId, request.ToWarehouseId,
            request.Date, request.Lines.Select(l => (l.ItemId, l.Qty)).ToList(),
            string.IsNullOrWhiteSpace(request.Reason) ? "تحويل داخلي بين قسمين" : request.Reason, cancellationToken);
        if (created.IsFailure)
            return Result.Failure<DepartmentTransferResult>(created.Error);

        var approved = await _inventory.ApproveTransferAsync(created.Value.Id, cancellationToken);
        if (approved.IsFailure)
        {
            // الاعتماد فشل (رصيد مش كافي مثلاً): بنشيل سند المسودة عشان مايفضلش قمامة في قايمة التحويلات.
            await _inventory.CancelDraftTransferAsync(created.Value.Id, cancellationToken);
            return Result.Failure<DepartmentTransferResult>(approved.Error);
        }

        var transfer = approved.Value;
        var value = RoundingPolicy.Money(transfer.Lines.Sum(l => l.Qty * l.UnitCost));

        // ٢) تحويل داخلي في الأرباح بنفس القيمة — إيراد للقسم اللي سلّم وتكلفة للقسم اللي استلم.
        // نفس جدول DepartmentTransfers اللي تقرير أرباح الأقسام بيقرأ منه، مربوط بسند المخزن.
        // قيمة صفر (صنف متوسط تكلفته صفر) مالهاش معنى في الأرباح — بنسجل المخزون بس.
        if (value > 0m)
        {
        _db.DepartmentTransfers.Add(new DepartmentTransfer
        {
            TransferDate = request.Date,
            FromDepartment = fromDepartment,
            ToDepartment = toDepartment,
            Amount = value,
            StockTransferId = transfer.Id,
            Reason = $"تحويل مخزني {transfer.TransferNumber}",
            CreatedAt = _clock.UtcNow,
            CreatedByUserId = _currentUser.UserId
        });
        }

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("stock.departmentTransfer", nameof(StockTransfer), transfer.TransferNumber,
            newValueJson: $"{fromDepartment}->{toDepartment};value={value}", cancellationToken: cancellationToken);

        return Result.Success(new DepartmentTransferResult(transfer.TransferNumber, transfer.Id, fromDepartment,
            toDepartment, value, transfer.Lines.Count));
    }

    /// <summary>التحويلات الداخلية الأخيرة — بتتعرض جنب سند التحويل على الشاشة.</summary>
    public async Task<IReadOnlyList<DepartmentTransferResult>> RecentAsync(int take = 50,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.DepartmentTransfers.AsNoTracking()
            .Where(t => !t.IsDeleted)
            .OrderByDescending(t => t.TransferDate).ThenByDescending(t => t.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        var transferIds = rows.Where(r => r.StockTransferId != null).Select(r => r.StockTransferId!.Value)
            .Distinct().ToList();
        var numbers = await _db.StockTransfers.AsNoTracking()
            .Where(t => transferIds.Contains(t.Id))
            .Select(t => new { t.Id, t.TransferNumber })
            .ToListAsync(cancellationToken);

        return rows.Select(row => new DepartmentTransferResult(
            numbers.FirstOrDefault(n => n.Id == row.StockTransferId)?.TransferNumber ??
            $"سطر أرباح {row.Id}",
            row.StockTransferId ?? 0,
            Departments.TitleAr(row.FromDepartment),
            Departments.TitleAr(row.ToDepartment),
            RoundingPolicy.Money(row.Amount),
            0)).ToList();
    }
}
