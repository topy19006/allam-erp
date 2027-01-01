using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

public sealed class SqlMoneyTests
{
    [Theory]
    // عمود واحد: خام ÷١٠٬٠٠٠ · عبر EF مضبوط
    [InlineData(283_343.3334, 1, SqlReadPath.Raw, 28.33433334)]
    [InlineData(28.33433333, 1, SqlReadPath.Ef, 28.33433333)]
    // ضرب عمودين (Qty × AvgCost، الاتنين بمقياس ٤): خام ÷١٠^٨ · عبر EF ÷١٠٬٠٠٠
    [InlineData(100_000_000_000, 2, SqlReadPath.Raw, 1_000)]
    [InlineData(10_000_000, 2, SqlReadPath.Ef, 1_000)]
    public void Scale_factor_depends_on_scaled_columns_and_read_path(
        decimal raw, int columns, SqlReadPath path, decimal expected)
    {
        SqlMoney.From(raw, columns, path).Should().BeApproximately(expected, 0.0000001m);
    }

    [Fact]
    public void Zero_and_one_column_cases_do_not_double_divide()
    {
        // عمود واحد خام: القيمة الأصلية ٢٨٫٣٣٤٣٣٣٣٣ متخزنة ٢٨٣٬٣٤٣٫٣٣٣٤
        SqlMoney.From(283_343.3334m, 1, SqlReadPath.Raw).Should().BeApproximately(28.33433334m, 0.0000001m);

        // عبر EF المحوّل قسم خلاص — مفيش قسمة تانية
        SqlMoney.From(28.33433333m, 1, SqlReadPath.Ef).Should().Be(28.33433333m);

        // صفر بيفضل صفر في كل الحالات
        SqlMoney.From(0m, 2, SqlReadPath.Raw).Should().Be(0m);
    }
}
