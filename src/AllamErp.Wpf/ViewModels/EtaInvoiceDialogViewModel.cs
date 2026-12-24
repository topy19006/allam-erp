using System.Globalization;
using AllamErp.Application.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// نافذة حالة الفاتورة الإلكترونية لفاتورة واحدة — بتفتح من جنب الفاتورة نفسها،
/// وبتعرض الحالة والـUUID ووقت الإرسال ورسالة الخطأ، ومعاها إعادة الإرسال.
/// </summary>
public sealed partial class EtaInvoiceDialogViewModel : ObservableObject
{
    private readonly IEtaInvoicingService _eta;
    private readonly int _invoiceId;

    public EtaInvoiceDialogViewModel(IEtaInvoicingService eta, int invoiceId, string invoiceNumber)
    {
        _eta = eta;
        _invoiceId = invoiceId;
        InvoiceNumber = invoiceNumber;
    }

    public string InvoiceNumber { get; }

    [ObservableProperty] private string status = "…";
    [ObservableProperty] private string statusTone = "neutral";
    [ObservableProperty] private string uuid = "—";
    [ObservableProperty] private string sentAt = "—";
    [ObservableProperty] private string error = string.Empty;
    [ObservableProperty] private bool hasError;
    [ObservableProperty] private string documentPath = string.Empty;
    [ObservableProperty] private bool hasDocument;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool isBusy;

    /// <summary>الزر بيتقفل وهو بيرسل — مفيش ضغطتين ورا بعض.</summary>
    public bool CanResend => !IsBusy;

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanResend));

    /// <summary>الشاشة بتقفل النافذة لما الأمر ده يتنادى.</summary>
    public event EventHandler? CloseRequested;

    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var statuses = await _eta.GetStatusesAsync(new[] { _invoiceId });
            var info = statuses.GetValueOrDefault(_invoiceId);
            var key = info?.Status ?? EtaStatus.NotSent;
            (Status, StatusTone) = EtaStatusText.Describe(key);

            Uuid = string.IsNullOrWhiteSpace(info?.Uuid) ? "—" : info!.Uuid;
            SentAt = info?.SentAt is { } sent
                ? sent.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
                : "—";
            Error = info?.Error ?? string.Empty;
            HasError = !string.IsNullOrWhiteSpace(info?.Error);
            DocumentPath = info?.DocumentPath ?? string.Empty;
            HasDocument = !string.IsNullOrWhiteSpace(info?.DocumentPath);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ResendAsync()
    {
        var confirmed = await AllamErp.Wpf.Views.ConfirmDialog.AskAsync(null, "إعادة إرسال الفاتورة",
            $"فاتورة {InvoiceNumber} هتتبعت لـ ETA تاني. الإرسال المسجّل قبل كده مش بيتشال.",
            "أرسل", danger: true);
        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var result = await _eta.ResendAsync(_invoiceId);
            Message = result.Message;
            await LoadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);
}
