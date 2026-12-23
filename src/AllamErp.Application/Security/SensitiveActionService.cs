using System.Security.Cryptography;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Security;

/// <summary>
/// تأكيد الهوية للعمليات الخطيرة (بند ١٢): إعادة فتح أمر مقفول، استعادة نسخة، إقفال فترة،
/// حذف مستند مرحّل، إقفال سنة. مش زرار واحد — المستخدم بيكتب كلمة السر بتاعته
/// وبعدها التذكرة بتتستهلك مرة واحدة في خلال دقيقتين.
/// </summary>
public sealed class SensitiveActionService
{
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(2);

    public const string ProductionReopen = "production.reopen";
    public const string BackupRestore = "backup.restore";
    public const string PeriodClose = "period.close";
    public const string YearClose = "year.close";
    public const string PostedDocumentDelete = "document.deletePosted";
    public const string PayrollApprove = "payroll.approve";
    public const string UserPasswordReset = "user.resetPassword";

    public static readonly string[] All =
    {
        ProductionReopen, BackupRestore, PeriodClose, YearClose, PostedDocumentDelete, PayrollApprove,
        UserPasswordReset
    };

    public static string TitleAr(string actionKey) => actionKey switch
    {
        ProductionReopen => "إعادة فتح أمر تشغيل مقفول",
        BackupRestore => "استعادة نسخة احتياطية",
        PeriodClose => "إقفال فترة مالية",
        YearClose => "إقفال سنة مالية",
        PostedDocumentDelete => "حذف مستند مرحّل",
        PayrollApprove => "اعتماد مسير رواتب",
        UserPasswordReset => "تغيير كلمة سر مستخدم آخر",
        _ => actionKey
    };

    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly ConfirmationTicketStore _tickets;
    private readonly IAuditWriter _audit;

    public SensitiveActionService(IAppDbContext db, IPasswordHasher hasher, ICurrentUser currentUser, IClock clock,
        ConfirmationTicketStore tickets, IAuditWriter audit)
    {
        _db = db;
        _hasher = hasher;
        _currentUser = currentUser;
        _clock = clock;
        _tickets = tickets;
        _audit = audit;
    }

    /// <summary>بتتأكد من كلمة سر المستخدم الحالي وبتطلع تذكرة صالحة للعملية دي بس.</summary>
    public async Task<Result<string>> ConfirmAsync(string password, string actionKey, string? note = null,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.UserId;
        if (userId is null)
            return Result.Failure<string>(new Error("confirm.session", "لازم تكون داخل باسمك عشان تأكد العملية"));

        if (string.IsNullOrWhiteSpace(password))
            return Result.Failure<string>(new Error("confirm.empty",
                $"اكتب كلمة المرور بتاعتك لتأكيد «{TitleAr(actionKey)}»"));

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return Result.Failure<string>(new Error("confirm.user", "المستخدم مش موجود"));

        if (!_hasher.Verify(password, user.PasswordHash))
        {
            await _audit.WriteAsync("sensitive.denied", nameof(SensitiveActionService), actionKey,
                reason: "كلمة سر غلط في تأكيد عملية حساسة", cancellationToken: cancellationToken);
            return Result.Failure<string>(new Error("confirm.invalid", "كلمة المرور غير صحيحة"));
        }

        var token = _tickets.Issue(actionKey, userId.Value, _clock.UtcNow);
        await _audit.WriteAsync("sensitive.confirm", nameof(SensitiveActionService), actionKey,
            reason: note, cancellationToken: cancellationToken);
        return Result.Success(token);
    }

    /// <summary>الخدمة نفسها بتنادي دي قبل تنفيذ العملية: بتتأكد إن فيه تذكرة سارية للمستخدم.</summary>
    public Result Require(string actionKey)
    {
        if (_currentUser.UserId is null)
            return Result.Failure(new Error("confirm.session", "لازم تكون داخل باسمك عشان تعمل العملية دي"));

        return _tickets.Consume(actionKey, _currentUser.UserId.Value, _clock.UtcNow)
            ? Result.Success()
            : Result.Failure(new Error("confirm.required",
                $"«{TitleAr(actionKey)}» محتاجة تأكيد كلمة المرور بتاعتك الأول"));
    }

    /// <summary>بديل: طلب موافقة مدير (بيتسجل في شاشة الموافقات) بدل كلمة السر.</summary>
    public async Task<Result<ApprovalRequest>> RequestManagerApprovalAsync(string actionKey, string entityName,
        string? entityId, string? note, CancellationToken cancellationToken = default)
    {
        var request = new ApprovalRequest
        {
            ActionKey = actionKey,
            EntityName = entityName,
            EntityId = entityId,
            Status = "pending",
            Note = note,
            RequestedByUserId = _currentUser.UserId,
            RequestedAt = _clock.UtcNow
        };

        _db.ApprovalRequests.Add(request);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("approval.request", nameof(ApprovalRequest), entityId,
            newValueJson: actionKey, reason: note, cancellationToken: cancellationToken);
        return Result.Success(request);
    }
}

/// <summary>تذاكر التأكيد: في الذاكرة، صالحة دقيقتين، وبتتستهلك مرة واحدة.</summary>
public sealed class ConfirmationTicketStore
{
    private readonly Dictionary<string, (string ActionKey, int UserId, DateTime ExpiresAt)> _tickets =
        new(StringComparer.Ordinal);

    public string Issue(string actionKey, int userId, DateTime now)
    {
        Purge(now);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
        _tickets[token] = (actionKey, userId, now.Add(SensitiveActionService.TicketLifetime));
        return token;
    }

    public bool Consume(string actionKey, int userId, DateTime now)
    {
        Purge(now);
        var match = _tickets.FirstOrDefault(pair =>
            pair.Value.ActionKey == actionKey && pair.Value.UserId == userId);
        if (string.IsNullOrEmpty(match.Key)) return false;

        _tickets.Remove(match.Key);
        return true;
    }

    public bool IsValid(string token, DateTime now) =>
        _tickets.TryGetValue(token, out var ticket) && ticket.ExpiresAt > now;

    private void Purge(DateTime now)
    {
        foreach (var expired in _tickets.Where(pair => pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToList())
            _tickets.Remove(expired);
    }
}
