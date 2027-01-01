using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة الصندوق المقفول في الكومبو: WPF مابيعملش SelectionBoxItemTemplate لما الكومبو
/// معرّف بـDisplayMemberPath، فلو القالب رسم SelectionBoxItem على طول بيرسم ToString
/// بتاع الكلاس (SublimationCustomerOption { Id = ... }) بدل النص اللي على الشاشة.
/// </summary>
public sealed class ComboBoxSelectionBoxXamlTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Fact]
    public void ClosedBox_RendersThroughDisplayMemberPathConverter()
    {
        var document = LoadTheme();

        var presenter = document.Descendants(Presentation + "ContentPresenter")
            .Single(element => element.Element(Presentation + "ContentPresenter.Content") is not null);

        var content = presenter.Element(Presentation + "ContentPresenter.Content")!;
        var multi = content.Element(Presentation + "MultiBinding");

        multi.Should().NotBeNull("الصندوق المقفول لازم يترجم على DisplayMemberPath مش على القيمة الخام");
        ((string?)multi!.Attribute("Converter")).Should().Be("{StaticResource SelectionBoxContent}");

        var paths = multi.Elements(Presentation + "Binding")
            .Select(binding => (string?)binding.Attribute("Path"))
            .ToArray();

        paths.Should().BeEquivalentTo(new[] { "SelectionBoxItem", "DisplayMemberPath" },
            "الترجمة محتاجة القيمة ومسار العرض مع بعض");
    }

    [Fact]
    public void NoPresenter_DrawsRawSelectionBoxItem()
    {
        var document = LoadTheme();

        var raw = document.Descendants(Presentation + "ContentPresenter")
            .Where(element => ((string?)element.Attribute("Content"))?
                .Contains("SelectionBoxItem", StringComparison.Ordinal) == true)
            .Select(element => (string?)element.Attribute("Content"))
            .ToArray();

        raw.Should().BeEmpty("الرسم الخام بيرجّع اسم الكلاس: " + string.Join(",", raw));
    }

    [Fact]
    public void Screens_WithDisplayMemberPath_DoNotAlsoSetItemTemplate()
    {
        var conflicting = Directory
            .EnumerateFiles(FindScreensDirectory(), "*.xaml", SearchOption.AllDirectories)
            .SelectMany(file => XDocument.Load(file).Descendants(Presentation + "ComboBox"))
            .Where(combo => combo.Attribute("DisplayMemberPath") is not null
                            && combo.Attribute("ItemTemplate") is not null)
            .Select(combo => (string?)combo.Attribute("DisplayMemberPath"))
            .ToArray();

        conflicting.Should().BeEmpty("الاتنين مع بعض بيتعارضوا: " + string.Join(",", conflicting));
    }

    [Fact]
    public void OpenList_RendersThroughTheComboItemTemplate_notTheRawKey()
    {
        var document = LoadTheme();

        // قالب عنصر الكومبو (AppComboItem) لازم يمرّر ContentTemplate بتاع العنصر،
        // وإلا القايمة المفتوحة بترسم النص الخام (cash / hired / items) بينما
        // الصندوق المقفول بيعرض العربي — نفس الكومبو بلغتين.
        var itemTemplate = document.Descendants(Presentation + "Style")
            .Where(style => (string?)style.Attribute("TargetType") == "ComboBoxItem")
            .SelectMany(style => style.Descendants(Presentation + "ControlTemplate"))
            .Single(template => template.Descendants(Presentation + "TextBlock")
                .Any(text => ((string?)text.Attribute("Text"))?.Contains("ItemLabel", StringComparison.Ordinal) == true));

        var templated = itemTemplate.Descendants(Presentation + "ContentPresenter")
            .SingleOrDefault(presenter => ((string?)presenter.Attribute("ContentTemplate"))?
                .Contains("TemplateBinding ContentTemplate", StringComparison.Ordinal) == true);

        templated.Should().NotBeNull("عنصر الكومبو لازم يرسم بـItemTemplate بتاع الكومبو مش بالنص الخام");
        ((string?)templated!.Attribute("Content"))?.Should().Contain("TemplateBinding Content",
            "التمبليت بيرسم محتوى العنصر نفسه");

        // والنص الخام باقي كـfallback لعنصر مالوش ItemTemplate (نص عادي أو DisplayMemberPath).
        var fallback = itemTemplate.Descendants(Presentation + "TextBlock")
            .Any(text => ((string?)text.Attribute("Text"))?.Contains("ItemLabel", StringComparison.Ordinal) == true);
        fallback.Should().BeTrue("العنصر اللي مالوش ItemTemplate لسه محتاج منطق ItemLabel");

        var nullTemplateTrigger = itemTemplate.Descendants(Presentation + "Trigger")
            .Any(trigger => (string?)trigger.Attribute("Property") == "ContentTemplate");
        nullTemplateTrigger.Should().BeTrue("التبديل بين الاتنين بيحصل على ContentTemplate = null");
    }

    [Fact]
    public void SelectionBoxContent_IsDefinedInControlsDictionary_NotOnlyInAppXaml()    {
        var document = LoadTheme();
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        var defined = document.Root!
            .Elements()
            .Any(element => (string?)element.Attribute(x + "Key") == "SelectionBoxContent");

        defined.Should().BeTrue(
            "أداة اللقطات بتبني Application بنفسها وتدمج الثيم من غير App.xaml — مفتاح مش معرّف في Controls.xaml بيكسر الشاشة وقت التشغيل");
    }

    private static XDocument LoadTheme() => XDocument.Parse(File.ReadAllText(FindSource("Theme", "Controls.xaml")));

    private static string FindScreensDirectory() => Path.GetDirectoryName(FindSource("Views", "Screens", "ItemsView.xaml"))!;

    private static string FindSource(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            var candidate = Path.Combine(new[] { directory.FullName, "src", "AllamErp.Wpf" }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException("مش لاقي " + string.Join("/", parts) + " من " + AppContext.BaseDirectory);
    }
}
