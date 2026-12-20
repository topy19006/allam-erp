using AllamErp.Application.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace AllamErp.Wpf.ViewModels;

public partial class ActivationViewModel : ObservableObject
{
    private readonly ILicenseService _license;

    [ObservableProperty] private string machineId;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string? expiryText;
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
            return;
        }

        ExpiryText = $"صالح حتى {stored.ExpiresAt:yyyy-MM-dd}";
        StatusMessage = stored.IsExpired(DateTime.UtcNow)
            ? "انتهت صلاحية الترخيص — البرنامج في وضع القراءة فقط، والتصدير والنسخ الاحتياطي متاحان."
            : "الترخيص ساري على هذا الجهاز.";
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
