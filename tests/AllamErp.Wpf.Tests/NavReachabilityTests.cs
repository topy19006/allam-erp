using System;
using System.Collections.Generic;
using System.Linq;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// كل شاشة مسجّلة لازم يكون ليها مدخل وصول: بند في القائمة الجانبية، أو — لو بتتفتح من جوّه
/// شاشة تانية — نتيجة في البحث Ctrl+K. قبل كده القائمة كانت بتعرض أول ٥ شاشات بس لكل قسم،
/// فنص شاشات المخزون والخياطة والتقارير والإعدادات مكانتش قابلة للوصول خالص.
/// </summary>
public sealed class NavReachabilityTests
{
    [Fact]
    public void Every_registered_screen_has_an_access_entry()
    {
        var reachable = ShellViewModel.AllScreenEntries()
            .Select(entry => entry.Key)
            .ToHashSet(StringComparer.Ordinal);

        var missing = NavigationService.Registrations
            .Select(registration => registration.Key)
            .Where(key => !reachable.Contains(key))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();

        missing.Should().BeEmpty(
            "الشاشة المسجّلة اللي مالهاش بند في القائمة ولا نتيجة في البحث محدش يقدر يوصلها");
    }

    [Fact]
    public void Every_section_shows_all_of_its_screens()
    {
        var sections = ShellViewModel.BuildMenu().Where(item => item.Children.Count > 0).ToList();

        sections.Should().NotBeEmpty("القائمة لازم يكون فيها أقسام");

        foreach (var section in sections)
        {
            section.VisibleChildren.Should().HaveCount(section.Children.Count,
                $"قسم «{section.Title}» لازم يعرض كل شاشاته — القطع على ٥ كان بيخفي الباقي");
        }
    }

    [Fact]
    public void Context_screens_are_searchable_entries()
    {
        var entries = ShellViewModel.AllScreenEntries()
            .Select(entry => entry.Key)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var (key, _) in ShellViewModel.ContextScreens)
            entries.Should().Contain(key, "الشاشات اللي بتتفتح من جوّه شاشات تانية لازم تلاقيها بالبحث");
    }
}
