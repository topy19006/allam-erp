using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.Controls;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// عمود التكلفة: بيختفي لمستخدم مش عنده صلاحية «يشوف التكلفة»، والشاشة بتفضل تفتح.
/// </summary>
public sealed class CostGateTests
{
    [Fact]
    public void Cost_column_is_hidden_without_cost_permission()
    {
        UiTestThread.Run(() =>
        {
            var original = CostGate.Resolver;
            try
            {
                CostGate.Resolver = () => false;

                var column = new DataGridTextColumn { Header = "متوسط التكلفة" };
                CostGate.SetEnabled(column, true);

                column.Visibility.Should().Be(Visibility.Collapsed, "أمين المخزن من غير صلاحية تكلفة مش بيشوف العمود");

                var label = new TextBlock { Text = "المتوسط المرجح" };
                CostGate.SetEnabled(label, true);
                label.Visibility.Should().Be(Visibility.Collapsed);
            }
            finally
            {
                CostGate.Resolver = original;
            }
        });
    }

    [Fact]
    public void Cost_column_is_visible_with_cost_permission()
    {
        UiTestThread.Run(() =>
        {
            var original = CostGate.Resolver;
            try
            {
                CostGate.Resolver = () => true;

                var column = new DataGridTextColumn { Header = "المتوسط" };
                CostGate.SetEnabled(column, true);

                column.Visibility.Should().Be(Visibility.Visible);
            }
            finally
            {
                CostGate.Resolver = original;
            }
        });
    }
}
