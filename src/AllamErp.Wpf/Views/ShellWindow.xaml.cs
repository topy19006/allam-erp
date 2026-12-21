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
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(3) };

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
        SizeChanged += OnSizeChanged;
        _viewModel.SelectedNav = _viewModel.SidebarItems[0];
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.CurrentView)) AnimateScreenIn();
    }

    /// <summary>Screen change: fade + 12px slide from the right, 200ms ease-out.</summary>
    private void AnimateScreenIn()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (ScreenHost.RenderTransform is not TranslateTransform slide)
        {
            slide = new TranslateTransform();
            ScreenHost.RenderTransform = slide;
        }

        ScreenHost.Opacity = 0;
        slide.X = 12;
        ScreenHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = ActualWidth < 1180;
        if (compact == _viewModel.IsCompact) return;
        _viewModel.IsCompact = compact;

        var animation = new GridLengthAnimation
        {
            From = SidebarColumn.Width,
            To = new GridLength(compact ? 72 : 240),
            Duration = TimeSpan.FromMilliseconds(200),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        SidebarColumn.BeginAnimation(ColumnDefinition.WidthProperty, animation);

        var visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        BrandText.Visibility = visibility;
        SectionsLabel.Visibility = visibility;
        DbCard.Visibility = visibility;
    }

    private void OnToast(object? sender, string message)
    {
        Dispatcher.Invoke(() =>
        {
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
