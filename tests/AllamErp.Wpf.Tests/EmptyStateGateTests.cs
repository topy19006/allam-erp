using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// قايمة فاضية من غير أي كلمة: الشاشة بتبان عطلانة مش فاضية. الشل بيعرض بانر خطأ لما
/// التحميل يفشل، لكن «مفيش داتا» حالة عادية مش خطأ — ولازم تتقال.
/// <para>
/// التلات شاشات دول أول حاجة بتتفتح في أول يوم (المركز المحاسبي، دليل الحسابات،
/// الأرصدة الافتتاحية) وكانوا بيعرضوا فراغ خالص. الاختبار بيمنع الرجوع، وبيتأكد كمان
/// إن كل سطر في بيسلاين البوابة ليه سبب مكتوب — عشان البيسلاين ما يتحولش لقايمة تجاهل.
/// </para>
/// </summary>
public sealed class EmptyStateGateTests
{
    [Theory]
    [InlineData("ChartOfAccountsView.xaml", "Roots")]
    [InlineData("OpeningBalancesView.xaml", "Rows")]
    [InlineData("AccountingHubView.xaml", "RecentEntries")]
    public void Data_list_says_it_is_empty(string file, string collection)
    {
        var document = XDocument.Load(ScreenPath(file));

        var emptyState = document.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "EmptyState");

        emptyState.Should().NotBeNull("القايمة " + collection + " لازم يكون ليها حالة فاضية موحّدة");

        ((string?)emptyState!.Attribute("Visibility")).Should()
            .Contain(collection + ".Count", "الحالة الفاضية تظهر لما " + collection + " يبقى فاضي بس")
            .And.Contain("EmptyCollection");

        ((string?)emptyState.Attribute("Title")).Should().NotBeNullOrWhiteSpace("الحالة الفاضية لازم تقول حاجة");
        ((string?)emptyState.Attribute("Hint")).Should().NotBeNullOrWhiteSpace("ولازم تقول المستخدم يعمل إيه بعدها");
    }

    [Fact]
    public void Hub_alerts_card_says_there_is_nothing_to_act_on()
    {
        var document = XDocument.Load(ScreenPath("AccountingHubView.xaml"));

        var caption = document.Descendants()
            .Where(element => element.Name.LocalName == "TextBlock")
            .FirstOrDefault(element => ((string?)element.Attribute("Visibility"))?.Contains("Alerts.Count") == true);

        caption.Should().NotBeNull("كارت «محتاج تصرف» ما يفضلش عنوان فاضي من غير سطر");
        ((string?)caption!.Attribute("Text")).Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Every_baseline_line_carries_a_reason()
    {
        var baseline = Path.Combine(RepoRoot(), "scripts", "empty-state-baseline.txt");

        File.Exists(baseline).Should().BeTrue("بيسلاين البوابة لازم يكون في الريبو: " + baseline);

        var lines = File.ReadAllLines(baseline)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("#"))
            .ToList();

        lines.Should().NotBeEmpty("البيسلاين مكتوب بأسباب مش فاضي");

        foreach (var line in lines)
        {
            var parts = line.Split('|');
            parts.Should().HaveCount(2, "كل سطر لازم يكون الشاشة|السبب: " + line);
            parts[0].Should().EndWith(".xaml", "الشاشة بالاسم والامتداد: " + line);
            parts[1].Trim().Should().NotBeNullOrWhiteSpace("سطر من غير سبب = تجاهل مكتوب مش قرار: " + line);
        }
    }

    private static string ScreenPath(string file) =>
        Path.Combine(RepoRoot(), "src", "AllamErp.Wpf", "Views", "Screens", file);

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var level = 0; level < 10 && directory is not null; level++, directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Wpf")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
