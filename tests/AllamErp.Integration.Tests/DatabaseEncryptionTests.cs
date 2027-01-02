using System.Text;
using AllamErp.Infrastructure.Security;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// السؤال اللي محمد بيسأله: «حد يفتح قاعدة البيانات ويشوف أسعاري؟»
/// الاختبار ده بيقفل الملف ويفتحه زي أي حد معاه الملف بس — من غير كلمة السر.
/// </summary>
public sealed class DatabaseEncryptionTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-cipher-{Guid.NewGuid():N}.db");
    private const string Passphrase = "كلمة-سر-الورشة-2027";

    public DatabaseEncryptionTests() => DatabaseEncryption.EnsureSqlCipher();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try { if (File.Exists(_path + suffix)) File.Delete(_path + suffix); } catch (IOException) { }
        }
    }

    private void CreateEncryptedDatabase()
    {
        var connectionString = DatabaseEncryption.WithPassword($"Data Source={_path}", Passphrase) + ";Pooling=False";
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE Items (Code TEXT, Name TEXT, SalePrice TEXT);
            INSERT INTO Items (Code, Name, SalePrice) VALUES ('T-SHIRT', 'تيشيرت قطن', '245.50');
            """;
        command.ExecuteNonQuery();
    }

    [Fact]
    public void The_database_file_does_not_open_without_the_password()
    {
        CreateEncryptedDatabase();

        // ١) الملف مش بيبدأ بترويسة SQLite المعروفة.
        DatabaseEncryption.IsEncryptedFile(_path).Should().BeTrue("الملف متشفّر");

        // ٢) ولا بايت واحد من أسماء الأصناف أو السعر ظاهر في الملف (زي ما أداة sqlite3 العادية هتقراه).
        var bytes = File.ReadAllBytes(_path);
        var text = Encoding.UTF8.GetString(bytes);
        text.Should().NotContain("T-SHIRT");
        text.Should().NotContain("تيشيرت");
        text.Should().NotContain("245.50");
        text.Should().NotContain("Items");

        // ٣) وفتحه من غير كلمة السر بيفشل.
        var plain = new SqliteConnection($"Data Source={_path};Pooling=False");
        var open = () =>
        {
            plain.Open();
            using var command = plain.CreateCommand();
            command.CommandText = "SELECT count(*) FROM Items";
            command.ExecuteScalar();
        };
        open.Should().Throw<SqliteException>("من غير كلمة السر الملف مش قاعدة بيانات مفهومة");

        // ٤) وكلمة السر الغلط كمان بتترفض.
        DatabaseEncryption.VerifyPassphrase(_path, "غلط").IsFailure.Should().BeTrue();
        DatabaseEncryption.VerifyPassphrase(_path, Passphrase).IsSuccess.Should().BeTrue();
    }
}
