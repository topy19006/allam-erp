using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// كارت تشغيل ورشة السلك سكرين (A4) — بيقرأ أمر الطباعة ويعرضه ورقة جاهزة للطباعة.
/// كل القيم من `PrintingJob` في المشروع القديم، مفيش حقل مخترع.
/// </summary>
public sealed partial class SilkTicketViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;

    public SilkTicketViewModel(SilkScreenService silk) => _silk = silk;

    public string FactoryName => "مصنع علام";
    public string FactoryLine => "ورشة طباعة السلك سكرين — Silk Screen Workshop";

    [ObservableProperty] private string jobNumber = "—";
    [ObservableProperty] private string orderRef = "—";
    [ObservableProperty] private string customerName = "—";
    [ObservableProperty] private string designName = "—";
    [ObservableProperty] private string statusLabel = "—";
    [ObservableProperty] private string createdText = "—";
    [ObservableProperty] private string qtyRequiredText = "—";
    [ObservableProperty] private string qtyPrintedText = "—";
    [ObservableProperty] private string defectText = "—";
    [ObservableProperty] private string colorsText = "—";
    [ObservableProperty] private string screensText = "—";
    [ObservableProperty] private string inkType = "—";
    [ObservableProperty] private string printLocation = "—";
    [ObservableProperty] private string meshLabel = "—";
    [ObservableProperty] private string dryerLabel = "—";
    [ObservableProperty] private string costPerPiece = "—";
    [ObservableProperty] private string salePrice = "—";
    [ObservableProperty] private string totalDue = "—";
    [ObservableProperty] private string filmReadyText = "لم تُجهَّز";
    [ObservableProperty] private string screensReadyText = "لم تُجهَّز";
    [ObservableProperty] private string notes = "—";
    [ObservableProperty] private string? designImage;
    [ObservableProperty] private bool hasJob;

    public async Task LoadAsync()
    {
        var ticket = await _silk.GetTicketAsync(null);
        if (ticket is null)
        {
            HasJob = false;
            return;
        }

        HasJob = true;
        JobNumber = ticket.JobNumber;
        OrderRef = ticket.OrderNumber ?? "تشغيل مستقل";
        CustomerName = ticket.CustomerName;
        DesignName = ticket.DesignName;
        StatusLabel = ticket.StatusLabel;
        CreatedText = ticket.CreatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        QtyRequiredText = Num(ticket.QtyRequired);
        QtyPrintedText = Num(ticket.QtyPrinted);
        DefectText = Num(ticket.DefectQty);
        ColorsText = Num(ticket.ColorsCount);
        ScreensText = Num(ticket.ScreensCount);
        InkType = ticket.InkType;
        PrintLocation = ticket.PrintLocation;
        MeshLabel = ticket.MeshLabel;
        DryerLabel = ticket.DryerTemp is null ? "—" : Num(ticket.DryerTemp.Value) + "°C";
        CostPerPiece = Money(ticket.CostPerPiece);
        SalePrice = Money(ticket.SalePricePerPiece);
        var qty = ticket.QtyPrinted > 0 ? ticket.QtyPrinted : ticket.QtyRequired;
        TotalDue = Money(ticket.SalePricePerPiece * qty);
        FilmReadyText = ticket.FilmReady ? "جاهزة ✓" : "لم تُجهَّز";
        ScreensReadyText = ticket.ScreensReady ? "جاهزة ✓" : "لم تُجهَّز";
        Notes = string.IsNullOrWhiteSpace(ticket.Notes) ? "—" : ticket.Notes;
        DesignImage = string.IsNullOrWhiteSpace(ticket.DesignImage) ? null : ticket.DesignImage;
    }

    private static string Num(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
