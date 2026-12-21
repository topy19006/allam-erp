using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class PrintingMixItem
{
    public PrintingMixItem(PrintingMixRow row)
    {
        ColorNo = row.ColorNo.ToString(CultureInfo.InvariantCulture);
        ColorName = row.ColorName;
        InkType = row.InkType;
        ScreenNo = row.ScreenNo;
        MeshCount = row.MeshCount > 0 ? row.MeshCount.ToString("N0", CultureInfo.InvariantCulture) : "—";
        Underbase = row.IsUnderbase ? "نعم" : "—";
        Flash = row.FlashAfter ? "تشخين" : "—";
        Coverage = ArFormat.Percent(row.CoveragePct);
        GramsPerPiece = row.GramsPerPiece.ToString("N2", CultureInfo.InvariantCulture);
        OrderGrams = row.OrderGrams.ToString("N0", CultureInfo.InvariantCulture);
        Mix = BuildMix(row);
        Viscosity = row.Viscosity;
    }

    private static string BuildMix(PrintingMixRow row)
    {
        var parts = new List<string>(4);
        if (row.BinderPct > 0) parts.Add("بيندر " + ArFormat.Percent(row.BinderPct));
        if (row.PastePct > 0) parts.Add("بست " + ArFormat.Percent(row.PastePct));
        if (row.ThinnerPct > 0) parts.Add("مخفف " + ArFormat.Percent(row.ThinnerPct));
        if (row.RetarderPct > 0) parts.Add("ريتاردر " + ArFormat.Percent(row.RetarderPct));
        return parts.Count == 0 ? "غير مسجلة" : string.Join(" · ", parts);
    }

    public string ColorNo { get; }
    public string ColorName { get; }
    public string InkType { get; }
    public string ScreenNo { get; }
    public string MeshCount { get; }
    public string Underbase { get; }
    public string Flash { get; }
    public string Coverage { get; }
    public string GramsPerPiece { get; }
    public string OrderGrams { get; }
    public string Mix { get; }
    public string Viscosity { get; }
}

public sealed class PrintingFabricItem
{
    public PrintingFabricItem(PrintingFabricRow row)
    {
        ColorName = row.ColorName;
        Hex = row.Hex;
        QtyRequired = row.QtyRequired.ToString("N0", CultureInfo.InvariantCulture);
        QtyPrinted = row.QtyPrinted.ToString("N0", CultureInfo.InvariantCulture);
        Defect = row.DefectQty.ToString("N0", CultureInfo.InvariantCulture);
        Remaining = Math.Max(0, row.QtyRequired - row.QtyPrinted).ToString("N0", CultureInfo.InvariantCulture);
    }

    public string ColorName { get; }
    public string Hex { get; }
    public string QtyRequired { get; }
    public string QtyPrinted { get; }
    public string Defect { get; }
    public string Remaining { get; }
}

public sealed class PrintingPositionItem
{
    public PrintingPositionItem(PrintingPositionRow row)
    {
        PositionName = row.PositionName;
        Dimensions = row.Dimensions;
        Notes = row.Notes;
    }

    public string PositionName { get; }
    public string Dimensions { get; }
    public string Notes { get; }
}

/// <summary>تفاصيل أمر الطباعة: الخلطة، ألوان القماش، جدول السقوط.</summary>
public sealed partial class PrintingJobViewModel : ObservableObject
{
    private readonly PrintingDetailQueryService _details;
    private readonly PrintingJobCardBuilder _cardBuilder;
    private int _jobId;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string title = "أمر طباعة";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string jobNumber = "—";
    [ObservableProperty] private string customerName = "—";
    [ObservableProperty] private string designName = "—";
    [ObservableProperty] private string statusLabel = string.Empty;
    [ObservableProperty] private string statusBackground = "#EAF2ED";
    [ObservableProperty] private string statusForeground = "#0B4A38";
    [ObservableProperty] private string blanksSource = "—";
    [ObservableProperty] private string printLocation = "—";
    [ObservableProperty] private string inkType = "—";
    [ObservableProperty] private string dryerTemp = "—";
    [ObservableProperty] private string dryerAndMesh = "—";
    [ObservableProperty] private string meshCount = "—";
    [ObservableProperty] private string qtyRequired = "0";
    [ObservableProperty] private string qtyPrinted = "0";
    [ObservableProperty] private string defectQty = "0";
    [ObservableProperty] private string colorsCount = "0";
    [ObservableProperty] private string screensCount = "0";
    [ObservableProperty] private string costPerPiece = "0.00";
    [ObservableProperty] private string salePricePerPiece = "0.00";
    [ObservableProperty] private string createdAt = "—";
    [ObservableProperty] private string mixTotal = "0";
    [ObservableProperty] private bool hasMix;
    [ObservableProperty] private bool hasFabrics;
    [ObservableProperty] private bool hasPositions;
    [ObservableProperty] private string printStatus = string.Empty;

    public PrintingJobViewModel(PrintingDetailQueryService details, PrintingJobCardBuilder cardBuilder)
    {
        _details = details;
        _cardBuilder = cardBuilder;
    }

    public ObservableCollection<PrintingMixItem> Mix { get; } = new();
    public ObservableCollection<PrintingFabricItem> Fabrics { get; } = new();
    public ObservableCollection<PrintingPositionItem> Positions { get; } = new();

    public async Task LoadLatestAsync()
    {
        var latestId = await _details.LatestJobIdAsync();
        if (latestId is null) { IsLoading = false; return; }
        await LoadAsync(latestId.Value);
    }

    public async Task LoadAsync(int jobId)
    {
        IsLoading = true;
        try
        {
            var detail = await _details.LoadAsync(jobId);
            if (detail is null) return;
            _jobId = detail.JobId;

            Title = "أمر طباعة " + detail.JobNumber;
            Subtitle = detail.CustomerName + " · " + detail.QtyRequired.ToString("N0", CultureInfo.InvariantCulture) + " قطعة";
            JobNumber = detail.JobNumber;
            CustomerName = detail.CustomerName;
            DesignName = detail.DesignName;
            StatusLabel = detail.StatusLabel;
            StatusBackground = detail.StatusLabel == "مكتمل" ? "#EAF2ED" : "#F7EDD6";
            StatusForeground = detail.StatusLabel == "مكتمل" ? "#0B4A38" : "#8C6420";
            BlanksSource = detail.BlanksSourceLabel;
            PrintLocation = detail.PrintLocation;
            InkType = detail.InkType;
            DryerTemp = detail.DryerTemp;
            DryerAndMesh = detail.DryerTemp == "—"
                ? (detail.MeshCount > 0 ? "شبك " + detail.MeshCount.ToString("N0", CultureInfo.InvariantCulture) : "—")
                : detail.DryerTemp + " · شبك " + detail.MeshCount.ToString("N0", CultureInfo.InvariantCulture);
            MeshCount = detail.MeshCount > 0 ? detail.MeshCount.ToString("N0", CultureInfo.InvariantCulture) : "—";
            QtyRequired = detail.QtyRequired.ToString("N0", CultureInfo.InvariantCulture);
            QtyPrinted = detail.QtyPrinted.ToString("N0", CultureInfo.InvariantCulture);
            DefectQty = detail.DefectQty.ToString("N0", CultureInfo.InvariantCulture);
            ColorsCount = detail.ColorsCount.ToString(CultureInfo.InvariantCulture);
            ScreensCount = detail.ScreensCount.ToString(CultureInfo.InvariantCulture);
            CostPerPiece = detail.CostPerPiece.ToString("N2", CultureInfo.InvariantCulture);
            SalePricePerPiece = detail.SalePricePerPiece.ToString("N2", CultureInfo.InvariantCulture);
            CreatedAt = detail.CreatedAt;

            Mix.Clear();
            foreach (var row in detail.Mix) Mix.Add(new PrintingMixItem(row));
            Fabrics.Clear();
            foreach (var row in detail.FabricColors) Fabrics.Add(new PrintingFabricItem(row));
            Positions.Clear();
            foreach (var row in detail.Positions) Positions.Add(new PrintingPositionItem(row));

            MixTotal = detail.Mix.Sum(m => m.OrderGrams).ToString("N0", CultureInfo.InvariantCulture);
            HasMix = Mix.Count > 0;
            HasFabrics = Fabrics.Count > 0;
            HasPositions = Positions.Count > 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>كرت تشغيل PDF: بيتولد جنب مستندات المستخدم وبيتفتح بالعارض الافتراضي.</summary>
    [RelayCommand]
    private async Task PrintCardAsync()
    {
        if (_jobId <= 0) return;
        try
        {
            var bytes = await _cardBuilder.RenderAsync(_jobId);
            if (bytes is null || bytes.Length == 0) return;

            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "Prints");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"printing-card-{JobNumber}.pdf");
            await File.WriteAllBytesAsync(path, bytes);

            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            PrintStatus = "تعذر إنشاء الكرت: " + ex.Message;
        }
    }
}
