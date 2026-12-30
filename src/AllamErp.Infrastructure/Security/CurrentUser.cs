using System.Collections.Generic;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;

namespace AllamErp.Infrastructure.Security;

public sealed class CurrentUser : ICurrentUser, ISessionPermissionSink
{
    private SessionUser? _session;

    public int? UserId => _session?.UserId;
    public string? UserName => _session?.UserName;
    public string? FullName => _session?.FullName;
    public string? RoleName => _session?.RoleName;
    public bool CanViewCost => _session?.CanViewCost ?? false;

    /// <summary>تحديث الصلاحيات من غير ما الجلسة تتقفل (بيتنادى من الحاجز قبل الحفظ).</summary>
    public void ApplyPermissions(IReadOnlyDictionary<string, ModulePermission> permissions)
    {
        if (_session is null) return;

        _session = new SessionUser
        {
            UserId = _session.UserId,
            UserName = _session.UserName,
            FullName = _session.FullName,
            RoleName = _session.RoleName,
            CanViewCost = _session.CanViewCost,
            MustChangePassword = _session.MustChangePassword,
            Permissions = permissions
        };
    }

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
