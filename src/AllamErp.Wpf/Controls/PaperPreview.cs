using AllamErp.Wpf.Formatting;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>مقاس الورقة في المعاينة.</summary>
public enum PaperSizeKind
{
    /// <summary>A4 طولي — ٧٩٤×١١٢٣ بكسل منطقي.</summary>
    A4Portrait,

    /// <summary>A4 عرضي — للمصفوفات العريضة.</summary>
    A4Landscape,

    /// <summary>إيصال حراري ٨٠ مم — ٣٠٢ بكسل منطقي عرض.</summary>
    Thermal80
}

/// <summary>
/// معاينة ورق حقيقية جوه الشاشة قبل الطباعة: الورقة بنفس مقاسها الحقيقي
/// (A4 أو ٨٠ مم)، وبتتكبر وتتصغر من ٥٠٪ لـ٢٠٠٪ أو تتظبط على قد الشاشة.
/// المحتوى بيتحط جوه <see cref="PaperContent"/>، فالورقة بتبان زي ما هتطلع من الطابعة.
/// </summary>
public sealed class PaperPreview : Border
{
    public static readonly DependencyProperty PaperProperty =
        DependencyProperty.Register(nameof(Paper), typeof(PaperSizeKind), typeof(PaperPreview),
            new PropertyMetadata(PaperSizeKind.A4Portrait, OnPaperChanged));

    public static readonly DependencyProperty ZoomProperty =
        DependencyProperty.Register(nameof(Zoom), typeof(double), typeof(PaperPreview),
            new PropertyMetadata(0.8, OnZoomChanged, CoerceZoom));

    public static readonly DependencyProperty PaperContentProperty =
        DependencyProperty.Register(nameof(PaperContent), typeof(object), typeof(PaperPreview),
            new PropertyMetadata(null, OnContentChanged));

    public static readonly DependencyProperty CaptionProperty =
        DependencyProperty.Register(nameof(Caption), typeof(string), typeof(PaperPreview),
            new PropertyMetadata("معاينة قبل الطباعة", OnContentChanged));

    private readonly Border _paper;
    private readonly ContentPresenter _presenter;
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _zoomLabel;
    private readonly TextBlock _caption;
    private readonly ScaleTransform _scale = new(0.8, 0.8);
    private bool _fitRequested;

    public PaperPreview()
    {
        CornerRadius = new CornerRadius(14);
        Padding = new Thickness(12);
        SetResourceReference(BackgroundProperty, "Surface2Brush");
        SetResourceReference(BorderBrushProperty, "BorderBrushSofter");
        BorderThickness = new Thickness(1);

        _caption = new TextBlock
        {
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Right
        };
        _caption.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");

        _zoomLabel = new TextBlock
        {
            Text = "80%",
            FontSize = 11,
            MinWidth = 44,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _zoomLabel.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");

        var zoomOut = SmallButton("\uE738", "تصغير المعاينة");
        zoomOut.Click += (_, _) => Zoom = Math.Max(0.5, Math.Round(Zoom - 0.1, 2));
        var zoomIn = SmallButton("\uE710", "تكبير المعاينة");
        zoomIn.Click += (_, _) => Zoom = Math.Min(2, Math.Round(Zoom + 0.1, 2));
        var fit = new Button { Content = "ملاءمة", Height = 26, Padding = new Thickness(10, 0, 10, 0) };
        if (System.Windows.Application.Current?.TryFindResource("SecondaryButton") is Style buttonStyle)
            fit.Style = buttonStyle;
        fit.FontSize = 11;
        fit.Click += (_, _) =>
        {
            _fitRequested = true;
            ApplyZoom();
        };

        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        tools.Children.Add(zoomOut);
        tools.Children.Add(_zoomLabel);
        tools.Children.Add(zoomIn);
        tools.Children.Add(fit);

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(tools, Dock.Left);
        header.Children.Add(tools);
        header.Children.Add(_caption);

        _presenter = new ContentPresenter();

        _paper = new Border
        {
            Background = Brushes.Transparent,
            LayoutTransform = _scale,
            Child = _presenter
        };
        // الورقة بتفضل بيضا في الوضعين (DESIGN-V3-SCREENS §4.5): دي ورقة A4 فعلية بتتطبع.
        _paper.SetResourceReference(BackgroundProperty, "PrintPaperBrush");
        _paper.SetResourceReference(BorderBrushProperty, "BorderBrushSoft");
        _paper.BorderThickness = new Thickness(1);
        _paper.Effect = System.Windows.Application.Current?.TryFindResource("CardShadow") as System.Windows.Media.Effects.Effect;

        var host = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        host.Children.Add(_paper);

        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = host
        };

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(_scroll);
        Child = root;

        ApplyPaper();
        ApplyZoom();
    }

    /// <summary>مقاس الورقة.</summary>
    public PaperSizeKind Paper
    {
        get => (PaperSizeKind)GetValue(PaperProperty);
        set => SetValue(PaperProperty, value);
    }

    /// <summary>التكبير من ٠.٥ لـ٢.</summary>
    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    /// <summary>محتوى الورقة (الشاشة اللي هتتطبع).</summary>
    public object? PaperContent
    {
        get => GetValue(PaperContentProperty);
        set => SetValue(PaperContentProperty, value);
    }

    /// <summary>سطر صغير فوق المعاينة بيقول الورقة مقاسها إيه.</summary>
    public string Caption
    {
        get => (string)GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    /// <summary>مقاس الورقة بالبكسل المنطقي (٩٦ نقطة/بوصة).</summary>
    public (double Width, double MinHeight) PaperSize => Paper switch
    {
        PaperSizeKind.A4Landscape => (1123, 794),
        // ٦٢٠ كانت بتسيب نص الإيصال ورق فاضي — الإيصال بيطول لو محتواه أطول.
        PaperSizeKind.Thermal80 => (302, 380),
        _ => (794, 1123)
    };

    private static object CoerceZoom(DependencyObject d, object value) =>
        Math.Clamp((double)value, 0.5, 2.0);

    private static void OnZoomChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((PaperPreview)d).ApplyZoom();

    private static void OnPaperChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var preview = (PaperPreview)d;
        preview.ApplyPaper();
        preview.ApplyZoom();
    }

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((PaperPreview)d).Refresh();

    private void Refresh()
    {
        _presenter.Content = PaperContent;
        _caption.Text = $"{Caption} · {PaperLabel(Paper)}";
    }

    private void ApplyPaper()
    {
        var (width, minHeight) = PaperSize;
        _paper.Width = width;
        _paper.MinHeight = minHeight;
        Refresh();
    }

    private static string PaperLabel(PaperSizeKind paper) => paper switch
    {
        PaperSizeKind.A4Landscape => "A4 عرضي 297×210 مم",
        PaperSizeKind.Thermal80 => "إيصال حراري 80 مم",
        _ => "A4 طولي 210×297 مم"
    };

    private void ApplyZoom()
    {
        var zoom = _fitRequested ? FitZoom() : Zoom;
        _fitRequested = false;
        _scale.ScaleX = zoom;
        _scale.ScaleY = zoom;
        _zoomLabel.Text = ArFormat.Percent((decimal)Math.Round(zoom * 100), "N0");
    }

    private double FitZoom()
    {
        var available = _scroll.ViewportWidth - 8;
        if (available <= 0) available = ActualWidth - 40;
        if (available <= 0) return Zoom;
        return Math.Clamp(Math.Round(available / PaperSize.Width, 2), 0.5, 2.0);
    }

    private static Button SmallButton(string glyph, string tip)
    {
        var button = new Button
        {
            Content = glyph,
            Width = 26,
            Height = 26,
            Margin = new Thickness(0, 0, 4, 0),
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 11,
            ToolTip = tip
        };
        if (System.Windows.Application.Current?.TryFindResource("SecondaryButton") is Style style)
            button.Style = style;
        return button;
    }
}
