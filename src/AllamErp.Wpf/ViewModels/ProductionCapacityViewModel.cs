using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Wpf.Formatting;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record CapacityLoadItem(string Stage, string Date, string Planned, string Capacity, string Utilization,
    bool IsOverloaded);
public sealed record LateOrderItem(int OrderId, string Number, string Customer, string Due, string DaysLate,
    string Remaining, string Suggested, bool Notified);
public sealed record EfficiencyItem(string Stage, string Standard, string Actual, string Efficiency, string Qty);
public sealed record MachineItem(int Id, string Code, string Name, string Stage, string Status, string StatusLabel,
    string DailyCapacity);
public sealed record OrderOption(int Id, string Label) { public override string ToString() => Label; }
public sealed record StageOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// الطاقة والجدولة والماكينات والمؤقتات (بنود ١٠٩، ١١٣، ١١٦، ١١٧):
/// تحميل كل مرحلة أسبوع قدام، المتأخر بتاريخ مقترح، مؤقت المرحلة والكفاءة، وحالة الماكينات.
/// </summary>
public sealed partial class ProductionCapacityViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveMachineStatusCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly ProductionService _production;
    private readonly AppDbContext _db;
    private readonly IClock _clock;

    public ProductionCapacityViewModel(ProductionService production, AppDbContext db, IClock clock)
    {
        _production = production;
        _db = db;
        _clock = clock;
    }

    public ObservableCollection<CapacityLoadItem> Load { get; } = new();
    public ObservableCollection<LateOrderItem> LateOrders { get; } = new();
    public ObservableCollection<EfficiencyItem> Efficiency { get; } = new();
    public ObservableCollection<MachineItem> Machines { get; } = new();
    public ObservableCollection<OrderOption> Orders { get; } = new();
    public ObservableCollection<StageOption> Stages { get; } = new();

    private readonly List<CapacityLoadItem> _allLoad = new();
    private readonly List<LateOrderItem> _allLateOrders = new();
    private readonly List<EfficiencyItem> _allEfficiency = new();
    private readonly List<MachineItem> _allMachines = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في جداول الطاقة والمتأخرات والكفاءة والماكينات — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter()
    {
        AllamErp.Wpf.Services.LocalSearch.Apply(Load, _allLoad, SearchText);
        AllamErp.Wpf.Services.LocalSearch.Apply(LateOrders, _allLateOrders, SearchText);
        AllamErp.Wpf.Services.LocalSearch.Apply(Efficiency, _allEfficiency, SearchText);
        AllamErp.Wpf.Services.LocalSearch.Apply(Machines, _allMachines, SearchText);
    }

    [ObservableProperty] private OrderOption? selectedOrder;
    [ObservableProperty] private StageOption? selectedStage;
    [ObservableProperty] private MachineItem? selectedMachine;
    [ObservableProperty] private string machineStatus = "running";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string machinesLabel = "0";
    [ObservableProperty] private string lateLabel = "0";
    /// <summary>سطر «بيعرض أول ٥٠٠ من X» — فاضي لو المتأخرات أقل من الصفحة.</summary>
    [ObservableProperty] private string lateNote = string.Empty;
    [ObservableProperty] private string overloadLabel = "0";

    public IReadOnlyList<LabeledOption> MachineStatuses { get; } = new[]
    {
        "running", "maintenance", "breakdown", "idle"
    }.Select(key => new LabeledOption(key, Converters.StatusToArabicConverter.Translate(key))).ToArray();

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
        var today = _clock.Today;
        Subtitle = $"من {today:dd/MM/yyyy} · 7 أيام قدام";

        var load = await _production.CapacityLoadAsync(today, 7);
        _allLoad.Clear();
        foreach (var row in load.Where(row => row.DailyCapacity > 0m || row.QtyPlanned > 0))
        {
            _allLoad.Add(new CapacityLoadItem(row.StageName, row.WorkDate.ToString("ddd dd/MM", CultureInfo.InvariantCulture),
                row.QtyPlanned.ToString("N0", CultureInfo.InvariantCulture),
                row.DailyCapacity.ToString("N0", CultureInfo.InvariantCulture),
                ArFormat.Percent(row.UtilizationPct, "N0"), row.IsOverloaded));
        }

        OverloadLabel = load.Count(row => row.IsOverloaded).ToString("N0", CultureInfo.InvariantCulture);

        // المتأخرات صفحة واحدة من القاعدة (٥٠٠) — العدّاد الكلي لسه بيظهر في الرأس.
        var late = await _production.LateOrdersPageAsync(page: 1, pageSize: ListCap.DefaultLimit);
        _allLateOrders.Clear();
        foreach (var row in late.Rows)
        {
            _allLateOrders.Add(new LateOrderItem(row.OrderId, row.OrderNumber, row.CustomerName,
                row.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                row.DaysLate.ToString("N0", CultureInfo.InvariantCulture),
                (row.Qty - row.Completed).ToString("N0", CultureInfo.InvariantCulture),
                row.SuggestedDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "بلا طاقة",
                row.CustomerNotified));
        }

        LateLabel = QtyFormat.Value(late.Total);
        LateNote = late.Rows.Count < late.Total
            ? "بيعرض أول " + late.Rows.Count.ToString("N0", CultureInfo.InvariantCulture) + " من " +
              QtyFormat.Value(late.Total) + " أمر متأخر"
            : string.Empty;

        var efficiency = await _production.StageEfficiencyAsync();
        _allEfficiency.Clear();
        foreach (var row in efficiency)
        {
            _allEfficiency.Add(new EfficiencyItem(row.StageName,
                row.StandardMinutes.ToString("N0", CultureInfo.InvariantCulture),
                row.ActualMinutes.ToString("N0", CultureInfo.InvariantCulture),
                ArFormat.Percent(row.EfficiencyPct, "N0"),
                row.Qty.ToString("N0", CultureInfo.InvariantCulture)));
        }

        var machines = await _production.ListMachinesAsync();
        _allMachines.Clear();
        foreach (var machine in machines)
        {
            _allMachines.Add(new MachineItem(machine.Id, machine.Code, machine.Name, machine.StageId?.ToString() ?? "—",
                machine.Status, machine.StatusLabel,
                machine.DailyQtyCapacity.ToString("N0", CultureInfo.InvariantCulture)));
        }
        ApplyRowFilter();

        MachinesLabel = machines.Count.ToString("N0", CultureInfo.InvariantCulture);

        var stages = await _db.ProductionStages.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.SortOrder)
            .ToListAsync();
        Stages.Clear();
        foreach (var stage in stages) Stages.Add(new StageOption(stage.Id, stage.Name));

        var orders = await _db.ProductionOrders.AsNoTracking()
            .Where(o => !o.IsDeleted && !AllamErp.Domain.Calculators.ProductionLate.ClosedStatuses.Contains(o.Status))
            .OrderByDescending(o => o.Id).Take(200).ToListAsync();
        Orders.Clear();
        foreach (var order in orders) Orders.Add(new OrderOption(order.Id, $"{order.OrderNumber} — {order.Qty} قطعة"));

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task StartTimerAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null || SelectedStage is null)
        {
            Message = "اختر الأمر والمرحلة الأول.";
            HasMessage = true;
            return;
        }

        var started = await _production.StartTimerAsync(SelectedOrder.Id, SelectedStage.Id);
        Message = started.IsSuccess ? "المؤقت بدأ — امسح الكارت أو اقفله لما تخلص" : started.Error.Message;
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task StopTimerAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null || SelectedStage is null)
        {
            Message = "اختر الأمر والمرحلة الأول.";
            HasMessage = true;
            return;
        }

        var entry = await _db.StageTimeEntries
            .FirstOrDefaultAsync(t => t.ProductionOrderId == SelectedOrder.Id && t.StageId == SelectedStage.Id && t.IsRunning);
        if (entry is null)
        {
            Message = "مفيش مؤقت شغال على المرحلة دي.";
            HasMessage = true;
            return;
        }

        var stopped = await _production.StopTimerAsync(entry.Id);
        Message = stopped.IsSuccess ? "المؤقت اتوقف واتسجلت الدقايق" : stopped.Error.Message;
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ApplySuggestedAsync(LateOrderItem? row)
    {
        if (row is null) return;
        HasMessage = false;
        var parsed = DateOnly.TryParseExact(row.Suggested, "dd/MM/yyyy", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date);
        if (!parsed)
        {
            Message = "مفيش تاريخ مقترح للأمر ده — اضبط طاقة المرحلة الأول.";
            HasMessage = true;
            return;
        }

        var applied = await _production.ApplyRescheduleAsync(row.OrderId, date);
        if (applied.IsSuccess) await _production.MarkDelayNotifiedAsync(row.OrderId, date);
        Message = applied.IsSuccess ? $"اتغيّر تاريخ التسليم إلى {row.Suggested}" : applied.Error.Message;
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task SaveMachineStatusAsync()
    {
        HasMessage = false;
        if (SelectedMachine is null)
        {
            Message = "اختر الماكينة الأول.";
            HasMessage = true;
            return;
        }

        var result = await _production.SetMachineStatusAsync(SelectedMachine.Id, MachineStatus);
        Message = result.IsSuccess ? $"حالة {SelectedMachine.Name} اتغيرت" : result.Error.Message;
        HasMessage = true;
        await LoadAsync();
    }
}
