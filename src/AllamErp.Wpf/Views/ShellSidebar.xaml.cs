using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.Navigation;

namespace AllamErp.Wpf.Views;

/// <summary>
/// القائمة الجانبية v3 (272px): هيدر / إجراءات سريعة / بحث / مجموعات بأقسامها / فوتر.
/// الملف ده لوحده ملك البيلد — مفيش شاشة تانية بتعدّل فيه.
/// إحساس العمق بيتعلّق من هنا مش من XAML: الـtransform الطبقي (skew + scale) بيتعمل في الكود
/// على الصف اللي تحت الماوس بس، فالـXAML مابيشوفش أي نوع 3D.
///
/// شريط التنقل: عنصر واحد (ActiveRail) بيسافر بين البنود بـTranslate + Scale — مش شريط
/// بيختفي ويظهر في كل صف. الحركة سبرينج A، والطول بيتغيّر بـScaleY عشان مفيش تحريك Layout.
/// </summary>
public partial class ShellSidebar : UserControl
{
    private ViewModels.ShellViewModel? _viewModel;
    private double _railTop = double.NaN;
    private bool _railSyncing;
    private bool _railVisible;
    private bool _railLoggedMissing;
    private DispatcherTimer? _railRetry;

    public ShellSidebar()
    {
        InitializeComponent();

        // الأحداث بترتد من الصف للشريط — بنمسكها هنا ونختار الصف من الأصل.
        AddHandler(Mouse.MouseEnterEvent, new MouseEventHandler(OnPointerEnter), true);
        AddHandler(Mouse.MouseLeaveEvent, new MouseEventHandler(OnPointerLeave), true);

        SidebarSearch.PreviewKeyDown += OnSearchKeyDown;

        DataContextChanged += (_, _) => BindViewModel();
        Loaded += (_, _) =>
        {
            BindViewModel();
            SyncRail(animate: false);
            StartRailRetry();
        };
        Unloaded += (_, _) => DetachViewModel();

        // السكرول بيحرّك المحتوى نفسه، فالشريط بيتثبّت على مكانه الجديد فورًا (مش بيلحقه بأنيميشن).
        NavScroll.ScrollChanged += (_, _) => SyncRail(animate: false);

        // أي تغيير في الليّوت (فتح/قفل قسم، طي القائمة، تغيير مقاس) — الشريط يتثبّت على البند
        // الجديد فورًا (snap). الحركة (السفر) بتحصل على تغيير الاختيار نفسه بس، وإلا الشريط
        // بيتحرك من مكانه القديم بعد ما الليّوت اتغير، وبيلاقي نفسه في المكان الغلط في اللقطة.
        LayoutUpdated += (_, _) => SyncRail(animate: false);
        SizeChanged += (_, _) => SyncRail(animate: false);

        // الطبقة نفسها بتتغيّر لما القائمة تتوسّع/تتطوى أو الشل يترسم بمقاس تاني
        // (الرسم الخارجي للقطات بيرسم ١٩٢٠ بعد ما الليّوت اتحسب على ١٠٤٤).
        NavRailLayer.SizeChanged += (_, _) =>
        {
            _railTop = double.NaN;
            SyncRail(animate: false);
        };
    }

    /// <summary>Ctrl+K من أي مكان في البرنامج بيركّز على الخانة دي (ShellWindow بينده عليها).</summary>
    public void FocusSearch()
    {
        SidebarSearch.Focus();
        SidebarSearch.SelectAll();
    }

    /// <summary>Enter بيفتح لوحة البحث، وEsc بيفضي الخانة ويرجّع الفوكس للشاشة.</summary>
    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SidebarSearch.Clear();
            FocusManager.SetFocusedElement(this, null);
            Keyboard.ClearFocus();
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter) return;

        if (DataContext is ViewModels.ShellViewModel viewModel && viewModel.SearchCommand.CanExecute(null))
            viewModel.SearchCommand.Execute(null);
        e.Handled = true;
    }

    private void OnPointerEnter(object sender, MouseEventArgs e)
    {
        if (RowOf(e.OriginalSource as DependencyObject) is { } row) Tilt3D.Depth(row, true);
    }

    private void OnPointerLeave(object sender, MouseEventArgs e)
    {
        if (RowOf(e.OriginalSource as DependencyObject) is { } row) Tilt3D.Depth(row, false);
    }

    /// <summary>
    /// الصف اللي بياخد العمق = زرار جواه مربع أيقونة ٢٦×٢٦ (صف المستوى الأول).
    /// الفروع (٢٤) وأزرار البحث والطي والفوتر مابتاخدش ميل — المواصفة بتمنع الحركة دي على العناصر الصغيرة والمتكررة.
    /// </summary>
    private static Button? RowOf(DependencyObject? source)
    {
        var node = source;
        while (node is not null && node is not ShellSidebar)
        {
            if (node is Button button) return HasIconSquare(button) ? button : null;
            node = VisualTreeHelper.GetParent(node);
        }

        return null;
    }

    private static bool HasIconSquare(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { Width: 26, Height: 26 }) return true;
            if (HasIconSquare(child)) return true;
        }

        return false;
    }

    // ===== شريط التنقل الواحد =====

    private void BindViewModel()
    {
        var next = DataContext as ViewModels.ShellViewModel;
        if (ReferenceEquals(next, _viewModel)) return;

        DetachViewModel();
        _viewModel = next;
        _railTop = double.NaN;
        if (_viewModel is null) return;

        _viewModel.PropertyChanged += OnViewModelChanged;
        Dispatcher.BeginInvoke(new Action(() => SyncRail(animate: false)), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// شبكة أمان: أول كام لحظة بعد التحميل الليّوت ممكن يكون لسه مش مستقر، والشريط ميتلاقاش.
    /// بنعيد المحاولة كل نص ثانية لحد ما يظهر (٦ محاولات بس) وبعدها بنقف.
    /// </summary>
    private void StartRailRetry()
    {
        if (_railRetry is not null) return;
        var ticks = 0;
        _railRetry = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _railRetry.Tick += (_, _) =>
        {
            ticks++;
            SyncRail(animate: false);
            if (_railVisible || ticks >= 6)
            {
                _railRetry?.Stop();
                _railRetry = null;
                Trace($"retry done ticks={ticks} visible={_railVisible}");
            }
        };
        _railRetry.Start();
    }

    private void DetachViewModel()
    {
        if (_viewModel is not null) _viewModel.PropertyChanged -= OnViewModelChanged;
        _viewModel = null;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModels.ShellViewModel.SelectedNav) or nameof(ViewModels.ShellViewModel.IsCompact))
            Dispatcher.BeginInvoke(new Action(() => SyncRail(animate: true)), DispatcherPriority.Loaded);
    }

    /// <summary>تشخيص الشريط في السجلات (RAIL|...) — بيتشال لما الشكل يتثبت.</summary>
    private static void Trace(string message) => Console.WriteLine("RAIL|" + message);

    /// <summary>بيحسب مكان البند الحالي وبيحرّك الشريط عليه. Transform وOpacity بس.</summary>
    private void SyncRail(bool animate)
    {
        if (_railSyncing) return;
        _railSyncing = true;
        try
        {
            var row = CurrentRow();
            if (row is null)
            {
                if (!_railLoggedMissing)
                {
                    _railLoggedMissing = true;
                    var found = new List<string>();
                    WalkButtons(NavRailLayer, found);
                    var current = _viewModel is null ? "no-vm" : CurrentKey();
                    Trace("no row vm=" + (_viewModel is null ? "null" : "ok") + " groups=" +
                          (_viewModel is null ? 0 : _viewModel.SidebarItems.Count) +
                          " current=" + current + " buttons=[" + string.Join(",", found.Take(8)) + "]");
                }
                ActiveRail.BeginAnimation(UIElement.OpacityProperty, null);
                ActiveRail.Opacity = 0;
                _railVisible = false;
                _railTop = double.NaN;
                return;
            }

            Point origin;
            try
            {
                origin = row.TransformToVisual(NavRailLayer).Transform(new Point(0, 0));
            }
            catch (InvalidOperationException ex)
            {
                Trace("transform failed: " + ex.GetType().Name);
                return;
            }

            var railHeight = ActiveRail.Height > 0 ? ActiveRail.Height : 18;
            var railWidth = ActiveRail.Width > 0 ? ActiveRail.Width : 3;
            var targetTop = origin.Y + (row.ActualHeight - railHeight) / 2;
            var targetScale = RailScaleFor(row);

            // مكان الشريط أفقيًا: عند حرف الصف الداخلي. الإحداثيات في مساحة الطبقة
            // — في RTL المحور X مقلوب، فحرف الصف اليمين هو bounds.Left.
            var bounds = row.TransformToVisual(NavRailLayer)
                .TransformBounds(new Rect(0, 0, row.ActualWidth, row.ActualHeight));
            var mirrored = NavRailLayer.FlowDirection == FlowDirection.RightToLeft;
            var targetLeft = mirrored ? bounds.Left + 5 : bounds.Right - railWidth - 5;

            if (double.IsNaN(_railTop) || !animate) ApplyRail(targetTop, targetScale, targetLeft, animate: false);
            else if (Math.Abs(targetTop - _railTop) > 0.5) ApplyRail(targetTop, targetScale, targetLeft, animate: true);

            if (!_railVisible)
            {
                _railVisible = true;
                // الشريط بيظهر على طول (مفيش أنيميشن شفافية) — الحركة كلها في مكانه.
                ActiveRail.BeginAnimation(UIElement.OpacityProperty, null);
                ActiveRail.Opacity = 1;
                Trace($"show id={AutomationProperties.GetAutomationId(row)} rowH={row.ActualHeight:0.#} " +
                      $"top={targetTop:0.#} left={targetLeft:0.#} scale={targetScale:0.##} mirrored={mirrored} " +
                      $"rail={ActiveRail.ActualWidth:0.#}x{ActiveRail.ActualHeight:0.#} " +
                      $"op={ActiveRail.Opacity:0.##} layer={NavRailLayer.ActualWidth:0.#}x{NavRailLayer.ActualHeight:0.#}");
            }
        }
        finally
        {
            _railSyncing = false;
        }
    }

    private void ApplyRail(double top, double scale, double left, bool animate)
    {
        _railTop = top;

        if (!animate)
        {
            RailTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            RailScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            RailTranslate.X = left;
            RailTranslate.Y = top;
            RailScale.ScaleY = scale;
            return;
        }

        RailTranslate.X = left;

        if (ShellMotionSpec.SpringEnabled)
        {
            RailTranslate.BeginAnimation(TranslateTransform.YProperty,
                ShellMotionSpec.SpringA(RailTranslate.Y, top, ShellMotionSpec.EnterMs));
            RailScale.BeginAnimation(ScaleTransform.ScaleYProperty,
                ShellMotionSpec.SpringA(RailScale.ScaleY, scale, ShellMotionSpec.EnterMs));
            return;
        }

        // الـfallback: نفس الشكل بمدد v6.
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(ShellMotionSpec.FallbackSlowMs));
        RailTranslate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(RailTranslate.Y, top, duration) { EasingFunction = ease });
        RailScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(RailScale.ScaleY, scale, duration) { EasingFunction = ease });
    }

    private double RailScaleFor(FrameworkElement row)
    {
        var railHeight = ActiveRail.Height > 0 ? ActiveRail.Height : 18;
        var isChild = AutomationProperties.GetAutomationId(row)
            .StartsWith("NavScreenButton_", StringComparison.Ordinal);
        var target = isChild ? ChildRailHeight() : railHeight;
        return Math.Max(0.1, Math.Min(1, target / railHeight));
    }

    private double ChildRailHeight() =>
        TryFindResource("SbChildRailHeight") is double value && value > 0 ? value : 13;

    /// <summary>البند المعروض دلوقتي: الشاشة اللي جوه قسم، وإلا القسم نفسه.</summary>
    private FrameworkElement? CurrentRow()
    {
        var viewModel = _viewModel;
        if (viewModel is null) return null;

        ViewModels.NavItem? current = null;

        // (١) المختصرات — الرئيسية والتنبيهات ومركز الطباعة ولوحة المالك وتقرير الربحية
        // بنودها بتتعرض في مجموعة «المختصرات» مش في SidebarItems، فلازم تتفحص الأول.
        foreach (var shortcut in viewModel.ShortcutItems)
        {
            if (shortcut.IsCurrent)
            {
                current = shortcut;
                break;
            }
        }

        // (٢) الأقسام وشاشاتها
        if (current is null)
        {
            foreach (var group in viewModel.SidebarItems)
            {
                foreach (var child in group.Children)
                {
                    if (child.IsCurrent)
                    {
                        current = child;
                        break;
                    }
                }

                if (current is not null) break;
                if (group.IsCurrent)
                {
                    current = group;
                    break;
                }
            }
        }

        return current is null ? null : FindRow(NavRailLayer, current);
    }

    /// <summary>بند الشاشة الحالية زي ما الشريط شايفه (للتشخيص).</summary>
    private string CurrentKey()
    {
        if (_viewModel is null) return "none";
        foreach (var group in _viewModel.SidebarItems)
        {
            foreach (var child in group.Children)
                if (child.IsCurrent) return "child:" + child.Key;
            if (group.IsCurrent) return "group:" + group.Key;
        }

        return "none";
    }

    private static void WalkButtons(DependencyObject root, List<string> found)
    {
        if (found.Count >= 8) return;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count && found.Count < 8; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button button)
            {
                var id = AutomationProperties.GetAutomationId(button);
                var key = button.DataContext is ViewModels.NavItem item ? item.Key : button.DataContext?.GetType().Name ?? "null";
                found.Add(id + "/" + key);
            }

            WalkButtons(child, found);
        }
    }

    /// <summary>أول زرار الـDataContext بتاعه هو البند ده (صف القسم أو صف الفرع).</summary>
    private static Button? FindRow(DependencyObject root, object item)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button button && ReferenceEquals(button.DataContext, item)) return button;
            if (FindRow(child, item) is { } found) return found;
        }

        return null;
    }
}
