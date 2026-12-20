using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public partial class ChangePasswordViewModel : ObservableObject
{
    private readonly AuthService _auth;
    private readonly ICurrentUser _currentUser;

    [ObservableProperty] private string currentPassword = string.Empty;
    [ObservableProperty] private string newPassword = string.Empty;
    [ObservableProperty] private string confirmPassword = string.Empty;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private bool isBusy;

    public event EventHandler? PasswordChanged;

    public ChangePasswordViewModel(AuthService auth, ICurrentUser currentUser)
    {
        _auth = auth;
        _currentUser = currentUser;
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (IsBusy) return;

        if (NewPassword != ConfirmPassword)
        {
            ErrorMessage = "كلمتا المرور غير متطابقتين";
            return;
        }

        var userId = _currentUser.UserId;
        if (userId is null)
        {
            ErrorMessage = "انتهت الجلسة، أعد تسجيل الدخول";
            return;
        }

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var result = await _auth.ChangePasswordAsync(userId.Value, CurrentPassword, NewPassword);
            if (result.IsFailure)
            {
                ErrorMessage = result.Error.Message;
                return;
            }

            PasswordChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
