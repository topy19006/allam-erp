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
    private bool _isFullScreen;
    private WindowState _stateBeforeFullScreen = WindowState.Normal;

    public ShellWindow(ShellViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.LogoutRequested += OnLogout;
        _viewModel.ToastRequested += OnToast;
        AllamErp.Wpf.Navigation.ShellNavigation.RegisterNotify(OnSessionAlert);
        Notifications.StackHeightChanged += OnNotificationStackHeight;
        _viewModel.Navigating += OnNavigating;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.SelectedNav = _viewModel.SidebarItems[0];

        // آخر حجم وموضع قفل بيهم المستخدم — البرنامج يفتح زي ما سابه.
        AllamErp.Wpf.Services.WindowBounds.Restore(this);
        SizeChanged += (_, _) =>
        {
            _viewModel.SetAutoCompact(ActualWidth < 1100);
            // السقف نسبة من ارتفاع النافذة: بيتغيّر مع التصغير والتكبير.
            ApplyNotificationReserve();
        };

        // نهاية قياس الإقلاع: أول لحظة الواجهة بتبقى فاضية بعد ما النافذة اتعرضت — يعني الشاشة
        // الرئيسية جاهزة للاستخدام فعلاً، مش مجرد إن النافذة اتفتحت.
        Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
            AllamErp.Wpf.Services.StartupTrace.Complete("shell")), System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        // إشعارات الجلسة: المتأخرات والأصناف اللي تحت الحد ورصيد الخزنة السالب — مرة واحدة
        // بعد ما الشل يفتح، من بيانات حقيقية (مش سيدر تصوير).
        Loaded += async (_, _) =>
        {
            if (_sessionAlertsPublished) return;
            _sessionAlertsPublished = true;
            await AllamErp.Wpf.Services.SessionAlerts.PublishAsync(App.Services);
        };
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

        // تقليل الحركة: مفيش شبح ومفيش رستر — بنوفّر اللقطة والـUpdateLayout كمان.
        if (AllamErp.Wpf.Navigation.ShellMotionSpec.ReducedMotion)
        {
            ScreenGhost.Source = null;
            ScreenGhost.Visibility = Visibility.Collapsed;
            return;
        }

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

        // التلاشي بيبدأ هنا (لحظة اللقطة) مش بعد ما الشاشة الجديدة تتبني: البناء بياخد
        // ١٠٠–٢٠٠ms، فلو استنى كان الخروج طلع ١٤٧–٢٧٥ms بدل ٩٠.
        AllamErp.Wpf.Theme.MotionEngine.FadeOutGhost(ScreenGhost);

        // قياس زمن الخروج: من لحظة اللقطة لحد ما اللقطة تختفي فعلاً (GHOST|exit=<ms>).
        TrackGhostExit();
    }

    private static System.Diagnostics.Stopwatch? _ghostClock;
    private static EventHandler? _ghostWatch;

    private void TrackGhostExit()
    {
        // أداة قياس بس: بتشتغل لما ALLAM_GHOST_TRACE يتحدد. في الاستخدام العادي مفيش
        // كتابة لوج ولا مشترك على كل تنقّل — أداة قياس مالهاش إن تأثر على اللي بتقيسه.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ALLAM_GHOST_TRACE"))) return;

        _ghostClock?.Stop();
        _ghostClock = System.Diagnostics.Stopwatch.StartNew();
        if (_ghostWatch is null)
        {
            _ghostWatch = (_, _) =>
            {
                if (_ghostClock is null) return;
                if (ScreenGhost.Opacity > 0.01 && ScreenGhost.Visibility == Visibility.Visible) return;
                Console.WriteLine($"GHOST|exit={_ghostClock.ElapsedMilliseconds}ms");
                _ghostClock = null;
                CompositionTarget.Rendering -= _ghostWatch;
                _ghostWatch = null;
            };
        }
        CompositionTarget.Rendering -= _ghostWatch;
        CompositionTarget.Rendering += _ghostWatch;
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

    /// <summary>
    /// الشل بيسيب مساحة تحت المحتوى القابل للسكرول بقدر ارتفاع ستاك الإشعارات،
    /// عشان أي زرار في آخر الشاشة مايفضلش مستخبي تحت الإشعارات.
    /// </summary>
    private double _notificationStackHeight;

    private void OnNotificationStackHeight(object? sender, double height)
    {
        _notificationStackHeight = height;
        ApplyNotificationReserve();
    }

    /// <summary>
    /// المحجوز تحت المحتوى بقدر ارتفاع الستاك، بس بسقف نسبة من **مساحة المحتوى** (بحد أدنى ١٦٠px).
    ///
    /// كان محسوب من `ActualHeight` بتاع **النافذة**، والقياس اللي بيقول «٤٤٪» كان نسبة من
    /// **المحتوى**. ٢٥٪ من النافذة أكبر من ٢٥٪ من المحتوى، فالمرجع كان غلط مش الفكرة —
    /// الحساب نفسه في `LayoutBudget.NotificationReserve` عشان يتختبر من غير WPF.
    /// </summary>
    private void ApplyNotificationReserve()
    {
        var contentHeight = Notifications.Parent is Grid host && host.RowDefinitions.Count > 2
            ? host.RowDefinitions[2].ActualHeight
            : ActualHeight;

        var budget = AllamErp.Shared.LayoutBudget.NotificationReserve(_notificationStackHeight, contentHeight);

        Notifications.MaxStackHeight = budget;

        var padding = (Thickness)FindResource("PagePadding");
        var bottom = padding.Bottom + (budget > 0d ? budget + 12d : 0d);
        var margin = new Thickness(padding.Left, padding.Top, padding.Right, bottom);
        ScreenHost.Margin = margin;
        ScreenGhost.Margin = margin;
    }

    /// <summary>
    /// نفس مسار ShellNavigation.Toast، بس النتيجة بتروح لمركز التنبيهات: الإشعارات
    /// بتتراكم في الركن بدل ما تاخد مكان بعضها، و«تراجع» بقى زر جوه التنبيه.
    /// </summary>
    private bool _sessionAlertsPublished;

    /// <summary>إشعار من حدث حقيقي: كارت في المركز، وزرّه يفتح الشاشة اللي فيها التصرف.</summary>
    private void OnSessionAlert(AllamErp.Wpf.Services.SessionAlert alert)
    {
        Dispatcher.Invoke(() =>
        {
            var screen = alert.ScreenKey;
            Notifications.Push(alert.Message, alert.Kind, alert.Title, key: alert.Key,
                actionLabel: screen is null ? null : alert.ActionLabel,
                action: screen is null ? null : () => _viewModel.NavigateCommand.Execute(screen));
        });
    }

    private void OnToast(object? sender, string message)
    {
        Dispatcher.Invoke(() =>
        {
            Action? undo = _viewModel.HasToastAction
                ? () => _viewModel.RunToastActionCommand.Execute(null)
                : null;
            var label = string.IsNullOrWhiteSpace(_viewModel.ToastActionText) ? "تراجع" : _viewModel.ToastActionText;

            Notifications.Push(message, AllamErp.Wpf.Controls.NotificationKind.Info,
                actionLabel: undo is null ? null : label, action: undo);
        });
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
