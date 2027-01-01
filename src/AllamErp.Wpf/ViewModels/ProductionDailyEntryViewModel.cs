using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed record DailyEntryOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>سطر عامل في ورقة الورشة: الكميات بتتكتب بسرعة والإجمالي بيتحسب لوحده.</summary>
public sealed partial class DailyEntryRow : ObservableObject
{
    public DailyEntryRow(int employeeId, string name, decimal pieceRate)
    {
        EmployeeId = employeeId;
        Name = name;
        PieceRate = pieceRate;
    }

    public int EmployeeId { get; }
    public string Name { get; }

    [ObservableProperty] private decimal pieceRate;

    public string RateLabel => pieceRate.ToString("N2", CultureInfo.InvariantCulture);

    partial void OnPieceRateChanged(decimal value) => OnPropertyChanged(nameof(RateLabel));

    [ObservableProperty] private string good = "0";
    [ObservableProperty] private string defect = "0";
    [ObservableProperty] private string minutes = "0";

    /// <summary>خطأ السطر اللي بيظهر أحمر تحت الخلية ويمنع الحفظ.</summary>
    [ObservableProperty] private string? error;

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    public int TotalQty => GoodQty + DefectQty;

    public int GoodQty => Parse(Good);
    public int DefectQty => Parse(Defect);
    public int MinutesWorked => Parse(Minutes);

    partial void OnGoodChanged(string value)
    {
        OnPropertyChanged(nameof(RowTotalLabel));
        OnPropertyChanged(nameof(TotalQty));
    }

    partial void OnDefectChanged(string value) => OnPropertyChanged(nameof(TotalQty));

    public string RowTotalLabel =>
        (GoodQty * PieceRate).ToString("N2", CultureInfo.InvariantCulture);

    private static int Parse(string? text) =>
        AllamErp.Shared.ArabicInput.TryInt(text, out var value) && value > 0 ? value : 0;
}

/// <summary>
/// إدخال يومي سريع: العمال في عمود، الكميات سليم وهالك بتتكتب بسرعة بالكيبورد،
/// والإجمالي بيتحسب لوحده، والحفظ مرة واحدة على دفعة الورشة.
/// </summary>
public sealed partial class ProductionDailyEntryViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly IAppDbContext _db;
    private readonly ProductionService _production;
    private readonly IClock _clock;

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
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }
    private bool _loading;

    public ProductionDailyEntryViewModel(IAppDbContext db, ProductionService production, IClock clock)
    {
        _db = db;
        _production = production;
        _clock = clock;
    }

    public ObservableCollection<DailyEntryOption> Orders { get; } = new();
    public ObservableCollection<DailyEntryOption> Stages { get; } = new();
    public ObservableCollection<DailyEntryRow> Rows { get; } = new();

    /// <summary>لو مفيش عمال نشطين، الزرار ده بيودي على شاشة الموظفين عشان يتسجلوا.</summary>
    [RelayCommand]
    private void OpenEmployees() => ShellNavigation.Show("Employees");

    [ObservableProperty] private DailyEntryOption? selectedOrder;
    [ObservableProperty] private DailyEntryOption? selectedStage;
    [ObservableProperty] private string workDateText = string.Empty;
    [ObservableProperty] private string totalGoodLabel = "0";
    [ObservableProperty] private string totalDefectLabel = "0";
    [ObservableProperty] private string totalWageLabel = "0.00";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    /// <summary>المتبقي على الأمر في المرحلة المختارة — أي كمية أكبر منه بتتعلّم أحمر.</summary>
    [ObservableProperty] private int remainingQty;
    /// <summary>هل المرحلة مفتوحة على الأمر؟ التسجيل على مرحلة مقفولة بيتمنع.</summary>
    [ObservableProperty] private bool stageOpen = true;
    [ObservableProperty] private string stageStateLabel = string.Empty;
    [ObservableProperty] private bool hasErrors;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
        try
        {
        _loading = true;
        try
        {
            Orders.Clear();
            foreach (var order in await _db.ProductionOrders.AsNoTracking()
                         .Where(o => !o.IsDeleted && (o.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing && !AllamErp.Domain.Calculators.ProductionLate.ClosedStatuses.Contains(o.Status))
                         .OrderByDescending(o => o.Id).Take(60).ToListAsync())
            {
                Orders.Add(new DailyEntryOption(order.Id, $"{order.OrderNumber} — {order.ProductName}"));
            }

            Stages.Clear();
            foreach (var stage in await _db.ProductionStages.AsNoTracking()
                         .Where(s => s.IsActive).OrderBy(s => s.SortOrder).ToListAsync())
            {
                Stages.Add(new DailyEntryOption(stage.Id, stage.Name));
            }

            WorkDateText = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

            // الوصول من «جدول المراحل»: نفس الأمر ونفس المرحلة اللي اتضغط عليها.
            var requestedOrder = Navigation.ScreenRequest.Take("ProductionDailyEntry");
            var requestedStage = Navigation.ScreenRequest.Take("ProductionDailyEntry.Stage");
            SelectedOrder = (requestedOrder is int orderId ? Orders.FirstOrDefault(o => o.Id == orderId) : null)
                            ?? SelectedOrder ?? Orders.FirstOrDefault();
            SelectedStage = (requestedStage is int stageId ? Stages.FirstOrDefault(s => s.Id == stageId) : null)
                            ?? SelectedStage ?? Stages.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await LoadWorkersAsync();
    
            completed = true;
        }
        finally
        {
            EndLoadVisual(completed);
        }
    }

    partial void OnSelectedStageChanged(DailyEntryOption? value)
    {
        if (!_loading && value is not null) UiTask.Fire(() => LoadWorkersAsync(), nameof(ProductionDailyEntryViewModel));
    }

    partial void OnSelectedOrderChanged(DailyEntryOption? value)
    {
        if (!_loading && value is not null) UiTask.Fire(() => LoadWorkersAsync(), nameof(ProductionDailyEntryViewModel));
    }

    /// <summary>لو المستخدم غيّر تاريخ الشغل، أسعار القطع بتتحل من جديد على التاريخ الجديد.</summary>
    partial void OnWorkDateTextChanged(string value)
    {
        if (_loading) return;
        if (!DateOnly.TryParseExact((value ?? string.Empty).Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _)) return;
        UiTask.Fire(() => LoadWorkersAsync(refreshRatesOnly: true), nameof(ProductionDailyEntryViewModel));
    }

    private async Task LoadWorkersAsync(bool refreshRatesOnly = false)
    {
        TotalGoodLabel = "0";
        TotalDefectLabel = "0";
        TotalWageLabel = "0.00";

        var stageId = SelectedStage?.Id ?? 0;

        // المتبقي والمرحلة المفتوحة: التسجيل لازم يبقى في حدود الأمر وعلى مرحلة مفتوحة.
        RemainingQty = 0;
        StageOpen = true;
        StageStateLabel = string.Empty;
        if (SelectedOrder is not null && stageId != 0)
        {
            var order = await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == SelectedOrder.Id);
            var progress = await _db.OrderStageProgress.AsNoTracking()
                .FirstOrDefaultAsync(p => p.ProductionOrderId == SelectedOrder.Id && p.StageId == stageId);
            if (order is not null)
            {
                // مصدر واحد للمتبقي: سجلات الإنتاج نفسها، مش الحقل المخزّن.
                // صفحة الأمر بتحسب المسلّم من ProductionLogs، والحقل المخزّن
                // (OrderStageProgress.QtyCompleted) ممكن يختلف عنه — زي بيانات البذرة
                // اللي بتحط «مكتمل» من غير أي سجل. رقمين لنفس السؤال = الشاشة بتكدب.
                var completed = await _db.ProductionLogs.AsNoTracking()
                    .Where(l => l.ProductionOrderId == SelectedOrder.Id && l.StageId == stageId)
                    .SumAsync(l => (int?)l.QtyGood) ?? 0;
                RemainingQty = Math.Max(0, order.Qty - completed);
                StageOpen = progress is null
                    ? false
                    : progress.Status is "in_progress" or "inprogress" or "done";
                StageStateLabel = progress is null
                    ? "المرحلة مش مفتوحة على الأمر — افتحها من ورقة التشغيل الأول."
                    : $"المتبقي على المرحلة {RemainingQty} قطعة من {order.Qty}.";
            }
        }

        var workers = await _db.Employees.AsNoTracking()
            .Where(e => !e.IsDeleted && e.Status == "active").OrderBy(e => e.FullName).Take(80).ToListAsync();
        var rates = await _db.EmployeeStageRates.AsNoTracking()
            .Where(r => r.StageId == stageId).ToListAsync();
        // سعر القطعة بيتحل بتاريخ العمل (اللي في الشاشة) مش بتاريخ النهارده:
        // أحدث سعر ساري في يوم الشغل، وإلا سعر الإعداد العام، وإلا سعر العامل.
        var workDate = DateOnly.TryParseExact((WorkDateText ?? string.Empty).Trim(), AppDate.AcceptedFormats,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedWorkDate)
            ? parsedWorkDate
            : _clock.Today;
        var dated = await _db.StagePieceRates.AsNoTracking()
            .Where(r => r.StageId == stageId && r.EffectiveFrom <= workDate).ToListAsync();

        var rateByEmployee = workers.ToDictionary(w => w.Id, w =>
            dated.Where(r => r.EmployeeId == w.Id)
                .OrderByDescending(r => r.EffectiveFrom)
                .Select(r => (decimal?)r.PieceRate).FirstOrDefault()
            ?? rates.FirstOrDefault(r => r.EmployeeId == w.Id)?.PieceRate
            ?? (w.PayType == "piece" ? w.BaseSalaryOrRate : 0m));

        // تغيير تاريخ الشغل بيحدّث الأسعار بس — الكميات اللي المستخدم كتبها بتفضل مكانها.
        if (refreshRatesOnly && Rows.Count > 0 && Rows.All(r => rateByEmployee.ContainsKey(r.EmployeeId)))
        {
            foreach (var row in Rows) row.PieceRate = rateByEmployee[row.EmployeeId];
            Recalculate();
            return;
        }

        Rows.Clear();
        foreach (var worker in workers)
        {
            var row = new DailyEntryRow(worker.Id, worker.FullName, rateByEmployee[worker.Id]);
            row.PropertyChanged += (_, _) => Recalculate();
            Rows.Add(row);
        }
    }

    private void Recalculate()
    {
        Validate();
        var good = Rows.Sum(r => r.GoodQty);
        var defect = Rows.Sum(r => r.DefectQty);
        var wage = Rows.Sum(r => r.GoodQty * r.PieceRate);
        TotalGoodLabel = good.ToString("N0", CultureInfo.InvariantCulture);
        TotalDefectLabel = defect.ToString("N0", CultureInfo.InvariantCulture);
        TotalWageLabel = MoneyFormat.Amount(wage);
    }

    /// <summary>تحقق فوري: الكمية أكبر من المتبقي أو المرحلة مقفولة — تحذير أحمر تحت الخلية.</summary>
    private void Validate()
    {
        foreach (var row in Rows)
        {
            if (row.TotalQty <= 0)
            {
                row.Error = null;
                continue;
            }

            if (!StageOpen)
            {
                row.Error = "المرحلة مش مفتوحة على الأمر";
                continue;
            }

            if (RemainingQty > 0 && row.TotalQty > RemainingQty)
            {
                row.Error = $"أكبر من المتبقي ({RemainingQty})";
                continue;
            }

            row.Error = null;
        }

        HasErrors = Rows.Any(r => r.HasError);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        HasMessage = false;

        Validate();
        if (HasErrors)
        {
            Message = "فيه كميات مكتوبة بالأحمر — صحّحها الأول قبل الحفظ.";
            HasMessage = true;
            return;
        }
        if (SelectedOrder is null || SelectedStage is null)
        {
            Message = "اختر الأمر والمرحلة الأول.";
            HasMessage = true;
            return;
        }

        var filled = Rows.Where(r => r.GoodQty > 0 || r.DefectQty > 0).ToList();
        if (filled.Count == 0)
        {
            Message = "مفيش كميات مكتوبة.";
            HasMessage = true;
            return;
        }

        if (!DateOnly.TryParseExact(WorkDateText.Trim(), AppDate.AcceptedFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var workDate))
        {
            Message = "التاريخ لازم يكون بالشكل 2026-12-22.";
            HasMessage = true;
            return;
        }

        var rows = filled.Select(r => new ProductionLogRow(r.EmployeeId, SelectedStage.Id, r.GoodQty,
            r.DefectQty, 0, r.MinutesWorked, r.PieceRate)).ToList();

        var result = await _production.LogBatchAsync(SelectedOrder.Id, workDate, rows);
        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "تعذّر تسجيل الإنتاج.";
            HasMessage = true;
            return;
        }

        var skipped = result.Value.Skipped;
        Message = skipped.Count == 0
            ? $"اتسجل {result.Value.Accepted.Count} سطر لـ {filled.Count} عامل."
            : $"اتسجل {result.Value.Accepted.Count} سطر، و{skipped.Count} سطر اتخطى: {skipped[0].Reason}";
        HasMessage = true;

        foreach (var row in Rows)
        {
            row.Good = "0";
            row.Defect = "0";
            row.Minutes = "0";
        }

        Recalculate();
    }
}
