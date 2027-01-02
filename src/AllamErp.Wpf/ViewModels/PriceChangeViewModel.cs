using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Wpf.Formatting;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر صنف في شاشة تغيير الأسعار.</summary>
public sealed partial class PriceItemRow : ObservableObject
{
    public PriceItemRow(int id, string sku, string name, decimal salePrice, decimal avgCost)
    {
        Id = id;
        Sku = sku;
        Name = name;
        SalePrice = salePrice;
        AvgCost = avgCost;
    }

    public int Id { get; }
    public string Sku { get; }
    public string Name { get; }
    public decimal SalePrice { get; }
    public decimal AvgCost { get; }

    /// <summary>
    /// سعر بيع أقل من التكلفة: الشاشة دي بالظبط المفروض تكشف ده، وكانت بتعرض الصف عادي.
    /// FG-125 بتبيع 231.00 وتكلفتها 410.00 — خسارة 179 للقطعة، ومفيش أي علامة على الصف.
    /// </summary>
    public bool IsBelowCost => AvgCost > 0m && SalePrice < AvgCost;

    public string BelowCostLabel => !IsBelowCost
        ? string.Empty
        // الرقم مع العلامة: «تحت التكلفة» لوحدها بتقول إن فيه مشكلة ومش بتقول قد إيه.
        : $"تحت التكلفة (−{(AvgCost - SalePrice).ToString("N2", CultureInfo.InvariantCulture)})";

    public string SaleLabel => SalePrice.ToString("N2", CultureInfo.InvariantCulture);
    public string CostLabel => AvgCost.ToString("N2", CultureInfo.InvariantCulture);

    [ObservableProperty] private bool isSelected;
}

/// <summary>سطر في سجل تغيير الأسعار.</summary>
public sealed record PriceLogRowItem(string At, string Sku, string Name, string Kind, string OldValue,
    string NewValue, string ChangePct, string By, string Reason);

/// <summary>
/// شاشة تغيير الأسعار الجماعي: اختار أصناف، حدد نسبة أو سعر جديد، والتغيير بيتسجل في سجل
/// تغيير الأسعار بالقديم والجديد ومين غيّره. قبل كده الخدمة كانت موجودة ومفيش شاشة بتنادي عليها،
/// فسعر الصنف ماكانش بيتغير من البرنامج خالص.
/// </summary>
public sealed partial class PriceChangeViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly PriceChangeService _prices;
    private readonly IClock _clock;
    private List<PriceItemRow> _all = new();

    public PriceChangeViewModel(IAppDbContext db, PriceChangeService prices, IClock clock)
    {
        _db = db;
        _prices = prices;
        _clock = clock;
    }

    public ObservableCollection<PriceItemRow> Items { get; } = new();
    public ObservableCollection<PriceLogRowItem> Log { get; } = new();

    [ObservableProperty] private string search = string.Empty;
    [ObservableProperty] private bool saleKind = true;
    [ObservableProperty] private bool percentMode = true;
    [ObservableProperty] private string percentText = "0";
    [ObservableProperty] private string newValueText = "0";
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private string? message;

    /// <summary>بانر الرسالة بيظهر بس لما يبقى فيه رسالة — الـXAML بيربط HasMessage.</summary>
    public bool HasMessage => !string.IsNullOrWhiteSpace(Message);

    partial void OnMessageChanged(string? value) => OnPropertyChanged(nameof(HasMessage));
    [ObservableProperty] private string selectedCountLabel = "مفيش أصناف مختارة";

    public string KindLabel => SaleKind ? "سعر البيع" : "التكلفة";

    /// <summary>ربط الكومبو بالخاصيات (٠ = سعر البيع/نسبة، ١ = التكلفة/سعر جديد).</summary>
    public int SaleKindIndex
    {
        get => SaleKind ? 0 : 1;
        set => SaleKind = value == 0;
    }

    public int ModeIndex
    {
        get => PercentMode ? 0 : 1;
        set => PercentMode = value == 0;
    }

    partial void OnSearchChanged(string value) => ApplyFilter();

    partial void OnSaleKindChanged(bool value)
    {
        OnPropertyChanged(nameof(KindLabel));
        OnPropertyChanged(nameof(SaleKindIndex));
        UpdateSelectedCount();
    }

    partial void OnPercentModeChanged(bool value) => OnPropertyChanged(nameof(ModeIndex));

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
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        _all = await _db.Items.AsNoTracking()
            .Where(i => !i.IsDeleted)
            .OrderBy(i => i.Name)
            .Select(i => new PriceItemRow(i.Id, i.Sku, i.Name, i.SalePrice, i.AvgCost))
            .ToListAsync();
        ApplyFilter();
        await LoadLogAsync();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private void ApplyFilter()
    {
        Items.Clear();
        var term = Search?.Trim();
        foreach (var row in _all.Where(r => string.IsNullOrWhiteSpace(term) ||
                                           r.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                                           r.Sku.Contains(term, StringComparison.OrdinalIgnoreCase)))
            Items.Add(row);
        UpdateSelectedCount();
    }

    private void UpdateSelectedCount()
    {
        var count = _all.Count(r => r.IsSelected);
        SelectedCountLabel = count == 0 ? "مفيش أصناف مختارة" : $"{count} صنف مختار";
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        Message = null;
        var selected = _all.Where(r => r.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Message = "اختار صنف واحد على الأقل.";
            return;
        }

        if (string.IsNullOrWhiteSpace(Reason))
        {
            Message = "اكتب سبب التغيير — بيتسجل مع كل سطر في سجل الأسعار.";
            return;
        }

        if (PercentMode)
        {
            if ((string.IsNullOrWhiteSpace(PercentText?.Trim()) || !AllamErp.Shared.ArabicInput.TryNumber(PercentText?.Trim(), out var percent)))
            {
                Message = "النسبة مش رقم صحيح.";
                return;
            }
            if (percent is <= -100m or >= 1000m)
            {
                Message = "النسبة لازم تكون أكبر من −100٪ وأقل من 1000٪.";
                return;
            }

            var changed = 0;
            foreach (var row in selected)
            {
                var oldValue = SaleKind ? row.SalePrice : row.AvgCost;
                var newValue = RoundingPolicy.Money(oldValue * (1m + percent / 100m));
                if (newValue < 0m) newValue = 0m;
                if (newValue == oldValue) continue;

                var result = SaleKind
                    ? await _prices.UpdatePricesAsync(row.Id, newValue, null, Reason.Trim())
                    : await _prices.UpdatePricesAsync(row.Id, null, newValue, Reason.Trim());
                if (result.IsFailure)
                {
                    Message = $"{row.Name}: {result.Error.Message}";
                    return;
                }
                changed++;
            }

            Message = changed == 0
                ? "مفيش تغيير — الأصناف المختارة بنفس القيمة بعد النسبة."
                : $"اتغير {changed} صنف ({KindLabel}) بنسبة {ArFormat.Isolate(percent.ToString("0.##", CultureInfo.InvariantCulture) + "٪")}.";
        }
        else
        {
            if (selected.Count > 1)
            {
                Message = "السعر الجديد بيطبق على صنف واحد بس — للتغيير الجماعي استخدم نسبة.";
                return;
            }
            if ((string.IsNullOrWhiteSpace(NewValueText?.Trim()) || !AllamErp.Shared.ArabicInput.TryNumber(NewValueText?.Trim(), out var value)) ||
                value < 0m)
            {
                Message = "السعر الجديد لازم يكون رقم أكبر من أو يساوي صفر.";
                return;
            }

            var row = selected[0];
            var result = SaleKind
                ? await _prices.UpdatePricesAsync(row.Id, value, null, Reason.Trim())
                : await _prices.UpdatePricesAsync(row.Id, null, value, Reason.Trim());

            // سعر بيع تحت التكلفة: رفض افتراضي، وتجاوز صريح بعد ما المستخدم يقرا الفرق والنسبة.
            // الرفض المطلق كان هيقفل تصفية بضاعة أو عرض لعميل قديم — والقرار قراره، بس لازم يشوفه.
            if (result.IsFailure && result.Error.Code == "price.belowCost")
            {
                var proceed = await Views.ConfirmDialog.AskAsync(null, "سعر بيع تحت التكلفة",
                    result.Error.Message + "\n\nتحفظ السعر كده برضه؟", "أعرف، كمّل", danger: true);
                if (!proceed)
                {
                    Message = result.Error.Message;
                    return;
                }

                result = SaleKind
                    ? await _prices.UpdatePricesAsync(row.Id, value, null, Reason.Trim(), allowBelowCost: true)
                    : await _prices.UpdatePricesAsync(row.Id, null, value, Reason.Trim(), allowBelowCost: true);
            }

            if (result.IsFailure)
            {
                Message = result.Error.Message;
                return;
            }
            Message = $"اتغير {KindLabel} للصنف «{row.Name}» لـ{ArFormat.Number(value, "N2")}.";
        }

        foreach (var row in _all) row.IsSelected = false;
        UpdateSelectedCount();
        await LoadAsync();
    }

    [RelayCommand]
    private async Task LoadLogAsync()
    {
        Log.Clear();
        var from = _clock.Today.AddDays(-90);
        foreach (var row in await _prices.ChangedAsync(from, _clock.Today))
            Log.Add(new PriceLogRowItem(row.ChangedAt.ToString(AppDate.DisplayFormatWithTime, CultureInfo.InvariantCulture),
                row.Sku, row.Name, row.KindLabel, row.OldValue.ToString("N2", CultureInfo.InvariantCulture),
                row.NewValue.ToString("N2", CultureInfo.InvariantCulture),
                ArFormat.IsolateUnlessDash(HonestNumber.Percent(row.ChangePct, row.HasBaseline)),
                row.ChangedByName ?? "—", row.Reason ?? "—"));
    }

    [RelayCommand]
    private void SelectAllVisible()
    {
        foreach (var row in Items) row.IsSelected = true;
        UpdateSelectedCount();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var row in _all) row.IsSelected = false;
        UpdateSelectedCount();
    }
}
