using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public partial class LoginViewModel : ObservableObject
{
    private readonly AuthService _auth;

    [ObservableProperty] private string userName = string.Empty;
    [ObservableProperty] private string password = string.Empty;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private bool isBusy;

    public event EventHandler<SessionUser>? LoggedIn;

    public LoginViewModel(AuthService auth) => _auth = auth;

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
