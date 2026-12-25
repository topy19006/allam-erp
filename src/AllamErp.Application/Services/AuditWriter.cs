using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;

namespace AllamErp.Application.Services;

public sealed class AuditWriter : IAuditWriter
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public AuditWriter(IAppDbContext db, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
        string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default)
    {
        Stage(action, entityName, entityId, oldValueJson, newValueJson, reason);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
        string? newValueJson = null, string? reason = null)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            UserId = _currentUser.UserId,
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            OldValueJson = oldValueJson,
            NewValueJson = newValueJson,
            Reason = reason,
            At = _clock.UtcNow,
            MachineName = Environment.MachineName
        });
    }
}
