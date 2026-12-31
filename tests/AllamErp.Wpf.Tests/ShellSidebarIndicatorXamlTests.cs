using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة مؤشر التنقل الواحد (v2.1.0): القائمة الجانبية فيها **عنصر واحد** بيحمل خلفية البند
/// النشط (ActivePill) وبيتنقل بين البنود — مش خلفية في كل صف بتختفي وتظهر (قفزة).
///
/// الاختبار بيقرا XAML الشريط والكود اللي بيحرّكه من الشجرة المصدرية، وبيتحقق من:
///  ١) مفيش خلفية نشطة في أي DataTemplate (ChildPill اتشال).
///  ٢) المؤشر الواحد موجود مرة واحدة، جوه طبقة البنود، وStretch — فالـRTL مابيحركش مكانه.
///  ٣) حركته من الـTransform بس، ومفيش أنيميشن مكتوب في الـXAML.
///  ٤) النص فوقه (ZIndex 2) عشان مايتغطاش.
///  ٥) الحركة في الكود بتيجي من MotionTokens — مفيش رقم مدة مكتوب بإيد.
/// </summary>
public sealed class ShellSidebarIndicatorXamlTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Sidebar_HasExactlyOneActivePill_AndNoPerRowActiveBackground()
    {
        var document = LoadXaml();

        Named(document, "ActivePill").Should().HaveCount(1, "خلفية البند النشط عنصر واحد بس بيتحرك");
        Named(document, "ChildPill").Should().BeEmpty("خلفية كل فرع اتشالت — العنصر الواحد هو اللي بيتحرك");

        // أي خلفية بلون البند النشط جوه DataTemplate = خلفية لكل صف (قفزة) مش مؤشر واحد.
        var perRow = document.Descendants(Presentation + "DataTemplate")
            .SelectMany(template => template.Descendants())
            .Where(element => ((string?)element.Attribute("Background"))?
                .Contains("SidebarActiveBrush", StringComparison.Ordinal) == true)
            .Select(element => element.Name.LocalName)
            .ToArray();

        perRow.Should().BeEmpty("مفيش خلفية نشطة متكررة في القوالب: " + string.Join(",", perRow));
    }

    [Fact]
    public void ActivePill_LivesInTheNavLayer_BeforeTheItems()
    {
        var document = LoadXaml();
        var pill = Named(document, "ActivePill").Single();

        var layer = pill.Parent;
        layer.Should().NotBeNull();
        ((string?)layer!.Attribute(Xaml + "Name")).Should().Be("NavRailLayer", "المؤشر عايش في طبقة البنود");

        var siblings = layer.Elements().ToArray();
        siblings[0].Should().BeSameAs(pill, "المؤشر أول عنصر في الطبقة — بيتحط ورا البنود مش فوقيهم");
        siblings.Count(e => e.Name.LocalName == "ItemsControl").Should().Be(1);
    }

    [Fact]
    public void ActivePill_TakesItsSizeFromTheRow_SoRtlCannotShiftIt()
    {
        var pill = Named(LoadXaml(), "ActivePill").Single();

        ((string?)pill.Attribute("HorizontalAlignment")).Should().Be("Stretch",
            "العرض من الصف نفسه — مفيش إزاحة أفقية تتعكس في RTL");
        ((string?)pill.Attribute("VerticalAlignment")).Should().Be("Stretch", "الطول من الصف نفسه");
        ((string?)pill.Attribute("Margin")).Should().Be("0", "من غير هوامش أفقية");
        ((string?)pill.Attribute("IsHitTestVisible")).Should().Be("False", "المؤشر مابيمنعش الضغط");
        ((string?)pill.Attribute("Opacity")).Should().Be("0", "بيظهر أول ما البند الحالي يتحدد");
        ((string?)pill.Attribute("Background")).Should().Be("{DynamicResource SidebarActiveBrush}",
            "نفس لون البند النشط من الثيم");
    }

    [Fact]
    public void ActivePill_MovesWithTransformsOnly()
    {
        var pill = Named(LoadXaml(), "ActivePill").Single();

        var transforms = pill.Descendants()
            .Where(e => e.Name.LocalName is "ScaleTransform" or "TranslateTransform")
            .Select(e => e.Name.LocalName)
            .ToArray();

        transforms.Should().Contain("TranslateTransform", "السفر بين البنود بـTranslate");
        transforms.Should().Contain("ScaleTransform", "فرق الطول/العرض بين صف القسم وصف الفرع بـScale");

        pill.Descendants().Where(e => e.Name.LocalName.StartsWith("DoubleAnimation", StringComparison.Ordinal))
            .Should().BeEmpty("حركة المؤشر من الكود (MotionTokens)، مش أنيميشن مكتوب في الـXAML");
    }

    [Fact]
    public void RowText_RendersAboveThePill()
    {
        var document = LoadXaml();

        // قوالب صفوف البنود بس (خلفية التحويم بـSbRowRadius/SbChildRadius) — مش أزرار البحث والطي.
        var templates = document.Descendants(Presentation + "ControlTemplate")
            .Where(template => Named(template, "Fill").Any(fill =>
                ((string?)fill.Attribute("CornerRadius")) is "{StaticResource SbRowRadius}" or "{StaticResource SbChildRadius}"))
            .ToArray();

        templates.Should().HaveCount(2, "قالب صف القسم وقالب صف الفرع");

        foreach (var template in templates)
        {
            var presenter = template.Descendants(Presentation + "ContentPresenter").FirstOrDefault();
            presenter.Should().NotBeNull();
            ((string?)presenter!.Attribute("Panel.ZIndex")).Should().Be("2",
                "النص لازم يترسم فوق المؤشر (ZIndex 1)");
        }
    }

    [Fact]
    public void IndicatorMotion_ComesFromMotionTokens()
    {
        var code = LoadCodeBehind();

        code.Should().Contain("MotionTokens.For(SpringProfile.Surface)", "السبرينج من ورقة الحركة");
        code.Should().Contain("MotionTokens.SurfaceMs", "المدة من ورقة الحركة");
        code.Should().NotContain("FromMilliseconds(260", "مفيش مدة سبرينج مكتوبة بإيد");
        code.Should().Contain("SyncIndicator(", "الدالة اللي بتحرّك المؤشرين مع بعض");
        code.Should().Contain("IsVisibleRow(", "البند اللي جوه قسم مقفول بيقف على صف القسم");
    }

    private static System.Collections.Generic.IEnumerable<XElement> Named(XContainer root, string name) =>
        root.Descendants().Where(e => (string?)e.Attribute(Xaml + "Name") == name);

    private static XDocument LoadXaml() => XDocument.Parse(File.ReadAllText(FindSource("ShellSidebar.xaml")));

    private static string LoadCodeBehind() => File.ReadAllText(FindSource("ShellSidebar.xaml.cs"));

    private static string FindSource(string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "AllamErp.Wpf", "Views", file);
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException("مش لاقي " + file + " من " + AppContext.BaseDirectory);
    }
}
