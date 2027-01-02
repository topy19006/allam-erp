using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed record OpeningKindOption(string Key, string Label) { public override string ToString() => Label; }

public sealed partial class OpeningBalanceRowModel : ObservableObject
{
    [ObservableProperty] private string kind = "customer";
    [ObservableProperty] private string name = string.Empty;
    // الخانة بتفتح فاضية: «0» الجاهزة بتتقرا «مبلغ مسجل» واللي بيدوس حفظ بسرعة بيسجّل صفر.
    [ObservableProperty] private string debit = "";
    [ObservableProperty] private string credit = "";

    // سطور المخزون: الصنف والمخزن والكمية والتكلفة — المدين بيتحسب منها بدل ما يتكتب بالإيد
    // عشان القيد والكمية مايختلفوش.
    [ObservableProperty] private int itemId;
    [ObservableProperty] private int warehouseId;
    [ObservableProperty] private string qty = "0";
    [ObservableProperty] private string unitCost = "0";

    public bool IsStock => string.Equals(Kind, "stock", StringComparison.OrdinalIgnoreCase);

    /// <summary>سطر مخزون = المدين بيتحسب من الكمية والتكلفة، فخانة المدين بتتعطّل.</summary>
    public bool IsNotStock => !IsStock;

    public decimal QtyValue => Parse(Qty);
    public decimal UnitCostValue => Parse(UnitCost);

    public decimal DebitValue => IsStock ? Math.Round(QtyValue * UnitCostValue, 4, MidpointRounding.AwayFromZero)
        : Parse(Debit);
    public decimal CreditValue => IsStock ? 0m : Parse(Credit);

    partial void OnKindChanged(string value)
    {
        OnPropertyChanged(nameof(IsStock));
        OnPropertyChanged(nameof(IsNotStock));
        OnPropertyChanged(nameof(DebitValue));
        OnPropertyChanged(nameof(CreditValue));
    }

    partial void OnQtyChanged(string value) => OnPropertyChanged(nameof(DebitValue));
    partial void OnUnitCostChanged(string value) => OnPropertyChanged(nameof(DebitValue));

    // نفس قارئ الأرقام اللي باقي البرنامج بيستخدمه: «٥٠» و«50» و«1,200.5» كلهم أرقام.
    private static decimal Parse(string? raw) =>
        AllamErp.Shared.ArabicInput.TryNumber(raw ?? string.Empty, out var value) ? value : 0m;

    /// <summary>
    /// سبب رفض السطر أو null. قبل كده أي نص مش رقم كان بيتحوّل صفر والترحيل يعدي،
    /// فقيد افتتاحي بأرقام ناقصة يقدر يترحّل لو الطرفين طلعوا صفر.
    /// </summary>
    public string? Validate()
    {
        if (!IsStock && string.IsNullOrWhiteSpace(Name)) return "اكتب اسم الحساب أو العميل";

        if (IsStock)
        {
            if (ItemId <= 0) return "اختار الصنف";
            if (WarehouseId <= 0) return "اختار المخزن";
            if (!AllamErp.Shared.ArabicInput.TryNumber(Qty, out var qty)) return "الكمية مش رقم";
            if (qty <= 0m) return "الكمية لازم تكون أكبر من صفر";
            if (!AllamErp.Shared.ArabicInput.TryNumber(UnitCost, out var cost)) return "التكلفة مش رقم";
            if (cost < 0m) return "التكلفة مايكونش بالسالب";
            return null;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(Debit, out var debit)) return "المدين مش رقم";
        if (!AllamErp.Shared.ArabicInput.TryNumber(Credit, out var credit)) return "الدائن مش رقم";
        if (debit < 0m) return "المدين مايكونش بالسالب";
        if (credit < 0m) return "الدائن مايكونش بالسالب";
        if (debit > 0m && credit > 0m) return "السطر فيه مدين ودائن مع بعض — واحد بس";
        if (debit == 0m && credit == 0m) return "اكتب مبلغ في المدين أو الدائن";
        return null;
    }
}

/// <summary>خيار صنف أو مخزن في سطور المخزون الافتتاحية.</summary>
public sealed record OpeningPickOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>أرصدة افتتاحية في شاشة واحدة بقيد واحد متوازن، ومنع الترحيل لو مش متوازن (بند ٣٢).</summary>
public sealed partial class OpeningBalancesViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "PostCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly PeriodCloseService _service;
    private readonly IClock _clock;
    private readonly AppDbContext _db;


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

    public OpeningBalancesViewModel(PeriodCloseService service, IClock clock, AppDbContext db)
    {
        _service = service;
        _clock = clock;
        _db = db;
        OpeningDate = DateTime.Today;
        Rows.Add(new OpeningBalanceRowModel { Kind = "customer" });
    }

    /// <summary>أصناف ومخازن لسطور المخزون — بتتحمّل مرة واحدة عند فتح الشاشة.</summary>
    public ObservableCollection<OpeningPickOption> Items { get; } = new();
    public ObservableCollection<OpeningPickOption> Warehouses { get; } = new();

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var postedEntry = await _service.PostedOpeningEntryAsync();
        IsOpeningPosted = postedEntry is not null;
        if (IsOpeningPosted)
        {
            SetStatus($"الأرصدة الافتتاحية اترحّلت بالفعل في القيد {postedEntry} — التصحيح بتسوية مخزون أو قيد يدوي.");
        }

        if (Items.Count == 0)
        {
            foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted)
                         .OrderBy(i => i.Sku).Take(500)
                         .Select(i => new { i.Id, i.Sku, i.Name }).ToListAsync())
            {
                Items.Add(new OpeningPickOption(item.Id, item.Sku + " — " + item.Name));
            }
        }

        if (Warehouses.Count == 0)
        {
            foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
                         .OrderBy(w => w.Code).Select(w => new { w.Id, w.Code, w.NameAr }).ToListAsync())
            {
                Warehouses.Add(new OpeningPickOption(warehouse.Id, warehouse.Code + " — " + warehouse.NameAr));
            }
        }
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    public IReadOnlyList<OpeningKindOption> Kinds { get; } = new[]
    {
        new OpeningKindOption("customer", "عميل (مدين)"),
        new OpeningKindOption("supplier", "مورد (دائن)"),
        new OpeningKindOption("stock", "مخزون"),
        new OpeningKindOption("cash", "خزينة"),
        new OpeningKindOption("bank", "بنك")
    };

    [ObservableProperty] private DateTime? openingDate;
    [ObservableProperty] private string debitTotal = "0.00";
    [ObservableProperty] private string creditTotal = "0.00";
    [ObservableProperty] private string balanceState = "لسه ما اتعملتش معاينة";
    [ObservableProperty] private bool isBalanced;
    [ObservableProperty] private bool hasPreview;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool hasStatus;

    /// <summary>فيه قيد افتتاحي مرحّل — الترحيل بيقفل، والتصحيح بتسوية مخزون.</summary>
    [ObservableProperty] private bool isOpeningPosted;
    public bool CanPost => !IsOpeningPosted;

    partial void OnIsOpeningPostedChanged(bool value) => OnPropertyChanged(nameof(CanPost));

    public ObservableCollection<OpeningBalanceRowModel> Rows { get; } = new();

    [RelayCommand]
    private void AddRow() => Rows.Add(new OpeningBalanceRowModel());

    [RelayCommand]
    private void RemoveRow(OpeningBalanceRowModel? row)
    {
        if (row is not null && Rows.Count > 1) Rows.Remove(row);
    }

    private IReadOnlyList<OpeningBalanceLine> BuildLines() =>
        Rows.Select(r => new OpeningBalanceLine(r.Kind, RowName(r), r.DebitValue, r.CreditValue, null,
            r.IsStock ? r.ItemId : null, r.IsStock ? r.WarehouseId : null, r.IsStock ? r.QtyValue : 0m)).ToList();

    /// <summary>اسم السطر: اللي المستخدم كتبه، وإلا اسم الصنف/المخزن المختار.</summary>
    private string RowName(OpeningBalanceRowModel row)
    {
        if (!string.IsNullOrWhiteSpace(row.Name)) return row.Name.Trim();
        if (!row.IsStock) return "—";
        var item = Items.FirstOrDefault(i => i.Id == row.ItemId)?.Label ?? "صنف";
        var warehouse = Warehouses.FirstOrDefault(w => w.Id == row.WarehouseId)?.Label ?? "مخزن";
        return $"{item} · {warehouse}";
    }

    [RelayCommand]
    private async Task PreviewAsync()
    {
        var preview = await _service.PreviewOpeningAsync(BuildLines());
        DebitTotal = MoneyFormat.Amount(preview.DebitTotal);
        CreditTotal = MoneyFormat.Amount(preview.CreditTotal);
        IsBalanced = preview.IsBalanced;
        HasPreview = true;
        BalanceState = preview.IsBalanced
            ? "القيد متوازن — جاهز للترحيل"
            : string.Join(" | ", preview.Errors.Count > 0 ? preview.Errors : new[] { "القيد غير متوازن" });
        SetStatus(string.Empty);
    }

    [RelayCommand]
    private async Task PostAsync()
    {
        // أي خلية فيها نص مش رقم أو مبلغ سالب بتوقف الترحيل برسالة بتقول رقم السطر،
        // بدل ما تتحوّل صفر والقيد يترحّل بأرقام ناقصة.
        for (var i = 0; i < Rows.Count; i++)
        {
            var problem = Rows[i].Validate();
            if (problem is null) continue;
            SetStatus($"السطر {i + 1}: {problem}");
            return;
        }

        var preview = await _service.PreviewOpeningAsync(BuildLines());
        if (!preview.IsBalanced)
        {
            HasPreview = true;
            IsBalanced = false;
            BalanceState = string.Join(" | ", preview.Errors.Count > 0 ? preview.Errors : new[] { "القيد غير متوازن" });
            SetStatus("مش هينفع الترحيل — صلّح الفروق الأول");
            return;
        }

        var result = await _service.PostOpeningAsync(DateOnly.FromDateTime(OpeningDate ?? DateTime.Today), BuildLines());
        if (result.IsFailure)
        {
            SetStatus(result.Error.Message);
            return;
        }

        SetStatus($"اترحّل قيد افتتاحي واحد برقم {result.Value.EntryNumber}");
        Rows.Clear();
        Rows.Add(new OpeningBalanceRowModel());
        HasPreview = false;
    }

    private void SetStatus(string message)
    {
        StatusMessage = message;
        HasStatus = !string.IsNullOrWhiteSpace(message);
    }
}
