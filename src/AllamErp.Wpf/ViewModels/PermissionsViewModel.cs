using System.Collections.ObjectModel;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed partial class PermissionCellItem : ObservableObject
{
    public PermissionCellItem(PermissionCell cell)
    {
        ModuleKey = cell.ModuleKey;
        ModuleTitle = cell.ModuleTitle;
        canView = cell.CanView;
        canCreate = cell.CanCreate;
        canEdit = cell.CanEdit;
        canDelete = cell.CanDelete;
    }

    public string ModuleKey { get; }
    public string ModuleTitle { get; }
    [ObservableProperty] private bool canView;
    [ObservableProperty] private bool canCreate;
    [ObservableProperty] private bool canEdit;
    [ObservableProperty] private bool canDelete;

    public PermissionCell ToCell() => new(ModuleKey, ModuleTitle, CanView, CanCreate, CanEdit, CanDelete);
}

/// <summary>مصفوفة الصلاحيات: كل قسم مقابل عرض/إضافة/تعديل/حذف، ومفتاح «يشوف التكلفة».</summary>
public sealed partial class PermissionsViewModel : ObservableObject
{
    private readonly PermissionAdminService _permissions;

    /// <summary>أثناء التحميل بنمنع أي تحميل تاني على نفس الـDbContext.</summary>
    private bool _suppressReload;
    /// <summary>تحميل المصفوفة واحد ورا التاني — الـDbContext مايستحملش اتنين في نفس الوقت.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private OptionItem? selectedRole;
    [ObservableProperty] private bool canViewCost;

    public PermissionsViewModel(PermissionAdminService permissions) => _permissions = permissions;

    public ObservableCollection<OptionItem> Roles { get; } = new();
    public ObservableCollection<PermissionCellItem> Cells { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        _suppressReload = true;
        try
        {
            var roles = await _permissions.RolesAsync();
            Roles.Clear();
            foreach (var role in roles) Roles.Add(new OptionItem(role.Id, $"{role.NameAr} ({role.UserCount})"));

            var keep = SelectedRole?.Id ?? Roles.FirstOrDefault()?.Id ?? 0;
            SelectedRole = Roles.FirstOrDefault(r => r.Id == keep) ?? Roles.FirstOrDefault();
            await LoadMatrixAsync();
        }
        finally
        {
            IsLoading = false;
            _suppressReload = false;
        }
    }

    private async Task LoadMatrixAsync()
    {
        await _gate.WaitAsync();
        try
        {
            Cells.Clear();
            if (SelectedRole is null) return;

            var roles = await _permissions.RolesAsync();
            CanViewCost = roles.FirstOrDefault(r => r.Id == SelectedRole.Id)?.CanViewCost ?? false;

            foreach (var cell in await _permissions.MatrixAsync(SelectedRole.Id))
            {
                Cells.Add(new PermissionCellItem(cell));
            }
    
        }
        finally
        {
            _gate.Release();
        }
    }

    partial void OnSelectedRoleChanged(OptionItem? value)
    {
        if (!_suppressReload) _ = LoadMatrixAsync();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (SelectedRole is null) return;

        var result = await _permissions.SaveMatrixAsync(SelectedRole.Id, Cells.Select(c => c.ToCell()).ToList());
        var cost = await _permissions.SetCanViewCostAsync(SelectedRole.Id, CanViewCost);
        StatusMessage = result.IsSuccess && cost.IsSuccess ? "اتحفظت الصلاحيات" : result.Error.Message;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
