using System.Globalization;
using System.IO;
using AllamErp.Application.Services;
using AllamErp.Wpf.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// كارت تشغيل ورشة السلك سكرين (A4) — بيقرأ أمر الطباعة ويعرضه ورقة جاهزة للطباعة.
/// كل القيم من `PrintingJob` في المشروع القديم، مفيش حقل مخترع.
/// </summary>
public sealed partial class SilkTicketViewModel : ObservableObject
{
    private readonly SilkScreenService _silk;
    private readonly DocumentShareService? _share;

    public SilkTicketViewModel(SilkScreenService silk, SettingsService settings)
    {
        _silk = silk;
        _share = new DocumentShareService(settings);
    }

    public string FactoryName => "علام تكستايل";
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
    [ObservableProperty] private string shareMessage = string.Empty;
    [ObservableProperty] private bool isBusy;

    /// <summary>الألوان وتفاصيلها للصنايعي — سطر لكل لون.</summary>
    public System.Collections.ObjectModel.ObservableCollection<SilkTicketColorRow> Colors { get; } = new();

    /// <summary>المقاسات وسقوط الطبعة.</summary>
    public System.Collections.ObjectModel.ObservableCollection<SilkTicketSizeRow> Sizes { get; } = new();

    /// <summary>لون القطعة والألوان المطبوعة عليه.</summary>
    public System.Collections.ObjectModel.ObservableCollection<SilkTicketGarmentRow> Garments { get; } = new();

    [ObservableProperty] private bool hasColors;
    [ObservableProperty] private bool hasSizes;
    [ObservableProperty] private bool hasGarments;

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

    /// <summary>
    /// تحميل الكارت: أمر معيّن بالـid (من شاشة الأوامر الموحّدة)، أو آخر أمر لو مفيش id.
    /// </summary>
    public async Task LoadAsync(int? jobId = null)
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var ticket = await _silk.GetTicketAsync(jobId ?? ScreenRequest.Take("SilkTicket"));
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
        CreatedText = ticket.CreatedAt.ToString(AppDate.DisplayFormatWithTime, CultureInfo.InvariantCulture);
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

        // كارت الصنايعي: الألوان · المقاسات وسقوط الطبعة · لون القطعة.
        Colors.Clear();
        foreach (var color in ticket.Colors ?? Array.Empty<SilkScreenService.SilkTicketColorLine>())
        {
            Colors.Add(new SilkTicketColorRow(color.ColorNo.ToString(CultureInfo.InvariantCulture),
                color.PrintOrder.ToString(CultureInfo.InvariantCulture), color.Name, color.InkType,
                color.GramsPerPiece.ToString("0.#", CultureInfo.InvariantCulture) + " جم",
                string.IsNullOrWhiteSpace(color.GarmentColors) ? "—" : color.GarmentColors));
        }

        Sizes.Clear();
        foreach (var size in ticket.Sizes ?? Array.Empty<SilkScreenService.SilkTicketSizeLine>())
        {
            Sizes.Add(new SilkTicketSizeRow(size.SizeName,
                size.Qty.ToString("N0", CultureInfo.InvariantCulture),
                size.DropNeckCm.ToString("0.#", CultureInfo.InvariantCulture),
                size.DropWidthCm.ToString("0.#", CultureInfo.InvariantCulture)));
        }

        Garments.Clear();
        foreach (var garment in ticket.GarmentColors ?? Array.Empty<SilkScreenService.SilkTicketGarmentLine>())
        {
            Garments.Add(new SilkTicketGarmentRow(garment.GarmentColor,
                string.IsNullOrWhiteSpace(garment.PrintedColors) ? "—" : garment.PrintedColors));
        }

        HasColors = Colors.Count > 0;
        HasSizes = Sizes.Count > 0;
        HasGarments = Garments.Count > 0;
        DesignImage = string.IsNullOrWhiteSpace(ticket.DesignImage) ? null : ticket.DesignImage;

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>كارت التشغيل كـPDF جاهز للطباعة أو للإرسال.</summary>
    private async Task<string?> BuildPdfAsync()
    {
        if (_share is null) return null;

        var sections = new List<ExportSection>
        {
            new("بيانات الأمر", new[]
                {
                    new ExportColumn("البيان", 1f), new ExportColumn("القيمة", 1f)
                }, new[]
                {
                    new[] { "أمر الطباعة", JobNumber },
                    new[] { "مرجع الطلب", OrderRef },
                    new[] { "العميل", CustomerName },
                    new[] { "التصميم", DesignName },
                    new[] { "حالة التشغيل", StatusLabel },
                    new[] { "تاريخ الإنشاء", CreatedText }
                }, Array.Empty<string>()),
            new("الكميات", new[]
                {
                    new ExportColumn("المطلوب", 1f, true), new ExportColumn("المطبوع", 1f, true),
                    new ExportColumn("الهالك", 1f, true)
                }, new[] { new[] { QtyRequiredText, QtyPrintedText, DefectText } }, Array.Empty<string>()),
            new("مواصفات الطباعة", new[]
                {
                    new ExportColumn("البيان", 1f), new ExportColumn("القيمة", 1f)
                }, new[]
                {
                    new[] { "عدد الألوان", ColorsText },
                    new[] { "عدد الشبلونات", ScreensText },
                    new[] { "نوع الحبر", InkType },
                    new[] { "مكان الطباعة", PrintLocation },
                    new[] { "كثافة الحرير", MeshLabel },
                    new[] { "حرارة الفرن", DryerLabel },
                    new[] { "الأفلام", FilmReadyText },
                    new[] { "الشبلونات", ScreensReadyText }
                }, Array.Empty<string>()),
            new("المالية", new[]
                {
                    new ExportColumn("البيان", 1f), new ExportColumn("القيمة", 1f, true)
                }, new[]
                {
                    new[] { "تكلفة القطعة", CostPerPiece },
                    new[] { "سعر البيع", SalePrice },
                    new[] { "إجمالي المستحق", TotalDue }
                }, Array.Empty<string>()),
            new("ملاحظات فنية", new[] { new ExportColumn("ملاحظات", 1f) },
                new[] { new[] { Notes } }, Array.Empty<string>())
        };

        var path = DocumentShareService.PrintPathFor($"كارت-تشغيل-{JobNumber}");
        return await _share.ExportPdfAsync($"كارت تشغيل — {JobNumber}", CustomerName, sections, false, path);
    }

    /// <summary>معاينة/طباعة الورقة.</summary>
    [RelayCommand]
    private async Task PrintAsync()
    {
        IsBusy = true;
        try
        {
            var path = await BuildPdfAsync();
            ShareMessage = path is null
                ? "تعذر تجهيز الملف"
                : DocumentShareService.Open(path) ?? $"اتجهّز للطباعة: {path}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>PDF جاهز + فتح واتساب برسالة للورشة (المسار في الحافظة).</summary>
    [RelayCommand]
    private async Task SendWhatsAppAsync()
    {
        IsBusy = true;
        try
        {
            var path = await BuildPdfAsync();
            ShareMessage = path is null
                ? "تعذر تجهيز الملف"
                : DocumentShareService.ShareToWhatsApp(path,
                    $"كارت تشغيل أمر طباعة {JobNumber} — {DesignName} — {CustomerName}. الملف: {Path.GetFileName(path)}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Silk");

    private static string Num(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}

/// <summary>سطر لون في كارت الصنايعي (نصوص جاهزة للعرض).</summary>
public sealed record SilkTicketColorRow(string No, string Order, string Name, string Ink, string Grams,
    string Garments);

/// <summary>سطر مقاس مع سقوط الطبعة.</summary>
public sealed record SilkTicketSizeRow(string Size, string Qty, string DropNeck, string DropWidth);

/// <summary>لون قطعة والألوان المطبوعة عليه.</summary>
public sealed record SilkTicketGarmentRow(string Garment, string Printed);
