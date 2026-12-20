using System.Windows;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Security;
using AllamErp.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

public partial class LoginWindow : Window
{
    private readonly LoginViewModel _viewModel;

    public LoginWindow(LoginViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.LoggedIn += OnLoggedIn;
        Loaded += (_, _) => UserNameInput.Focus();
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e) => _viewModel.Password = PasswordInput.Password;

    private void OnActivationClick(object sender, RoutedEventArgs e)
    {
        var window = App.Services.GetRequiredService<ActivationWindow>();
        window.Owner = this;
        window.ShowDialog();
    }

    private void OnLoggedIn(object? sender, SessionUser session)
    {
        var currentUser = App.Services.GetRequiredService<ICurrentUser>();
        currentUser.SignIn(session);

        if (session.MustChangePassword)
        {
            var change = App.Services.GetRequiredService<ChangePasswordWindow>();
            change.Owner = this;
            change.ShowDialog();
        }

        var shell = App.Services.GetRequiredService<ShellWindow>();
        System.Windows.Application.Current.MainWindow = shell;
        shell.Show();
        Close();
    }
}
