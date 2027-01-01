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
public sealed partial class WarehouseTreeSetupViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveParentCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly WarehouseTreeService _tree;

    public WarehouseTreeSetupViewModel(WarehouseTreeService tree) => _tree = tree;

    public ObservableCollection<WarehouseSetupRowVm> Rows { get; } = new();
    public ObservableCollection<CustodyPickOption> Parents { get; } = new();

    private readonly List<WarehouseSetupRowVm> _allRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearch => !string.IsNullOrWhiteSpace(SearchText);

    // حالة الفاضي بتفرّق بين «مفيش مخازن» و«البحث مالقاش حاجة».
    public string EmptyTitle => HasSearch ? "مفيش نتائج للبحث" : "مفيش مخازن معرّفة";
    public string EmptyHint => HasSearch
        ? "جرّب كود أو اسم مخزن تاني، أو امسح البحث."
        : "ابدأ بإضافة مخزن مركزي، وبعدها مخازن الأقسام تحته.";

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilter();
        OnPropertyChanged(nameof(HasSearch));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyHint));
    }

    /// <summary>بحث محلي في مخازن الشجرة بالكود أو الاسم — من غير إعادة تحميل من القاعدة.</summary>
    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.ParentName.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    [ObservableProperty] private WarehouseSetupRowVm? selectedRow;
    [ObservableProperty] private CustodyPickOption? selectedParent;
    [ObservableProperty] private string summary = string.Empty;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    private void BeginLoadVisual()
    {
        if (++_loadDepth != 1) return;
        var token = ++_visualToken;
        _ = ShowLoadingVisualAfterDelayAsync(token);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && _loadDepth > 0) SetLoadingVisual(true);
    }

    private void EndLoadVisual(bool success)
    {
        if (--_loadDepth > 0) return;
        if (success) _hasLoadedOnce = true;
        _visualToken++;
        SetLoadingVisual(false);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        var rows = await _tree.RowsAsync();
        _allRows.Clear();
        foreach (var row in rows)
        {
            _allRows.Add(new WarehouseSetupRowVm(row.Id, row.Code, row.Name, row.KindLabel, row.RoleLabel,
                row.ParentWarehouseId, row.ParentName ?? "—",
                row.ChildCount.ToString("N0", CultureInfo.InvariantCulture)));
        }
        ApplyFilter();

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
        Summary = $"{(central).ToString("N0", CultureInfo.InvariantCulture)} مخزن مركزي · {(departments).ToString("N0", CultureInfo.InvariantCulture)} مخزن قسم · {(unclassified).ToString("N0", CultureInfo.InvariantCulture)} غير مصنف";

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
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
