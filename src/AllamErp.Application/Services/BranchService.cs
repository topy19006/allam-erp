using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>أرقام فرع واحد (بند ١٨٣).</summary>
public sealed record BranchReport(
    int BranchId,
    string BranchName,
    int Warehouses,
    int CashBoxes,
    decimal StockValue,
    decimal CashBalance,
    int StockMovements,
    decimal MovementValue,
    DateOnly From,
    DateOnly To);

/// <summary>تجميع الشركة: كل الفروع + اللي مش متخصّص لفرع.</summary>
public sealed record CompanyReport(
    IReadOnlyList<BranchReport> Branches,
    BranchReport Unassigned,
    decimal TotalStockValue,
    decimal TotalCashBalance,
    DateOnly From,
    DateOnly To);

/// <summary>
/// إدارة الفروع: تعريف فرع، ربط المخازن والخزائن بيه، وتقرير لكل فرع وتجميع على مستوى الشركة.
/// المبيعات بتتسجل على الشركة كلها لأن الفاتورة مش مربوطة بفرع في الموديل الحالي —
/// تقرير الفرع بيغطي المخزون والخزينة وحركة المخزن، والتجميع بيغطي الكل.
/// </summary>
public sealed class BranchService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly IAuditWriter _audit;

    public BranchService(IAppDbContext db, IClock clock, IAuditWriter audit)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
    }

    public Task<List<Branch>> ListAsync(CancellationToken cancellationToken = default) =>
        _db.Branches.AsNoTracking().OrderBy(b => b.Code).ToListAsync(cancellationToken);

    public async Task<Result<Branch>> CreateAsync(string code, string name, string? address = null,
        string? phone = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code)) return Result.Failure<Branch>(new Error("branch.code", "كود الفرع مطلوب"));
        if (string.IsNullOrWhiteSpace(name)) return Result.Failure<Branch>(new Error("branch.name", "اسم الفرع مطلوب"));
        if (await _db.Branches.AnyAsync(b => b.Code == code, cancellationToken))
            return Result.Failure<Branch>(new Error("branch.duplicate", "كود الفرع مستخدم بالفعل"));

        var branch = new Branch
        {
            Code = code.Trim(), Name = name.Trim(), Address = address, Phone = phone, CreatedAt = _clock.UtcNow
        };

        _db.Branches.Add(branch);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("branch.create", nameof(Branch), branch.Id.ToString(), newValueJson: branch.Name,
            cancellationToken: cancellationToken);
        return Result.Success(branch);
    }

    public async Task<Result> UpdateAsync(int branchId, string name, string? address, string? phone, bool isActive,
        CancellationToken cancellationToken = default)
    {
        var branch = await _db.Branches.FirstOrDefaultAsync(b => b.Id == branchId, cancellationToken);
        if (branch is null) return Result.Failure(new Error("branch.missing", "الفرع غير موجود"));

        branch.Name = name;
        branch.Address = address;
        branch.Phone = phone;
        branch.IsActive = isActive;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("branch.update", nameof(Branch), branchId.ToString(), cancellationToken: cancellationToken);
        return Result.Success();
    }

    /// <summary>ربط مخزن بفرع (أو فك الربط بـ null).</summary>
    public async Task<Result> AssignWarehouseAsync(int warehouseId, int? branchId, CancellationToken cancellationToken = default)
    {
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken);
        if (warehouse is null) return Result.Failure(new Error("branch.warehouse", "المخزن غير موجود"));
        if (branchId is not null && !await _db.Branches.AnyAsync(b => b.Id == branchId, cancellationToken))
            return Result.Failure(new Error("branch.missing", "الفرع غير موجود"));

        warehouse.BranchId = branchId;
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> AssignCashBoxAsync(int cashBoxId, int? branchId, CancellationToken cancellationToken = default)
    {
        var box = await _db.CashBoxes.FirstOrDefaultAsync(c => c.Id == cashBoxId, cancellationToken);
        if (box is null) return Result.Failure(new Error("branch.cashbox", "الخزنة غير موجودة"));
        if (branchId is not null && !await _db.Branches.AnyAsync(b => b.Id == branchId, cancellationToken))
            return Result.Failure(new Error("branch.missing", "الفرع غير موجود"));

        box.BranchId = branchId;
        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>تقرير فرع واحد في فترة: قيمة المخزون، رصيد الخزائن، وحركة المخزن.</summary>
    public async Task<BranchReport> ReportAsync(int? branchId, DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var utcRange1 = LocalDayRange.StartUtc(from);
        var utcRange2 = LocalDayRange.StartUtc(to.AddDays(1));
        var name = branchId is null
            ? "بدون فرع"
            : await _db.Branches.AsNoTracking().Where(b => b.Id == branchId).Select(b => b.Name)
                .FirstOrDefaultAsync(cancellationToken) ?? "فرع محذوف";

        var warehouses = _db.Warehouses.AsNoTracking().Where(w => w.BranchId == branchId && !w.IsDeleted);
        var warehouseIds = await warehouses.Select(w => w.Id).ToListAsync(cancellationToken);
        var cashBoxes = _db.CashBoxes.AsNoTracking().Where(c => c.BranchId == branchId);

        // معامل التخزين من الـprovider (SQLite ÷١٠^٤، SQL Server ×١) — لازم يتقرا برّه الاستعلام.
        var moneyScale = MoneySumScale.For(_db);
        var stockValue = warehouseIds.Count == 0
            ? 0m
            : RoundingPolicy.Money((decimal)await _db.StockBalances.AsNoTracking()
                .Where(b => warehouseIds.Contains(b.WarehouseId))
                .Join(_db.Items.AsNoTracking(), b => b.ItemId, i => i.Id,
                    (b, i) => new { b.Qty, ItemAvgCost = i.AvgCost, WarehouseAvgCost = b.AvgCost })
                .SumAsync(x => ((double)x.Qty / moneyScale) *
                               ((double)(x.WarehouseAvgCost > 0m ? x.WarehouseAvgCost.Value : x.ItemAvgCost) / moneyScale),
                    cancellationToken));

        var cash = await cashBoxes.SumAsync(c => (decimal?)c.Balance, cancellationToken) ?? 0m;

        var movements = _db.StockMovements.AsNoTracking()
            .Where(m => warehouseIds.Contains(m.WarehouseId)
                        && m.CreatedAt >= utcRange1
                        && m.CreatedAt < utcRange2);

        var movementCount = await movements.CountAsync(cancellationToken);
        var movementValue = await movements.SumAsync(m => (decimal?)m.TotalCost, cancellationToken) ?? 0m;

        return new BranchReport(branchId ?? 0, name, warehouseIds.Count,
            await cashBoxes.CountAsync(cancellationToken), stockValue, cash, movementCount, movementValue, from, to);
    }

    /// <summary>تجميع الشركة: كل فرع لوحده + الحركة اللي مش مربوطة بفرع + الإجمالي.</summary>
    public async Task<CompanyReport> ConsolidatedAsync(DateOnly from, DateOnly to,
        CancellationToken cancellationToken = default)
    {
        var branches = await ListAsync(cancellationToken);
        var reports = new List<BranchReport>(branches.Count);
        foreach (var branch in branches)
            reports.Add(await ReportAsync(branch.Id, from, to, cancellationToken));

        var unassigned = await ReportAsync(null, from, to, cancellationToken);
        return new CompanyReport(reports, unassigned,
            reports.Sum(r => r.StockValue) + unassigned.StockValue,
            reports.Sum(r => r.CashBalance) + unassigned.CashBalance, from, to);
    }
}
