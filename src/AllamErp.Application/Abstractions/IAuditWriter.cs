namespace AllamErp.Application.Abstractions;

public interface IAuditWriter
{
    Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
        string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// يضيف سطر التدقيق للكونتكست من غير ما يحفظ — للمستدعي اللي بيسجل دفعة كاملة بحفظ واحد.
    /// الحفظ مسؤولية المستدعي، وإلا السطر يفضل معلّق لحد الحفظ اللي بعده.
    /// </summary>
    void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
        string? newValueJson = null, string? reason = null);
}
