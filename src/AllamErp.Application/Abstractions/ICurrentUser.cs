namespace AllamErp.Application.Abstractions;

public interface ICurrentUser
{
    int? UserId { get; }
    string? UserName { get; }
    string? FullName { get; }
    string? RoleName { get; }
    bool CanViewCost { get; }
    bool HasPermission(string moduleKey, AllamErp.Shared.PermissionAction action);
    void SignIn(SessionUser user);
    void SignOut();
}

public sealed class SessionUser
{
    public int UserId { get; init; }
    public string UserName { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string RoleName { get; init; } = string.Empty;
    public bool CanViewCost { get; init; }
    public bool MustChangePassword { get; init; }
    public IReadOnlyDictionary<string, ModulePermission> Permissions { get; init; } =
        new Dictionary<string, ModulePermission>();
}

public sealed record ModulePermission(bool CanView, bool CanCreate, bool CanEdit, bool CanDelete,
    bool CanExport = false);
