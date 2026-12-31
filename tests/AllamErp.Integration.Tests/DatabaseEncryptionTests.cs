using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// بند ٩: تشفير قاعدة البيانات بكلمة سر عبر SQLCipher.
/// الاختبار بيبني قاعدة حقيقية، بيحوّلها مشفرة، ويتأكد إنها بتتفتح بكلمة السر بس،
/// وإن كود الاسترجاع بيرجّع الوصول، وإن المحاولات الغلط بتتقفل.
/// </summary>
public sealed class DatabaseEncryptionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-enc-{Guid.NewGuid():N}");
    private readonly string _database;

    public DatabaseEncryptionTests()
    {
        // لازم يتظبط قبل أول اتصال في العملية كلها، وإلا المكتبة بتثبّت محرك SQLite العادي.
        DatabaseEncryption.EnsureSqlCipher();
        Directory.CreateDirectory(_folder);
        _database = Path.Combine(_folder, "allam.db");
        CreatePlainDatabase();
    }

    private void CreatePlainDatabase()
    {
        DatabaseEncryption.EnsureSqlCipher();
        using var connection = new SqliteConnection($"Data Source={_database}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE Salaries (Id INTEGER PRIMARY KEY, Name TEXT, Net TEXT); " +
                              "INSERT INTO Salaries (Name, Net) VALUES ('محمد', '12000');";
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// بيفرّغ مجمع اتصالات SQLite (اللي بيسيب مقبض الملف مفتوح) وبينفّذ العملية،
    /// وبعيد المحاولة لو ويندوز رفض الوصول للملف لأن حد تاني ماسكه.
    /// </summary>
    private static T ReleaseFileHandle<T>(Func<T> action)
    {
        for (var attempt = 0; ; attempt++)
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try
            {
                return action();
            }
            catch (IOException) when (attempt < 10)
            {
                Thread.Sleep(150);
            }
        }
    }

    private static long CountRows(string path, string? password)
    {
        DatabaseEncryption.EnsureSqlCipher();
        using var connection = new SqliteConnection(DatabaseEncryption.WithPassword($"Data Source={path}", password));
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM Salaries";
        return (long)(command.ExecuteScalar() ?? 0L);
    }

    [Fact]
    public void Converting_a_plain_database_encrypts_it_and_the_password_is_required()
    {
        DatabaseEncryption.IsEncryptedFile(_database).Should().BeFalse();

        // التحويل بيفتح الملف للكتابة، ومجمع اتصالات SQLite ساعات لسه ماسك مقبض الملف
        // من إنشاء القاعدة في الـctor (شوفناه على runners ويندوز: «being used by another process»).
        // بنفرّغ المجمع ونعيد المحاولة كام مرة على قفل الملف — من غير ما نرخّي أي تحقق.
        var convert = ReleaseFileHandle(() => DatabaseEncryption.ConvertToEncrypted(_database, "Allam@2026Db"));
        convert.IsSuccess.Should().BeTrue(convert.IsFailure ? convert.Error.Message : string.Empty);

        DatabaseEncryption.IsEncryptedFile(_database).Should().BeTrue("ملف القاعدة بقى مشفر");

        CountRows(_database, "Allam@2026Db").Should().Be(1, "البيانات اتنقلت كاملة");

        // الملف نفسه بقى مشفّر: ترويسة SQLite اختفت.
        var header = ReleaseFileHandle(() => TestFiles.ReadAllBytes(_database));
        header.Take(15).Should().NotEqual(
            System.Text.Encoding.ASCII.GetBytes("SQLite format 3"), "الترويسة الأصلية اختفت");

        DatabaseEncryption.VerifyPassphrase(_database, "wrong-pass").IsFailure.Should().BeTrue();
        DatabaseEncryption.VerifyPassphrase(_database, "Allam@2026Db").IsSuccess.Should().BeTrue();

        // التحويل اتأكد إن الملف الجديد بيفتح بالمفتاح، فمينفعش تفضل نسخة أمان **غير مشفّرة**
        // جنب القاعدة: أي حد ياخدها يقرا الرواتب والأرصدة من غير كلمة سر.
        Directory.GetFiles(_folder, "*.plain-*.bak").Should().BeEmpty();
    }

    /// <summary>
    /// رقم إصدار القاعدة لازم يفضل زي ما هو بعد التشفير. من غيره التطبيق بيقرا صفر،
    /// فيعامله كإصدار ١ ويعيد مسار الترقية كله كل فتحة — نسخة أمان وإعادة تحويل أعمدة
    /// على قاعدة كبيرة، يعني دقايق انتظار عند كل تشغيل.
    /// </summary>
    [Fact]
    public void Encryption_keeps_the_database_version()
    {
        using (var connection = new SqliteConnection($"Data Source={_database};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 12";
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();

        var convert = ReleaseFileHandle(() => DatabaseEncryption.ConvertToEncrypted(_database, "Allam@2026Db"));
        convert.IsSuccess.Should().BeTrue(convert.IsFailure ? convert.Error.Message : string.Empty);

        ReadVersion(_database, "Allam@2026Db").Should().Be(12,
            "التشفير مينفعش يمسح إصدار القاعدة — وإلا الترقية تعيد نفسها كل فتحة");
    }

    [Fact]
    public void Changing_the_passphrase_keeps_the_version_too()
    {
        using (var connection = new SqliteConnection($"Data Source={_database};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 12";
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        DatabaseEncryption.ConvertToEncrypted(_database, "Old@2026Db").IsSuccess.Should().BeTrue();

        ReleaseFileHandle(() => DatabaseEncryption.ChangePassphrase(_database, "Old@2026Db", "New@2026Db"))
            .IsSuccess.Should().BeTrue();

        ReadVersion(_database, "New@2026Db").Should().Be(12, "تغيير الكلمة بيعيد التصدير، فلازم ينقل الإصدار معاه");
    }

    private static int ReadVersion(string databasePath, string passphrase)
    {
        DatabaseEncryption.EnsureSqlCipher();
        using var connection = new SqliteConnection(
            DatabaseEncryption.WithPassword($"Data Source={databasePath}", passphrase) + ";Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Changing_the_passphrase_keeps_the_data()
    {
        DatabaseEncryption.ConvertToEncrypted(_database, "Old@2026Db").IsSuccess.Should().BeTrue();

        var changed = DatabaseEncryption.ChangePassphrase(_database, "Old@2026Db", "New@2026Db");
        changed.IsSuccess.Should().BeTrue(changed.IsFailure ? changed.Error.Message : string.Empty);

        DatabaseEncryption.VerifyPassphrase(_database, "Old@2026Db").IsFailure.Should().BeTrue();
        CountRows(_database, "New@2026Db").Should().Be(1);
    }

    [Fact]
    public void Recovery_code_restores_access_when_the_password_is_forgotten()
    {
        DatabaseEncryption.ConvertToEncrypted(_database, "Forgotten@2026").IsSuccess.Should().BeTrue();

        var code = DatabaseEncryption.CreateRecoveryCode(_database, "Forgotten@2026");
        code.IsSuccess.Should().BeTrue(code.IsFailure ? code.Error.Message : string.Empty);
        DatabaseEncryption.HasRecoveryCode(_database).Should().BeTrue();

        // الملف نفسه مش بيحتوي كلمة السر نص صريح
        File.ReadAllText(DatabaseEncryption.RecoveryPathFor(_database)).Should().NotContain("Forgotten@2026");

        DatabaseEncryption.UnlockWithRecoveryCode(_database, "WRONG-CODE-1234").IsFailure.Should().BeTrue();

        var unlocked = DatabaseEncryption.UnlockWithRecoveryCode(_database, code.Value);
        unlocked.IsSuccess.Should().BeTrue(unlocked.IsFailure ? unlocked.Error.Message : string.Empty);
        unlocked.Value.Should().Be("Forgotten@2026");
    }

    [Fact]
    public void Five_wrong_attempts_lock_the_database_screen_for_fifteen_minutes()
    {
        DatabaseEncryption.LockedFor(_database).Should().BeNull();

        for (var i = 0; i < DatabaseEncryption.MaxAttempts; i++)
            DatabaseEncryption.RecordFailedAttempt(_database);

        var locked = DatabaseEncryption.LockedFor(_database);
        locked.Should().NotBeNull();
        locked!.Value.Should().BeGreaterThan(TimeSpan.FromMinutes(14));

        DatabaseEncryption.ClearAttempts(_database);
        DatabaseEncryption.LockedFor(_database).Should().BeNull();
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    [Fact]
    public void WithPassword_keeps_connection_pooling_enabled()
    {
        // الـpooling لازم يفضل شغال: من غيره كل scope بيدفع تكلفة اشتقاق
        // مفتاح SQLCipher وكاش صفحات بارد مع أول استعلام.
        var connection = DatabaseEncryption.WithPassword("Data Source=allam.db", "secret-pass");
        connection.Should().Contain("Password=secret-pass");
        connection.Should().NotContain("Pooling=False");

        DatabaseEncryption.WithPassword("Data Source=allam.db", null)
            .Should().Be("Data Source=allam.db");
    }
}
