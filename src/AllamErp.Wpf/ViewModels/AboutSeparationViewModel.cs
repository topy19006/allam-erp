using Allam.Separation.Separation;
using Allam.Separation.Update;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>
/// «حول القسم» + فحص التحديث. التحديث الإجباري بيبان هنا ببانر أحمر وزر تنزيل،
/// وبيتنبّه عليه كمان في مساحة العمل — النسخة القديمة مايشتغلش عليها شغل جديد.
/// </summary>
public sealed partial class AboutSeparationViewModel : ObservableObject
{
    private readonly string? _manifestPath;

    public AboutSeparationViewModel(string? manifestPath = null)
    {
        _manifestPath = manifestPath;
        Version = SeparationUpdate.CurrentVersion;
        Status = new UpdateStatus(Version, null, UpdateState.UpToDate, "لسه مافيش فحص", null, null);
        EngineLine = "فصل سبوت / CMYK (GCR بدون ICC) / مونوتون موجب وسالب / متجه (SVG)";
        OutputLine = "PDF بمقاس الورقة الحقيقي · PNG بـpHYs · TIFF بالـDPI في الوسوم · طباعة أفلام";
    }

    public string Title => "حول قسم فصل التصميمات";

    public string Version { get; }

    public string EngineLine { get; }

    public string OutputLine { get; }

    [ObservableProperty]
    private UpdateStatus _status;

    public string StateLabel => Status.StateLabel;

    [ObservableProperty]
    private bool _checking;

    public string Message => Checking ? "بيفحص التحديثات..." : Status.Message;

    public string LatestLabel => string.IsNullOrWhiteSpace(Status.LatestVersion)
        ? "—"
        : Status.LatestVersion!;

    public bool IsMandatory => Status.IsMandatory;

    public bool HasDownload => !string.IsNullOrWhiteSpace(Status.DownloadUrl);

    /// <summary>التحديث الإجباري ليه زراره لوحده — مانعرضش زرارين تنزيل لنفس الحاجة.</summary>
    public bool ShowOptionalDownload => HasDownload && !IsMandatory;

    public string? DownloadUrl => Status.DownloadUrl;

    public string Notes => string.IsNullOrWhiteSpace(Status.Notes) ? "—" : Status.Notes!;

    public string LastCheckedLabel { get; private set; } = "لسه مافيش فحص";

    partial void OnStatusChanged(UpdateStatus value)
    {
        OnPropertyChanged(nameof(StateLabel));
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(LatestLabel));
        OnPropertyChanged(nameof(IsMandatory));
        OnPropertyChanged(nameof(HasDownload));
        OnPropertyChanged(nameof(ShowOptionalDownload));
        OnPropertyChanged(nameof(DownloadUrl));
        OnPropertyChanged(nameof(Notes));
        OnPropertyChanged(nameof(LastCheckedLabel));
    }

    [RelayCommand]
    private async Task CheckAsync()
    {
        Checking = true;
        OnPropertyChanged(nameof(Message));
        var endpoint = SeparationSettings.Load().UpdateManifestUrl;
        var status = await SeparationUpdate.CheckAsync(Version, endpoint, _manifestPath);
        Checking = false;
        LastCheckedLabel = ArFormat.Isolate(DateTime.Now.ToString("HH:mm:ss"));
        Status = status;
    }

    [RelayCommand]
    private void Download()
    {
        var url = Status.DownloadUrl;
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception)
        {
            // لو النظام رفض يفتح المتصفح، الرابط نفسه معروض على الشاشة.
        }
    }
}
