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
    // الاعتماديات بتيجي بالحقن بدل الـservice locator الـstatic: الشاشة دي أول حاجة بتفتح
    // في البرنامج، وأي اعتماد على الـstatic كان بيخليها تتقفل في أي مضيف مش هو التطبيق.
    private readonly Microsoft.Extensions.DependencyInjection.IServiceScopeFactory _scopes;
    private readonly ICurrentUser _currentUser;

    public LoginWindow(LoginViewModel viewModel,
        Microsoft.Extensions.DependencyInjection.IServiceScopeFactory scopes, ICurrentUser currentUser)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _scopes = scopes;
        _currentUser = currentUser;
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

    // ===== شريط العنوان (WindowStyle=None) =====
    private void AuthTitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // دبل-كليك على الشريط بيكبّر/يرجّع زي شريط ويندوز.
        if (e.ClickCount == 2)
        {
            AuthWindowBar.ToggleMaximize(this);
            return;
        }

        AuthWindowBar.Drag(this, e);
    }

    private void CaptionMinimize_Click(object sender, RoutedEventArgs e) => AuthWindowBar.Minimize(this);

    private void CaptionMaximize_Click(object sender, RoutedEventArgs e) => AuthWindowBar.ToggleMaximize(this);

    private void CaptionClose_Click(object sender, RoutedEventArgs e) => AuthWindowBar.Close(this);

    private void OnPasswordChanged(object sender, RoutedEventArgs e) => _viewModel.Password = PasswordInput.Password;

    private void OnFirstRunPasswordChanged(object sender, RoutedEventArgs e) =>
        _viewModel.FirstRunPassword = FirstRunPasswordInput.Password;

    private void OnFirstRunConfirmChanged(object sender, RoutedEventArgs e) =>
        _viewModel.FirstRunConfirm = FirstRunConfirmInput.Password;

    private void OnActivationClick(object sender, RoutedEventArgs e)
    {
        var window = AllamErp.Wpf.Services.ScopedWindow.Open<ActivationWindow>(_scopes);
        window.Owner = this;
        window.ShowDialog();
    }

    private void OnLoggedIn(object? sender, SessionUser session)
    {
        _currentUser.SignIn(session);

        if (session.MustChangePassword)
        {
            var change = AllamErp.Wpf.Services.ScopedWindow.Open<ChangePasswordWindow>(_scopes);
            change.Owner = this;
            change.ShowDialog();
        }

        var shell = AllamErp.Wpf.Services.ScopedWindow.Open<ShellWindow>(_scopes);
        System.Windows.Application.Current.MainWindow = shell;
        shell.Show();
        Close();
    }
}
