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
}
