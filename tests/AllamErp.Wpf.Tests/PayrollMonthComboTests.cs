using System;
using System.IO;
using System.Linq;
using AllamErp.Shared;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// شهر المسير بقى كومبو عربي — والقيمة اللي بتوصل للكود لازم تفضل ISO «yyyy-MM» بالحرف،
/// لأنها بتتبعت لـ<c>ComputeAsync</c>، وبتتقارن بمسير محفوظ، وبتدخل في اسم ملف التصدير.
/// </summary>
public sealed class PayrollMonthComboTests
{
    [Fact]
    public void Picking_a_month_from_the_combo_sends_the_same_iso_to_the_code()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            using var scope = host.CreateScope();
            var vm = scope.ServiceProvider.GetRequiredService<PayrollViewModel>();

            var option = vm.MonthChoices.FirstOrDefault(o => o.Value == "2027-01");
            option.Should().NotBeNull("الكومبو بيغطي سنة ورا وسنة قدام");
            option!.Display.Should().Be("يناير 2027", "العرض عربي — مش ISO خام");

            vm.SelectedMonthChoice = option;

            vm.Month.Should().Be("2027-01", "اللي بيوصل للكود هو الـISO نفسه بالحرف");
        });
    }

    [Fact]
    public void A_run_month_outside_the_window_still_shows_in_the_combo()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            using var scope = host.CreateScope();
            var vm = scope.ServiceProvider.GetRequiredService<PayrollViewModel>();

            vm.Month = "2024-05";

            vm.Month.Should().Be("2024-05");
            vm.SelectedMonthChoice.Should().NotBeNull("الكومبو لازم يعرض الشهر اللي الكود شغال عليه");
            vm.SelectedMonthChoice!.Value.Should().Be("2024-05");
            vm.SelectedMonthChoice.Display.Should().Be("مايو 2024");
        });
    }

    [Fact]
    public void The_default_month_is_selected_and_is_iso()
    {
        using var host = new ScreenHost();

        UiTestThread.Run(() =>
        {
            using var scope = host.CreateScope();
            var vm = scope.ServiceProvider.GetRequiredService<PayrollViewModel>();

            vm.Month.Should().MatchRegex("^\\d{4}-\\d{2}$");
            vm.SelectedMonthChoice.Should().NotBeNull();
            vm.SelectedMonthChoice!.Value.Should().Be(vm.Month);
        });
    }

    [Fact]
    public void Both_screens_bind_the_combo_and_no_textbox_writes_the_iso_by_hand()
    {
        foreach (var view in new[] { "PayrollView.xaml", "PayrollRunView.xaml" })
        {
            var xaml = File.ReadAllText(FindScreen(view));
            xaml.Should().Contain("ItemsSource=\"{Binding MonthChoices}\"", view + " لازم يستعمل الكومبو");
            xaml.Should().Contain("DisplayMemberPath=\"Display\"", view + " بيعرض العربي مش الـISO");
            xaml.Should().NotContain("Text=\"{Binding Month,", view + " مفيش حقل بيكتب الشهر بالـISO بإيده");
        }
    }

    private static string FindScreen(string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "AllamErp.Wpf", "Views", "Screens", file);
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException(file);
    }
}
