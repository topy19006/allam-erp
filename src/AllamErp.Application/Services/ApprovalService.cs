using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record ApprovalRow(int Id, string ActionKey, string ActionTitle, string EntityName, string? EntityId,
    string Status, string? Note, string RequestedBy, DateTime RequestedAt, string? DecidedBy, DateTime? DecidedAt);

/// <summary>
/// اعتماد العمليات الحساسة (١١.٦): العملية اللي محتاجة موافقة مدير بتتسجل كطلب معلّق،
/// والمدير بيوافق أو يرفض، والقرار بيتسجل في سجل التدقيق.
/// </summary>
public sealed class ApprovalService
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;

    public ApprovalService(IAppDbContext db, ICurrentUser currentUser, IAuditWriter audit, IClock clock)
    {
        _db = db;
        _currentUser = currentUser;
        _audit = audit;
        _clock = clock;
    }

    /// <summary>
    /// المدير هو صاحب دور فيه صلاحية تعديل الإعدادات — مش اسم دور مكتوب «Admin».
    /// الاسم كان بيخلي أي دور مدير مسمّى غير كده مش قادر يعتمد أي طلب، وأي دور اسمه Admin
    /// (ولو من غير صلاحيات) يعتمد كل حاجة.
    /// </summary>
    public async Task<bool> IsApproverAsync(CancellationToken cancellationToken = default)
    {
        // مفيش جلسة ومفيش خروج = سياق نظام (اختبارات/تهيئة). بعد الخروج الرفض.
        if (_currentUser.UserId is not { } userId) return !_currentUser.HasSignedOut;

        var roleId = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => (int?)u.RoleId)
            .FirstOrDefaultAsync(cancellationToken);
        if (roleId is null) return false;

        return await _db.RolePermissions.AsNoTracking()
            .AnyAsync(p => p.RoleId == roleId.Value && p.ModuleKey == Modules.Settings && p.CanEdit,
                cancellationToken);
    }

    /// <summary>
    /// بوابة العملية الحساسة: المدير بيكمل على طول، وغير المدير بيتفتح له طلب موافقة والرفض
    /// بيرجع برسالة واضحة إن الطلب اتسجل باسمه.
    /// </summary>
    public async Task<Result> RequireAsync(string actionKey, string entityName, string? entityId, string? payload,
        string? note, CancellationToken cancellationToken = default)
    {
        if (await IsApproverAsync(cancellationToken)) return Result.Success();

        await RequestAsync(actionKey, entityName, entityId, payload, note, cancellationToken);
        return Result.Failure(new Error("approval.required",
            $"«{SensitiveActions.TitleAr(actionKey)}» محتاجة موافقة مدير — الطلب اتسجل وهيظهر في شاشة الاعتمادات"));
    }

    public async Task<Result<ApprovalRequest>> RequestAsync(string actionKey, string entityName, string? entityId,
        string? payload, string? note, CancellationToken cancellationToken = default)
    {
        var request = new ApprovalRequest
        {
            ActionKey = actionKey,
            EntityName = entityName,
            EntityId = entityId,
            PayloadJson = payload,
            Note = note,
            Status = "pending",
            RequestedByUserId = _currentUser.UserId,
            RequestedAt = _clock.UtcNow
        };

        _db.ApprovalRequests.Add(request);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("approval.request", nameof(ApprovalRequest), request.Id.ToString(),
            newValueJson: actionKey, reason: note, cancellationToken: cancellationToken);
        return Result.Success(request);
    }

    public async Task<List<ApprovalRow>> ListAsync(string? status, string? search = null,
        CancellationToken cancellationToken = default)
    {
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var query = _db.ApprovalRequests.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(r => r.Status == status);

        if (term is not null)
        {
            // الفلترة في القاعدة: الحالة بالعربي بتتحوّل لكودها، وعنوان الإجراء العربي بيتحوّل لمفاتيحه،
            // والباقي على اسم الكيان أو رقمه أو الملاحظة أو اسم صاحب الطلب.
            var statusCode = term switch
            {
                "معلق" or "معلّق" => "pending",
                "معتمد" => "approved",
                "مرفوض" => "rejected",
                _ => "\u0000"
            };
            var actionKeys = SensitiveActions.All
                .Where(key => SensitiveActions.TitleAr(key).Contains(term, StringComparison.OrdinalIgnoreCase))
                .ToList();

            query = query.Where(r => r.Status == statusCode
                || actionKeys.Contains(r.ActionKey)
                || r.EntityName.Contains(term)
                || (r.EntityId != null && r.EntityId.Contains(term))
                || (r.Note != null && r.Note.Contains(term))
                || _db.Users.Any(u => u.Id == r.RequestedByUserId
                    && (u.FullName.Contains(term) || u.UserName.Contains(term))));
        }

        var requests = await query.OrderByDescending(r => r.RequestedAt).Take(200).ToListAsync(cancellationToken);
        var userIds = requests.Select(r => r.RequestedByUserId).Concat(requests.Select(r => r.DecidedByUserId))
            .Where(id => id != null).Select(id => id!.Value).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.UserName }).ToListAsync(cancellationToken);

        string Name(int? id) => id is null
            ? "—"
            : users.FirstOrDefault(u => u.Id == id)?.FullName is { Length: > 0 } full
                ? full
                : users.FirstOrDefault(u => u.Id == id)?.UserName ?? "—";

        return requests.Select(r => new ApprovalRow(r.Id, r.ActionKey, SensitiveActions.TitleAr(r.ActionKey),
            r.EntityName, r.EntityId, r.Status, r.Note, Name(r.RequestedByUserId), r.RequestedAt,
            Name(r.DecidedByUserId), r.DecidedAt)).ToList();
    }

    public async Task<Result> DecideAsync(int requestId, bool approve, string? note,
        CancellationToken cancellationToken = default)
    {
        if (!await IsApproverAsync(cancellationToken))
            return Result.Failure(new Error("approval.permission", "الاعتماد للمدير فقط"));

        var request = await _db.ApprovalRequests.FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (request is null) return Result.Failure(new Error("approval.missing", "الطلب غير موجود"));
        if (request.Status != "pending")
            return Result.Failure(new Error("approval.done", "الطلب تم اعتماده أو رفضه بالفعل"));

        request.Status = approve ? "approved" : "rejected";
        request.DecidedByUserId = _currentUser.UserId;
        request.DecidedAt = _clock.UtcNow;
        if (!string.IsNullOrWhiteSpace(note)) request.Note = note;

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync(approve ? "approval.approve" : "approval.reject", nameof(ApprovalRequest),
            request.Id.ToString(), oldValueJson: "pending", newValueJson: request.Status, reason: note,
            cancellationToken: cancellationToken);

        return Result.Success();
    }
}
