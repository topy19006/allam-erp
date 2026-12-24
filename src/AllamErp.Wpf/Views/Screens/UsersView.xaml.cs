using System.Windows.Controls;
using AllamErp.Wpf.ViewModels;

namespace AllamErp.Wpf.Views.Screens;

public partial class UsersView : UserControl
{
    private readonly UsersViewModel _viewModel;

    public UsersView(UsersViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, System.Windows.RoutedEventArgs e) =>
        AllamErp.Wpf.Services.UiTask.Run(OnLoadedAsync, nameof(UsersView));

    private async Task OnLoadedAsync()
    {
        Loaded -= OnLoaded;
        await _viewModel.LoadAsync();
    
    }

    /// <summary>بند ١٩: كلمة سر اللي بيعمل تصفير كلمة سر مستخدم تاني.</summary>
    private void OnConfirmPasswordChanged(object sender, System.Windows.RoutedEventArgs e) =>
        _viewModel.ConfirmPasswordText = ConfirmPasswordInput.Password;
}
