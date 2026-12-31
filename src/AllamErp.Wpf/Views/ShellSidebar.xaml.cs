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
using AllamErp.Wpf.Theme;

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
    private bool _indicatorSyncing;
    private bool _indicatorVisible;
    private bool _indicatorTravelling;
    private DispatcherTimer? _railRetry;
    private Panel? _indicatorHost;
    private FrameworkElement? _indicatorRow;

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
            SyncIndicator(animate: false);
            StartRailRetry();
        };
        Unloaded += (_, _) => DetachViewModel();

        // السكرول بيحرّك المحتوى نفسه، فالشريط بيتثبّت على مكانه الجديد فورًا (مش بيلحقه بأنيميشن).
        NavScroll.ScrollChanged += (_, _) => SyncIndicator(animate: false);

        // أي تغيير في الليّوت (فتح/قفل قسم، طي القائمة، تغيير مقاس) — الشريط يتثبّت على البند
        // الجديد فورًا (snap). الحركة (السفر) بتحصل على تغيير الاختيار نفسه بس، وإلا الشريط
        // بيتحرك من مكانه القديم بعد ما الليّوت اتغير، وبيلاقي نفسه في المكان الغلط في اللقطة.
        LayoutUpdated += (_, _) => SyncIndicator(animate: false);
        SizeChanged += (_, _) => SyncIndicator(animate: false);

        // الطبقة نفسها بتتغيّر لما القائمة تتوسّع/تتطوى أو الشل يترسم بمقاس تاني
        // (الرسم الخارجي للقطات بيرسم ١٩٢٠ بعد ما الليّوت اتحسب على ١٠٤٤).
        NavRailLayer.SizeChanged += (_, _) =>
        {
            SyncIndicator(animate: false);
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
        if (_viewModel is null) return;

        _viewModel.PropertyChanged += OnViewModelChanged;
        Dispatcher.BeginInvoke(new Action(() => SyncIndicator(animate: false)), DispatcherPriority.Loaded);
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
            SyncIndicator(animate: false);
            if (_indicatorVisible || ticks >= 6)
            {
                _railRetry?.Stop();
                _railRetry = null;
                Trace($"retry done ticks={ticks} visible={_indicatorVisible}");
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
        if (e.PropertyName is not (nameof(ViewModels.ShellViewModel.SelectedNav) or nameof(ViewModels.ShellViewModel.IsCompact)))
            return;

        // السفر بيبدأ فورًا مش بعد الليّوت: أول layout pass بعد تغيير الشاشة بيثبّت المؤشر
        // على الصف الجديد، فلو استنينا الـLoaded كانت الحركة اتلغت قبل ما تبدأ.
        Trace($"nav {e.PropertyName} visible={_indicatorVisible} spring={ShellMotionSpec.SpringEnabled}");
        SyncIndicator(animate: true);
    }

    /// <summary>تشخيص الشريط في السجلات (RAIL|...) — بيتشال لما الشكل يتثبت.</summary>
    private static void Trace(string message) => Console.WriteLine("RAIL|" + message);

    /// <summary>
    /// المؤشر الواحد: عنصرين بيسافروا مع بعض بين البنود — الشريط الرفيع (ActiveRail) وخلفية
    /// البند النشط (ActivePill). الاتنين بيتنقلوا جوه صف البند الحالي نفسه (مش طبقة فوق البنود)،
    /// فالرسم مضمون في مكانه مهما اتغيّر الليّوت أو مقاس الرسم، والحركة رأسية بس — فمفيش
    /// إزاحة أفقية تتعكس في RTL.
    ///
    /// الحركة سبرينج السطح من MotionTokens (ShellMotionSpec.Spring على منحنى 520/38) —
    /// مفيش رقم حركة مكتوب في الملف ده.
    /// </summary>
    private void SyncIndicator(bool animate)
    {
        if (_indicatorSyncing) return;
        _indicatorSyncing = true;
        try
        {
            // الشل بيتفك من النافذة في الرندر خارج النافذة (Unloaded → DetachViewModel)، وبيعاد
            // استخدامه بعد كده من غير Loaded تاني، فالمؤشر بيبقى أعمى عن تغيير البند.
            // بنعيد الربط هنا عشان أي مزامنة ترجّع الاشتراك.
            if (_viewModel is null) BindViewModel();

            // الشل بيتفك من النافذة في الرندر خارج النافذة، والقائمة بتتعاد بناؤه، فالمؤشر بيفضل
            // معلّق في شجرة قديمة ومش بيترسم. بنكتشف ده كل layout pass ونعيد ضمه من جديد.
            if (!IsIndicatorUnderMe())
            {
                _indicatorHost = null;
                _indicatorRow = null;
                _indicatorVisible = false;
            }

            var row = CurrentRow();
            if (row is null)
            {
                HideIndicator();
                return;
            }

            var host = RowHost(row);
            if (host is null)
            {
                HideIndicator();
                return;
            }

            var childRow = row.ActualHeight > 0 && row.ActualHeight < 30;

            // الحركة بتبدأ من المكان اللي المؤشر واقف فيه دلوقتي — مش من مكان الصف القديم —
            // فلو المستخدم نقل ٣ شاشات ورا بعض، الحركة بتكمل من نصها لآخر مكان على طول
            // بدل ما تتراكم (كل حركة جديدة بتلغي اللي قبلها وتبدأ من القيمة المعروضة).
            var travel = 0.0;
            var moved = _indicatorVisible && _indicatorHost is not null
                        && !ReferenceEquals(_indicatorHost, host) && _indicatorRow is not null;
            if (moved) travel = OffsetBetween(_indicatorRow!, host);

            var pillFrom = moved ? travel + PillTranslate.Y : 0;
            var railFrom = moved ? travel + RailTranslate.Y : 0;

            var pillScaleFromX = 1.0;
            var pillScaleFromY = 1.0;
            if (moved)
            {
                // فرق الطول بين صف القسم (٣٨) وصف الفرع (٢٤) وفرق العرض بينهم — بيتقفل بـScale
                // عشان مفيش تحريك Layout، ونفس الشكل اللي المستخدم شايفه في الشريط.
                var oldWidth = ActivePill.ActualWidth * PillScale.ScaleX;
                var oldHeight = ActivePill.ActualHeight * PillScale.ScaleY;
                var newWidth = row.ActualWidth > 1 ? row.ActualWidth : oldWidth;
                var newHeight = row.ActualHeight > 1 ? row.ActualHeight : oldHeight;
                if (oldWidth > 1 && newWidth > 1) pillScaleFromX = ClampScale(oldWidth / newWidth);
                if (oldHeight > 1 && newHeight > 1) pillScaleFromY = ClampScale(oldHeight / newHeight);
            }

            if (!ReferenceEquals(_indicatorHost, host))
            {
                // لازم يتشال من أبوه الحالي (طبقة الـXAML أو صف قديم) قبل ما يتضاف لصف جديد.
                if (_indicatorHost is not null)
                {
                    _indicatorHost.Children.Remove(ActivePill);
                    _indicatorHost.Children.Remove(ActiveRail);
                }
                else
                {
                    if (ActivePill.Parent is Panel pillOwner) pillOwner.Children.Remove(ActivePill);
                    if (ActiveRail.Parent is Panel railOwner) railOwner.Children.Remove(ActiveRail);
                }

                // المؤشر تحت النص (ZIndex 2 في قالب الصف) وفوق خلفية التحويم (0).
                Panel.SetZIndex(ActivePill, 1);
                host.Children.Add(ActivePill);
                host.Children.Add(ActiveRail);
                _indicatorHost = host;
            }

            _indicatorRow = row;

            // الشريط على نفس مرجع الحرف اللي اتظبط في #595: في RTL «Right» هو الحرف الشمال (ناحية المحتوى).
            // نفس محاذاة وهامش RowRail/ChildRail بالحرف، عشان الشريط الواحد يقف مكانه بالظبط مش مكان تاني.
            ActiveRail.HorizontalAlignment = HorizontalAlignment.Right;
            ActiveRail.VerticalAlignment = VerticalAlignment.Center;
            ActiveRail.Margin = new Thickness(0, 0, childRow ? -13 : -7, 0);
            Grid.SetColumnSpan(ActiveRail, childRow ? 2 : 3);

            // خلفية البند بتاخد مقاس الصف نفسه بالكامل (Stretch) — مفيش إزاحة أفقية تتعكس في RTL،
            // والقائمة على اليمين زي ما هي.
            ActivePill.HorizontalAlignment = HorizontalAlignment.Stretch;
            ActivePill.VerticalAlignment = VerticalAlignment.Stretch;
            ActivePill.Margin = new Thickness(0);
            ActivePill.CornerRadius = childRow ? ChildPillRadius() : RowPillRadius();
            Grid.SetColumnSpan(ActivePill, childRow ? 2 : 3);

            var railScale = RailScaleFor(row);

            if (!_indicatorVisible || !animate || !ShellMotionSpec.SpringEnabled)
            {
                // المؤشر بيسافر دلوقتي وتغيّر الليّوت (فتح القسم اللي فيه الشاشة الجديدة مثلًا):
                // مش بنقطّع الحركة — هو جوه الصف فهيمشي معاه، والحركة بتكمل لآخرها.
                if (!animate && _indicatorTravelling) return;
                Trace($"snap visible={_indicatorVisible} animate={animate} spring={ShellMotionSpec.SpringEnabled}");
                SnapIndicator(railScale);
                return;
            }

            var travel1 = SpringTo(railFrom, 0);
            travel1.Completed += (_, _) => _indicatorTravelling = false;
            _indicatorTravelling = true;

            RailScale.BeginAnimation(ScaleTransform.ScaleYProperty, SpringTo(RailScale.ScaleY, railScale));
            RailTranslate.BeginAnimation(TranslateTransform.YProperty, travel1);
            PillTranslate.BeginAnimation(TranslateTransform.YProperty, SpringTo(pillFrom, 0));
            PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, SpringTo(pillScaleFromX, 1));
            PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, SpringTo(pillScaleFromY, 1));

            Trace($"move travel={travel:0.#} pillFrom={pillFrom:0.#} railFrom={railFrom:0.#} " +
                  $"scale={pillScaleFromX:0.##}x{pillScaleFromY:0.##} rowH={row.ActualHeight:0.#}");
        }
        catch (InvalidOperationException)
        {
            // الشجرة بتتعاد بناؤها (الرندر خارج النافذة بيفك الشل من النافذة) فالمؤشر بيتفك معاها
            // وTransformToVisual بيرمي. بنصفّر الحالة عشان أول مزامنة بعد كده تضيفه من جديد.
            _indicatorHost = null;
            _indicatorRow = null;
            _indicatorVisible = false;
        }
        finally
        {
            _indicatorSyncing = false;
        }
    }

    /// <summary>تثبيت المؤشر على البند الحالي فورًا: أول ظهور، سكرول، تغيير ليَّوت، أو حركة مقفولة.</summary>
    private void SnapIndicator(double railScale)
    {
        RailTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        RailScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        RailTranslate.Y = 0;
        RailScale.ScaleY = railScale;

        PillTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        PillTranslate.Y = 0;
        PillScale.ScaleX = 1;
        PillScale.ScaleY = 1;
        _indicatorTravelling = false;

        ActiveRail.BeginAnimation(UIElement.OpacityProperty, null);
        ActiveRail.Opacity = 1;
        ActivePill.BeginAnimation(UIElement.OpacityProperty, null);
        ActivePill.Opacity = 1;

        if (_indicatorVisible) return;
        _indicatorVisible = true;
        Trace($"show rowH={(_indicatorRow is null ? 0 : _indicatorRow.ActualHeight):0.#} " +
              $"host={(_indicatorHost?.GetType().Name ?? "null")}");
    }

    /// <summary>
    /// إعادة مزامنة المؤشر يدويًا بعد ما الشجرة تتعاد بناؤها. الرندر خارج النافذة بيحوّل الشل
    /// لحاوية تانية، وده بيعيد بناء صفوف القائمة، فالمؤشر بيتفك عن الشجرة وبيختفي من اللقطة.
    /// </summary>
    public void ResyncIndicator()
    {
        _indicatorHost = null;
        _indicatorRow = null;
        _indicatorVisible = false;
        _indicatorTravelling = false;
        SyncIndicator(animate: false);
    }

    /// <summary>هل المؤشرين لسه متصلين بشجرة السايدبار دي؟ (بيفكوا لما الصفوف تتعاد بناؤه).</summary>
    private bool IsIndicatorUnderMe() => IsUnderMe(ActiveRail) && IsUnderMe(ActivePill);

    private bool IsUnderMe(FrameworkElement element)
    {
        DependencyObject? node = element;
        for (var guard = 0; node is not null && guard < 64; guard++)
        {
            if (ReferenceEquals(node, this)) return true;
            node = VisualTreeHelper.GetParent(node) ?? (node as FrameworkElement)?.Parent as DependencyObject;
        }

        return false;
    }

    private void HideIndicator()
    {
        ActiveRail.BeginAnimation(UIElement.OpacityProperty, null);
        ActiveRail.Opacity = 0;
        ActivePill.BeginAnimation(UIElement.OpacityProperty, null);
        ActivePill.Opacity = 0;
        _indicatorVisible = false;
    }

    /// <summary>إزاحة رأسية بين عنصرين في نفس الشجرة (صفر لو الشجرة بتتعاد بناؤها).</summary>
    private static double OffsetBetween(FrameworkElement from, FrameworkElement to)
    {
        try
        {
            return from.TransformToVisual(to).Transform(new Point(0, 0)).Y;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    private static double ClampScale(double value) => Math.Max(0.5, Math.Min(2, value));

    /// <summary>حركة المؤشر: سبرينج السطح من ورقة الحركة — كل الأرقام من MotionTokens.</summary>
    private static DoubleAnimationUsingKeyFrames SpringTo(double from, double to)
    {
        var (stiffness, damping) = MotionTokens.For(SpringProfile.Surface);
        return ShellMotionSpec.Spring(from, to, MotionTokens.SurfaceMs, stiffness, damping, clamp: true);
    }

    private CornerRadius RowPillRadius() =>
        TryFindResource("SbRowRadius") is CornerRadius radius ? radius : new CornerRadius(9);

    private CornerRadius ChildPillRadius() =>
        TryFindResource("SbChildRadius") is CornerRadius radius ? radius : new CornerRadius(6);

    /// <summary>أول Grid جوه الصف — الشريط بيتضاف له فيبقى فوق خلفية الصف.</summary>
    private static Panel? RowHost(FrameworkElement row)
    {
        // بنفضّل أول Grid بياخد عرض الصف كله. البحث العميق كان بيلاقي جريد الأيقونة الأول
        // (جوّه الشيب)، فالشريط كان بيترسم على الأيقونة نفسها بدل ما يقف على حرف الصف.
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(row);
        Panel? fallback = null;
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is Grid grid && grid.ActualWidth > 0)
                {
                    if (grid.ActualWidth >= row.ActualWidth - 8) return grid;
                    fallback ??= grid;
                }

                queue.Enqueue(child);
            }
        }

        return fallback;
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
        ViewModels.NavItem? parent = null;
        if (current is null)
        {
            foreach (var group in viewModel.SidebarItems)
            {
                foreach (var child in group.Children)
                {
                    if (child.IsCurrent)
                    {
                        current = child;
                        parent = group;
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

        if (current is null) return null;

        var row = FindRow(NavRailLayer, current);
        if (IsVisibleRow(row)) return row;

        // الشاشة الحالية جوه قسم مقفول (أو القائمة مطوية): صفها مش ظاهر، فالمؤشر بيقف على
        // صف القسم نفسه بدل ما يروح لمكان مخفي أو لمكان غلط.
        if (parent is not null)
        {
            var sectionRow = FindRow(NavRailLayer, parent);
            if (IsVisibleRow(sectionRow)) return sectionRow;
        }

        return null;
    }

    /// <summary>صف ظاهر فعلًا؟ (القسم المقفول بيخفي فروعه بـVisibility.Collapsed).</summary>
    private static bool IsVisibleRow(FrameworkElement? row) => row is not null && row.IsVisible;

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

