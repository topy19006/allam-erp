using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Shared;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed class PeriodRowItem
{
    public PeriodRowItem(int id, string name, DateOnly start, DateOnly end, string status)
    {
        Id = id;
        Name = name;
        Range = $"{start:dd/MM/yyyy} — {end:dd/MM/yyyy}";
        Status = status;
        IsOpen = status == FiscalStatus.Open;
    }

    public int Id { get; }
    public string Name { get; }
    public string Range { get; }
    public string Status { get; }
    public bool IsOpen { get; }
    public string StatusLabel => Status switch
    {
        FiscalStatus.Open => "مفتوحة",
        FiscalStatus.Closed => "مقفولة",
        _ => "مقفلة نهائيًا"
    };
}

public sealed class ChecklistRowItem
{
    public ChecklistRowItem(ChecklistItem item)
    {
        Title = item.Title;
        Detail = item.Detail;
        Passed = item.Passed;
        Mark = item.Passed ? "✓" : "✕";
    }

    public string Title { get; }
    public string Detail { get; }
    public bool Passed { get; }
    public string Mark { get; }
}

public sealed class YearRowItem
{
    public YearRowItem(int id, int yearCode, string status)
    {
        Id = id;
        Label = yearCode.ToString(CultureInfo.InvariantCulture);
        Status = status == FiscalStatus.Closed ? "مقفولة" : "مفتوحة";
        IsOpen = status != FiscalStatus.Closed;
    }

    public int Id { get; }
    public string Label { get; }
    public string Status { get; }
    public bool IsOpen { get; }
}

/// <summary>إقفال الشهر والسنة: قائمة تحقق قبل الإقفال، إهلاك الشهر، وقيد إقفال السنة (بنود ٣٠ و٤٤ و٤٩).</summary>
public sealed partial class PeriodCloseViewModel : ObservableObject
{
    private readonly PeriodCloseService _service;
    private readonly AppDbContext _db;
    private readonly SensitiveActionService _sensitive;

    public PeriodCloseViewModel(PeriodCloseService service, AppDbContext db, SensitiveActionService sensitive)
    {
        _service = service;
        _db = db;
        _sensitive = sensitive;
    }

    [ObservableProperty] private PeriodRowItem? selectedPeriod;
    [ObservableProperty] private YearRowItem? selectedYear;
    [ObservableProperty] private string canCloseLabel = "اختار فترة";
    [ObservableProperty] private bool canClose;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool hasStatus;

    public ObservableCollection<PeriodRowItem> Periods { get; } = new();
    public ObservableCollection<ChecklistRowItem> Checklist { get; } = new();
    public ObservableCollection<YearRowItem> Years { get; } = new();

    partial void OnSelectedPeriodChanged(PeriodRowItem? value)
    {
        if (value is not null && !_suppressPeriodReload)
            UiTask.Fire(() => LoadChecklistAsync(value.Id), nameof(PeriodCloseViewModel));
    }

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

    /// <summary>الاختيار الافتراضي جوه LoadAsync — الشيك ليست بتتحمّل هناك بنفسها.</summary>
    private bool _suppressPeriodReload;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var periods = await _db.FiscalPeriods.AsNoTracking().OrderByDescending(p => p.StartDate).Take(36).ToListAsync();
        Periods.Clear();
        foreach (var period in periods)
            Periods.Add(new PeriodRowItem(period.Id, period.NameAr, period.StartDate, period.EndDate, period.Status));

        var years = await _db.FiscalYears.AsNoTracking().OrderByDescending(y => y.YearCode).ToListAsync();
        Years.Clear();
        foreach (var year in years) Years.Add(new YearRowItem(year.Id, year.YearCode, year.Status));

        // الاختيار الافتراضي بيتحط من غير ما يشغّل تحميل تاني من المعالج — والشيك ليست
        // بتتحمّل هنا صراحةً بدل UiTask.Fire، على نفس الـDbContext وبالتتابع.
        _suppressPeriodReload = true;
        try
        {
            SelectedPeriod ??= Periods.FirstOrDefault();
            SelectedYear ??= Years.FirstOrDefault(y => y.IsOpen);
        }
        finally
        {
            _suppressPeriodReload = false;
        }

        if (SelectedPeriod is not null) await LoadChecklistAsync(SelectedPeriod.Id);

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private async Task LoadChecklistAsync(int periodId)
    {
        var checklist = await _service.ChecklistAsync(periodId);
        Checklist.Clear();
        foreach (var item in checklist.Items) Checklist.Add(new ChecklistRowItem(item));
        CanClose = checklist.CanClose;
        CanCloseLabel = checklist.CanClose
            ? "كل البنود سليمة — الإقفال مسموح"
            : $"{checklist.Failures.Count} بند محتاج تصليح قبل الإقفال";
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private async Task RunDepreciationAsync()
    {
        if (SelectedPeriod is null) return;
        var result = await _service.RunDepreciationAsync(SelectedPeriod.Id);
        SetStatus(result.IsFailure
            ? result.Error.Message
            : $"اترحّل إهلاك الشهر: {MoneyFormat.Amount(result.Value)} ج.م");
        await LoadChecklistAsync(SelectedPeriod.Id);
    }

    [RelayCommand]
    private async Task ClosePeriodAsync()
    {
        if (SelectedPeriod is null) return;
        var result = await _service.CloseGuardedAsync(SelectedPeriod.Id);
        SetStatus(result.IsFailure ? result.Error.Message : $"اتقفلت فترة {SelectedPeriod.Name}");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task CloseYearAsync()
    {
        if (SelectedYear is null) return;
        var year = await _db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == SelectedYear.Id);
        if (year is null) return;

        // إقفال السنة عملية حساسة: تأكيد كلمة المرور الأول عشان الخدمة تقبل التنفيذ.
        var prompt = new AllamErp.Wpf.Views.PasswordPromptWindow(
            "إقفال سنة مالية",
            $"هتقفل السنة المالية {year.YearCode} وكل فتراتها. اكتب كلمة مرورك للمتابعة.");
        prompt.Owner = System.Windows.Application.Current?.MainWindow;
        if (prompt.ShowDialog() != true) return;

        var confirm = await _sensitive.ConfirmAsync(prompt.Value, SensitiveActionService.YearClose);
        if (confirm.IsFailure)
        {
            SetStatus(confirm.Error.Message);
            return;
        }

        var result = await _service.CloseYearAsync(year.Id, year.EndDate);
        // الإقفال بدون حركة بيرجع نجاح بقيمة فاضية (مفيش قيد إقفال) — بتتعرض كملاحظة مش كخطأ.
        SetStatus(!result.IsSuccess
            ? result.Error.Message
            : result.Value is null
                ? $"اتقفلت السنة المالية {year.YearCode} من غير قيد إقفال — مفيش إيراد أو مصروف فيها"
                : $"اتقفلت السنة المالية {year.YearCode} بقيد إقفال");
        await LoadAsync();
    }

    private void SetStatus(string message)
    {
        StatusMessage = message;
        HasStatus = !string.IsNullOrWhiteSpace(message);
    }
}
