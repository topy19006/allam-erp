using System.IO;
using System.Text.RegularExpressions;
using AllamErp.Application.Services;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// أداء الأقسام: «مفيش مبيعات» و«مبيعات بربح صفر» حالتين مختلفتين.
///
/// الهامش لوحده مش كفاية: قسم مبيعاته صفر وربحه صفر بيطلع هامش ٠٪، وقسم باع وربح صفر
/// بيطلع هامش ٠٪ برضه. الأول لسه مابدأش، والتاني بيخسر أو بيسعّر غلط — والقرار غير.
/// </summary>
public sealed class DepartmentPerformanceHonestyTests
{
    [Fact]
    public void HasSales_follows_revenue_not_margin()
    {
        var noSales = new DepartmentPerformanceRow("قسم", 3, 100, 90, 0m, 0m, 0, 0m, MarginPct: 0m, Revenue: 0m);
        var soldAtCost = new DepartmentPerformanceRow("قسم", 3, 100, 90, 0m, 0m, 0, 0m, MarginPct: 0m, Revenue: 5000m);

        // الهامش صفر في الاتنين — والفرق اللي الشاشة محتاجاه في HasSales.
        noSales.MarginPct.Should().Be(soldAtCost.MarginPct);
        noSales.HasSales.Should().BeFalse("مفيش مبيعات خالص");
        soldAtCost.HasSales.Should().BeTrue("فيه مبيعات، والربح هو اللي صفر");
    }

    [Fact]
    public void Every_builder_passes_revenue()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(),
            "src", "AllamErp.Application", "Services", "ProductionService.Execution.cs"));

        var builders = Regex.Matches(source, @"new DepartmentPerformanceRow\(");
        builders.Count.Should().BeGreaterThan(0, "لازم يكون فيه باني واحد على الأقل");

        foreach (Match builder in builders)
        {
            // آخر وسيط قبل القوس الأخير لازم يكون الإيراد
            var tail = source.Substring(builder.Index, Math.Min(600, source.Length - builder.Index));
            tail.Should().Contain("revenue", "كل باني لازم يمرّر الإيراد، وإلا الشاشة هتقول «مفيش مبيعات» على قسم عنده مبيعات");
        }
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
