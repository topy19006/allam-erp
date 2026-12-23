using AllamErp.Application.Abstractions;
using AllamErp.Shared;

namespace AllamErp.Infrastructure.Security;

public sealed class CurrentUser : ICurrentUser
{
    private SessionUser? _session;

    public int? UserId => _session?.UserId;
    public string? UserName => _session?.UserName;
    public string? FullName => _session?.FullName;
    public string? RoleName => _session?.RoleName;
    public bool CanViewCost => _session?.CanViewCost ?? false;

    public bool HasPermission(string moduleKey, PermissionAction action)
    {
        if (_session is null) return false;
        if (!_session.Permissions.TryGetValue(moduleKey, out var permission)) return false;

        return action switch
        {
            PermissionAction.View => permission.CanView,
            PermissionAction.Create => permission.CanCreate,
            PermissionAction.Edit => permission.CanEdit,
            PermissionAction.Delete => permission.CanDelete,
            PermissionAction.Export => permission.CanExport,
            _ => false
        };
    }

    public void SignIn(SessionUser user) => _session = user;
    public void SignOut() => _session = null;
}
