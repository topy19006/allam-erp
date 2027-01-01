using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// «مبيعات حسب الصنف»: الربح = الإيراد لما تكلفة البضاعة مش مسجّلة، فالهامش بيطلع 100% وهو رقم ناقص.
/// السطر اللي بيقول السبب ده لازم يظهر بعدد الفواتير، وميظهرش خالص لما كل الفواتير ليها تكلفة.
/// </summary>
public sealed class SalesCostWarningTests
{
    [Fact]
    public void No_warning_when_every_invoice_has_a_cost()
    {
        SalesAnalysisViewModel.CostWarningText(0, "0.00").Should().BeEmpty();
    }

    [Fact]
    public void Warning_states_the_count_and_the_reason()
    {
        var text = SalesAnalysisViewModel.CostWarningText(3, "12,400.00");

        text.Should().Contain("3");
        text.Should().Contain("12,400.00");
        text.Should().Contain("الربح = الإيراد", "السبب لازم يتقال — الهامش 100% مش رقم نهائي");
    }
}
