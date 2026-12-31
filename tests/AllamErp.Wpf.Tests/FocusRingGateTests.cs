using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة «التركيز بالكيبورد باين»: كل كنترول بيتنقل له بالـTab لازم يبان عليه إطار
/// بتباين ٣:١ على الأقل مع اللي وراه (WCAG 2.1 — 1.4.11 التركيز المرئي، و2.4.11 التركيز).
///
/// القياس هنا من ألوان التوكنز نفسها، بنفس طريقة docs/CONTRAST-MEASUREMENT.md (قسم «حساب
/// التوكن»)، مش من لقطة: الحلقة بتترسم فوق الكارت/الخلفية، فلو لونها شفاف بنخلطه بالخلفية
/// الأول وبعدين نقيس — ده اللي المستخدم شايفه فعلًا.
///
/// السبب إن البوابة دي موجودة: الحلقة كانت #26… بشفافية ١٥٪، وده كان بيطلع ١٫٢٣:١ في الفاتح
/// و١٫٣٠:١ في الغامق — أي حلقة موجودة في الكود وغير موجودة على الشاشة. الرقم مش بيتشاف
/// بالعين في مراجعة كود، فبيتحرس هنا.
/// </summary>
public sealed class FocusRingGateTests
{
    private static readonly string[] Surfaces =
    {
        "SurfaceColor", "Surface2Color", "Surface3Color", "AppBackgroundColor"
    };

    /// <summary>الأنماط اللي منها بيتنقل المستخدم بالـTab في شاشات الإدخال.</summary>
    private static readonly (string Name, string Marker)[] FocusableStyles =
    {
        ("PrimaryButton", "<Style x:Key=\"PrimaryButton\""),
        ("SecondaryButton", "<Style x:Key=\"SecondaryButton\""),
        ("AppTextBox", "<Style x:Key=\"AppTextBox\""),
        ("AppPasswordBox", "<Style x:Key=\"AppPasswordBox\""),
        ("AppComboBox", "<Style x:Key=\"AppComboBox\""),
        ("AppDatePicker", "<Style x:Key=\"AppDatePicker\""),
        ("TabRadio", "<Style x:Key=\"TabRadio\""),
        ("CheckBox", "<Style TargetType=\"CheckBox\">"),
        ("TabItem", "<Style TargetType=\"TabItem\">")
    };

    [Theory]
    [InlineData("Tokens.xaml")]
    [InlineData("TokensDark.xaml")]
    public void Focus_ring_has_at_least_three_to_one_against_every_surface(string themeFile)
    {
        var text = ReadTheme(themeFile);
        var ring = ColorOf(text, "FocusRingColor");

        foreach (var surfaceName in Surfaces)
        {
            var surface = ColorOf(text, surfaceName);
            var rendered = Over(ring, surface);
            var ratio = ContrastRatio(rendered, surface);

            Assert.True(ratio >= 3.0,
                $"{themeFile}: حلقة التركيز على {surfaceName} تباينها {ratio:0.00}:1 — أقل من ٣:١. "
                + "الحلقة لازم تبان على الشاشة مش تبقى في الكود بس.");
        }
    }

    [Theory]
    [InlineData("Tokens.xaml")]
    [InlineData("TokensDark.xaml")]
    public void Focus_ring_is_at_least_two_pixels(string themeFile)
    {
        var text = ReadTheme(themeFile);
        var match = Regex.Match(text, "x:Key=\"FocusRingThickness\">([0-9.]+)<");

        Assert.True(match.Success, $"{themeFile}: مفيش توكن FocusRingThickness");
        var thickness = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(thickness >= 2.0,
            $"{themeFile}: سمك حلقة التركيز {thickness}px — أقل من ٢px مش بيتشاف على خلفية غامقة.");
    }

    [Fact]
    public void Every_input_control_style_shows_a_keyboard_focus_ring()
    {
        var controls = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Theme", "Controls.xaml"));

        foreach (var (name, marker) in FocusableStyles)
        {
            var block = StyleBlock(controls, marker);

            Assert.True(block.Contains("x:Name=\"Ring\""),
                $"ستايل {name}: مفيش حلقة تركيز (Border x:Name=\"Ring\") في القالب.");
            Assert.True(
                block.Contains("IsKeyboardFocused") || block.Contains("IsKeyboardFocusWithin"),
                $"ستايل {name}: الحلقة موجودة بس مفيش تريجر بيظهرها وقت التركيز بالكيبورد.");
            Assert.True(block.Contains("FocusRingThickness"),
                $"ستايل {name}: الحلقة بتاخد سمكها من التوكن FocusRingThickness مش من رقم في الكنترول.");
        }
    }

    [Fact]
    public void Controls_without_our_template_fall_back_to_the_focus_ring_visual()
    {
        var controls = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Theme", "Controls.xaml"));

        Assert.Contains("x:Key=\"FocusRingVisual\"", controls);
        foreach (var type in new[] { "RadioButton", "Slider" })
        {
            var block = StyleBlock(controls, $"<Style TargetType=\"{type}\">");
            Assert.True(block.Contains("FocusVisualStyle"),
                $"{type} من غير قالب عندنا، فلازم ياخد FocusVisualStyle وإلا بيرجع لإطار ويندوز المنقّط.");
        }
    }

    // ===== مساعدات: نفس حساب docs/CONTRAST-MEASUREMENT.md =====

    private sealed record Rgba(double R, double G, double B, double A);

    private static string ReadTheme(string file) =>
        File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Theme", file));

    private static Rgba ColorOf(string text, string key)
    {
        var match = Regex.Match(text, "x:Key=\"" + key + "\">#([0-9A-Fa-f]{6,8})<");
        Assert.True(match.Success, $"التوكن {key} مش موجود في الثيم");

        var hex = match.Groups[1].Value;
        var alpha = hex.Length == 8 ? System.Convert.ToInt32(hex[..2], 16) / 255.0 : 1.0;
        var offset = hex.Length == 8 ? 2 : 0;

        return new Rgba(
            System.Convert.ToInt32(hex.Substring(offset, 2), 16),
            System.Convert.ToInt32(hex.Substring(offset + 2, 2), 16),
            System.Convert.ToInt32(hex.Substring(offset + 4, 2), 16),
            alpha);
    }

    /// <summary>الحلقة فوق الخلفية: الشفافية بتخلطها بالخلفية، وده اللون اللي العين شايفاه.</summary>
    private static Rgba Over(Rgba top, Rgba bottom) => new(
        top.R * top.A + bottom.R * (1 - top.A),
        top.G * top.A + bottom.G * (1 - top.A),
        top.B * top.A + bottom.B * (1 - top.A),
        1.0);

    private static double ContrastRatio(Rgba a, Rgba b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var lighter = System.Math.Max(la, lb);
        var darker = System.Math.Min(la, lb);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double Luminance(Rgba color) =>
        0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

    private static double Linear(double channel)
    {
        var c = channel / 255.0;
        return c <= 0.04045 ? c / 12.92 : System.Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    /// <summary>كتلة ستايل واحدة: من سطر الستايل لحد أول ستايل تالي.</summary>
    private static string StyleBlock(string text, string marker)
    {
        var start = text.IndexOf(marker, System.StringComparison.Ordinal);
        Assert.True(start >= 0, $"مش لاقي الستايل {marker} في Controls.xaml");

        var next = text.IndexOf("\n    <Style", start + marker.Length, System.StringComparison.Ordinal);
        return next < 0 ? text[start..] : text[start..next];
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AllamErp.sln"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + System.AppContext.BaseDirectory);
    }
}
