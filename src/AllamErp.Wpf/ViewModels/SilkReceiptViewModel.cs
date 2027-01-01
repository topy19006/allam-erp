using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// سند التحصيل — ورقة تتحفظ مع العميل بعد تحصيل أمر الطباعة.
/// أرقامه من `PrintingJobAccounting.Summarize` زي شاشة القسم بالظبط.
/// </summary>
public sealed partial class SilkReceiptViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;

    public SilkReceiptViewModel(SilkScreenService silk) => _silk = silk;

    public string FactoryName => "علام تكستايل";
    public string FactoryLine => "ورشة طباعة السلك سكرين — 48 شارع الجيش، طنطا";

    [ObservableProperty] private string jobNumber = "—";
    [ObservableProperty] private string customerName = "—";
    [ObservableProperty] private string designName = "—";
    [ObservableProperty] private string qtyText = "—";
    [ObservableProperty] private string totalDue = "0.00";
    [ObservableProperty] private string paid = "0.00";
    [ObservableProperty] private string remaining = "0.00";
    [ObservableProperty] private string paymentStatus = "—";
    [ObservableProperty] private string dateText = "—";
    [ObservableProperty] private string settledText = "—";
    [ObservableProperty] private bool hasReceipt;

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
        var receipt = await _silk.GetReceiptAsync(null);
        if (receipt is null)
        {
            HasReceipt = false;
            return;
        }

        HasReceipt = true;

        JobNumber = receipt.JobNumber;
        CustomerName = receipt.CustomerName;
        DesignName = receipt.DesignName;
        QtyText = (receipt.QtyPrinted > 0 ? receipt.QtyPrinted : receipt.QtyRequired)
            .ToString("N0", CultureInfo.InvariantCulture);
        TotalDue = Money(receipt.TotalDue);
        Paid = Money(receipt.Paid);
        Remaining = Money(receipt.Remaining);
        PaymentStatus = receipt.PaymentStatus;
        // مفيش تاريخ اختراع: لو الأمر لسه ما اتحصّلش، الخانة تفضل فاضية.
        DateText = receipt.SettledDate is null
            ? "—"
            : receipt.SettledDate.Value.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        SettledText = receipt.SettledAmount is null ? "—" : Money(receipt.SettledAmount.Value);

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    // العزل في المصدر: الإيصال بيتسلّم للعميل، والرقم بيدخل جوه سطر عربي.
    private static string Money(decimal value) => ArFormat.Isolate(value.ToString("N2", CultureInfo.InvariantCulture));

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
