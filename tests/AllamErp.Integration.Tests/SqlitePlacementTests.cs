using AllamErp.Infrastructure.Security;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// قاعدة SQLite على فولدر مشترك = تلف بيانات مش رسالة خطأ (WAL محتاج shared memory).
/// الاختبارات دي بتثبت الرفض قبل أي كتابة.
/// </summary>
public sealed class SqlitePlacementTests
{
    [Fact]
    public void A_local_database_path_is_accepted()
    {
        var path = Path.Combine(Path.GetTempPath(), $"allam-erp-local-{Guid.NewGuid():N}.db");
        File.WriteAllText(path, string.Empty);
        try
        {
            SqlitePlacement.EnsureLocalOnly(path).IsSuccess.Should().BeTrue();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(@"\\server\share\allam.db")]
    [InlineData(@"\\192.168.1.10\erp\allam.db")]
    [InlineData("//server/share/allam.db")]
    public void A_network_path_is_refused_with_a_clear_message(string path)
    {
        SqlitePlacement.IsNetworkPath(path).Should().BeTrue();

        var result = SqlitePlacement.EnsureLocalOnly(path);

        result.IsFailure.Should().BeTrue("SQLite على share بيتلف");
        result.Error.Code.Should().Be("db.placement.network");
        result.Error.Message.Should().Contain("شبكة");
        result.Error.Message.Should().Contain("SQL Server", "الرسالة لازم تقول البديل");
    }

    [Fact]
    public void A_database_file_locked_by_another_process_is_refused()
    {
        var path = Path.Combine(Path.GetTempPath(), $"allam-erp-locked-{Guid.NewGuid():N}.db");
        File.WriteAllText(path, "x");
        try
        {
            using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var result = SqlitePlacement.EnsureLocalOnly(path);

            result.IsFailure.Should().BeTrue();
            result.Error.Code.Should().Be("db.placement.locked");
            result.Error.Message.Should().Contain("مفتوح");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void The_path_is_read_from_the_connection_string()
    {
        SqlitePlacement.PathFrom("Data Source=C:\\ERP\\allam.db;Password=x")
            .Should().Be(@"C:\ERP\allam.db");
        SqlitePlacement.PathFrom("Data Source=:memory:").Should().BeNull();
        SqlitePlacement.PathFrom("Server=.;Database=erp").Should().BeNull();
    }
}
