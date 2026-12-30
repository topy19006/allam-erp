using System.Collections.Generic;
using System.Linq;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Services;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// التصدير: عمود التكلفة مابيتصدّرش لمستخدم مش عنده صلاحية «يشوف التكلفة»،
/// وباقي الأعمدة بتفضل في مكانها.
/// </summary>
public sealed class ExportCostColumnTests
{
    [Fact]
    public void Cost_column_is_dropped_from_the_export_without_cost_permission()
    {
        var columns = new List<ExportColumn>
        {
            new("الكود", 1f),
            new("متوسط التكلفة", 1.2f, true),
            new("الرصيد", 1f, true),
            new("القيمة", 1.2f, true),
            new("الحالة", 1f)
        };

        var rows = new List<IReadOnlyList<string>>
        {
            new[] { "A-1", "100.00", "5.00", "500.00", "متاح" }
        };

        var (keptColumns, keptRows) = ScreenExporter.WithoutCostColumns(columns, rows, "متوسط التكلفة", "القيمة");

        keptColumns.Select(column => column.Title).Should().Equal("الكود", "الرصيد", "الحالة");
        keptRows.Single().Should().Equal("A-1", "5.00", "متاح");
    }

    [Fact]
    public void Nothing_is_dropped_when_the_column_title_does_not_match()
    {
        var columns = new List<ExportColumn> { new("الكود", 1f), new("الرصيد", 1f, true) };
        var rows = new List<IReadOnlyList<string>> { new[] { "A-1", "5.00" } };

        var (keptColumns, keptRows) = ScreenExporter.WithoutCostColumns(columns, rows, "متوسط التكلفة");

        keptColumns.Should().HaveCount(2);
        keptRows.Single().Should().Equal("A-1", "5.00");
    }

    [Fact]
    public void Cost_visibility_can_be_overridden_for_tests_and_calls()
    {
        var original = ScreenExporter.CostResolver;
        try
        {
            ScreenExporter.CostResolver = () => false;
            ScreenExporter.CanSeeCost().Should().BeFalse();

            ScreenExporter.CostResolver = () => true;
            ScreenExporter.CanSeeCost().Should().BeTrue();
        }
        finally
        {
            ScreenExporter.CostResolver = original;
        }
    }
}
