using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>بيانات مرحلة إنتاج من الشاشة.</summary>
public sealed record StageDraft(string Name, int SortOrder, bool IsActive, string? DepartmentKey = null,
    decimal DefaultPieceRate = 0m);

/// <summary>
/// إضافة وتعديل مراحل الإنتاج (قص، خياطة، تشطيب، كي…) من جوه البرنامج.
/// قبل كده المراحل كانت بتتعمل في التهيئة الأولية بس، والمصنع اللي عنده مرحلة زيادة
/// (زي «تطريز» أو «كبس») ماكانش يقدر يضيفها.
/// ملاحظة: سعر القطعة لكل مرحلة بيتسجل لكل عامل في شاشة أسعار القطعة — مش على المرحلة نفسها،
/// فمفيش سعر بيتغير من هنا.
/// </summary>
public sealed class ProductionStageService
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;

    public ProductionStageService(IAppDbContext db, IAuditWriter audit, ICurrentUser currentUser)
    {
        _db = db;
        _audit = audit;
        _currentUser = currentUser;
    }

    /// <summary>الأقسام اللي المرحلة ممكن تتبعها (نفس مفردات النظام).</summary>
    public static IReadOnlyList<string> KnownDepartments { get; } = new[]
    {
        Departments.Sewing, Departments.Silk, Departments.Dtf, Departments.Sub, Departments.General
    };

    public async Task<IReadOnlyList<ProductionStage>> ListAsync(CancellationToken cancellationToken = default) =>
        await _db.ProductionStages.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

    public async Task<Result<ProductionStage>> CreateAsync(StageDraft draft,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Create))
            return Result.Failure<ProductionStage>(new Error("stage.permission", "لا تملك صلاحية إضافة مراحل"));

        var error = await ValidateAsync(draft, null, cancellationToken);
        if (error is not null) return Result.Failure<ProductionStage>(error);

        var stage = new ProductionStage
        {
            Name = draft.Name.Trim(),
            SortOrder = draft.SortOrder,
            IsActive = draft.IsActive,
            DepartmentKey = string.IsNullOrWhiteSpace(draft.DepartmentKey) ? null : draft.DepartmentKey.Trim(),
            DefaultPieceRate = RoundingPolicy.Money(draft.DefaultPieceRate)
        };
        _db.ProductionStages.Add(stage);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("stage.create", nameof(ProductionStage), stage.Id.ToString(),
            newValueJson: $"name={stage.Name};order={stage.SortOrder}", cancellationToken: cancellationToken);
        return Result.Success(stage);
    }

    public async Task<Result<ProductionStage>> UpdateAsync(int stageId, StageDraft draft,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Edit))
            return Result.Failure<ProductionStage>(new Error("stage.permission", "لا تملك صلاحية تعديل المراحل"));

        var stage = await _db.ProductionStages.FirstOrDefaultAsync(s => s.Id == stageId, cancellationToken);
        if (stage is null) return Result.Failure<ProductionStage>(new Error("stage.missing", "المرحلة غير موجودة"));

        var error = await ValidateAsync(draft, stageId, cancellationToken);
        if (error is not null) return Result.Failure<ProductionStage>(error);

        var oldName = stage.Name;
        stage.Name = draft.Name.Trim();
        stage.SortOrder = draft.SortOrder;
        stage.IsActive = draft.IsActive;
        stage.DepartmentKey = string.IsNullOrWhiteSpace(draft.DepartmentKey) ? null : draft.DepartmentKey.Trim();
        stage.DefaultPieceRate = RoundingPolicy.Money(draft.DefaultPieceRate);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("stage.update", nameof(ProductionStage), stage.Id.ToString(),
            oldValueJson: $"name={oldName}", newValueJson: $"name={stage.Name};order={stage.SortOrder}",
            cancellationToken: cancellationToken);
        return Result.Success(stage);
    }

    /// <summary>المرحلة مابتتحذفش لو عليها شغل — بتتقفل (غير مفعّلة) بدل الحذف.</summary>
    public async Task<Result> DeactivateAsync(int stageId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Production, PermissionAction.Edit))
            return Result.Failure(new Error("stage.permission", "لا تملك صلاحية تعديل المراحل"));

        var stage = await _db.ProductionStages.FirstOrDefaultAsync(s => s.Id == stageId, cancellationToken);
        if (stage is null) return Result.Failure(new Error("stage.missing", "المرحلة غير موجودة"));

        stage.IsActive = false;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("stage.deactivate", nameof(ProductionStage), stageId.ToString(),
            cancellationToken: cancellationToken);
        return Result.Success();
    }

    private async Task<Error?> ValidateAsync(StageDraft draft, int? excludeId, CancellationToken cancellationToken)
    {
        var name = draft.Name?.Trim() ?? string.Empty;
        if (name.Length == 0) return new Error("stage.name", "اسم المرحلة مطلوب");
        if (draft.SortOrder < 0) return new Error("stage.order", "ترتيب المرحلة لا يكون بالسالب");
        if (draft.DefaultPieceRate < 0m) return new Error("stage.rate", "سعر القطعة لا يكون سالبًا");
        if (draft.DepartmentKey is not null && !KnownDepartments.Contains(draft.DepartmentKey.Trim()))
            return new Error("stage.department", "القسم غير معروف");

        var duplicate = await _db.ProductionStages.AnyAsync(s => s.Name == name &&
                                                                 (excludeId == null || s.Id != excludeId),
            cancellationToken);
        if (duplicate) return new Error("stage.duplicate", $"فيه مرحلة اسمها «{name}» بالفعل");

        return null;
    }
}
