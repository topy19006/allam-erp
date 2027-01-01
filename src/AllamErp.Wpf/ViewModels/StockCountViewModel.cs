using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر جرد: رصيد النظام وكمية العدّ والفرق.</summary>
public sealed class CountLineItem : ObservableObject
{
    private string _counted = "0";

    public CountLineItem(int itemId, string sku, string name, string unit, decimal systemQty, decimal avgCost)
    {
        ItemId = itemId;
        Sku = sku;
        Name = name;
        Unit = unit;
        SystemQty = systemQty;
        AvgCost = avgCost;
        _counted = QtyFormat.Value(systemQty);
    }

    public int ItemId { get; }
    public string Sku { get; }
    public string Name { get; }
    public string Unit { get; }
    public decimal SystemQty { get; }
    public decimal AvgCost { get; }
    private bool _hideSystem;

    /// <summary>الجرد الأعمى: رصيد النظام مخفي والعداد بيبدأ فاضي (بند ٩٤).</summary>
    public void SetHideSystem(bool hide)
    {
        if (_hideSystem == hide) return;
        _hideSystem = hide;
        if (hide) Counted = string.Empty;
        OnPropertyChanged(nameof(SystemLabel));
        OnPropertyChanged(nameof(AutomationName));
    }

    public string SystemLabel => _hideSystem ? "—" : QtyFormat.Value(SystemQty);

    public string Counted
    {
        get => _counted;
        set
        {
            if (!SetProperty(ref _counted, value)) return;
            OnPropertyChanged(nameof(VarianceLabel));
            OnPropertyChanged(nameof(VarianceValue));
            OnPropertyChanged(nameof(VarianceValueLabel));
            OnPropertyChanged(nameof(Direction));
            OnPropertyChanged(nameof(DeltaLabel));
            OnPropertyChanged(nameof(AutomationName));
        }
    }

    public decimal CountedQty => AllamErp.Shared.ArabicInput.TryNumber(Counted, out var parsed)
        ? parsed
        : 0m;

    public decimal Variance => CountedQty - SystemQty;

    public decimal VarianceValue => Variance * AvgCost;

    /// <summary>up = زيادة، down = عجز، none = مطابق.</summary>
    public string Direction => Variance > 0m ? "up" : Variance < 0m ? "down" : "none";

    public string DeltaLabel => Variance > 0m
        ? "▲ " + QtyFormat.Value(Variance)
        : Variance < 0m
            ? "▼ " + QtyFormat.Value(Math.Abs(Variance))
            : "—";

    public string VarianceLabel => QtyFormat.Value(Variance);

    // فرق القيمة ممكن يبقى سالب (عجز)، فبيمشي على MoneyFormat عشان الإشارة تفضل قبل الرقم.
    public string VarianceValueLabel => MoneyFormat.Amount(VarianceValue);

    public string AutomationName =>
        $"{Name}: رصيد النظام {SystemLabel}، المعدود {Counted}، الفرق {DeltaLabel}";
}

public sealed record CountWarehouseOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// الجرد الفعلي: بتختار المخزن، البرنامج بيجيب رصيد النظام، بتكتب الكميات المعدودة أو بتعدّها بالباركود،
/// والفرق بلونه وقيمته، وبعدها الاعتماد بيعمل حركة تسوية وقيد بالفرق.
/// </summary>
public sealed partial class StockCountViewModel : ObservableObject
{
    private readonly InventoryService _inventory;
    private readonly IAppDbContext _db;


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

    private readonly List<CountLineItem> _all = new();

    private readonly ICurrentUser _currentUser;

    private readonly InventoryQueryService _query;

    public StockCountViewModel(InventoryService inventory, InventoryQueryService query, IAppDbContext db,
        ICurrentUser currentUser)
    {
        _inventory = inventory;
        _query = query;
        _db = db;
        _currentUser = currentUser;
        quickCount = UiState.GetBool("stockcount.quick");
        search = UiState.Get("stockcount.search");
    }

    public ObservableCollection<CountWarehouseOption> Warehouses { get; } = new();
    public ObservableCollection<CountLineItem> Lines { get; } = new();

    [ObservableProperty] private CountWarehouseOption? selectedWarehouse;
    [ObservableProperty] private string countDate = DateTime.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    [ObservableProperty] private bool isBlind;
    [ObservableProperty] private string linesCount = "0";

    /// <summary>من أصناف الشيت، اللي ليه رصيد فعلي في المخزن — الشجرة بتعدّ دول بس.</summary>
    [ObservableProperty] private string inStockCount = "0";
    [ObservableProperty] private string differencesCount = "0";
    [ObservableProperty] private string lastSession = "—";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string search;
    [ObservableProperty] private bool quickCount;
    [ObservableProperty] private string scanCode = string.Empty;
    [ObservableProperty] private string scanFeedback = "جاهز للمسح — امسح باركود الصنف";
    [ObservableProperty] private CountLineItem? selectedLine;
    [ObservableProperty] private string differenceValue = "0";
    [ObservableProperty] private string differenceHint = "إجمالي قيمة الفرق";
    [ObservableProperty] private string? exportMessage;
    [ObservableProperty] private bool hasExportMessage;

    private bool _loading;

    public bool HasSearch => !string.IsNullOrWhiteSpace(Search);

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _loading = true;
        try
        {
            Warehouses.Clear();
            // نفس مصدر القايمة في باقي الشاشات: مرتّبة بالكود ومقيّدة بنطاق المستخدم.
            foreach (var warehouse in await _query.WarehousesAsync())
            {
                Warehouses.Add(new CountWarehouseOption(warehouse.Id, warehouse.Name));
            }

            SelectedWarehouse ??= Warehouses.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await LoadLinesAsync();
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    partial void OnSelectedWarehouseChanged(CountWarehouseOption? value)
    {
        if (!_loading && value is not null) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadLinesAsync);
    }

    partial void OnSearchChanged(string value)
    {
        UiState.Set("stockcount.search", value);
        OnPropertyChanged(nameof(HasSearch));
        ApplyFilter();
    }

    partial void OnQuickCountChanged(bool value) => UiState.SetBool("stockcount.quick", value);

    partial void OnIsBlindChanged(bool value)
    {
        foreach (var line in _all) line.SetHideSystem(value);
    }

    [RelayCommand]
    private async Task LoadLinesAsync()
    {
        foreach (var line in _all) line.PropertyChanged -= LineOnPropertyChanged;
        _all.Clear();
        Lines.Clear();
        if (SelectedWarehouse is null) return;

        var rows = await _inventory.BuildCountSheetAsync(SelectedWarehouse.Id, IsBlind);

        foreach (var row in rows)
        {
            var line = new CountLineItem(row.ItemId, row.Sku, row.Name, row.Unit, row.OnHandQty, row.AvgCost);
            line.SetHideSystem(IsBlind);
            line.PropertyChanged += LineOnPropertyChanged;
            _all.Add(line);
        }

        var last = await _db.StockCounts.AsNoTracking()
            .Where(c => c.WarehouseId == SelectedWarehouse.Id)
            .OrderByDescending(c => c.Id).Select(c => c.SessionNumber).FirstOrDefaultAsync();

        LastSession = last ?? "—";
        LinesCount = _all.Count.ToString("N0", CultureInfo.InvariantCulture);
        // نفس التمييز اللي في شجرة المخازن: «صنف برصيد» ≠ «صنف ليه صف في المخزن».
        InStockCount = _all.Count(l => l.SystemQty != 0m).ToString("N0", CultureInfo.InvariantCulture);
        ApplyFilter();
        RecalculateTotals();
    }

    private void LineOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CountLineItem.Counted) or nameof(CountLineItem.VarianceLabel))
        {
            RecalculateTotals();
        }
    }

    private void RecalculateTotals()
    {
        var differences = _all.Where(l => l.Variance != 0m).ToList();
        DifferencesCount = differences.Count.ToString("N0", CultureInfo.InvariantCulture);
        var value = differences.Sum(l => l.VarianceValue);
        DifferenceValue = MoneyFormat.Amount(value);
        DifferenceHint = value == 0m
            ? "مفيش فروق في القيمة"
            : value > 0m
                ? "زيادة في قيمة الجرد (ج.م)"
                : "عجز في قيمة الجرد (ج.م)";
    }

    private void ApplyFilter()
    {
        var term = Search?.Trim();
        Lines.Clear();
        foreach (var line in _all)
        {
            if (!string.IsNullOrWhiteSpace(term)
                && !line.Sku.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !line.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Lines.Add(line);
        }

        // ورقة الجرد بقت بتشمل كل أصناف المخزن (حتى اللي رصيدها صفر)، فلو الأصناف كتير
        // بنعرض دفعة منها والبحث/المسح بيوصل لأي صنف — بدل ما الشاشة تحمّل آلاف السطور مرة واحدة.
        if (Lines.Count > CountSheetPageSize && string.IsNullOrWhiteSpace(term))
        {
            var hidden = Lines.Count - CountSheetPageSize;
            while (Lines.Count > CountSheetPageSize) Lines.RemoveAt(Lines.Count - 1);
            ScanFeedback = $"بيبان أول {(CountSheetPageSize).ToString("N0", CultureInfo.InvariantCulture)} صنف من {(_all.Count).ToString("N0", CultureInfo.InvariantCulture)} — ابحث بالكود أو امسح الباركود للصنف اللي عايزه (وفيه {(hidden).ToString("N0", CultureInfo.InvariantCulture)} مخفيين)";
        }
    }

    private const int CountSheetPageSize = 400;

    /// <summary>
    /// فتح المخزن اللي اتقفل بجرد أعمى واعتماده فشل: قبل كده كان مفيش أي طريق للفتح
    /// غير الاعتماد الناجح، فالاستلام والصرف يفضلوا واقفين على المخزن.
    /// الفتح بيتسجل في سجل التعديلات باسم اللي فتحه.
    /// </summary>
    [RelayCommand]
    private async Task UnlockWarehouseAsync()
    {
        HasMessage = false;
        if (SelectedWarehouse is null)
        {
            Message = "اختر المخزن الأول.";
            HasMessage = true;
            return;
        }

        var user = _currentUser;
        if (!user.HasPermission(Modules.Stock, PermissionAction.Edit)
            && !user.HasPermission(Modules.Stock, PermissionAction.Delete))
        {
            Message = "فتح المخزن المقفول محتاج صلاحية تعديل أو حذف في المخزون.";
            HasMessage = true;
            return;
        }

        var open = await _db.StockCounts.AsNoTracking()
            .Where(c => c.WarehouseId == SelectedWarehouse.Id && c.LockWarehouse
                        && c.UnlockedAt == null && c.Status != "approved")
            .OrderByDescending(c => c.Id)
            .Select(c => new { c.Id, c.SessionNumber })
            .FirstOrDefaultAsync();
        if (open is null)
        {
            Message = $"مخزن «{SelectedWarehouse.Label}» مش مقفول — مفيش جرد مفتوح قافله.";
            HasMessage = true;
            return;
        }

        var confirmed = await Views.ConfirmDialog.AskAsync(null, "فتح المخزن",
            $"المخزن «{SelectedWarehouse.Label}» مقفول بجرد {open.SessionNumber}. فتحه معناه إن الحركة ترجع تشتغل " +
            "عليه، والجرد ده هيفضل مسودة من غير اعتماد. نفتح؟", "افتح المخزن");
        if (!confirmed) return;

        var unlocked = await _inventory.UnlockWarehouseAsync(open.Id, $"فتح يدوي من شاشة الجرد — {open.SessionNumber}");
        Message = unlocked.IsSuccess
            ? $"اتفتح مخزن «{SelectedWarehouse.Label}» — الحركة رجعت عليه، والجرد {open.SessionNumber} لسه مسودة."
            : unlocked.Error.Message;
        HasMessage = true;
        await LoadLinesAsync();
    }

    [RelayCommand]
    private async Task ClearSearchAsync()
    {
        Search = string.Empty;
        await Task.CompletedTask;
    }

    /// <summary>
    /// قارئ الباركود (USB بيكتب زي الكيبورد): المسح بيروح على الصنف، وفي وضع الجرد السريع
    /// بيزوّد العدّاد واحد بصوت تأكيد، والكمية تفضل قابلة للتعديل بالكيبورد على طول.
    /// </summary>
    [RelayCommand]
    private async Task ScanAsync(string? code)
    {
        // Enter في الصندوق بيبعت النص كباراميتر؛ لو الأمر اتنادى من مكان تاني بنقرا الخانة نفسها.
        var term = (string.IsNullOrWhiteSpace(code) ? ScanCode : code).Trim();
        if (term.Length == 0) return;

        // الباركود المطبوع (صنف أو دفعة) بيتقرأ من سجل الباركود الأول (بند ١٠٤).
        var scanned = await _inventory.ResolveBarcodeAsync(term, SelectedWarehouse?.Id);
        var line = scanned is null
            ? null
            : _all.FirstOrDefault(l => l.ItemId == scanned.ItemId);
        line ??= _all.FirstOrDefault(l => string.Equals(l.Sku, term, StringComparison.OrdinalIgnoreCase))
                 ?? _all.FirstOrDefault(l => l.Sku.StartsWith(term, StringComparison.OrdinalIgnoreCase))
                 ?? _all.FirstOrDefault(l => l.Name.Contains(term, StringComparison.OrdinalIgnoreCase));

        if (line is null)
        {
            ScanFeedback = $"مفيش صنف بالكود «{term}» في المخزن ده";
            return;
        }

        if (QuickCount)
        {
            var next = line.CountedQty + 1m;
            line.Counted = QtyFormat.Value(next);
            ScanFeedback = $"{line.Name} — العدّاد {QtyFormat.Value(next)}";
            try
            {
                System.Media.SystemSounds.Asterisk.Play();
            }
            catch
            {
                // الصوت تحسين — لو مفيش صوت الجهاز بيكمل عادي.
            }
        }
        else
        {
            ScanFeedback = scanned?.LotNo is { Length: > 0 }
                ? $"{line.Name} — دفعة {scanned.LotNo} (ينتهي {scanned.ExpiryDate:dd/MM/yyyy}) اكتب الكمية"
                : $"{line.Name} — اكتب الكمية المعدودة";
        }

        // الفلتر ممكن يكون مخفي السطر، فبنشيل البحث عشان السطر يبان.
        if (!Lines.Contains(line))
        {
            Search = string.Empty;
        }

        SelectedLine = line;
    }

    [RelayCommand]
    private void ClearCounts()
    {
        foreach (var line in _all)
        {
            line.Counted = IsBlind ? string.Empty : QtyFormat.Value(line.SystemQty);
        }

        RecalculateTotals();
        ScanFeedback = IsBlind ? "اتفضّت الكميات المعدودة" : "اترجعت كل الكميات لرصيد النظام";
    }

    /// <summary>Creates the session from the counted sheet and approves it, so the difference is posted.</summary>
    [RelayCommand]
    private async Task ApproveAsync()
    {
        HasMessage = false;
        if (SelectedWarehouse is null)
        {
            Message = "اختر المخزن الأول.";
            HasMessage = true;
            return;
        }

        // نص مش رقم في الكمية المعدودة كان بيبقى صفر، فالجرد يسجل عجز وهمي بالتكلفة.
        foreach (var line in _all)
        {
            if (string.IsNullOrWhiteSpace(line.Counted))
            {
                continue;
            }

            if (!AllamErp.Shared.ArabicInput.TryNumber(line.Counted, out var countedQty) || countedQty < 0m)
            {
                Message = $"«{line.Name}»: الكمية المعدودة لازم تكون رقم صفر أو أكتر.";
                HasMessage = true;
                SelectedLine = line;
                return;
            }
        }

        // تاريخ الجرد مش مفهوم كان بيبقى تاريخ النهاردة بصمت.
        if (!string.IsNullOrWhiteSpace(CountDate) && !AppDate.TryParse(CountDate, out DateOnly _))
        {
            Message = "تاريخ الجرد لازم يكون تاريخ صحيح (يوم/شهر/سنة).";
            HasMessage = true;
            return;
        }

        // في الجرد الأعمى السطور اللي العامل مامسكهاش ماتتحسبش عجز.
        var counted = _all.Where(l => l.Variance != 0m
                                      && (!IsBlind || !string.IsNullOrWhiteSpace(l.Counted))).ToList();
        if (counted.Count == 0)
        {
            Message = "مفيش فروق في الكميات المعدودة.";
            HasMessage = true;
            return;
        }

        var date = AppDate.TryParse(CountDate, out DateOnly parsed)
            ? parsed
            : DateOnly.FromDateTime(DateTime.Today);

        var lines = counted.Select(l => (l.ItemId, l.CountedQty, (string?)null)).ToList();
        // الجرد الأعمى بيفتح جلسة بتقفل المخزن للحركة لحد الاعتماد (بند ٩٥).
        var created = IsBlind
            ? await _inventory.CreateBlindCountAsync(SelectedWarehouse.Id, date, lines)
            : await _inventory.CreateCountAsync(SelectedWarehouse.Id, date, false, lines);
        if (created.IsFailure)
        {
            Message = created.Error.Message;
            HasMessage = true;
            return;
        }

        var value = await _inventory.CountVarianceValueAsync(created.Value.Id);
        var approved = await _inventory.ApproveCountAsync(created.Value.Id);
        if (approved.IsFailure)
        {
            Message = approved.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتعتمد جرد {created.Value.SessionNumber}: {counted.Count} صنف بفرق، وقيمته {ArFormat.Number(value, "N2")} ج.م.";
        HasMessage = true;
        await LoadLinesAsync();
    }

    [RelayCommand]
    private void Export()
    {
        var columns = new List<ExportColumn>
        {
            new("الكود", 1f),
            new("الصنف", 2.4f),
            new("الوحدة", 0.9f),
            new("رصيد النظام", 1.2f, true),
            new("الكمية المعدودة", 1.2f, true),
            new("الفرق", 1.1f, true),
            new("قيمة الفرق", 1.2f, true)
        };

        var rows = _all.Select(line => (IReadOnlyList<string>)new[]
        {
            line.Sku, line.Name, line.Unit, line.SystemLabel, line.Counted, line.VarianceLabel,
            line.VarianceValueLabel
        }).ToList();

        var result = AllamErp.Wpf.Services.ScreenExporter.ExportAll("الجرد الفعلي", columns, rows, new[]
        {
            $"المخزن: {SelectedWarehouse?.Label ?? "—"}",
            $"أصناف: {_all.Count.ToString("N0", CultureInfo.InvariantCulture)} · أصناف بفرق: {DifferencesCount}",
            $"قيمة الفرق: {DifferenceValue} ج.م"
        });

        ExportMessage = (result.All(r => r.Ok) ? "اتحفظت 3 ملفات: Excel و PDF و Word" : result.First(r => !r.Ok).Message);
        HasExportMessage = true;
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Stock");
}
