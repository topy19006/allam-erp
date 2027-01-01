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
public sealed partial class DeviceSettingsViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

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

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private DevicePrintSettings Current() => new(UserName, Environment.MachineName,
        Blank(InvoicePrinter), Blank(ReceiptPrinter), Blank(LabelPrinter), PaperSize,
        !string.IsNullOrWhiteSpace(MarginMm) && AllamErp.Shared.ArabicInput.TryInt(MarginMm, out var margin) ? margin : 10,
        !string.IsNullOrWhiteSpace(Copies) && AllamErp.Shared.ArabicInput.TryInt(Copies, out var count) ? count : 1);

    private static string? Blank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [RelayCommand]
    private async Task SaveAsync()
    {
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
