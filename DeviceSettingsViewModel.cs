using System.Globalization;
using System.Windows;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// إعدادات الجهاز والطباعة (بند ١٨٠): كل مستخدم على كل جهاز ليه طابعته ومقاسه وهوامشه،
/// واختبار طباعة قبل ما يبدأ الشغل، والطابعة الافتراضية للفواتير والكروت.
/// </summary>
public sealed partial class DeviceSettingsViewModel : ObservableObject
{
    private readonly DeviceSettingsService _devices;
    private readonly ICurrentUser _user;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string deviceLabel = string.Empty;
    [ObservableProperty] private string invoicePrinter = string.Empty;
    [ObservableProperty] private string receiptPrinter = string.Empty;
    [ObservableProperty] private string labelPrinter = string.Empty;
    [ObservableProperty] private string paperSize = "A4";
    [ObservableProperty] private string marginMm = "10";
    [ObservableProperty] private string copies = "1";
    [ObservableProperty] private string statusMessage = string.Empty;

    // مقاسات المستندات اللي بتطبع A4/A5/Letter. الإيصال (80/58مم) والليبل ليهم مقاساتهم جوّه مستنداتهم.
    public IReadOnlyList<string> PaperSizes { get; } = new[] { "A4", "A5", "Letter" };

    public DeviceSettingsViewModel(DeviceSettingsService devices, ICurrentUser user)
    {
        _devices = devices;
        _user = user;
    }

    private string UserName => _user.UserName ?? "غير مسجل";

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var settings = await _devices.GetAsync(UserName, Environment.MachineName);
            DeviceLabel = $"{UserName} · {Environment.MachineName}";
            InvoicePrinter = settings.InvoicePrinter ?? string.Empty;
            ReceiptPrinter = settings.ReceiptPrinter ?? string.Empty;
            LabelPrinter = settings.LabelPrinter ?? string.Empty;
            PaperSize = settings.PaperSize;
            MarginMm = settings.MarginMm.ToString(CultureInfo.InvariantCulture);
            Copies = settings.Copies.ToString(CultureInfo.InvariantCulture);
            AllamErp.Wpf.Services.PrintPreferences.Apply(settings);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private DevicePrintSettings Current() => new(UserName, Environment.MachineName,
        Blank(InvoicePrinter), Blank(ReceiptPrinter), Blank(LabelPrinter), PaperSize,
        int.TryParse(MarginMm, out var margin) ? margin : 10,
        int.TryParse(Copies, out var count) ? count : 1);

    private static string? Blank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [RelayCommand]
    private async Task SaveAsync()
    {
        // هامش/نسخ مش رقم كانوا بيرجعوا ١٠ و١ بصمت والرسالة «اتحفظت».
        if (!int.TryParse(MarginMm, out var marginCheck) || marginCheck < 0 || marginCheck > 50)
        {
            StatusMessage = "الهامش لازم يكون رقم من 0 لـ 50 مم.";
            return;
        }

        if (!int.TryParse(Copies, out var copiesCheck) || copiesCheck < 1 || copiesCheck > 99)
        {
            StatusMessage = "عدد النسخ لازم يكون رقم من 1 لـ 99.";
            return;
        }

        var current = Current();
        var result = await _devices.SaveAsync(current);
        if (result.IsSuccess) AllamErp.Wpf.Services.PrintPreferences.Apply(current);
        StatusMessage = result.IsSuccess
            ? "اتحفظت إعدادات الطباعة للجهاز ده"
            : result.Error.Message;
    }

    /// <summary>اختبار طباعة: بيطبع صفحة فيها الإعدادات الحالية على الطابعة اللي تختارها.</summary>
    [RelayCommand]
    private void TestPrint()
    {
        try
        {
            var dialog = new System.Windows.Controls.PrintDialog();
            if (dialog.ShowDialog() != true) return;

            var lines = DeviceSettingsService.TestPageLines(Current());
            var visual = new System.Windows.Media.DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                var typeface = new System.Windows.Media.Typeface(
                    new System.Windows.Media.FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                var brush = System.Windows.Media.Brushes.Black;
                var y = 20d;

                foreach (var line in lines)
                {
                    var text = new System.Windows.Media.FormattedText(line,
                        CultureInfo.GetCultureInfo("ar-EG"), FlowDirection.RightToLeft,
                        typeface, 14, brush, 1.0);
                    context.DrawText(text, new Point(dialog.PrintableAreaWidth - text.Width - 20, y));
                    y += text.Height + 8;
                }
            }

            dialog.PrintVisual(visual, "اختبار طباعة — علام ERP");
            StatusMessage = "اتبعتت صفحة الاختبار للطابعة";
        }
        catch (Exception ex)
        {
            StatusMessage = FriendlyErrors.Message(ex, "DeviceSettings");
        }
    }
}
