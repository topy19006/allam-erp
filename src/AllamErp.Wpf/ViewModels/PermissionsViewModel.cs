using System.Collections.ObjectModel;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Services;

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

    /// <summary>صف «تحديد الكل»: بيعلم الأربع صلاحيات مع بعض.</summary>
    public bool AllGranted
    {
        get => CanView && CanCreate && CanEdit && CanDelete;
        set
        {
            CanView = value;
            CanCreate = value;
            CanEdit = value;
            CanDelete = value;
        }
    }

    partial void OnCanViewChanged(bool value) => OnPropertyChanged(nameof(AllGranted));
    partial void OnCanCreateChanged(bool value) => OnPropertyChanged(nameof(AllGranted));
    partial void OnCanEditChanged(bool value) => OnPropertyChanged(nameof(AllGranted));
    partial void OnCanDeleteChanged(bool value) => OnPropertyChanged(nameof(AllGranted));

    public bool HasAny => CanView || CanCreate || CanEdit || CanDelete;

    /// <summary>البند ١٩٣: بحث في الصلاحيات بالاسم أو المفتاح.</summary>
    public bool Matches(string term) =>
        string.IsNullOrWhiteSpace(term)
        || ModuleTitle.Contains(term, StringComparison.OrdinalIgnoreCase)
        || ModuleKey.Contains(term, StringComparison.OrdinalIgnoreCase);
    [ObservableProperty] private bool canView;
    [ObservableProperty] private bool canCreate;
    [ObservableProperty] private bool canEdit;
    [ObservableProperty] private bool canDelete;

    public PermissionCell ToCell() => new(ModuleKey, ModuleTitle, CanView, CanCreate, CanEdit, CanDelete);
}

/// <summary>مصفوفة الصلاحيات: كل قسم مقابل عرض/إضافة/تعديل/حذف، ومفتاح «يشوف التكلفة».</summary>
public sealed partial class PermissionsViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly PermissionAdminService _permissions;

    /// <summary>أثناء التحميل بنمنع أي تحميل تاني على نفس الـDbContext.</summary>
    private bool _suppressReload;
    /// <summary>تحميل المصفوفة واحد ورا التاني — الـDbContext مايستحملش اتنين في نفس الوقت.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);

    [ObservableProperty] private bool isLoading;

    /// <summary>
    /// أول تحميل ناجح خلص؟ قبل كده مفيش أرقام على الشاشة، فالهيكل الرمادي هو اللي بيتعرض؛ وبعديه
    /// أي تحميل تاني «تحديث» فوق أرقام موجودة — لازم تبان قديمة لحد ما الجديدة توصل.
    /// </summary>
    private bool _hasLoadedOnce;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    // ---------------- علامة التحميل متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة ----------------

    /// <summary>
    /// مدة التأخير البصري قبل ما الهيكل أو العلامة يظهروا: الشاشة اللي بتحمّل في أقل من كده
    /// مش بتشوف ومضة خالص — والبطيئة بس هي اللي بتشوف العلامة.
    /// </summary>
    private const int VisualDelayMs = 180;

    private bool _showLoadingVisual;
    private int _visualToken;

    partial void OnIsLoadingChanged(bool value)
    {
        if (value)
        {
            var token = ++_visualToken;
            _ = ShowLoadingVisualAfterDelayAsync(token);
            return;
        }

        _visualToken++;
        SetLoadingVisual(false);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && IsLoading) SetLoadingVisual(true);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    /// <summary>التحميل نجح وطلع بيانات — من هنا ورايح أي تحميل تاني «تحديث».</summary>
    private void MarkLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private OptionItem? selectedRole;
    [ObservableProperty] private bool canViewCost;
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool onlyGranted;
    [ObservableProperty] private bool allView;
    [ObservableProperty] private bool allCreate;
    [ObservableProperty] private bool allEdit;
    [ObservableProperty] private bool allDelete;
    [ObservableProperty] private string filterSummary = string.Empty;

    public PermissionsViewModel(PermissionAdminService permissions) => _permissions = permissions;

    public ObservableCollection<OptionItem> Roles { get; } = new();
    public ObservableCollection<PermissionCellItem> Cells { get; } = new();
    /// <summary>الصفوف الظاهرة بعد البحث والفلتر — الجدول بيقرا من هنا.</summary>
    public ObservableCollection<PermissionCellItem> VisibleCells { get; } = new();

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
            MarkLoaded();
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

            ApplyFilter();
    
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>البندان ١٩٢/١٩٣: البحث + «اللي عنده وصول بس» + ملخص العدد.</summary>
    private void ApplyFilter()
    {
        var term = SearchText?.Trim() ?? string.Empty;
        VisibleCells.Clear();
        foreach (var cell in Cells)
        {
            if (!cell.Matches(term)) continue;
            if (OnlyGranted && !cell.HasAny) continue;
            VisibleCells.Add(cell);
        }

        var granted = Cells.Count(c => c.HasAny);
        FilterSummary = $"{VisibleCells.Count} من {Cells.Count} شاشة ظاهرة · {granted} عليها وصول";
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnOnlyGrantedChanged(bool value) => ApplyFilter();

    partial void OnAllViewChanged(bool value) => SetColumn(value, "view");
    partial void OnAllCreateChanged(bool value) => SetColumn(value, "create");
    partial void OnAllEditChanged(bool value) => SetColumn(value, "edit");
    partial void OnAllDeleteChanged(bool value) => SetColumn(value, "delete");

    private void SetColumn(bool value, string column)
    {
        foreach (var cell in VisibleCells)
        {
            switch (column)
            {
                case "view": cell.CanView = value; break;
                case "create": cell.CanCreate = value; break;
                case "edit": cell.CanEdit = value; break;
                case "delete": cell.CanDelete = value; break;
            }
        }
    }

    partial void OnSelectedRoleChanged(OptionItem? value)
    {
        if (!_suppressReload) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadMatrixAsync);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (SelectedRole is null)
        {
            StatusMessage = "اختار الدور الأول عشان تحفظ صلاحياته.";
            return;
        }

        var result = await _permissions.SaveMatrixAsync(SelectedRole.Id, Cells.Select(c => c.ToCell()).ToList());
        var cost = await _permissions.SetCanViewCostAsync(SelectedRole.Id, CanViewCost);
        StatusMessage = result.IsSuccess && cost.IsSuccess ? "اتحفظت الصلاحيات" : result.Error.Message;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
