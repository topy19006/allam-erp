using System.Windows;
using AllamErp.Application.Abstractions;
using AllamErp.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

public partial class ShellWindow : Window
{
    private readonly ShellViewModel _viewModel;

    public ShellWindow(ShellViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.LogoutRequested += OnLogout;
        _viewModel.NavigateCommand.Execute("Dashboard");
    }

    private void OnLogout(object? sender, EventArgs e)
    {
        App.Services.GetRequiredService<ICurrentUser>().SignOut();

        var login = App.Services.GetRequiredService<LoginWindow>();
        System.Windows.Application.Current.MainWindow = login;
        login.Show();
        Close();
    }
}
