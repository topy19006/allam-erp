using System.IO;
using System.Linq;
using System.Windows;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة دائمة لعيب القائمة الجانبية (v2.0.0): أنيميشنات الـXAML كانت بتستهدف
/// `(UIElement.RenderTransform)` من غير `Storyboard.TargetName`، فبتتنفذ على زرار
/// الـRenderTransform بتاعه null بدل جريد `Root`، وبترمي
/// InvalidOperationException: '[Unknown]' property does not point to a DependencyObject in path
/// أول ما الماوس يعدّي على بند والقائمة مفتوحة من محرر — والمستخدم يفقد اللي بيكتبه.
///
/// الاختبار بيقرا XAML الشريط نفسه من الـassembly ويتحقق من قاعدتين:
///  ١) أي أنيميشن على مسار RenderTransform لازم يكون له Storyboard.TargetName.
///  ٢) أي Storyboard.TargetName لازم يكون عنده عنصر بنفس الاسم في نفس القالب.
/// الفحص على الملف مباشرةً (مش على شجرة بصرية) عشان يبقى حتمي ومش معتمد على تحقق العناصر.
/// </summary>
public sealed class ShellSidebarMotionXamlTests
{
    private const string SidebarXaml = "/AllamErp;component/Views/ShellSidebar.xaml";
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void EverySidebarMotion_HasATargetNameThatExistsInItsTemplate()
    {
        var document = LoadSidebarXaml();

        var problems = new List<string>();
        var motionAnimations = 0;

        foreach (var template in document.Descendants(Presentation + "ControlTemplate"))
        {
            var names = template.Descendants()
                .Select(element => (string?)element.Attribute(Xaml + "Name"))
                .Where(name => !string.IsNullOrEmpty(name))
                .ToHashSet(StringComparer.Ordinal);

            foreach (var animation in template.Descendants()
                         .Where(element => element.Name.LocalName is "DoubleAnimation" or "DoubleAnimationUsingKeyFrames"))
            {
                var property = (string?)animation.Attribute("Storyboard.TargetProperty");
                if (property is null || !property.Contains("RenderTransform", StringComparison.Ordinal)) continue;

                motionAnimations++;

                var target = (string?)animation.Attribute("Storyboard.TargetName");
                if (string.IsNullOrWhiteSpace(target))
                {
                    problems.Add($"أنيميشن على «{property}» من غير Storyboard.TargetName");
                    continue;
                }

                if (!names.Contains(target))
                {
                    problems.Add($"TargetName=\"{target}\" مش موجود في القالب");
                }
            }
        }

        motionAnimations.Should().BeGreaterThan(0, "حركة تحويم بنود القائمة لازم تكون موجودة");
        problems.Should().BeEmpty("كل أنيميشن لازم يستهدف عنصر موجود في قالبه:\n" + string.Join("\n", problems));
    }

    private static XDocument LoadSidebarXaml()
    {
        var resource = System.Windows.Application.GetResourceStream(new Uri(SidebarXaml, UriKind.Relative));
        resource.Should().NotBeNull("XAML الشريط لازم يكون مضمّن في الـassembly");

        using var reader = new StreamReader(resource!.Stream);
        return XDocument.Parse(reader.ReadToEnd());
    }
}
