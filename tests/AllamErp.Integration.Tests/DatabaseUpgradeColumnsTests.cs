using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// بند ٦٣: الترقية لازم تضيف الأعمدة الناقصة على الجداول القديمة، مش الجداول بس.
/// الاختبارات دي على قراءة سكربت الموديل نفسه — من غير قاعدة بيانات.
/// </summary>
public sealed class DatabaseUpgradeColumnsTests
{
    private const string CreateTable = """
        CREATE TABLE "Warehouses" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_Warehouses" PRIMARY KEY AUTOINCREMENT,
            "Code" TEXT NOT NULL,
            "Department" TEXT NOT NULL,
            "Note" TEXT NULL,
            CONSTRAINT "FK_Warehouses_Branches_BranchId" FOREIGN KEY ("BranchId") REFERENCES "Branches" ("Id")
        );
        """;

    [Fact]
    public void It_reads_every_column_and_ignores_the_table_constraints()
    {
        var columns = DatabaseUpgradeService.ParseColumns(CreateTable).ToList();

        columns.Select(c => c.Name).Should().Equal("Id", "Code", "Department", "Note");
        columns.Should().NotContain(c => c.Definition.StartsWith("CONSTRAINT"));
    }

    [Fact]
    public void A_not_null_column_gets_a_default_so_old_rows_can_be_kept()
    {
        var definition = DatabaseUpgradeService.ColumnForAlter("\"Department\" TEXT NOT NULL");

        definition.Should().Contain("DEFAULT ''");
        definition.Should().EndWith("DEFAULT ''");
    }

    [Fact]
    public void Numbers_default_to_zero_and_optional_columns_stay_as_they_are()
    {
        DatabaseUpgradeService.ColumnForAlter("\"PaidAmount\" TEXT NOT NULL").Should().Contain("DEFAULT ''");
        DatabaseUpgradeService.ColumnForAlter("\"TaxAmount\" INTEGER NOT NULL").Should().EndWith("DEFAULT 0");
        DatabaseUpgradeService.ColumnForAlter("\"Note\" TEXT NULL").Should().NotContain("DEFAULT");
    }

    [Fact]
    public void The_splitter_keeps_every_statement_of_the_model_script()
    {
        var script = CreateTable + "\nCREATE INDEX \"IX_Warehouses_Code\" ON \"Warehouses\" (\"Code\");\n";
        var statements = DatabaseUpgradeService.SplitStatements(script).ToList();

        statements.Should().HaveCount(2);
        statements[0].Should().StartWith("CREATE TABLE");
        statements[1].Should().StartWith("CREATE INDEX");
    }

    /// <summary>
    /// الأرقام العربية والفارسية والفاصلة العشرية العربية بتتطبّع قبل التحويل — عميل مصري
    /// ممكن يكون مخزّن مبالغه «١٥٬٠٠٠٫٥٠»، ومن غير التطبيع بتبقى صفر.
    /// </summary>
    [Theory]
    [InlineData("١٢٣", "123")]
    [InlineData("١٢٣٫٤٥", "123.45")]
    [InlineData("۱۵٬۰۰۰٫۵۰", "15000.50")]
    [InlineData("12٣", "123")]
    [InlineData("1,500.00", "1500.00")]
    [InlineData("-٥٠٠٫٢٥", "-500.25")]
    public void Arabic_and_persian_digits_are_normalized_before_conversion(string raw, string expected)
    {
        DatabaseUpgradeService.NormalizeNumberText(raw).Should().Be(expected);
    }

    [Theory]
    [InlineData("N/A")]
    [InlineData("   ")]
    [InlineData("")]
    [InlineData("12,5")]
    [InlineData("—")]
    public void Text_that_is_not_a_number_has_no_normalized_value(string raw)
    {
        DatabaseUpgradeService.NormalizeNumberText(raw).Should().BeNull();
    }

    /// <summary>
    /// عدّاد الخلايا اللي مش أرقام: بيتحسب بس اللي مش رقم بعد التطبيع. الفاضي والصفر والأرقام
    /// العربية مش خسارة — التحويل بقى بيفهمها.
    /// </summary>
    [Fact]
    public async Task Only_cells_that_stay_non_numeric_are_counted()
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await using (var create = connection.CreateCommand())
        {
            create.CommandText = "CREATE TABLE Money (Amount TEXT NOT NULL);";
            await create.ExecuteNonQueryAsync();
        }

        foreach (var value in new[] { "N/A", "—", "   ", "١٢٣", "١٢٣٫٤٥", "۱۵٬۰۰۰٫۵۰", "12٣", "0.0000", "12.5000", "" })
        {
            await using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO Money (Amount) VALUES ($v);";
            insert.Parameters.AddWithValue("$v", value);
            await insert.ExecuteNonQueryAsync();
        }

        var (count, samples) = await DatabaseUpgradeService.CountNonNumericAsync(connection, "Money", "Amount");

        count.Should().Be(2, "'N/A' و'—' بس هما اللي فعلاً مش أرقام بعد التطبيع");
        samples.Should().Contain("N/A");
        samples.Should().Contain("—");
    }
}
