using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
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
        _viewModel.Navigating += OnNavigating;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            HideToast();
        };
        _viewModel.SelectedNav = _viewModel.SidebarItems[0];

        // آخر حجم وموضع قفل بيهم المستخدم — البرنامج يفتح زي ما سابه.
        AllamErp.Wpf.Services.WindowBounds.Restore(this);
        SizeChanged += (_, _) => _viewModel.SetAutoCompact(ActualWidth < 1100);

        // نهاية قياس الإقلاع: أول لحظة الواجهة بتبقى فاضية بعد ما النافذة اتعرضت — يعني الشاشة
        // الرئيسية جاهزة للاستخدام فعلاً، مش مجرد إن النافذة اتفتحت.
        Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
            AllamErp.Wpf.Services.StartupTrace.Complete("shell")), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += (_, _) => AllamErp.Wpf.Services.WindowBounds.Save(this);
    }

    private double _lastSidebarWidth = 248;

    /// <summary>لوحة أوامر Ctrl+K — نفس مسار التنقل اللي القائمة الفرعية بتستخدمه.</summary>
    private void OpenCommandPalette()
    {
        var palette = new CommandPaletteWindow(_viewModel.SidebarItems) { Owner = this };
        if (palette.ShowDialog() == true && !string.IsNullOrWhiteSpace(palette.SelectedKey))
            _viewModel.NavigateCommand.Execute(palette.SelectedKey);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.CurrentHost)) AnimateScreenIn();
        else if (e.PropertyName == nameof(ShellViewModel.SidebarWidthValue)) AnimateSidebarWidth();
    }

    /// <summary>فرد/طي القائمة في ٢٤٠ms — العرض بس هو اللي بيتحرك، والمحتوى بياخد المساحة في نفس اللحظة.</summary>
    private void AnimateSidebarWidth()
    {
        var target = _viewModel.SidebarWidthValue;
        AllamErp.Wpf.Theme.MotionEngine.AnimateSidebar(Sidebar, _lastSidebarWidth, target);
        _lastSidebarWidth = target;
    }

    /// <summary>F11 شاشة كاملة، وEsc بيخرج منها.</summary>
    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.F11)
        {
            ToggleFullScreen();
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.K && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            // Ctrl+K بيركّز على خانة البحث في القائمة الجانبية (الوعد المكتوب على الخانة).
            // لو القائمة مطوية بنفتحها الأول، وبعدها الفوكس على الخانة.
            if (_viewModel.IsCompact) _viewModel.ToggleSidebarCommand.Execute(null);
            Sidebar.FocusSearch();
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

    /// <summary>
    /// قبل ما المحتوى يتغيّر: لقطة من الشاشة الحالية بحجمها الحقيقي.
    /// الـlayout لازم يكون خلص قبل الرندر، وإلا اللقطة بتطلع فاضية (وميض أبيض في نص الانتقال).
    /// </summary>
    private void OnNavigating()
    {
        // أي انتقال شغّال بيتقفل الأول، عشان اللقطة تاخد الشاشة كاملة مش نص شفافة.
        AllamErp.Wpf.Navigation.ShellTransition.Finish();

        if (ScreenHost.ActualWidth < 1 || ScreenHost.ActualHeight < 1)
        {
            ScreenGhost.Source = null;
            ScreenGhost.Visibility = Visibility.Collapsed;
            return;
        }

        // الـlayout بيتحسب قبل الرندر — من غير السطر ده اللقطة بتيجي فاضية أول مرة.
        ScreenHost.UpdateLayout();

        var width = (int)Math.Ceiling(ScreenHost.ActualWidth);
        var height = (int)Math.Ceiling(ScreenHost.ActualHeight);
        if (width < 1 || height < 1) return;

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(ScreenHost);
        bitmap.Freeze();

        ScreenGhost.Source = bitmap;
        ScreenGhost.Opacity = 1;
        ScreenGhost.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// انتقال الشاشة v7 «ملموس»: القديمة صورة بتختفي ٩٠ms، والجديدة بتدخل سبرينج A
    /// ٢٦٠ms بإزاحة ١٢px. الأرقام والـfallback في Navigation/ShellMotionSpec،
    /// والتنفيذ في Navigation/ShellTransition — MotionEngine مالوش علاقة بالانتقال هنا.
    /// </summary>
    private void AnimateScreenIn()
    {
        AllamErp.Wpf.Navigation.ShellTransition.Run(ScreenHost, ScreenGhost);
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
            ToastHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(AllamErp.Wpf.Theme.MotionEngine.ToastIn)) { EasingFunction = ease });
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(60, 0, TimeSpan.FromMilliseconds(AllamErp.Wpf.Theme.MotionEngine.ToastIn)) { EasingFunction = ease });
            _toastTimer.Stop();
            _toastTimer.Start();
        });
    }

    private void HideToast()
    {
        ToastHost.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(AllamErp.Wpf.Theme.MotionEngine.ToastOut)));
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
    /// <summary>قائمة «...» في الهيدر: بفتح الـContextMenu على الزر نفسه.</summary>
    private void OnMoreActionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.ContextMenu is not null)
        {
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            button.ContextMenu.IsOpen = true;
        }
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
