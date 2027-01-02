using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed record RateEmployeeOption(int Id, string Label) { public override string ToString() => Label; }

public sealed record RateStageOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>سطر سعر قابل للتعديل في مكانه: التغيير بيتحفظ لوحده بعد ٧٠٠ms من آخر حرف.</summary>
public sealed partial class RateRow : ObservableObject
{
    private CancellationTokenSource? _debounce;

    public RateRow(int employeeId, int stageId, string employee, string stage, decimal rate,
        string effectiveFrom, string source, Action<RateRow>? onCommit)
    {
        EmployeeId = employeeId;
        StageId = stageId;
        Employee = employee;
        Stage = stage;
        OriginalRate = rate;
        RateText = rate.ToString("N2", CultureInfo.InvariantCulture);
        EffectiveFrom = effectiveFrom;
        Source = source;
        OnCommit = onCommit;
    }

    public int EmployeeId { get; }
    public int StageId { get; }
    public string Employee { get; }
    public string Stage { get; }
    public decimal OriginalRate { get; set; }
    public string EffectiveFrom { get; set; }
    public string Source { get; set; }
    public Action<RateRow>? OnCommit { get; set; }

    [ObservableProperty] private string rateText = "0.00";
    [ObservableProperty] private string? rowMessage;

    public bool HasRowMessage => !string.IsNullOrWhiteSpace(RowMessage);
    partial void OnRowMessageChanged(string? value) => OnPropertyChanged(nameof(HasRowMessage));

    partial void OnRateTextChanged(string value)
    {
        _debounce?.Cancel();
        _debounce = new CancellationTokenSource();
        var token = _debounce.Token;
        _ = Task.Delay(700, token).ContinueWith(task =>
        {
            if (!task.IsCanceled) OnCommit?.Invoke(this);
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.FromCurrentSynchronizationContext());
    }
}

/// <summary>
/// أسعار القطعة لكل عامل على كل مرحلة بتاريخ سريان — تعديل السعر مايغيّرش أجور الشهور القديمة،
/// لأن كل سطر إنتاج بيسجل السعر الساري يوم العمل.
/// </summary>
public sealed partial class PieceRatesViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveRateCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly AllamErp.Wpf.Services.IStageEditorDialog _stageEditor;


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

    public PieceRatesViewModel(IAppDbContext db, IClock clock, AllamErp.Wpf.Services.IStageEditorDialog stageEditor)
    {
        _db = db;
        _clock = clock;
        _stageEditor = stageEditor;
    }

    public ObservableCollection<RateEmployeeOption> Employees { get; } = new();
    public ObservableCollection<RateStageOption> Stages { get; } = new();
    public ObservableCollection<RateRow> Rows { get; } = new();

    /// <summary>كل أسعار القطع زي ما نزلت — البحث بيفلتر منها من غير رجوع للداتابيز.</summary>
    private readonly List<RateRow> _allRows = new();

    /// <summary>فلتر بحث باسم العامل أو المرحلة.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplySearchFilter();
    }

    /// <summary>زر «امسح البحث» في الحالة الفاضية.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void ApplySearchFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Employee.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Stage.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    [ObservableProperty] private RateEmployeeOption? selectedEmployee;
    [ObservableProperty] private RateStageOption? selectedStage;
    [ObservableProperty] private string rateText = "0";
    [ObservableProperty] private string effectiveFromText = string.Empty;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        Employees.Clear();
        foreach (var employee in await _db.Employees.AsNoTracking()
                     .Where(e => !e.IsDeleted && e.Status == "active").OrderBy(e => e.FullName).ToListAsync())
        {
            Employees.Add(new RateEmployeeOption(employee.Id, employee.FullName));
        }

        Stages.Clear();
        foreach (var stage in await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive)
                     .OrderBy(s => s.SortOrder).ToListAsync())
        {
            Stages.Add(new RateStageOption(stage.Id, stage.Name));
        }

        EffectiveFromText = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        SelectedEmployee ??= Employees.FirstOrDefault();
        SelectedStage ??= Stages.FirstOrDefault();
        await RefreshAsync();
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>إضافة مرحلة إنتاج جديدة (قص، خياطة، تطريز…) — كانت بتتعمل في التهيئة الأولية بس.</summary>
    [RelayCommand]
    private async Task NewStageAsync()
    {
        var saved = _stageEditor.Show(null);
        if (saved == true) await LoadAsync();
    }

    /// <summary>تعديل المرحلة المختارة (اسم/ترتيب/مفعّلة).</summary>
    [RelayCommand]
    private async Task EditStageAsync()
    {
        if (SelectedStage is null) return;
        var saved = _stageEditor.Show(SelectedStage.Id);
        if (saved == true) await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _allRows.Clear();
        Rows.Clear();

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted).ToListAsync();
        var stages = await _db.ProductionStages.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();
        var baseRates = await _db.EmployeeStageRates.AsNoTracking().ToListAsync();
        var dated = await _db.StagePieceRates.AsNoTracking().ToListAsync();
        var today = _clock.Today;

        foreach (var employee in employees)
        {
            foreach (var stage in stages)
            {
                var latest = dated.Where(r => r.EmployeeId == employee.Id && r.StageId == stage.Id
                                              && r.EffectiveFrom <= today)
                    .OrderByDescending(r => r.EffectiveFrom).FirstOrDefault();
                var baseRate = baseRates.FirstOrDefault(r => r.EmployeeId == employee.Id && r.StageId == stage.Id);
                if (latest is null && baseRate is null) continue;

                var rate = latest?.PieceRate ?? baseRate!.PieceRate;
                _allRows.Add(new RateRow(employee.Id, stage.Id, employee.FullName, stage.Name, rate,
                    latest is null ? "—" : latest.EffectiveFrom.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture),
                    latest is null ? "الإعداد العام" : "سعر بتاريخ سريان",
                    row => _ = CommitInlineAsync(row)));
            }
        }

        ApplySearchFilter();
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>حفظ تلقائي لسعر اتعدّل في مكانه — ولو فيه أوامر مفتوحة بيسأل الأول.</summary>
    private async Task CommitInlineAsync(RateRow row)
    {
        if (!AllamErp.Shared.ArabicInput.TryNumber(row.RateText, out var rate)
            || rate < 0m)
        {
            row.RowMessage = "السعر لازم يكون رقم";
            return;
        }

        if (Math.Abs(rate - row.OriginalRate) < 0.005m)
        {
            row.RowMessage = null;
            return;
        }

        var openOrders = await _db.ProductionOrders.AsNoTracking()
            .CountAsync(o => !o.IsDeleted && (o.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing
                             && !AllamErp.Domain.Calculators.ProductionLate.ClosedStatuses.Contains(o.Status));
        if (openOrders > 0)
        {
            var confirmed = await Views.ConfirmDialog.AskAsync(null, "سعر قطعة على أوامر مفتوحة",
                $"{row.Employee} — {row.Stage}: السعر هيتغيّر من {ArFormat.Number((row.OriginalRate), "N2")} لـ {ArFormat.Number((rate), "N2")}. " +
                $"فيه {openOrders} أمر مفتوح هياخد السعر الجديد من النهارده.", "غيّر السعر");
            if (!confirmed) return;
        }

        var today = _clock.Today;
        var existing = await _db.StagePieceRates.FirstOrDefaultAsync(r =>
            r.EmployeeId == row.EmployeeId && r.StageId == row.StageId && r.EffectiveFrom == today);
        if (existing is null)
        {
            _db.StagePieceRates.Add(new StagePieceRate
            {
                EmployeeId = row.EmployeeId,
                StageId = row.StageId,
                PieceRate = rate,
                EffectiveFrom = today,
                CreatedAt = _clock.UtcNow
            });
        }
        else
        {
            existing.PieceRate = rate;
        }

        await _db.SaveChangesAsync();
        row.OriginalRate = rate;
        row.EffectiveFrom = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        row.Source = "سعر بتاريخ سريان";
        row.RowMessage = "اتحفظ";
        Message = $"اتحفظ سعر {row.Employee} على {row.Stage}: {ArFormat.Number((rate), "N2")} من {today:dd/MM/yyyy}.";
        HasMessage = true;
    }

    [RelayCommand]
    private async Task SaveRateAsync()
    {
        HasMessage = false;
        if (SelectedEmployee is null || SelectedStage is null)
        {
            Message = "اختر العامل والمرحلة.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(RateText, out var rate) || rate < 0m)
        {
            Message = "السعر لازم يكون رقم.";
            HasMessage = true;
            return;
        }

        if (!DateOnly.TryParseExact(EffectiveFromText.Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var effectiveFrom))
        {
            Message = "تاريخ السريان لازم يكون بالشكل 2026-12-22.";
            HasMessage = true;
            return;
        }

        var existing = await _db.StagePieceRates.FirstOrDefaultAsync(r =>
            r.EmployeeId == SelectedEmployee.Id && r.StageId == SelectedStage.Id
            && r.EffectiveFrom == effectiveFrom);

        if (existing is null)
        {
            _db.StagePieceRates.Add(new StagePieceRate
            {
                EmployeeId = SelectedEmployee.Id,
                StageId = SelectedStage.Id,
                PieceRate = rate,
                EffectiveFrom = effectiveFrom,
                CreatedAt = _clock.UtcNow
            });
        }
        else
        {
            existing.PieceRate = rate;
        }

        await _db.SaveChangesAsync();
        Message = $"اتحفظ سعر {ArFormat.Number((rate), "N2")} لـ {SelectedEmployee.Label} على {SelectedStage.Label} من {effectiveFrom:dd/MM/yyyy}.";
        HasMessage = true;
        await RefreshAsync();
    }
}
