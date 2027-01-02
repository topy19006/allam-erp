using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Wpf.Formatting;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record StagePaymentItem(string Stage, string Percent, string Amount, string Received,
    string Remaining, bool IsComplete, decimal RemainingValue);

public sealed record StageOrderOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// دفعات مراحل أوردر الخياطة: ٣٠٪ دفعة أولى، ٤٠٪ بعد الإنتاج، ٣٠٪ عند التسليم.
/// التحصيل بيتسجل بسند قبض على العميل، والتوزيع على المراحل بالترتيب (الأولى الأول).
/// </summary>
public sealed partial class StagePaymentsViewModel : ObservableObject
{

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

    private static readonly (string Stage, decimal Percent)[] Milestones =
    {
        ("دفعة أولى (اعتماد الأوردر)", 30m),
        ("بعد الإنتاج", 40m),
        ("عند التسليم", 30m)
    };

    private readonly IAppDbContext _db;
    private readonly VoucherService _vouchers;

    public StagePaymentsViewModel(IAppDbContext db, VoucherService vouchers)
    {
        _db = db;
        _vouchers = vouchers;
    }

    public ObservableCollection<StagePaymentItem> Stages { get; } = new();

    private readonly List<StagePaymentItem> _allStages = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyStageFilter();

    /// <summary>بحث محلي في دفعات المراحل (اسم المرحلة) — من غير إعادة تحميل.</summary>
    private void ApplyStageFilter() => AllamErp.Wpf.Services.LocalSearch.Apply(Stages, _allStages, SearchText);
    public ObservableCollection<StageOrderOption> Orders { get; } = new();

    [ObservableProperty] private StageOrderOption? selectedOrder;
    [ObservableProperty] private string orderValue = "0.00";
    [ObservableProperty] private string totalReceived = "0.00";
    [ObservableProperty] private string totalRemaining = "0.00";
    [ObservableProperty] private string customerName = "—";
    [ObservableProperty] private double paidRatio;
    // مفيش تحصيل = نسبة صفر: بنعرض حالة فاضية بدل شريط فاضي وحباية «0%». 
    [ObservableProperty] private bool hasPayments;
    [ObservableProperty] private string paidPercentLabel = "0٪";
    [ObservableProperty] private string dueLabel = "0.00";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    private bool _loading;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        // أثناء التحميل بنمنع الـhandler إنه يبدأ تحديث تاني على نفس الـDbContext.
        _loading = true;
        try
        {
            await LoadCoreAsync();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private async Task LoadCoreAsync()
    {
        Orders.Clear();
        foreach (var order in await _db.ProductionOrders.AsNoTracking()
                     .Where(o => (o.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing && !o.IsDeleted)
                     .OrderByDescending(o => o.Id).Take(50).ToListAsync())
        {
            Orders.Add(new StageOrderOption(order.Id, $"{order.OrderNumber} — {order.ProductName}"));
        }

        SelectedOrder ??= Orders.FirstOrDefault();
    }

    partial void OnSelectedOrderChanged(StageOrderOption? value)
    {
        if (!_loading && value is not null) AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), nameof(StagePaymentsViewModel));
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _allStages.Clear();
        if (SelectedOrder is null) return;

        var order = await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == SelectedOrder.Id);
        if (order is null) return;

        var customer = await _db.Customers.AsNoTracking().Where(c => c.Id == order.CustomerId)
            .Select(c => c.Name).FirstOrDefaultAsync() ?? "—";
        CustomerName = customer;

        var value = RoundingPolicy.Money(order.Qty * order.SalePrice);
        OrderValue = Money(value);

        var received = await _db.Vouchers.AsNoTracking()
            .Where(v => v.VoucherType == "receipt" && v.PartyId == order.CustomerId)
            .SumAsync(v => (decimal?)v.Amount) ?? 0m;

        var pool = received;
        foreach (var (stage, percent) in Milestones)
        {
            var amount = RoundingPolicy.Money(value * percent / 100m);
            var paid = Math.Min(pool, amount);
            pool -= paid;
            var remaining = RoundingPolicy.Money(amount - paid);
            _allStages.Add(new StagePaymentItem(stage, ArFormat.Percent(percent, "0"),
                Money(amount), Money(paid), Money(remaining), remaining <= 0m, remaining));
        }
        ApplyStageFilter();

        TotalReceived = Money(Math.Min(received, value));
        TotalRemaining = Money(Math.Max(0m, value - received));

        // ملخص واحد فوق الجدول: مستحق / مدفوع / باقي، وشريط تقدم واحد.
        var paidTotal = Math.Min(received, value);
        PaidRatio = value <= 0m ? 0d : (double)(paidTotal / value);
        HasPayments = PaidRatio > 0d;
        // مفيش مستحق = مفيش نسبة. «تم تحصيل ٠٪» بتتقري «محصلش حاجة من اللي عليه»، والحقيقة مفيش عليه حاجة.
        PaidPercentLabel = value <= 0m
            ? MoneyFormat.Placeholder
            : ArFormat.Percent(Math.Round(100m * paidTotal / value), "0");
        DueLabel = Money(value);
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task CollectAsync(StagePaymentItem? stage)
    {
        HasMessage = false;
        if (stage is null || SelectedOrder is null)
        {
            Message = "اختر الأوردر والمرحلة.";
            HasMessage = true;
            return;
        }

        // القيمة الرقمية من السطر نفسه — قراءة النص المعروض كانت بتفصل الشاشة عند أي تنسيق مختلف.
        var remaining = stage.RemainingValue;
        if (remaining <= 0m)
        {
            Message = "المرحلة دي محصّلة بالكامل.";
            HasMessage = true;
            return;
        }

        var order = await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == SelectedOrder.Id);
        var cashBox = await _db.CashBoxes.AsNoTracking().OrderBy(b => b.Id).FirstOrDefaultAsync();
        if (order is null || cashBox is null)
        {
            Message = "مفيش خزينة مسجّلة.";
            HasMessage = true;
            return;
        }

        var result = await _vouchers.CreateReceiptAsync(order.CustomerId, cashBox.Id, remaining,
            DateOnly.FromDateTime(DateTime.Today), Array.Empty<VoucherAllocationRequest>());

        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "تعذّر تسجيل التحصيل.";
            HasMessage = true;
            return;
        }

        Message = $"اتسجل سند قبض {Money(remaining)} على {stage.Stage}.";
        HasMessage = true;
        await RefreshAsync();
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
