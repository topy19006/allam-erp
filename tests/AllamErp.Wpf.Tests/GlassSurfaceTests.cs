using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Xml.Linq;
using AllamErp.Wpf.Controls;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// الزجاج المفروست: القيم في ملفين (فاتح/غامق) والقرار في الكود.
/// الاختبارات بتحرس أربع حاجات بيبوظوا بسهولة:
///   ١) ملف الفاتح وملف الغامق يفضلوا نفس المفاتيح — مفتاح ناقص = سطح أعمى في وضع من الاتنين.
///   ٢) النص فوق الزجاج يفضل مقروء (تباين مركّب ≥ 4.5:1) في الوضعين.
///   ٣) الضباب يفضل BlurEffect ناعم — مفيش shader مكتوب بالإيد ومفيش رقم أكبر من الميزانية.
///   ٤) لو مفيش خلفية أو الجهاز بطيء: نفس الشكل بصبغة مقفولة، مفيش اختفاء ولا تغيير في الشكل.
/// شكل القالب (الطبقات والقص) بيتحقق من الـXAML نفسه مش من عنصر متبني: الفحص لازم يبقى حتمي.
/// </summary>
public sealed class GlassThemeXamlTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace P = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Fact]
    public void Light_and_dark_glass_define_the_same_keys()
    {
        var light = Keys("Glass.xaml");
        var dark = Keys("GlassDark.xaml");

        light.Should().NotBeEmpty();
        dark.Should().BeEquivalentTo(light,
            "أي مفتاح في الفاتح لازم يكون موجود في الغامق — وإلا السطح بيقع في وضع من الاتنين");
    }

    [Fact]
    public void Every_palette_key_the_control_reads_exists_in_both_files()
    {
        var control = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Controls", "GlassSurface.cs"));
        var used = Regex.Matches(control, @"palette\[""([^""]+)""\]")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToList();

        used.Should().Contain(new[] { "GlassTintBrush", "GlassSolidTintBrush", "GlassEdgeBrush", "GlassSheenBrush", "GlassSurfaceShadow", "GlassBlurRadius" });

        var light = Keys("Glass.xaml");
        var dark = Keys("GlassDark.xaml");
        used.Where(k => !light.Contains(k) || !dark.Contains(k)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Glass.xaml", "Tokens.xaml")]
    [InlineData("GlassDark.xaml", "TokensDark.xaml")]
    public void Text_over_the_glass_stays_readable(string glassFile, string tokensFile)
    {
        var background = ParseColor(tokensFile, "AppBackgroundColor");
        var ink = ParseColor(tokensFile, "InkColor");

        // الصبغة المركّبة فوق الخلفية = اللي العين شايفاه فعليًا حوالين النص.
        foreach (var key in new[] { "GlassTintColor", "GlassSolidTintColor" })
        {
            var tint = ParseColor(glassFile, key);
            var ratio = Contrast(Composite(tint, background), ink);

            ratio.Should().BeGreaterOrEqualTo(4.5,
                $"{glassFile}:{key} فوق {tokensFile} لازم يفضل مقروء مع لون النص (التباين {ratio:0.00})");
        }
    }

    [Fact]
    public void Blur_stays_a_soft_blur_with_no_custom_shader()
    {
        foreach (var file in new[] { "Glass.xaml", "GlassDark.xaml" })
        {
            var text = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Theme", file));

            var radius = double.Parse(Value(file, "GlassBlurRadius"));
            radius.Should().BeGreaterThan(0).And.BeLessOrEqualTo(24,
                $"{file}: نصف قطر أكبر من ٢٤ بيبقى تقيل على العناصر العائمة");

            // الفحص على الاستخدام نفسه مش على ذكر اللفظ: التعليقات بتشرح الممنوع ومسموح تكتبه.
            Regex.IsMatch(text, @"ShaderEffect|Storyboard").Should().BeFalse(
                $"{file}: ممنوع shader مكتوب بالإيد وممنوع تحريك الضباب (تحريكه بيعيد رسمه كل إطار)");
        }

        var control = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Controls", "GlassSurface.cs"));
        // ممنوع shader مكتوب بالإيد وممنوع لقطة ثابتة للخلفية (الضباب حيّ، واللقطة بتتقدم مع السكرول).
        Regex.IsMatch(control, @"new\s+\w*ShaderEffect|:\s*ShaderEffect|RenderTargetBitmap\(").Should().BeFalse();
    }

    [Fact]
    public void The_control_hardcodes_no_colour()
    {
        var control = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Controls", "GlassSurface.cs"));
        Regex.Matches(control, "#[0-9A-Fa-f]{3,8}")
            .Select(m => m.Value)
            .Should().BeEmpty("كل لون في Theme/Glass*.xaml — القاعدة في المشروع كله");
    }

    [Fact]
    public void The_confirm_dialog_is_a_glass_surface()
    {
        // التوست مش هنا: وكيل الإشعارات بيستبدل التوست القديم بـNotificationCenter،
        // وزجاج الإشعارات بيتحط في PR تاني بعد ما يندمج.
        var confirm = File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views", "ConfirmDialog.xaml"));
        confirm.Should().Contain("<controls:GlassSurface", "الديالوج سطح عائم ولازم يكون زجاج");
        confirm.Should().Contain("CornerRadius=\"{StaticResource CardRadius}\"", "نفس نصف قطر الكارت — الشكل ما اتغيّرش");
        confirm.Should().NotContain("Style=\"{StaticResource Card}\"", "الكارت العادي اتشال من الديالوج");
    }

    [Fact]
    public void The_template_has_the_four_layers_and_none_of_them_takes_the_mouse()
    {
        var document = XDocument.Parse(File.ReadAllText(
            Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Theme", "Glass.xaml")));

        var template = document.Descendants(P + "ControlTemplate").Single();
        var byName = template.Descendants()
            .Where(e => (string?)e.Attribute(X + "Name") is not null)
            .ToDictionary(e => (string)e.Attribute(X + "Name")!, e => e);

        foreach (var name in new[] { "PART_Blur", "PART_Tint", "PART_Sheen", "PART_Edge" })
        {
            byName.Should().ContainKey(name);
            ((string?)byName[name].Attribute("IsHitTestVisible")).Should().Be("False",
                $"{name} طبقة رسم بس — الضغط بيروح للمحتوى");
        }

        // الطبقة اللي بترسم الضباب لازم تقرأ الفرشاة والتأثير من الكونترول، مش من قيمة ثابتة.
        ((string?)byName["PART_Blur"].Attribute("Fill")).Should().Be("{TemplateBinding BlurFill}");
        ((string?)byName["PART_Blur"].Attribute("Effect")).Should().Be("{TemplateBinding BackdropBlur}");
        ((string?)byName["PART_Tint"].Attribute("Background")).Should().Be("{TemplateBinding Tint}");
        ((string?)byName["PART_Edge"].Attribute("BorderBrush")).Should().Be("{TemplateBinding Edge}");
    }

    private static HashSet<string> Keys(string file)
    {
        var document = XDocument.Parse(File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Theme", file)));
        // الستايل مش قيمة لون — موجود في ملف الفاتح بس لأنه هو اللي الكود بيحمّله.
        return document.Root!.Elements()
            .Where(element => element.Name.LocalName != "Style")
            .Select(element => (string?)element.Attribute(X + "Key"))
            .Where(key => !string.IsNullOrEmpty(key))
            .Select(key => key!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string Value(string file, string key)
    {
        var document = XDocument.Parse(File.ReadAllText(Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Theme", file)));
        return document.Root!.Elements()
            .First(element => (string?)element.Attribute(X + "Key") == key)
            .Value.Trim();
    }

    private static System.Windows.Media.Color ParseColor(string file, string key) =>
        (System.Windows.Media.Color)ColorConverter.ConvertFromString(Value(file, key));

    private static System.Windows.Media.Color Composite(System.Windows.Media.Color top, System.Windows.Media.Color bottom)
    {
        var alpha = top.A / 255d;
        return System.Windows.Media.Color.FromRgb(
            (byte)Math.Round((top.R * alpha) + (bottom.R * (1 - alpha))),
            (byte)Math.Round((top.G * alpha) + (bottom.G * (1 - alpha))),
            (byte)Math.Round((top.B * alpha) + (bottom.B * (1 - alpha))));
    }

    private static double Contrast(System.Windows.Media.Color a, System.Windows.Media.Color b)
    {
        var high = Math.Max(Luminance(a), Luminance(b));
        var low = Math.Min(Luminance(a), Luminance(b));
        return (high + 0.05) / (low + 0.05);
    }

    private static double Luminance(System.Windows.Media.Color color)
    {
        static double Channel(byte value)
        {
            var c = value / 255d;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
    }

    internal static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf", "Theme", "Glass.xaml")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("مش لاقي جذر المشروع من " + AppContext.BaseDirectory);
    }
}

/// <summary>
/// سلوك السطح نفسه: الضباب، السقوط لسطح مقفول، والقيم الافتراضية.
/// كل الفحوص دي بتقرا خصائص الكونترول مباشرة — مش بتعتمد على إن القالب اتبنى،
/// عشان النتيجة تبقى واحدة سواء العنصر اتحط في نافذة أو لأ.
/// </summary>
public sealed class GlassSurfaceTests
{
    [Fact]
    public void Without_a_backdrop_it_falls_back_to_the_solid_tint()
    {
        UiTestThread.Run(() =>
        {
            var surface = new GlassSurface();

            surface.IsFrostedNow.Should().BeFalse("مفيش حاجة وراه يضبّها");
            Solid(surface.Tint).Should().Be(Solid(Resource("Glass", "GlassSolidTintBrush")), "الصبغة المقفولة");
            surface.Edge.Should().NotBeNull("الشكل ما بيتغيّرش: الحافة فاضلة");
            surface.SurfaceShadow.Should().NotBeNull("والظل كمان");
        });
    }

    [Fact]
    public void A_backdrop_on_a_supported_device_turns_the_frost_on()
    {
        UiTestThread.Run(() =>
        {
            var previous = GlassSurface.BlurOverride;
            try
            {
                GlassSurface.BlurOverride = true;
                var surface = new GlassSurface { Backdrop = new Border() };

                surface.FrostEligible.Should().BeTrue();
                Solid(surface.Tint).Should().Be(Solid(Resource("Glass", "GlassTintBrush")), "الصبغة الشفافة");
            }
            finally
            {
                GlassSurface.BlurOverride = previous;
            }
        });
    }

    [Fact]
    public void A_slow_device_keeps_the_shape_and_drops_only_the_blur()
    {
        UiTestThread.Run(() =>
        {
            var previous = GlassSurface.BlurOverride;
            try
            {
                GlassSurface.BlurOverride = false;
                var surface = new GlassSurface { Backdrop = new Border(), CornerRadius = new CornerRadius(11) };

                surface.FrostEligible.Should().BeFalse("Tier أقل من ٢ = مفيش ضباب");
                Solid(surface.Tint).Should().Be(Solid(Resource("Glass", "GlassSolidTintBrush")));
                surface.CornerRadius.TopLeft.Should().Be(11, "الشكل زي ما هو");
                surface.SurfaceShadow.Should().NotBeNull();
                surface.Edge.Should().NotBeNull();
            }
            finally
            {
                GlassSurface.BlurOverride = previous;
            }
        });
    }

    [Fact]
    public void The_backdrop_must_not_be_an_ancestor_of_the_surface()
    {
        UiTestThread.Run(() =>
        {
            var previous = GlassSurface.BlurOverride;
            try
            {
                GlassSurface.BlurOverride = true;
                var host = new Grid();
                var surface = new GlassSurface();
                host.Children.Add(surface);
                surface.Backdrop = host;

                surface.FrostEligible.Should().BeFalse("الضباب ساعتها هيرسم السطح جوه نفسه");
            }
            finally
            {
                GlassSurface.BlurOverride = previous;
            }
        });
    }

    [Fact]
    public void The_blur_is_a_gaussian_blur_effect_not_a_shader()
    {
        UiTestThread.Run(() =>
        {
            var surface = new GlassSurface();

            surface.BackdropBlur.Should().BeOfType<BlurEffect>();
            ((BlurEffect)surface.BackdropBlur!).KernelType.Should().Be(KernelType.Gaussian);
            ((BlurEffect)surface.BackdropBlur!).Radius.Should().Be(18, "الرقم من Theme/Glass*.xaml");
            surface.BlurFill.Should().BeOfType<VisualBrush>();
        });
    }

    private static System.Windows.Media.Color Solid(Brush? brush) =>
        brush is SolidColorBrush solid ? solid.Color : throw new InvalidOperationException("الصبغة لازم تكون SolidColorBrush");

    private static Brush Resource(string file, string key) => (Brush)Load(file)[key];

    private static ResourceDictionary Load(string name) => new()
    {
        Source = new Uri($"pack://application:,,,/AllamErp;component/Theme/{name}.xaml", UriKind.Absolute)
    };
}
