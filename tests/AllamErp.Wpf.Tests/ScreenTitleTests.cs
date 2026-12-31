using System;
using System.Collections.Generic;
using System.Linq;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// عنوان الهيدر فوق كل شاشة لازم يبقى عربي. قبل كده الشاشات اللي مالهاش بند في القائمة
/// (GeneralLedger، VatReturn، ChartOfAccounts، DebtAging، SilkOrder، SeparationRecovery)
/// كان الهيدر بيعرض مفتاحها بالإنجليزي، لأن العنوان كان بيرجع لـmenuKey.
/// </summary>
public sealed class ScreenTitleTests
{
    private static bool HasArabic(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text.Any(ch => ch >= '\u0600' && ch <= '\u06FF');

    private static Dictionary<string, string> TitlesOfMenu()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Walk(IEnumerable<NavItem> items)
        {
            foreach (var item in items)
            {
                map[item.Key] = item.Title;
                Walk(item.Children);
            }
        }
        Walk(ShellViewModel.BuildMenu());
        return map;
    }

    [Fact]
    public void Every_registered_screen_has_an_arabic_header_title()
    {
        var menu = TitlesOfMenu();
        var context = ShellViewModel.ContextScreens.ToDictionary(entry => entry.Key, entry => entry.Title, StringComparer.Ordinal);

        var broken = new List<string>();
        foreach (var registration in NavigationService.Registrations)
        {
            var title = menu.TryGetValue(registration.Key, out var fromMenu)
                ? fromMenu
                : context.TryGetValue(registration.Key, out var fromContext) ? fromContext : null;

            if (title is null) broken.Add(registration.Key + " → مفيش عنوان خالص");
            else if (!HasArabic(title)) broken.Add(registration.Key + " → " + title);
        }

        broken.Should().BeEmpty("عنوان الهيدر لازم يبقى عربي؛ اللي بيرجع لمفتاح الشاشة بيطلع بالإنجليزي");
    }

    [Fact]
    public void Context_screens_have_arabic_titles()
    {
        foreach (var (key, title) in ShellViewModel.ContextScreens)
            HasArabic(title).Should().BeTrue($"شاشة السياق «{key}» لازم يكون ليها عنوان عربي");
    }
}
