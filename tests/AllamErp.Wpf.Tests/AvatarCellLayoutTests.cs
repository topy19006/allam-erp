using System.IO;
using System.Linq;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// الأفاتار في جداول الموظفين كان في عمود Grid الـAuto، ونص الاسم الطويل كان بيعدّي تحته
/// فيبان الأفاتار «فوق الاسم» وبيغطي أول حروفه (شاشة مسير الرواتب على 1280).
/// القاعدة: الأفاتار بيتحط في DockPanel وبس، والنص بياخد الباقي ويتقص بنقط.
/// </summary>
public sealed class AvatarCellLayoutTests
{
    [Fact]
    public void Every_avatar_in_a_screen_is_docked_next_to_its_text()
    {
        var screens = Path.Combine(RepoRoot(), "src", "AllamErp.Wpf", "Views", "Screens");
        var offenders = Directory.GetFiles(screens, "*.xaml")
            .SelectMany(file => File.ReadAllLines(file)
                .Where(line => line.Contains("<ph:AvatarTile"))
                .Where(line => !line.Contains("DockPanel.Dock="))
                .Select(line => $"{Path.GetFileName(file)}: {line.Trim()}"))
            .ToList();

        offenders.Should().BeEmpty(
            "الأفاتار لازم يكون DockPanel.Dock جوه DockPanel — عمود Grid بيسيب الاسم يعدّي تحته");

        // العربي بيتقرا من اليمين: الأفاتار أول حاجة في السطر، وبعدين الاسم.
        var startSide = Directory.GetFiles(screens, "*.xaml")
            .SelectMany(file => File.ReadAllLines(file)
                .Where(line => line.Contains("<ph:AvatarTile"))
                .Where(line => !line.Contains("DockPanel.Dock=\"Left\""))
                .Select(line => $"{Path.GetFileName(file)}: {line.Trim()}"))
            .ToList();

        startSide.Should().BeEmpty("الأفاتار بيتحط في بداية السطر (DockPanel.Dock=\"Left\" جوه RTL)");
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
