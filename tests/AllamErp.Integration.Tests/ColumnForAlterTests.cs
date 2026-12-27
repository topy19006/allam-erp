using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// تعريف العمود وقت الترقية: أي عمود NOT NULL لازم ياخد DEFAULT، وإلا SQLite يرفض
/// إضافة العمود والترقية كلها تفشل. والحالة اللي كشفت العيب: اسم عمود فيه كلمة DEFAULT.
/// </summary>
public sealed class ColumnForAlterTests
{
    [Fact]
    public void Not_null_column_gets_a_default_even_when_its_name_contains_default()
    {
        // الاسم نفسه فيه «Default» — الفحص لازم يكون على التعريف بعد الاسم
        DatabaseUpgradeService.ColumnForAlter("\"DefaultPieceRate\" TEXT NOT NULL", typeof(decimal))
            .Should().Be("\"DefaultPieceRate\" TEXT NOT NULL DEFAULT 0");

        DatabaseUpgradeService.ColumnForAlter("\"Notes\" TEXT NOT NULL", typeof(string))
            .Should().Be("\"Notes\" TEXT NOT NULL DEFAULT ''");

        DatabaseUpgradeService.ColumnForAlter("\"IsActive\" INTEGER NOT NULL", typeof(bool))
            .Should().Be("\"IsActive\" INTEGER NOT NULL DEFAULT 0");
    }

    [Fact]
    public void Nullable_column_and_existing_default_are_left_alone()
    {
        DatabaseUpgradeService.ColumnForAlter("\"ResponsibleName\" TEXT NULL")
            .Should().Be("\"ResponsibleName\" TEXT NULL");

        DatabaseUpgradeService.ColumnForAlter("\"Kind\" TEXT NOT NULL DEFAULT 'raw'")
            .Should().Be("\"Kind\" TEXT NOT NULL DEFAULT 'raw'");
    }
}
