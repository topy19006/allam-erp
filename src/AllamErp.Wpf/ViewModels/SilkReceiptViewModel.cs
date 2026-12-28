using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// سند التحصيل — ورقة تتحفظ مع العميل بعد تحصيل أمر الطباعة.
/// أرقامه من `PrintingJobAccounting.Summarize` زي شاشة القسم بالظبط.
/// </summary>
public sealed partial class SilkReceiptViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;

    public SilkReceiptViewModel(SilkScreenService silk) => _silk = silk;

    public string FactoryName => "مصنع علام";
    public string FactoryLine => "ورشة طباعة السلك سكرين — ٤٨ شارع الجيش، طنطا";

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

    public async Task LoadAsync()
    {
        var receipt = await _silk.GetReceiptAsync(null);
        if (receipt is null) return;

        JobNumber = receipt.JobNumber;
        CustomerName = receipt.CustomerName;
        DesignName = receipt.DesignName;
        QtyText = (receipt.QtyPrinted > 0 ? receipt.QtyPrinted : receipt.QtyRequired)
            .ToString("N0", CultureInfo.InvariantCulture);
        TotalDue = Money(receipt.TotalDue);
        Paid = Money(receipt.Paid);
        Remaining = Money(receipt.Remaining);
        PaymentStatus = receipt.PaymentStatus;
        DateText = (receipt.SettledDate ?? DateOnly.FromDateTime(DateTime.Today))
            .ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        SettledText = receipt.SettledAmount is null ? "—" : Money(receipt.SettledAmount.Value);
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");
}
