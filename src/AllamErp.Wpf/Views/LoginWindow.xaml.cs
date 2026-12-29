using System.ComponentModel;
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
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Closed += (_, _) => _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        Loaded += async (_, _) =>
        {
            await _viewModel.InitializeAsync();
            ApplyFirstRunState();

            // المثبّت كتب كلمة سر المدير في firstrun.json — بنستخدمها ونعدّي شاشة التعيين،
            // فالمستخدم بيشوف شاشة كود الاسترجاع بس في أول تشغيل.
            var seededAdmin = AllamErp.Wpf.Services.FirstRunSeed.Load()?.AdminPassword;
            if (_viewModel.IsFirstRun && !string.IsNullOrWhiteSpace(seededAdmin))
            {
                FirstRunPasswordInput.Password = seededAdmin;
                FirstRunConfirmInput.Password = seededAdmin;
                if (_viewModel.CompleteFirstRunCommand.CanExecute(null))
                    _viewModel.CompleteFirstRunCommand.Execute(null);
                return;
            }

            if (_viewModel.IsFirstRun) FirstRunPasswordInput.Focus();
            else UserNameInput.Focus();
        };
    }

    /// <summary>
    /// بعد نجاح تعيين كلمة سر المدير الـViewModel بيقلب IsFirstRun — من غير السطر ده الشاشة
    /// بتفضل على لوحة التعيين والزرار بيبان كإنه مش شغال، مع إن كلمة السر اتحفظت فعلًا.
    /// </summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LoginViewModel.IsFirstRun)) return;
        // أول تشغيل خلص — ملف المثبّت مالوش لازمة بعد كده، وفيه كلمة سر مكتوبة.
        if (!_viewModel.IsFirstRun) AllamErp.Wpf.Services.FirstRunSeed.Delete();

        ApplyFirstRunState();
        if (_viewModel.IsFirstRun)
        {
            FirstRunPasswordInput.Focus();
        }
        else
        {
            FirstRunPasswordInput.Clear();
            FirstRunConfirmInput.Clear();
            PasswordInput.Focus();
        }
    }

    /// <summary>بند ٦: أول تشغيل بيعرض لوحة تعيين كلمة السر بدل لوحة الدخول.</summary>
    private void ApplyFirstRunState()
    {
        var firstRun = _viewModel.IsFirstRun;
        FirstRunPanel.Visibility = firstRun ? Visibility.Visible : Visibility.Collapsed;
        LoginPanel.Visibility = firstRun ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e) => _viewModel.Password = PasswordInput.Password;

    private void OnFirstRunPasswordChanged(object sender, RoutedEventArgs e) =>
        _viewModel.FirstRunPassword = FirstRunPasswordInput.Password;

    private void OnFirstRunConfirmChanged(object sender, RoutedEventArgs e) =>
        _viewModel.FirstRunConfirm = FirstRunConfirmInput.Password;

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
