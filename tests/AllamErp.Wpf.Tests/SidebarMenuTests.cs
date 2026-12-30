using System.Collections.Generic;
using System.Linq;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// القائمة الجانبية: كل شاشة مسجّلة ليها بند، وقسم «الإعدادات» فيه كل شاشاته (١٠) مش ٥.
/// </summary>
public sealed class SidebarMenuTests
{
    [Fact]
    public void Settings_section_lists_all_of_its_screens_including_tools()
    {
        var settings = ShellViewModel.BuildMenu().Single(item => item.Key == "Settings");

        settings.Children.Select(child => child.Key).Should().BeEquivalentTo(new[]
        {
            "Users", "Permissions", "AuditLog", "Approvals", "AdminSettings",
            "Branches", "DeviceSettings", "FirstRunImport", "SystemStatus", "Tools"
        });

        // اللي بيتعرض في الشريط هو كل الأبناء، مش أول ٥.
        settings.VisibleChildren.Should().HaveCount(settings.Children.Count);
        settings.Children.Should().Contain(child => child.Key == "Tools");
    }

    [Fact]
    public void Every_menu_entry_points_at_a_registered_screen()
    {
        var registered = NavigationService.Registrations.Select(registration => registration.Key)
            .ToHashSet(System.StringComparer.Ordinal);

        var missing = ShellViewModel.ScreenLeafEntries()
            .Where(entry => !registered.Contains(entry.Key))
            .Select(entry => entry.Key + " → " + entry.Title)
            .ToList();

        missing.Should().BeEmpty("بند في القائمة بيشاور على شاشة مش مسجّلة مش هيفتح حاجة");
    }

    [Fact]
    public void No_registered_screen_is_missing_from_the_menu_or_the_search()
    {
        var entries = ShellViewModel.AllScreenEntries().Select(entry => entry.Key)
            .ToHashSet(System.StringComparer.Ordinal);

        var missing = NavigationService.Registrations
            .Select(registration => registration.Key)
            .Where(key => !entries.Contains(key))
            .OrderBy(key => key)
            .ToList();

        missing.Should().BeEmpty("شاشة مسجّلة من غير مدخل وصول = شاشة محدش يقدر يفتحها");
    }
}
