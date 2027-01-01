using System.IO;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// مسطرة السعر في «أمر السلك» كان مكتوب فيها «التعادل 10.38» **بالأرقام في الـXAML**، فبتظهر
/// زي ما هي مهما كانت التكاليف — حتى وهي كلها صفر. رقم محسوب لازم يتقرا من الـViewModel.
/// </summary>
public sealed class SilkBreakEvenLabelTests
{
    [Fact]
    public void Break_even_label_is_bound_not_hard_coded()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "AllamErp.Wpf", "Views", "Screens",
            "SilkJobFormView.xaml"));

        xaml.Should().NotMatchRegex(@"Text=""التعادل\s*[0-9]",
            "نقطة التعادل رقم محسوب — رقم مكتوب في XAML بيفضل على الشاشة مهما كانت التكلفة");
        xaml.Should().Contain("{Binding BreakEvenCaption}", "الليبل بياخد الرقم من الـViewModel");
    }

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AllamErp.sln"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
