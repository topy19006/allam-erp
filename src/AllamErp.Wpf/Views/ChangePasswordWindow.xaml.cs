using System.Windows;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views;

public partial class ChangePasswordWindow : Window
{
    private readonly ChangePasswordViewModel _viewModel;

    public ChangePasswordWindow(ChangePasswordViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.PasswordChanged += (_, _) => Close();
    }

    private void OnCurrentChanged(object sender, RoutedEventArgs e) => _viewModel.CurrentPassword = CurrentInput.Password;
    private void OnNewChanged(object sender, RoutedEventArgs e) => _viewModel.NewPassword = NewInput.Password;
    private void OnConfirmChanged(object sender, RoutedEventArgs e) => _viewModel.ConfirmPassword = ConfirmInput.Password;
}
