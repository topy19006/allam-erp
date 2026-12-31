using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// سطح زجاج مفروست — للعناصر العائمة بس: الشريط العائم للإجراءات الجماعية، الديالوجات، التوست.
/// ممنوع على الكروت والصفوف: دول ليهم Card في Controls.xaml.
///
/// إزاي الضباب بيشتغل من غير shader:
///   VisualBrush بياخد المنطقة اللي ورا السطح بالظبط (بإحداثيات الـBackdrop)، وBlurEffect
///   ناعم (18) بيفردها. الصبغة والحافة والظل فوقها من Theme/Glass*.xaml.
///   WPF مالوش انكسار حقيقي — ده blur + طبقة شفافة + حافة، وده كفاية بصريًا وبيرخص على الـGPU.
///
/// الحالات اللي بيرجع فيها لسطح مقفول (نفس الشكل، من غير ضباب):
///   • مفيش Backdrop (ديالوج في نافذة مستقلة مالوش حاجة وراه).
///   • الجهاز مش بيدعم تسريع كامل (RenderTier أقل من 2 — RDP أو كارت قديم).
///   • الـBackdrop هو نفسه أب للسطح (الضباب ساعتها هيرسم نفسه — لفة ممنوعة).
/// الشكل (نصف القطر والحافة والظل) ما بيتغيّرش في أي حالة من دول.
/// </summary>
public class GlassSurface : ContentControl
{
    // كسول + لكل ثريد: القاموس والستايل مالهمش affinity لثريد واحد، والاختبارات بتفتح
    // نوافذ على STA خاصة بيها. تحميلهم جوه الـstatic ctor كان بيحوّل أي مشكلة في الملف
    // لـTypeInitializationException بتوقّع كل الاختبارات من غير رسالة واضحة.
    [ThreadStatic] private static ResourceDictionary? _lightPalette;
    [ThreadStatic] private static ResourceDictionary? _darkPalette;
    [ThreadStatic] private static Style? _surfaceStyle;

    private static ResourceDictionary LightPalette => _lightPalette ??= Load("Glass");

    private static ResourceDictionary DarkPalette => _darkPalette ??= Load("GlassDark");

    /// <summary>قالب السطح نفسه — بيتحمّل من الكود عشان مفيش مضيف ينسى يضم الملف.</summary>
    private static Style SurfaceStyle => _surfaceStyle ??= LightPalette["GlassSurfaceStyle"] as Style
        ?? throw new InvalidOperationException("GlassSurfaceStyle مش موجود في Theme/Glass.xaml");

    /// <summary>تجاوز لدعم الضباب (null = حسب قدرة الجهاز). بيستخدمه الفحص واللقطات.</summary>
    public static bool? BlurOverride { get; set; }

    /// <summary>الجهاز بيرسم على كارت (Tier 2) — الضباب ساعتها رخيص. غير كده بنقفل الضباب.</summary>
    public static bool BlurSupported => BlurOverride ?? (RenderCapability.Tier >> 16) >= 2;

    private static readonly DependencyPropertyKey BlurFillKey = DependencyProperty.RegisterReadOnly(
        nameof(BlurFill), typeof(Brush), typeof(GlassSurface), new PropertyMetadata(null));

    public static readonly DependencyProperty BlurFillProperty = BlurFillKey.DependencyProperty;

    private static readonly DependencyPropertyKey BackdropBlurKey = DependencyProperty.RegisterReadOnly(
        nameof(BackdropBlur), typeof(Effect), typeof(GlassSurface), new PropertyMetadata(null));

    public static readonly DependencyProperty BackdropBlurProperty = BackdropBlurKey.DependencyProperty;

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(CornerRadius), typeof(GlassSurface),
        new PropertyMetadata(new CornerRadius(16), OnGeometryChanged));

    public static readonly DependencyProperty BackdropProperty = DependencyProperty.Register(
        nameof(Backdrop), typeof(Visual), typeof(GlassSurface), new PropertyMetadata(null, OnBackdropChanged));

    public static readonly DependencyProperty FrostedProperty = DependencyProperty.Register(
        nameof(Frosted), typeof(bool), typeof(GlassSurface), new PropertyMetadata(true, OnBackdropChanged));

    public static readonly DependencyProperty BlurRadiusProperty = DependencyProperty.Register(
        nameof(BlurRadius), typeof(double), typeof(GlassSurface),
        new PropertyMetadata(18d, OnBlurRadiusChanged));

    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(
        nameof(Tint), typeof(Brush), typeof(GlassSurface), new PropertyMetadata(null));

    public static readonly DependencyProperty EdgeProperty = DependencyProperty.Register(
        nameof(Edge), typeof(Brush), typeof(GlassSurface), new PropertyMetadata(null));

    public static readonly DependencyProperty SheenProperty = DependencyProperty.Register(
        nameof(Sheen), typeof(Brush), typeof(GlassSurface), new PropertyMetadata(null));

    public static readonly DependencyProperty SurfaceShadowProperty = DependencyProperty.Register(
        nameof(SurfaceShadow), typeof(Effect), typeof(GlassSurface), new PropertyMetadata(null));

    private readonly VisualBrush _backdropBrush;
    private readonly BlurEffect _blurEffect;
    private readonly DispatcherTimer _tracker;

    private Grid? _clipHost;
    private Rectangle? _blurRect;
    private Brush? _tintFrosted;
    private Brush? _tintSolid;
    private Rect _lastRect = Rect.Empty;
    private bool _hooked;

    public GlassSurface()
    {
        _backdropBrush = new VisualBrush
        {
            Stretch = Stretch.Fill,
            ViewboxUnits = BrushMappingMode.Absolute,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Top,
            Viewbox = new Rect(0, 0, 1, 1)
        };

        // Performance مش HighQuality: سطح عائم صغير، والفرق مش بيبان — والسرعة بتفرق.
        _blurEffect = new BlurEffect
        {
            KernelType = KernelType.Gaussian,
            RenderingBias = RenderingBias.Performance,
            Radius = 18
        };

        SetValue(BlurFillKey, _backdropBrush);
        SetValue(BackdropBlurKey, _blurEffect);

        Style = SurfaceStyle;
        ApplyPalette();

        // الحركة بتغيّر RenderTransform ومابتغيّرش الـlayout، فمفيش حدث بيقول لنا
        // إن السطح اتحرك. مؤقت ١٠٠ms بيعيد حساب المنطقة، ولو مفيش تغيير بيخرج فورًا
        // (فالسطح الثابت مش بيعيد رسم الضباب كل شوية).
        _tracker = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(100) };
        _tracker.Tick += (_, _) => Sync();

        Sync();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += (_, _) =>
        {
            UpdateClip();
            Sync();
        };
    }

    /// <summary>ضباب اللي ورا السطح. لو null = سطح مقفول بنفس الشكل.</summary>
    public Visual? Backdrop
    {
        get => (Visual?)GetValue(BackdropProperty);
        set => SetValue(BackdropProperty, value);
    }

    /// <summary>false = اقفل الضباب واقعد على الصبغة المقفولة (للعناصر اللي عايزة سطح صريح).</summary>
    public bool Frosted
    {
        get => (bool)GetValue(FrostedProperty);
        set => SetValue(FrostedProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public double BlurRadius
    {
        get => (double)GetValue(BlurRadiusProperty);
        set => SetValue(BlurRadiusProperty, value);
    }

    public Brush? Tint
    {
        get => (Brush?)GetValue(TintProperty);
        set => SetValue(TintProperty, value);
    }

    public Brush? Edge
    {
        get => (Brush?)GetValue(EdgeProperty);
        set => SetValue(EdgeProperty, value);
    }

    public Brush? Sheen
    {
        get => (Brush?)GetValue(SheenProperty);
        set => SetValue(SheenProperty, value);
    }

    public Effect? SurfaceShadow
    {
        get => (Effect?)GetValue(SurfaceShadowProperty);
        set => SetValue(SurfaceShadowProperty, value);
    }

    /// <summary>الفرشاة اللي القالب بيرسمها كطبقة ضباب (VisualBrush على الـBackdrop).</summary>
    public Brush? BlurFill => (Brush?)GetValue(BlurFillProperty);

    /// <summary>تأثير الضباب نفسه — عشان الفحص يتأكد إنه BlurEffect ناعم مش تأثير مكتوب بالإيد.</summary>
    public Effect? BackdropBlur => (Effect?)GetValue(BackdropBlurProperty);

    /// <summary>هل السطح دلوقتي بيعرض ضباب حقيقي (مش صبغة مقفولة)؟</summary>
    public bool IsFrostedNow => _blurRect is not null && _blurRect.Visibility == Visibility.Visible;

    /// <summary>
    /// قرار الضباب قبل أي إحداثيات: عنده خلفية، والضباب مسموح على الجهاز، والخلفية مش أب للسطح.
    /// الفحص بيستخدمها عشان يختبر القرار من غير نافذة حقيقية.
    /// </summary>
    internal bool FrostEligible =>
        Frosted && Backdrop is not null && BlurSupported && !IsInside(Backdrop);

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        _clipHost = GetTemplateChild("PART_ClipHost") as Grid;
        _blurRect = GetTemplateChild("PART_Blur") as Rectangle;

        UpdateBlurInset();
        UpdateClip();
        Sync();
    }

    private static ResourceDictionary Load(string name)
    {
        var dictionary = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/AllamErp;component/Theme/{name}.xaml", UriKind.Absolute)
        };

        return dictionary;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_hooked)
        {
            ThemeService.Changed += OnThemeChanged;
            _hooked = true;
        }

        UpdateClip();
        Sync();
        _tracker.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _tracker.Stop();
        if (!_hooked) return;
        ThemeService.Changed -= OnThemeChanged;
        _hooked = false;
    }

    private void OnThemeChanged(bool dark)
    {
        // السطح ممكن يكون اتعمل على ثريد تاني (الاختبارات بتفتح نوافذ على STA خاص بيها).
        // تعديل خصائص عنصر من ثريد مش بتاعه بيرمي، فبنرجّع الشغل لـdispatcher بتاعه.
        if (!Dispatcher.CheckAccess())
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(() => { ApplyPalette(); Sync(); }));
            return;
        }

        ApplyPalette();
        Sync();
    }

    /// <summary>كل ألوان السطح من ملف الوضع الحالي — مفيش لون مكتوب في الكود.</summary>
    private void ApplyPalette()
    {
        var palette = IsDarkTheme() ? DarkPalette : LightPalette;

        _tintFrosted = (Brush)palette["GlassTintBrush"];
        _tintSolid = (Brush)palette["GlassSolidTintBrush"];
        Edge = (Brush)palette["GlassEdgeBrush"];
        Sheen = (Brush)palette["GlassSheenBrush"];
        SurfaceShadow = (Effect)palette["GlassSurfaceShadow"];
        BlurRadius = (double)palette["GlassBlurRadius"];
        Tint = _tintFrosted;
    }

    /// <summary>
    /// الوضع الحالي. بنسأل ThemeService الأول، وبعدين بنقيس لون الخلفية نفسه:
    /// فيه مضيفين (أداة اللقطات مثلًا) بيبدّلوا ملف التوكنز على طول من غير ما يمرّوا على
    /// ThemeService، فـIsDark بيفضل false والسطح كان بيطلع فاتح في الوضع الغامق.
    /// </summary>
    private bool IsDarkTheme()
    {
        if (ThemeService.IsDark) return true;

        if (TryFindResource("AppBackgroundColor") is Color background)
        {
            var luminance = (0.2126 * background.R) + (0.7152 * background.G) + (0.0722 * background.B);
            return luminance < 128;
        }

        return false;
    }

    private static void OnBackdropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var surface = (GlassSurface)d;
        // خلفية جديدة = منطقة جديدة، حتى لو نفس الإحداثيات.
        surface._lastRect = Rect.Empty;
        surface.Sync();
    }

    private static void OnGeometryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var surface = (GlassSurface)d;
        surface.UpdateClip();
        surface.Sync();
    }

    private static void OnBlurRadiusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var surface = (GlassSurface)d;
        surface._blurEffect.Radius = (double)e.NewValue;
        surface.UpdateBlurInset();
        surface.Sync();
    }

    /// <summary>مستطيل الضباب أكبر من السطح بـ٢×نصف القطر من كل ناحية — عشان حواف التلاشي تقع برّه القص.</summary>
    private void UpdateBlurInset()
    {
        if (_blurRect is null) return;
        var inset = Math.Max(0, BlurRadius) * 2;
        _blurRect.Margin = new Thickness(-inset);
    }

    private void UpdateClip()
    {
        if (_clipHost is null) return;

        var radius = Math.Max(
            Math.Max(CornerRadius.TopLeft, CornerRadius.TopRight),
            Math.Max(CornerRadius.BottomLeft, CornerRadius.BottomRight));

        _clipHost.Clip = ActualWidth > 0 && ActualHeight > 0
            ? new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), radius, radius)
            : null;
    }

    /// <summary>بيزامن منطقة الضباب مع مكان السطح الحالي جوه الـBackdrop.</summary>
    private void Sync()
    {
        var backdrop = Backdrop;
        var live = FrostEligible && backdrop is not null;

        // الصبغة بتتحدد حتى لو القالب لسه ماتعمّلش — السطح بيبان صح من أول لحظة.
        Tint = live ? _tintFrosted : _tintSolid;

        if (_blurRect is null) return;
        _blurRect.Visibility = live ? Visibility.Visible : Visibility.Collapsed;

        if (!live || ActualWidth < 1 || ActualHeight < 1) return;

        GeneralTransform transform;
        try
        {
            transform = TransformToVisual(backdrop!);
        }
        catch (InvalidOperationException)
        {
            // الـBackdrop في شجرة تانية (نافذة تانية) — مفيش إحداثيات مشتركة، فسطح مقفول.
            Tint = _tintSolid;
            _blurRect.Visibility = Visibility.Collapsed;
            return;
        }

        var origin = transform.Transform(new Point(0, 0));
        var inset = Math.Max(0, BlurRadius) * 2;
        var rect = new Rect(origin.X - inset, origin.Y - inset, ActualWidth + (2 * inset), ActualHeight + (2 * inset));

        if (rect == _lastRect) return;
        _lastRect = rect;

        _backdropBrush.Visual = backdrop;
        _backdropBrush.Viewbox = rect;
    }

    /// <summary>هل الـBackdrop أب للسطح؟ الضباب ساعتها هيرسم السطح جوه نفسه.</summary>
    private bool IsInside(Visual backdrop)
    {
        DependencyObject? node = this;
        while (node is not null)
        {
            if (ReferenceEquals(node, backdrop)) return true;
            node = VisualTreeHelper.GetParent(node);
        }

        return false;
    }
}
