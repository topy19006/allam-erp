using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed record DuplicatePartyUiRow(int Id, string Code, string Name, string Phone, string Balance,
    string Documents);

public sealed record DuplicateGroupUiRow(string MatchOn, string Key, string Count);

/// <summary>
/// بند ١٣٧: كشف العملاء المكررين (نفس الرقم أو نفس الاسم) بمعاينة قبل الدمج،
/// والدمج بيتنقل بالحركات والأرصدة وبيقفل المكرر.
/// </summary>
public sealed partial class PartyDuplicatesViewModel : ObservableObject
{
    private readonly PartiesQueryService _parties;

    public PartyDuplicatesViewModel(PartiesQueryService parties) => _parties = parties;

    public ObservableCollection<DuplicateGroupUiRow> Groups { get; } = new();

    private readonly List<DuplicateGroupUiRow> _allGroups = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyGroupFilter();

    /// <summary>بحث محلي في مجموعات المكررين — من غير إعادة تحميل.</summary>
    private void ApplyGroupFilter() => LocalSearch.Apply(Groups, _allGroups, SearchText);
    public ObservableCollection<DuplicatePartyUiRow> Parties { get; } = new();

    private IReadOnlyList<DuplicateGroup> _raw = Array.Empty<DuplicateGroup>();

    [ObservableProperty] private DuplicateGroupUiRow? selectedGroup;
    [ObservableProperty] private DuplicatePartyUiRow? selectedPrimary;
    [ObservableProperty] private DuplicatePartyUiRow? selectedDuplicate;
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string previewLabel = string.Empty;
    [ObservableProperty] private string groupsCountLabel = "0";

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

    [RelayCommand]
    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _raw = await _parties.FindDuplicateCustomersAsync();

        _allGroups.Clear();
        foreach (var group in _raw)
        {
            _allGroups.Add(new DuplicateGroupUiRow(group.MatchOn, group.Key,
                group.Parties.Count.ToString(CultureInfo.InvariantCulture)));
        }
        ApplyGroupFilter();

        GroupsCountLabel = _raw.Count.ToString(CultureInfo.InvariantCulture);
        Parties.Clear();
        PreviewLabel = string.Empty;

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private void LoadGroup()
    {
        if (SelectedGroup is null) return;

        var group = _raw.FirstOrDefault(g => g.MatchOn == SelectedGroup.MatchOn && g.Key == SelectedGroup.Key);
        if (group is null) return;

        Parties.Clear();
        foreach (var party in group.Parties)
        {
            Parties.Add(new DuplicatePartyUiRow(party.Id, party.Code, party.Name, party.Phone ?? "—",
                party.Balance.ToString("N2", CultureInfo.InvariantCulture),
                party.Documents.ToString(CultureInfo.InvariantCulture)));
        }
    }

    [RelayCommand]
    private async Task PreviewAsync()
    {
        if (SelectedPrimary is null || SelectedDuplicate is null)
        {
            Show("اختار الأصل والمكرر من القايمة");
            return;
        }

        var preview = await _parties.MergePreviewAsync("customer", SelectedPrimary.Id, SelectedDuplicate.Id);
        if (preview is null)
        {
            Show("مش قادر أجيب معاينة للدمج");
            return;
        }

        PreviewLabel = preview.Summary;
    }

    [RelayCommand]
    private async Task MergeAsync()
    {
        if (SelectedPrimary is null || SelectedDuplicate is null)
        {
            Show("اختار الأصل والمكرر من القايمة");
            return;
        }

        if (string.IsNullOrWhiteSpace(Reason))
        {
            Show("سبب الدمج مطلوب");
            return;
        }

        var result = await _parties.MergePartiesAsync("customer", SelectedPrimary.Id, SelectedDuplicate.Id, Reason);
        Show(result.IsFailure ? result.Error.Message : $"اتدمج «{SelectedDuplicate.Name}» في «{SelectedPrimary.Name}»");
        if (result.IsSuccess)
        {
            Reason = string.Empty;
            await LoadAsync();
        }
    }

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}
