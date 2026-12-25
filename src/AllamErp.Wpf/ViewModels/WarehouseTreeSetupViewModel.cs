using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر مخزن في شاشة ضبط الشجرة.</summary>
public sealed record WarehouseSetupRowVm(int Id, string Code, string Name, string KindLabel, string RoleLabel,
    int? ParentId, string ParentName, string Children);

/// <summary>
/// ضبط شجرة المخازن: المخزن المركزي أب لكل مخازن الأقسام.
/// كل مخزن هنا ليه أب واحد، والقواعد (مفيش دورة · مخزن القسم ميكونش أب · المركزي ميتحطش تحت قسم) في الخدمة.
/// </summary>
public sealed partial class WarehouseTreeSetupViewModel : ObservableObject
{
    private readonly WarehouseTreeService _tree;

    public WarehouseTreeSetupViewModel(WarehouseTreeService tree) => _tree = tree;

    public ObservableCollection<WarehouseSetupRowVm> Rows { get; } = new();
    public ObservableCollection<CustodyPickOption> Parents { get; } = new();

    [ObservableProperty] private WarehouseSetupRowVm? selectedRow;
    [ObservableProperty] private CustodyPickOption? selectedParent;
    [ObservableProperty] private string summary = string.Empty;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        var rows = await _tree.RowsAsync();
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(new WarehouseSetupRowVm(row.Id, row.Code, row.Name, row.KindLabel, row.RoleLabel,
                row.ParentWarehouseId, row.ParentName ?? "—",
                row.ChildCount.ToString("N0", CultureInfo.InvariantCulture)));
        }

        var previous = SelectedParent?.Id;
        Parents.Clear();
        Parents.Add(new CustodyPickOption(0, "بدون أب (مخزن مستقل)"));
        // الأب المسموح: أي مخزن مركزي، وأي مخزن بقى أب فعلاً (حتى لو نوعه قديم) —
        // من غير كده اختيار مخزن أبوه مش «central» كان بيقفل على «بدون أب» وحفظه يمسح الأب بالغلط.
        var parentIds = rows.Where(r => r.ParentWarehouseId is > 0).Select(r => r.ParentWarehouseId!.Value).ToHashSet();
        foreach (var row in rows.Where(r => r.KindLabel == "مركزي" || parentIds.Contains(r.Id)))
        {
            Parents.Add(new CustodyPickOption(row.Id, row.Code + " — " + row.Name));
        }

        SelectedParent = Parents.FirstOrDefault(p => p.Id == previous) ?? Parents.FirstOrDefault();

        var central = rows.Count(r => r.RoleLabel == "مركزي");
        var departments = rows.Count(r => r.RoleLabel.StartsWith("قسم", StringComparison.Ordinal));
        var unclassified = rows.Count(r => r.RoleLabel == "غير مصنف");
        Summary = $"{central:N0} مخزن مركزي · {departments:N0} مخزن قسم · {unclassified:N0} غير مصنف";
    }

    /// <summary>لما نختار مخزن، القائمة بتقف على أبوه الحالي عشان التعديل يبان.</summary>
    partial void OnSelectedRowChanged(WarehouseSetupRowVm? value)
    {
        if (value is null) return;
        SelectedParent = Parents.FirstOrDefault(p => p.Id == (value.ParentId ?? 0)) ?? Parents.FirstOrDefault();
    }

    [RelayCommand]
    private async Task SaveParentAsync()
    {
        HasMessage = false;
        if (SelectedRow is null)
        {
            Message = "اختار المخزن الأول من الجدول.";
            HasMessage = true;
            return;
        }

        var parentId = SelectedParent is { Id: > 0 } ? SelectedParent.Id : (int?)null;
        var result = await _tree.SetParentAsync(SelectedRow.Id, parentId);
        Message = result.IsSuccess
            ? $"اتحفظ أب المخزن «{SelectedRow.Name}»" + (parentId is null
                ? " — بقى مخزن مستقل."
                : $" — بقى تحت «{SelectedParent!.Label}».")
            : result.Error.Message;
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Warehouses");
}
