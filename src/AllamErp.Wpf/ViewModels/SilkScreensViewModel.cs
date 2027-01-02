using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record SilkScreenRowItem(int Id, string ScreenNo, string Size, string Colors, string Mesh, string Usage,
    string State, string Cost, string Job);
public sealed record SilkJobOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// سجل الشبلونات (بند ١١٩): رقم الشاشة والمقاس وعدد الألوان ومرات الاستخدام وحالتها وتكلفتها على الأمر.
/// </summary>
public sealed partial class SilkScreensViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveScreenCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SilkScreenService _silk;
    private readonly AppDbContext _db;

    public SilkScreensViewModel(SilkScreenService silk, AppDbContext db)
    {
        _silk = silk;
        _db = db;
    }

    public ObservableCollection<SilkScreenRowItem> Screens { get; } = new();

    private readonly List<SilkScreenRowItem> _allScreens = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyScreenFilter();

    /// <summary>بحث محلي في سجل الشبلونات (رقم الشبلونة/المقاس/الحالة) — من غير إعادة تحميل.</summary>
    private void ApplyScreenFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(Screens, _allScreens, SearchText);
    public ObservableCollection<SilkJobOption> Jobs { get; } = new();

    [ObservableProperty] private SilkScreenRowItem? selectedScreen;
    [ObservableProperty] private SilkJobOption? selectedJob;
    [ObservableProperty] private string screenNo = string.Empty;
    [ObservableProperty] private string sizeLabel = string.Empty;
    [ObservableProperty] private string colorsCount = string.Empty;
    [ObservableProperty] private string meshCount = string.Empty;
    [ObservableProperty] private string maxUses = string.Empty;
    [ObservableProperty] private string screenCost = string.Empty;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string readyCount = "0";
    [ObservableProperty] private string refreshCount = "0";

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
        var rows = await _silk.ListScreensAsync();
        _allScreens.Clear();
        foreach (var row in rows)
        {
            _allScreens.Add(new SilkScreenRowItem(row.Id, row.ScreenNo, row.SizeLabel ?? "—",
                row.ColorsCount.ToString("N0", CultureInfo.InvariantCulture),
                row.MeshCount?.ToString("N0", CultureInfo.InvariantCulture) ?? "—",
                ArFormat.Isolate($"{row.UsageCount}/{row.MaxUses}"), row.StateLabel, MoneyFormat.Amount(row.Cost),
                row.JobId?.ToString() ?? "—"));
        }
        ApplyScreenFilter();

        ReadyCount = rows.Count(row => row.State == "ready").ToString("N0", CultureInfo.InvariantCulture);
        RefreshCount = rows.Count(row => row.State == "needs_refresh").ToString("N0", CultureInfo.InvariantCulture);

        var jobPicks = await _silk.ListJobOptionsAsync();
        Jobs.Clear();
        foreach (var job in jobPicks.Rows)
            Jobs.Add(new SilkJobOption(job.Id, $"{job.JobNumber} — {job.DesignName}"));
        if (jobPicks.Total > jobPicks.Rows.Count)
            Jobs.Add(new SilkJobOption(0, $"فيه {jobPicks.Total - jobPicks.Rows.Count} أمر تاني مش في القايمة — استخدم البحث"));

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    [RelayCommand]
    private async Task SaveScreenAsync()
    {
        HasMessage = false;
        if (string.IsNullOrWhiteSpace(ColorsCount) || string.IsNullOrWhiteSpace(MaxUses))
        {
            Message = "اكتب عدد الألوان وعدد الاستخدامات المسموح بيها للشبلونة.";
            HasMessage = true;
            return;
        }

        var colors = AllamErp.Shared.ArabicInput.TryInt(ColorsCount, out var parsedColors) ? parsedColors : 1;
        var mesh = AllamErp.Shared.ArabicInput.TryInt(MeshCount, out var parsedMesh) ? parsedMesh : (int?)null;
        var max = AllamErp.Shared.ArabicInput.TryInt(MaxUses, out var parsedMax) ? parsedMax : 50;
        var cost = AllamErp.Shared.ArabicInput.TryNumber(ScreenCost, out var parsedCost)
            ? parsedCost
            : 0m;

        var saved = await _silk.SaveScreenAsync(SelectedScreen?.Id, ScreenNo, SizeLabel, colors, mesh, max, cost);
        Message = saved.IsSuccess ? "الشبلونة اتحفظت" : saved.Error.Message;
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RegisterUseAsync()
    {
        HasMessage = false;
        if (SelectedScreen is null)
        {
            Message = "اختر الشبلونة الأول.";
            HasMessage = true;
            return;
        }

        var cost = AllamErp.Shared.ArabicInput.TryNumber(SelectedScreen.Cost, out var parsed) ? parsed : 0m;
        var result = await _silk.RegisterScreenUseAsync(SelectedScreen.ScreenNo, SelectedJob?.Id,
            SelectedJob is null ? null : cost);
        Message = result.IsSuccess
            ? $"اتسجل استخدام {SelectedScreen.ScreenNo} ({(SelectedJob is null ? "بلا أمر" : SelectedJob.Label)})"
            : result.Error.Message;
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task MarkRefreshedAsync()
    {
        HasMessage = false;
        if (SelectedScreen is null)
        {
            Message = "اختر الشبلونة الأول.";
            HasMessage = true;
            return;
        }

        var result = await _silk.SetScreenStateAsync(SelectedScreen.Id, "ready");
        Message = result.IsSuccess ? "الشبلونة رجعت جاهزة والعداد اتصفّر" : result.Error.Message;
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task MarkDamagedAsync()
    {
        HasMessage = false;
        if (SelectedScreen is null) return;

        var result = await _silk.SetScreenStateAsync(SelectedScreen.Id, "damaged");
        Message = result.IsSuccess ? "الشبلونة اتعلّمت تالفة" : result.Error.Message;
        HasMessage = true;
        await LoadAsync();
    }
}
