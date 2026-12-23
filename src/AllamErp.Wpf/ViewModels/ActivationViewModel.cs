using AllamErp.Application.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace AllamErp.Wpf.ViewModels;

public partial class ActivationViewModel : ObservableObject
{
    private readonly ILicenseService _license;

    [ObservableProperty] private string machineId;
    [ObservableProperty] private string code = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string? expiryText;
    [ObservableProperty] private string licenseStateText = "بيتم التحقق…";
    [ObservableProperty] private string licenseDetail = string.Empty;
    [ObservableProperty] private bool isBusy;

    public ActivationViewModel(ILicenseService license)
    {
        _license = license;
        machineId = license.MachineId;
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var stored = await _license.GetStoredLicenseAsync();
        if (stored is null)
        {
            StatusMessage = "لا يوجد ترخيص مسجل على هذا الجهاز. استورد ملف .lic للتفعيل.";
            ExpiryText = null;
            LicenseStateText = "مفيش ترخيص مسجل";
            LicenseDetail = "البرنامج شغال في وضع التجربة. ابعت كود الجهاز للمالك وهو يبعتلك كود التفعيل.";
            return;
        }

        var expired = stored.IsExpired(DateTime.UtcNow);
        ExpiryText = $"صالح حتى {stored.ExpiresAt:yyyy-MM-dd}";
        LicenseStateText = expired ? "الترخيص منتهي" : "الترخيص ساري";
        LicenseDetail = expired
            ? "البرنامج في وضع القراءة فقط، والتصدير والنسخ الاحتياطي متاحان."
            : "الترخيص مربوط بالجهاز ده ومش بيتنقل لغيره.";
        StatusMessage = expired
            ? "انتهت صلاحية الترخيص — البرنامج في وضع القراءة فقط، والتصدير والنسخ الاحتياطي متاحان."
            : "الترخيص ساري على هذا الجهاز.";
    }

    /// <summary>بيكتب بصمة الجهاز في الحافظة عشان العميل يبعتها للمالك بسهولة.</summary>
    [RelayCommand]
    private void CopyMachineId()
    {
        try
        {
            System.Windows.Clipboard.SetText(MachineId);
            StatusMessage = "اتنسخت بصمة الجهاز — ابعتها للمالك وهو هيبعتلك الكود.";
        }
        catch (Exception)
        {
            StatusMessage = "مش قادر أنسخ. اكتب البصمة بإيدك.";
        }
    }

    /// <summary>تفعيل بالكود المكتوب — بيتحقق أوفلاين ومربوط بالجهاز.</summary>
    [RelayCommand]
    private async Task ActivateAsync()
    {
        if (string.IsNullOrWhiteSpace(Code))
        {
            StatusMessage = "اكتب كود التفعيل الأول.";
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _license.ActivateAsync(Code.Trim());
            StatusMessage = result.IsSuccess ? "تم تفعيل البرنامج بالكود." : result.Error.Message;
            await LoadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>واتساب المالك برسالة جاهزة فيها كود الجهاز.</summary>
    [RelayCommand]
    private void ContactOwner()
    {
        try
        {
            var message = $"محتاج تفعيل علام تكستايل.\nكود الجهاز: {MachineId}\nحالة الترخيص: {LicenseStateText}";
            var text = Uri.EscapeDataString(message);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                $"https://wa.me/{PricingViewModel.OwnerWhatsApp}?text={text}") { UseShellExecute = true });
        }
        catch (Exception)
        {
            StatusMessage = "مش قادر أفتح واتساب. ابعت كود الجهاز للمالك على 01012379950.";
        }
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "اختر ملف الترخيص",
            Filter = "ملف ترخيص (*.lic)|*.lic|كل الملفات (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true) return;

        IsBusy = true;
        try
        {
            var result = await _license.ImportAsync(dialog.FileName);
            StatusMessage = result.IsSuccess ? "تم تفعيل الترخيص بنجاح." : result.Error.Message;
            await LoadAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }
}
