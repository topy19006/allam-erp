namespace AllamErp.Application.Abstractions;

public interface IAuditWriter
{
    Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
        string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default);
}
