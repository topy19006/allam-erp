using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public partial class LoginViewModel : ObservableObject
{
    private readonly AuthService _auth;
    private readonly SettingsService _settings;

    [ObservableProperty] private string userName = string.Empty;
    [ObservableProperty] private string password = string.Empty;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private bool isBusy;

    public event EventHandler<SessionUser>? LoggedIn;

    public LoginViewModel(AuthService auth, SettingsService settings)
    {
        _auth = auth;
        _settings = settings;
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ErrorMessage = null;

        try
        {
            var result = await _auth.LoginAsync(UserName?.Trim() ?? string.Empty, Password ?? string.Empty);
            if (result.IsFailure)
            {
                ErrorMessage = result.Error.Message;
                return;
            }

            // بند ٦٤: تقرير ما بعد الاستعادة بيتعرض مرة واحدة قبل ما الشغل يكمل.
            var report = await _settings.GetAsync(AllamErp.Infrastructure.Backup.RestoreService.PostRestoreReportKey);
            if (!string.IsNullOrWhiteSpace(report))
            {
                System.Windows.MessageBox.Show(report, "فحص بعد الاستعادة", System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Information);
                await _settings.SetAsync(AllamErp.Infrastructure.Backup.RestoreService.PostRestoreReportKey, string.Empty);
            }

            LoggedIn?.Invoke(this, result.Value);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"تعذر الاتصال بقاعدة البيانات: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
