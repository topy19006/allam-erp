using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// دائرة لون حقيقية جنب اسم اللون: ألوان الأقمشة والأحبار اللي في الداتا
/// (أبيض، كحلي، تركواز…) بتتحوّل للون اللي بيشوفه العامل، ولو الاسم مش معروف
/// بتظهر دائرة رمادية بحرف اللون بدل ما تختفي.
/// </summary>
public sealed class SwatchDot : Grid
{
    public static readonly DependencyProperty ColorNameProperty =
        DependencyProperty.Register(nameof(ColorName), typeof(string), typeof(SwatchDot),
            new PropertyMetadata(string.Empty, OnColorChanged));

    public static readonly DependencyProperty DiameterProperty =
        DependencyProperty.Register(nameof(Diameter), typeof(double), typeof(SwatchDot),
            new PropertyMetadata(18d, OnColorChanged));

    private readonly Border _dot = new();
    private readonly TextBlock _initial = new();

    public SwatchDot()
    {
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;

        _dot.CornerRadius = new CornerRadius(999);
        _dot.BorderThickness = new Thickness(1);
        _dot.SetResourceReference(Border.BorderBrushProperty, "BorderBrushSoft");

        _initial.FontSize = 9;
        _initial.FontWeight = FontWeights.Bold;
        _initial.HorizontalAlignment = HorizontalAlignment.Center;
        _initial.VerticalAlignment = VerticalAlignment.Center;

        Children.Add(_dot);
        Children.Add(_initial);
        Refresh();
    }

    /// <summary>اسم اللون بالعربي زي ما هو مكتوب في الأمر.</summary>
    public string ColorName
    {
        get => (string)GetValue(ColorNameProperty);
        set => SetValue(ColorNameProperty, value);
    }

    /// <summary>قطر الدائرة.</summary>
    public double Diameter
    {
        get => (double)GetValue(DiameterProperty);
        set => SetValue(DiameterProperty, value);
    }

    private static void OnColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SwatchDot)d).Refresh();

    private void Refresh()
    {
        var size = Diameter;
        Width = size;
        Height = size;
        _dot.Width = size;
        _dot.Height = size;
        _dot.CornerRadius = new CornerRadius(size / 2);

        var name = (ColorName ?? string.Empty).Trim();
        ToolTip = string.IsNullOrWhiteSpace(name) ? null : name;

        if (ColorPalette.TryResolve(name, out var color))
        {
            _dot.Background = new SolidColorBrush(color);
            _initial.Text = string.Empty;
            // الألوان الفاتحة محتاجة حرف غامق والعكس، عشان يبان في الوضعين.
            _initial.Foreground = Brushes.Transparent;
            return;
        }

        _dot.SetResourceReference(Border.BackgroundProperty, "NeutralSoftBrush");
        _initial.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");
        _initial.Text = string.IsNullOrWhiteSpace(name) ? "?" : name[..1];
    }
}

/// <summary>أسماء ألوان الأقمشة والأحبار بالعربي مع اللون الحقيقي بتاعها.</summary>
public static class ColorPalette
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ابيض"] = "#FFFFFF", ["أبيض"] = "#FFFFFF", ["white"] = "#FFFFFF", ["اوف وايت"] = "#F5F1E6",
        ["اسود"] = "#191512", ["أسود"] = "#191512", ["black"] = "#191512",
        ["احمر"] = "#C0392B", ["أحمر"] = "#C0392B", ["red"] = "#C0392B", ["نبيتي"] = "#7B1E2B",
        ["ازرق"] = "#1F5FA8", ["أزرق"] = "#1F5FA8", ["blue"] = "#1F5FA8", ["كحلي"] = "#16233F",
        ["سماوي"] = "#6FB6D9", ["تركواز"] = "#2AA7A0", ["فيروزي"] = "#2AA7A0",
        ["اخضر"] = "#2E7D5F", ["أخضر"] = "#2E7D5F", ["green"] = "#2E7D5F", ["زيتي"] = "#6B7A3A",
        ["اصفر"] = "#E3B72B", ["أصفر"] = "#E3B72B", ["yellow"] = "#E3B72B", ["ليموني"] = "#D7E04A",
        ["برتقالي"] = "#E07B2B", ["orange"] = "#E07B2B", ["خردلي"] = "#C9A227",
        ["بني"] = "#7A5230", ["brown"] = "#7A5230", ["بيج"] = "#D9C7A7", ["كريمي"] = "#F0E6D2",
        ["رمادي"] = "#8A8A8A", ["gray"] = "#8A8A8A", ["grey"] = "#8A8A8A", ["فضي"] = "#C0C0C0",
        ["بنفسجي"] = "#6B3FA0", ["purple"] = "#6B3FA0", ["موف"] = "#9B7EBD",
        ["وردي"] = "#E08AA8", ["بينك"] = "#E08AA8", ["pink"] = "#E08AA8", ["فوشيا"] = "#C2185B",
        ["ذهبي"] = "#C9A227", ["gold"] = "#C9A227", ["نحاسي"] = "#B06A3B",
        ["مطفي"] = "#4A4A4A", ["سيلفر"] = "#C0C0C0"
    };

    /// <summary>بيحوّل اسم لون عربي أو إنجليزي للون حقيقي.</summary>
    public static bool TryResolve(string? name, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(name)) return false;

        var key = name.Trim();
        foreach (var prefix in new[] { "لون", "قماش" })
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal)) key = key[prefix.Length..].Trim();
        }

        if (Map.TryGetValue(key, out var hex))
        {
            color = (Color)ColorConverter.ConvertFromString(hex);
            return true;
        }

        // أسماء مركبة زي «أزرق فاتح» أو «أحمر غامق» — بناخد أول كلمة معروفة.
        foreach (var part in key.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Map.TryGetValue(part, out var partHex)) continue;
            color = (Color)ColorConverter.ConvertFromString(partHex);
            return true;
        }

        return false;
    }

    /// <summary>اللون كنص hex — للاستخدام في التصدير والطباعة.</summary>
    public static string HexOrNeutral(string? name) =>
        TryResolve(name, out var color)
            ? "#" + color.R.ToString("X2", CultureInfo.InvariantCulture)
                   + color.G.ToString("X2", CultureInfo.InvariantCulture)
                   + color.B.ToString("X2", CultureInfo.InvariantCulture)
            : "#8A8073";
}
