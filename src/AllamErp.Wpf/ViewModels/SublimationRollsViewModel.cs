using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed record CustodyCustomerOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>خيار حالة الرول: المفتاح المخزّن + التسمية العربية المعروضة.</summary>
public sealed record RollStatusOption(string Key, string Label) { public override string ToString() => Label; }

/// <summary>
/// مخزن السبليميشن: رولات بالمتر (رقم الرول · العرض · المتر المتاح · الجرام · الحالة)
/// وتبويب أمانة العملاء (قماش العميل: دخل · خرج · رصيد).
/// </summary>
public sealed partial class SublimationRollsViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveRollCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private static decimal Parse(string? value) =>
        AllamErp.Shared.ArabicInput.TryNumber(value, out var parsedNumber) ? parsedNumber : 0m;

    private readonly SublimationService _service;
    private readonly IAppDbContext? _db;

    public SublimationRollsViewModel(SublimationService service, IAppDbContext db)
    {
        _service = service;
        _db = db;
    }

    public ObservableCollection<SublimationRollRow> Rolls { get; } = new();

    private readonly List<SublimationRollRow> _allRolls = new();
    private readonly List<SublimationCustodyRow> _allCustody = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRollFilter();

    /// <summary>بحث محلي في مخزن الرولات وأمانة العملاء (رقم الرول/العميل) — من غير إعادة تحميل.</summary>
    private void ApplyRollFilter()
    {
        AllamErp.Wpf.Services.LocalSearch.Apply(Rolls, _allRolls, SearchText);
        AllamErp.Wpf.Services.LocalSearch.Apply(Custody, _allCustody, SearchText);
    }
    public ObservableCollection<SublimationCustodyRow> Custody { get; } = new();
    public ObservableCollection<SublimationOrderRow> Orders { get; } = new();
    public ObservableCollection<CustodyCustomerOption> Customers { get; } = new();

    public RollStatusOption[] Statuses { get; } =
    {
        new(SublimationRollStatus.Available, SublimationRollStatus.Label(SublimationRollStatus.Available)),
        new(SublimationRollStatus.InUse, SublimationRollStatus.Label(SublimationRollStatus.InUse)),
        new(SublimationRollStatus.Finished, SublimationRollStatus.Label(SublimationRollStatus.Finished)),
        new(SublimationRollStatus.Hold, SublimationRollStatus.Label(SublimationRollStatus.Hold))
    };

    // ── رول ────────────────────────────────────────────────────────────────
    [ObservableProperty] private SublimationRollRow? selectedRoll;
    [ObservableProperty] private string rollNumber = string.Empty;
    [ObservableProperty] private string widthCm = string.Empty;
    [ObservableProperty] private string metresAvailable = string.Empty;
    [ObservableProperty] private string gramsPerSqm = string.Empty;
    [ObservableProperty] private string pricePerMetre = string.Empty;
    [ObservableProperty] private string selectedStatus = SublimationRollStatus.Available;
    [ObservableProperty] private string consumeMetres = string.Empty;

    /// <summary>الأمر اللي هيتم الصرف عليه — الصرف لازم يبقى على أمر عشان يطلع سند مخزني.</summary>
    [ObservableProperty] private SublimationOrderRow? consumeOrder;

    // ── أمانة ──────────────────────────────────────────────────────────────
    [ObservableProperty] private CustodyCustomerOption? custodyCustomer;
    [ObservableProperty] private string custodyFabric = string.Empty;
    [ObservableProperty] private string custodyWidthCm = string.Empty;
    [ObservableProperty] private string custodyMetresIn = string.Empty;

    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";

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
        if (_db is not null && Customers.Count == 0)
        {
            var customers = await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted)
                .OrderBy(c => c.Name).Take(400).Select(c => new { c.Id, c.Name }).ToListAsync();
            foreach (var customer in customers)
                Customers.Add(new CustodyCustomerOption(customer.Id, customer.Name));
            CustodyCustomer ??= Customers.FirstOrDefault();
        }

        _allRolls.Clear();
        foreach (var roll in await _service.ListRollsAsync()) _allRolls.Add(roll);

        _allCustody.Clear();
        foreach (var row in await _service.ListCustodyAsync()) _allCustody.Add(row);

        ApplyRollFilter();

        Orders.Clear();
        foreach (var order in await _service.ListAsync("all")) Orders.Add(order);
        ConsumeOrder ??= Orders.FirstOrDefault();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    partial void OnSelectedRollChanged(SublimationRollRow? value)
    {
        if (value is null) return;
        RollNumber = value.RollNumber;
        WidthCm = value.WidthCm.ToString("0.##", CultureInfo.InvariantCulture);
        MetresAvailable = value.MetresAvailable.ToString("0.###", CultureInfo.InvariantCulture);
        GramsPerSqm = value.GramsPerSqm.ToString("0.##", CultureInfo.InvariantCulture);
        PricePerMetre = value.PricePerMetre.ToString("0.##", CultureInfo.InvariantCulture);
        SelectedStatus = value.Status;
    }

    [RelayCommand]
    private void NewRoll()
    {
        SelectedRoll = null;
        RollNumber = string.Empty;
        WidthCm = string.Empty;
        MetresAvailable = string.Empty;
        GramsPerSqm = string.Empty;
        PricePerMetre = string.Empty;
        SelectedStatus = SublimationRollStatus.Available;
    }

    [RelayCommand]
    private async Task SaveRollAsync()
    {
        if (string.IsNullOrWhiteSpace(RollNumber) || string.IsNullOrWhiteSpace(WidthCm)
            || string.IsNullOrWhiteSpace(MetresAvailable))
        {
            Message = "رقم الرول والعرض والمتر المتاح مطلوبين";
            MessageTone = "warning";
            return;
        }

        // النص اللي مش رقم كان بيتحوّل صفر بهدوء — دلوقتي كل خانة بتتحقق لوحدها برسالة اسمها.
        if (!AllamErp.Shared.ArabicInput.TryNumber(WidthCm, out var width) || width <= 0m)
        {
            Message = "«عرض الرول (سم)» لازم يكون رقم أكبر من صفر";
            MessageTone = "danger";
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(MetresAvailable, out var metres) || metres <= 0m)
        {
            Message = "«المتر المتاح» لازم يكون رقم أكبر من صفر";
            MessageTone = "danger";
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(GramsPerSqm, out var grams) || grams < 0m)
        {
            Message = "«الجرام للمتر المربع» لازم يكون رقم من غير سالب";
            MessageTone = "danger";
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(PricePerMetre, out var price) || price < 0m)
        {
            Message = "«سعر المتر» لازم يكون رقم من غير سالب";
            MessageTone = "danger";
            return;
        }

        var result = await _service.SaveRollAsync(SelectedRoll?.Id, RollNumber, Parse(WidthCm), Parse(MetresAvailable),
            Parse(GramsPerSqm), Parse(PricePerMetre), SelectedStatus);

        if (!result.IsSuccess)
        {
            Message = result.Error?.Message ?? "ماحصلش حفظ الرول";
            MessageTone = "danger";
            return;
        }

        Message = $"اتحفظ الرول {result.Value.RollNumber}";
        MessageTone = "success";
        await LoadAsync();
    }

    /// <summary>صرف متر من الرول المختار — الرصيد بالمتر.</summary>
    [RelayCommand]
    private async Task ConsumeAsync()
    {
        if (SelectedRoll is null)
        {
            Message = "اختار الرول الأول";
            MessageTone = "warning";
            return;
        }

        if (ConsumeOrder is null)
        {
            Message = "اختار الأمر اللي هيتم الصرف عليه";
            MessageTone = "warning";
            return;
        }

        if (string.IsNullOrWhiteSpace(ConsumeMetres))
        {
            Message = "اكتب المتر المطلوب صرفه";
            MessageTone = "warning";
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(ConsumeMetres, out var consume) || consume <= 0m)
        {
            Message = "«المتر المصروف» لازم يكون رقم أكبر من صفر";
            MessageTone = "danger";
            return;
        }

        var result = await _service.ConsumeRollAsync(SelectedRoll.Id, Parse(ConsumeMetres), ConsumeOrder.Id);
        if (!result.IsSuccess)
        {
            Message = result.Error?.Message ?? "ماحصلش الصرف";
            MessageTone = "danger";
            return;
        }

        Message = $"اتصرف {ArFormat.Number((Parse(ConsumeMetres)), "N2")} متر من الرول {SelectedRoll.RollNumber}";
        MessageTone = "success";
        ConsumeMetres = "0";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AddCustodyAsync()
    {
        if (CustodyCustomer is null)
        {
            Message = "اختار العميل الأول";
            MessageTone = "warning";
            return;
        }

        if (string.IsNullOrWhiteSpace(CustodyFabric) || string.IsNullOrWhiteSpace(CustodyMetresIn))
        {
            Message = "وصف القماش والمتر الداخل مطلوبين";
            MessageTone = "warning";
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(CustodyWidthCm, out var custodyWidth) || custodyWidth < 0m)
        {
            Message = "«عرض القماش (سم)» لازم يكون رقم من غير سالب";
            MessageTone = "danger";
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(CustodyMetresIn, out var custodyMetres) || custodyMetres <= 0m)
        {
            Message = "«المتر الداخل» لازم يكون رقم أكبر من صفر";
            MessageTone = "danger";
            return;
        }

        var result = await _service.AddCustodyAsync(CustodyCustomer.Id, CustodyFabric, Parse(CustodyWidthCm),
            Parse(CustodyMetresIn));
        if (!result.IsSuccess)
        {
            Message = result.Error?.Message ?? "ماحصلش تسجيل الأمانة";
            MessageTone = "danger";
            return;
        }

        Message = $"اتسجلت أمانة {ArFormat.Number((Parse(CustodyMetresIn)), "N2")} متر للعميل";
        MessageTone = "success";
        CustodyMetresIn = "0";
        CustodyFabric = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("SublimationBoard");

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
