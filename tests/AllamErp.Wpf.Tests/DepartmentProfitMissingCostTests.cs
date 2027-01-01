using AllamErp.Application.Services;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// «مفيش تكلفة» مش «تكلفة صفر». صف قسم عمالته مش مسجّلة مايعرضش ٠٫٠٠ ولا ربح متضخّم محسوب
/// على أجور صفر؛ العمالة التقديرية بتتعرض برقم + علامة تحذير؛ والهامش بيتشال لما الأساس صفر.
/// </summary>
public sealed class DepartmentProfitMissingCostTests
{
    private static DepartmentProfitRow Row(decimal revenue, decimal labour, string labourSource,
        decimal transferIn = 0m)
    {
        var profit = revenue + transferIn - 1000m - labour;
        return new DepartmentProfitRow("sewing", "الخياطة", "خياطة", revenue, 1000m, labour, 0m, 0m,
            transferIn, 0m, profit, 50m, 0m, profit, 50m, false, labourSource);
    }

    [Fact]
    public void عمالة_مش_مسجلة_بتتعرض_كلمة_مش_صفر()
    {
        var item = new DepartmentProfitRowItem(Row(10_000m, 0m, "missing"), 10_000m, isTotal: false);

        item.Labour.Should().Be("غير مسجّلة", "مفيش سجل عمالة — الصفر كان بيقرأ كأنه أجور مقاسة");
        item.DirectProfit.Should().Be("—", "الربح اتحسب على أجور صفر، فهو مش ربح ناقص");
        item.AfterDistribution.Should().Be("—");
        item.DirectMargin.Should().Be("—");
        item.Margin.Should().Be("—");
    }

    [Fact]
    public void عمالة_تقديرية_بتتعرض_برقم_وعلامة()
    {
        var item = new DepartmentProfitRowItem(Row(10_000m, 2_000m, "production"), 10_000m, isTotal: false);

        item.Labour.Should().Contain("⚠", "الرقم من سجلات الإنتاج — تقديري مش أجور فعلية");
        item.Labour.Should().NotBe("غير مسجّلة");
        item.DirectProfit.Should().NotBe("—", "الرقم قريب من الصح، فبيتعرض مع تحذير بدل ما يختفي");
    }

    [Fact]
    public void هامش_بأساس_صفر_بيبقى_شرطة_مش_صفر()
    {
        var item = new DepartmentProfitRowItem(Row(0m, 0m, "payroll"), 10_000m, isTotal: false);

        item.DirectMargin.Should().Be("—", "مقام صفر = نسبة مستحيلة، مش ٠٪");
        item.Margin.Should().Be("—");
    }

    [Fact]
    public void سطر_الإجمالي_بياخد_تحذير_لما_قسم_واحد_ناقص()
    {
        var total = new DepartmentProfitRowItem(Row(10_000m, 1_000m, ""), 10_000m,
            isTotal: true, anyLabourMissing: true);

        total.DirectProfit.Should().EndWith("⚠", "الإجمالي مبني على أقسام بعضها ناقص العمالة");
        total.Margin.Should().Be("—");
    }
}
