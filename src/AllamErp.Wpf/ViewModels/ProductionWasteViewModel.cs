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

public sealed record WasteOption(int Id, string Label) { public override string ToString() => Label; }

public sealed record ProductionWasteReasonRow(string Reason, string Qty, string Cost, string Share);

/// <summary>
/// الهالك وأسبابه: تسجيل الهالك بسبب (قص، طباعة، خياطة، عيب قماش) وتكلفته،
/// وتقرير بأكتر سبب بيخسرك.
/// </summary>
public sealed partial class ProductionWasteViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private static readonly string[] Reasons = { "عيوب طباعة", "قص", "خياطة", "عيب قماش", "تجهيز/تغليف", "أخرى" };

    /// <summary>فاصل بين السبب والملاحظة — التجميع في التقرير بيعتمد على السبب اللي قبله.</summary>
    private const string NoteSeparator = " | ";

    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public ProductionWasteViewModel(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
        ReasonOptions = new ObservableCollection<string>(Reasons);
    }

    public ObservableCollection<WasteOption> Orders { get; } = new();
    public ObservableCollection<WasteOption> Stages { get; } = new();
    public ObservableCollection<string> ReasonOptions { get; }
    public ObservableCollection<ProductionWasteReasonRow> ReasonRows { get; } = new();

    /// <summary>الفترة اللي الكروت بتجمع منها — «آخر 90 يوم». الشاشة كانت بتعرض إجمالي
    /// من غير ما تقول فترته، فكانت بتتقارن بتقرير الشهر وتطلع أرقام مختلفة من غير سبب ظاهر.</summary>
    [ObservableProperty] private string periodLabel = string.Empty;

    private readonly List<ProductionWasteReasonRow> _allReasonRows = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyReasonFilter();

    /// <summary>بحث محلي في أسباب الهالك — من غير إعادة تحميل.</summary>
    private void ApplyReasonFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(ReasonRows, _allReasonRows, SearchText);

    [ObservableProperty] private WasteOption? selectedOrder;
    [ObservableProperty] private WasteOption? selectedStage;
    [ObservableProperty] private string selectedReason = Reasons[0];
    [ObservableProperty] private string qtyText = "0";
    [ObservableProperty] private string costText = "0";
    [ObservableProperty] private string noteText = string.Empty;
    [ObservableProperty] private string workDateText = string.Empty;
    [ObservableProperty] private string totalQtyLabel = "0";
    [ObservableProperty] private string totalCostLabel = "0.00";
    [ObservableProperty] private string topReasonLabel = "—";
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
        var completed = false;
        BeginLoadVisual();
    try
    {
        Orders.Clear();
        Orders.Add(new WasteOption(0, "بدون أمر"));
        foreach (var order in await _db.ProductionOrders.AsNoTracking()
                     .Where(o => !o.IsDeleted && (o.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing)
                     .OrderByDescending(o => o.Id).Take(60).ToListAsync())
        {
            Orders.Add(new WasteOption(order.Id, $"{order.OrderNumber} — {order.ProductName}"));
        }

        Stages.Clear();
        Stages.Add(new WasteOption(0, "بدون مرحلة"));
        foreach (var stage in await _db.ProductionStages.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync())
        {
            Stages.Add(new WasteOption(stage.Id, stage.Name));
        }

        WorkDateText = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        SelectedOrder ??= Orders.FirstOrDefault();
        SelectedStage ??= Stages.FirstOrDefault();
        await RefreshAsync();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _allReasonRows.Clear();
        var since = _clock.Today.AddDays(-90);
        PeriodLabel = $"آخر 90 يوم — من {since.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture)}";
        var rows = await _db.WasteLogs.AsNoTracking().Where(w => w.WorkDate >= since).ToListAsync();

        var totalQty = rows.Sum(r => r.Qty);
        var totalCost = rows.Sum(r => r.CostValue);
        TotalQtyLabel = totalQty.ToString("N0", CultureInfo.InvariantCulture);
        TotalCostLabel = MoneyFormat.Amount(totalCost);

        var grouped = rows
            .GroupBy(r => string.IsNullOrWhiteSpace(r.Reason) ? "بدون سبب" : r.Reason!.Split(NoteSeparator)[0].Trim())
            .Select(g => new
            {
                Reason = g.Key,
                Qty = g.Sum(x => x.Qty),
                Cost = g.Sum(x => x.CostValue)
            })
            .OrderByDescending(g => g.Cost)
            .ToList();

        foreach (var group in grouped)
        {
            var share = totalCost == 0m ? 0m : group.Cost / totalCost * 100m;
            _allReasonRows.Add(new ProductionWasteReasonRow(group.Reason,
                group.Qty.ToString("N0", CultureInfo.InvariantCulture),
                group.Cost.ToString("N2", CultureInfo.InvariantCulture),
                ArFormat.Percent(share, "0.#")));
        }
        ApplyReasonFilter();

        TopReasonLabel = grouped.Count == 0 ? "—" : grouped[0].Reason;

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        HasMessage = false;
        if ((string.IsNullOrWhiteSpace(QtyText) || !AllamErp.Shared.ArabicInput.TryInt(QtyText, out var qty)) || qty <= 0)
        {
            Message = "الكمية لازم تكون رقم أكبر من صفر.";
            HasMessage = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(SelectedReason))
        {
            Message = "اختار سبب الهالك من القائمة — السبب إلزامي عشان يتجمّع في التقرير.";
            HasMessage = true;
            return;
        }

        if (SelectedReason == "أخرى" && string.IsNullOrWhiteSpace(NoteText))
        {
            Message = "لو السبب «أخرى» اكتب ملاحظة توضّح إيه اللي حصل.";
            HasMessage = true;
            return;
        }

        if ((string.IsNullOrWhiteSpace(CostText) || !AllamErp.Shared.ArabicInput.TryNumber(CostText, out var cost)) || cost < 0m)
        {
            Message = "التكلفة لازم تكون رقم.";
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

        _db.WasteLogs.Add(new WasteLog
        {
            ProductionOrderId = SelectedOrder is null || SelectedOrder.Id == 0 ? null : SelectedOrder.Id,
            StageId = SelectedStage is null || SelectedStage.Id == 0 ? null : SelectedStage.Id,
            WorkDate = workDate,
            Qty = qty,
            Reason = string.IsNullOrWhiteSpace(NoteText)
                ? SelectedReason
                : $"{SelectedReason}{NoteSeparator}{NoteText.Trim()}",
            CostValue = cost
        });
        await _db.SaveChangesAsync();

        Message = $"اتسجل هالك {qty} بسبب {SelectedReason}.";
        HasMessage = true;
        QtyText = "0";
        CostText = "0";
        NoteText = string.Empty;
        await RefreshAsync();
    }
}
