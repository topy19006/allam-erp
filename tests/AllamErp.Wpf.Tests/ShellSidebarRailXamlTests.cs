using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة شريط التنقل الواحد: القائمة الجانبية فيها شريط واحد (ActiveRail) بيسافر بين البنود،
/// ومفيش شريط لكل صف بيتخفي ويظهر. والحركة كلها Transform — مفيش أنيميشن Layout في الـXAML.
/// </summary>
public sealed class ShellSidebarRailXamlTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Sidebar_HasExactlyOneTravelingRail()
    {
        var document = LoadSidebarXaml();

        var rails = Named(document, "ActiveRail").ToArray();
        rails.Should().HaveCount(1, "شريط التنقل عنصر واحد بس");

        Named(document, "RowRail").Should().BeEmpty("شريط كل صف اتشال — الشريط الواحد هو اللي بيتحرك");
        Named(document, "ChildRail").Should().BeEmpty("شريط كل فرع اتشال — الشريط الواحد هو اللي بيتحرك");
    }

    [Fact]
    public void Rail_SitsInsideTheNavScroller_BesideTheItems()
    {
        var document = LoadSidebarXaml();

        var rail = Named(document, "ActiveRail").Single();
        var layer = rail.Parent;
        layer.Should().NotBeNull();
        (layer!.Attribute(Xaml + "Name")?.Value).Should().Be("NavRailLayer", "الشريط عايش في طبقة فوق البنود");

        layer.Elements(Presentation + "ItemsControl").Should().HaveCount(1, "البنود والطبقة في نفس الـGrid");

        var scroll = layer.Parent;
        scroll.Should().NotBeNull();
        (scroll!.Attribute(Xaml + "Name")?.Value).Should().Be("NavScroll", "الطبقة جوه السكرول، فبتتحرك مع المحتوى");
        scroll.Name.LocalName.Should().Be("ScrollViewer");
    }

    [Fact]
    public void Rail_MovesWithTransformsOnly()
    {
        var document = LoadSidebarXaml();
        var rail = Named(document, "ActiveRail").Single();

        var transforms = rail.Descendants()
            .Where(e => e.Name.LocalName is "ScaleTransform" or "TranslateTransform")
            .Select(e => e.Name.LocalName)
            .ToArray();

        transforms.Should().Contain("TranslateTransform", "السفر بين البنود بـTranslate");
        transforms.Should().Contain("ScaleTransform", "فرق الطول بين القسم والفرع بـScaleY");

        rail.Descendants().Where(e => e.Name.LocalName.StartsWith("DoubleAnimation", StringComparison.Ordinal))
            .Should().BeEmpty("حركة الشريط من الكود (ShellMotionSpec)، مش أنيميشن مكتوب في الـXAML");

        ((string?)rail.Attribute("Background")).Should().Be("{StaticResource SbAccentBrush}");
        ((string?)rail.Attribute("Opacity")).Should().Be("0", "بيظهر أول ما البند الحالي يتحدد");
    }

    private static System.Collections.Generic.IEnumerable<XElement> Named(XDocument document, string name) =>
        document.Descendants().Where(e => (string?)e.Attribute(Xaml + "Name") == name);

    private static XDocument LoadSidebarXaml()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "AllamErp.Wpf", "Views", "ShellSidebar.xaml");
            if (File.Exists(candidate)) return XDocument.Parse(File.ReadAllText(candidate));
        }

        throw new FileNotFoundException("مش لاقي src/AllamErp.Wpf/Views/ShellSidebar.xaml من " + AppContext.BaseDirectory);
    }
}
