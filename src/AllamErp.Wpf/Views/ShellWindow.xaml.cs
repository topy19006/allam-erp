using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AllamErp.Application.Abstractions;
using AllamErp.Wpf.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.Views;

public partial class ShellWindow : Window
{
    private readonly ShellViewModel _viewModel;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly Queue<string> _toastQueue = new();
    private bool _toastShowing;
    private bool _isFullScreen;
    private WindowState _stateBeforeFullScreen = WindowState.Normal;

    public ShellWindow(ShellViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.LogoutRequested += OnLogout;
        _viewModel.ToastRequested += OnToast;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            HideToast();
        };
        _viewModel.SelectedNav = _viewModel.SidebarItems[0];

        // آخر حجم وموضع قفل بيهم المستخدم — البرنامج يفتح زي ما سابه.
        AllamErp.Wpf.Services.WindowBounds.Restore(this);
        SizeChanged += (_, _) => _viewModel.IsCompact = ActualWidth < 1180;
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += (_, _) => AllamErp.Wpf.Services.WindowBounds.Save(this);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.CurrentView)) AnimateScreenIn();
    }

    /// <summary>F11 شاشة كاملة، وEsc بيخرج منها.</summary>
    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.F11)
        {
            ToggleFullScreen();
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Escape && _isFullScreen)
        {
            ToggleFullScreen();
            e.Handled = true;
        }
    }

    private void ToggleFullScreen()
    {
        if (_isFullScreen)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowState = _stateBeforeFullScreen;
            ResizeMode = ResizeMode.CanResize;
            _isFullScreen = false;
            return;
        }

        _stateBeforeFullScreen = WindowState;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Normal;
        WindowState = WindowState.Maximized;
        _isFullScreen = true;
    }

    /// <summary>Screen change: fade + 8px slide from the right, 160ms ease-out.</summary>
    private void AnimateScreenIn()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (ScreenHost.RenderTransform is not TranslateTransform slide)
        {
            slide = new TranslateTransform();
            ScreenHost.RenderTransform = slide;
        }

        if (!AllamErp.Wpf.Theme.ThemeService.AnimationsEnabled)
        {
            ScreenHost.Opacity = 1;
            slide.X = 0;
            return;
        }

        ScreenHost.Opacity = 0;
        slide.X = 8;
        ScreenHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
    }

    private void OnToast(object? sender, string message)
    {
        Dispatcher.Invoke(() =>
        {
            // طابور: الرسائل بتظهر واحدة ورا التانية بدل ما تاخد مكان بعضها.
            if (_toastShowing)
            {
                _toastQueue.Enqueue(message);
                return;
            }

            _toastShowing = true;
            ToastText.Text = message;
            ToastHost.Visibility = Visibility.Visible;
            var slide = new TranslateTransform(0, 60);
            ToastHost.RenderTransform = slide;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            ToastHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(60, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            _toastTimer.Stop();
            _toastTimer.Start();
        });
    }

    private void HideToast()
    {
        ToastHost.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180)));
        ToastHost.Visibility = Visibility.Collapsed;
        _toastShowing = false;

        if (_toastQueue.Count > 0) OnToast(this, _toastQueue.Dequeue());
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

/// <summary>Animates a Grid column width (WPF has no built-in GridLength animation).</summary>
public sealed class GridLengthAnimation : AnimationTimeline
{
    public override Type TargetPropertyType => typeof(GridLength);

    protected override Freezable CreateInstanceCore() => new GridLengthAnimation();

    public GridLength From { get; set; }
    public GridLength To { get; set; }
    public IEasingFunction? EasingFunction { get; set; }

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
    {
        var progress = animationClock.CurrentProgress ?? 0;
        if (EasingFunction is not null) progress = EasingFunction.Ease(progress);
        var from = From.Value;
        var to = To.Value;
        return new GridLength(from + (to - from) * progress, GridUnitType.Pixel);
    }
}
