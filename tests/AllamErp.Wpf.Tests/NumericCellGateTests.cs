using System.IO;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة اتجاه خلايا الجداول: WPF بيتجاهل حروف التحكم في الاتجاه (U+2066 وU+202A)،
/// فالنسبة السالبة كانت تظهر «%67.9-» بدل «-67.9%» في أي خلية RTL.
/// الحل الوحيد اللي بيشتغل هو FlowDirection على الخلية، والسلوك لازم يتعلّق من مكان مركزي
/// واحد. الاختبار ده بيمنع إن حد يشيل الربط، أو يضيف ستايل خلية مركزي جديد من غيره.
/// </summary>
public sealed class NumericCellGateTests
{
    private const string BehaviorSetter = "controls:NumericCellFlow.Enabled";

    [Fact]
    public void The_grid_cell_style_carries_the_numeric_flow_behavior()
    {
        var cellStyle = Styles().FirstOrDefault(style =>
            (string?)style.Attribute("TargetType") == "DataGridCell" && style.Attribute(KeyName) is null);

        cellStyle.Should().NotBeNull("الستايل الضمني للـDataGridCell هو المكان الوحيد اللي كل الجداول بتشترك فيه");
        HasBehavior(cellStyle!).Should().BeTrue($"ستايل خلية الـDataGrid لازم يشغّل {BehaviorSetter}");
    }

    [Fact]
    public void Every_central_cell_text_style_carries_the_same_behavior()
    {
        // أي ستايل نص مركزي اسمه بينتهي بـCell وبيستعمل كـElementStyle لازم ياخد نفس السلوك،
        // لأن الستايل الصريح بيلغي الستايل الضمني للخلية.
        var cellTextStyles = Styles()
            .Where(style => (string?)style.Attribute("TargetType") == "TextBlock")
            .Where(style => ((string?)style.Attribute(KeyName) ?? string.Empty).EndsWith("Cell", System.StringComparison.Ordinal))
            .ToList();

        cellTextStyles.Should().NotBeEmpty("في ستايلات خلية مركزية زي NumericCell");

        var missing = cellTextStyles
            .Where(style => !HasBehavior(style))
            .Select(style => (string?)style.Attribute(KeyName))
            .ToList();

        missing.Should().BeEmpty($"ستايلات الخلية المركزية لازم تشغّل {BehaviorSetter}: " + string.Join(", ", missing));
    }

    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XName KeyName => X + "Key";

    private static bool HasBehavior(XElement style) =>
        style.Elements(style.Name.Namespace + "Setter").Any(setter =>
            (string?)setter.Attribute("Property") == BehaviorSetter && (string?)setter.Attribute("Value") == "True");

    private static System.Collections.Generic.List<XElement> Styles()
    {
        var path = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Theme", "Controls.xaml");
        File.Exists(path).Should().BeTrue("ملف الثيم المركزي لازم يكون موجود: " + path);
        return XDocument.Parse(File.ReadAllText(path)).Descendants()
            .Where(element => element.Name.LocalName == "Style")
            .ToList();
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf", "Theme")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("مش لاقي شجرة المصدر من " + AppContext.BaseDirectory);
    }
}
