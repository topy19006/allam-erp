using System.Globalization;
using System.Collections.ObjectModel;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>عقدة في شجرة الحسابات على الشاشة — بتحمل العرض والأبناء مع بعض.</summary>
public sealed class AccountTreeItem
{
    public AccountTreeItem(AccountTreeNode node)
    {
        Id = node.Id;
        Code = node.Code;
        Name = node.Name;
        TypeLabel = node.TypeLabel;
        SideLabel = node.SideLabel;
        IsHeader = node.IsHeader;
        IsActive = node.IsActive;
        OwnBalance = MoneyFormat.OrDash(Math.Abs(node.OwnBalance));
        RollupBalance = MoneyFormat.OrDash(Math.Abs(node.RollupBalance));
        MovementCount = node.MovementCount;
        MappingKeys = node.MappingKeys.Count == 0 ? "—" : string.Join("، ", node.MappingKeys);
        Children = new ObservableCollection<AccountTreeItem>(node.Children.Select(child => new AccountTreeItem(child)));
        HasChildren = Children.Count > 0;
        IsExpanded = true;
    }

    public int Id { get; }
    public string Code { get; }
    public string Name { get; }
    public string TypeLabel { get; }
    public string SideLabel { get; }
    public bool IsHeader { get; }
    public bool IsActive { get; }
    public string OwnBalance { get; }
    public string RollupBalance { get; }
    public int MovementCount { get; }
    public string MappingKeys { get; }
    public bool HasChildren { get; }
    public bool IsExpanded { get; set; }
    public ObservableCollection<AccountTreeItem> Children { get; }

    public string KindLabel => IsHeader ? "رئيسي" : "فرعي";
    public string StatusLabel => IsActive ? "مفتوح" : "موقوف";
    public string MovementLabel => MovementCount == 0 ? "—" : MovementCount.ToString("N0", CultureInfo.InvariantCulture);
    public string Display => $"{Code} — {Name}";
}

public sealed record AccountTypeOption(string Key, string Label) { public override string ToString() => Label; }

/// <summary>سطر ربط مفتاح محاسبي بحساب، قابل للتعديل من الشاشة.</summary>
public sealed partial class MappingEditItem : ObservableObject
{
    private readonly Action<MappingEditItem> _save;

    public MappingEditItem(AccountMappingRow row, Action<MappingEditItem> save)
    {
        Key = row.MappingKey;
        Title = row.MappingTitle;
        AccountCode = row.AccountCode ?? string.Empty;
        AccountName = row.AccountName ?? "غير مربوط";
        IsMissing = row.IsMissing;
        IsWrongNature = row.IsWrongNature;
        _save = save;
    }

    public string Key { get; }
    public string Title { get; }
    public string AccountName { get; }
    public bool IsMissing { get; }
    public bool IsWrongNature { get; }

    [ObservableProperty] private string accountCode;

    public string StatusLabel => IsMissing ? "مش مربوط" : IsWrongNature ? "طبيعة غلط" : "مربوط";
    public bool HasProblem => IsMissing || IsWrongNature;

    [RelayCommand]
    private void Save() => _save(this);
}

/// <summary>
/// دليل الحسابات: شجرة كاملة بأرصدة متراكمة، إضافة وتعديل وإيقاف، وربط المفاتيح المحاسبية
/// اللي الترحيل التلقائي بيدور عليها — من غير ما حد يفتح قاعدة البيانات.
/// </summary>
public sealed partial class ChartOfAccountsViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveAccountCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly AccountingSectionService _section;
    private readonly IClock _clock;

    public ChartOfAccountsViewModel(AppDbContext db, AccountingService accounting, JournalPostingService posting,
        IAuditWriter audit, ICurrentUser user, IClock clock)
    {
        _section = new AccountingSectionService(db, accounting, posting, audit, user, clock);
        _clock = clock;
        Types = new ObservableCollection<AccountTypeOption>(AccountTaxonomy.Types
            .Select(type => new AccountTypeOption(type, AccountTaxonomy.TypeLabel(type))));
        SelectedType = Types[0];
    }

    public ObservableCollection<AccountTreeItem> Roots { get; } = new();
    public ObservableCollection<MappingEditItem> Mappings { get; } = new();
    public ObservableCollection<AccountTypeOption> Types { get; }

    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private bool showInactive;
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool hasStatus;
    [ObservableProperty] private bool isEditing;

    [ObservableProperty] private AccountTreeItem? selectedAccount;
    [ObservableProperty] private string editCode = string.Empty;
    [ObservableProperty] private string editName = string.Empty;
    [ObservableProperty] private AccountTypeOption? selectedType;
    [ObservableProperty] private bool editIsHeader;
    [ObservableProperty] private bool editIsActive = true;
    [ObservableProperty] private string parentLabel = "بدون أب (حساب رئيسي)";
    [ObservableProperty] private string editorTitle = "حساب جديد";
    [ObservableProperty] private string balanceLabel = "—";
    [ObservableProperty] private string movementLabel = "—";

    private int? _editingId;
    private int? _parentId;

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
        var completed = false;
        BeginLoadVisual();
    try
    {
        IsLoading = true;
        try
        {
            var tree = await _section.ChartTreeAsync(ShowInactive);

            Roots.Clear();
            foreach (var node in tree) Roots.Add(new AccountTreeItem(node));

            var mappings = await _section.MappingsAsync();
            Mappings.Clear();
            foreach (var mapping in mappings) Mappings.Add(new MappingEditItem(mapping, SaveMapping));

            StatusMessage = string.Empty;
            HasStatus = false;
        }
        finally
        {
            IsLoading = false;
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    partial void OnSelectedAccountChanged(AccountTreeItem? value)
    {
        if (value is null) return;

        _editingId = value.Id;
        _parentId = null;
        EditorTitle = $"تعديل حساب {value.Code}";
        EditCode = value.Code;
        EditName = value.Name;
        EditIsHeader = value.IsHeader;
        EditIsActive = value.IsActive;
        SelectedType = Types.FirstOrDefault(t => t.Label == value.TypeLabel) ?? Types[0];
        ParentLabel = "زي ما هو";
        BalanceLabel = $"{value.RollupBalance} ج.م";
        MovementLabel = value.MovementCount == 0 ? "من غير حركة" : $"{(value.MovementCount).ToString("N0", CultureInfo.InvariantCulture)} سطر محاسبي";
        IsEditing = true;
    }

    partial void OnSearchTextChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var match = FindFirst(Roots, value.Trim());
        if (match is not null) SelectedAccount = match;
    }

    private static AccountTreeItem? FindFirst(IEnumerable<AccountTreeItem> items, string text)
    {
        foreach (var item in items)
        {
            if (item.Code.StartsWith(text, StringComparison.Ordinal) ||
                item.Name.Contains(text, StringComparison.Ordinal))
                return item;

            var child = FindFirst(item.Children, text);
            if (child is not null) return child;
        }

        return null;
    }

    /// <summary>حساب جديد تحت الحساب المختار (لو رئيسي)، وإلا حساب رئيسي جديد.</summary>
    [RelayCommand]
    private void NewAccount()
    {
        _editingId = null;
        _parentId = SelectedAccount is { IsHeader: true } ? SelectedAccount.Id : null;
        EditorTitle = _parentId is null ? "حساب رئيسي جديد" : $"حساب جديد تحت {SelectedAccount!.Code}";
        ParentLabel = _parentId is null ? "بدون أب (حساب رئيسي)" : $"{SelectedAccount!.Code} — {SelectedAccount.Name}";
        EditCode = _parentId is null ? string.Empty : SelectedAccount!.Code;
        EditName = string.Empty;
        EditIsHeader = _parentId is null;
        EditIsActive = true;
        SelectedType = _parentId is null
            ? Types[0]
            : Types.FirstOrDefault(t => t.Label == SelectedAccount!.TypeLabel) ?? Types[0];
        BalanceLabel = "—";
        MovementLabel = "من غير حركة";
        IsEditing = true;
        SetStatus(_parentId is null
            ? "اكتب كود الحساب الرئيسي (مثال: 6) واسمه"
            : $"كود الحساب لازم يبدأ بـ {SelectedAccount!.Code} ويكون أطول منه");
    }

    [RelayCommand]
    private async Task SaveAccountAsync()
    {
        if (SelectedType is null)
        {
            SetStatus("اختار نوع الحساب");
            return;
        }

        var request = new AccountEditRequest(_editingId, EditCode, EditName, SelectedType.Key,
            AccountTaxonomy.DefaultSide(SelectedType.Key), _parentId, EditIsHeader, EditIsActive);

        var result = await _section.SaveAccountAsync(request);
        if (result.IsFailure)
        {
            SetStatus(result.Error.Message);
            return;
        }

        SetStatus(_editingId is null
            ? $"الحساب {result.Value.Code} اتضاف"
            : $"الحساب {result.Value.Code} اتعدل");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ToggleActiveAsync()
    {
        if (SelectedAccount is null)
        {
            SetStatus("اختار حساب الأول");
            return;
        }

        var target = !SelectedAccount.IsActive;
        var result = await _section.SetAccountActiveAsync(SelectedAccount.Id, target);
        if (result.IsFailure)
        {
            SetStatus(result.Error.Message);
            return;
        }

        SetStatus(target ? "الحساب اتفعّل" : "الحساب اتوقف — مش هيظهر في القوائم");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    /// <summary>
    /// ربط حساب بقسم: الحفظ في قاعدة البيانات ممكن يفشل (تعارض/صلاحية/قفل)، و`async void`
    /// كان بيحوّل أي استثناء هنا لقفل البرنامج في وش المستخدم. UiTask بيمسكه ويسجّله ويعرضه عربي.
    /// </summary>
    private void SaveMapping(MappingEditItem item) => AllamErp.Wpf.Services.UiTask.Run(async () =>
    {
        var result = await _section.SaveMappingAsync(item.Key, item.AccountCode);
        SetStatus(result.IsFailure
            ? $"{item.Title}: {result.Error.Message}"
            : $"تم ربط «{item.Title}» بالحساب {item.AccountCode}");

        if (result.IsSuccess) await LoadAsync();
    }, "ChartOfAccountsView");

    private void SetStatus(string message)
    {
        StatusMessage = message;
        HasStatus = !string.IsNullOrWhiteSpace(message);
    }
}
