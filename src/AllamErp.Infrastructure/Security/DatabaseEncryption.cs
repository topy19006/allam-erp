using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AllamErp.Shared;
using Microsoft.Data.Sqlite;

namespace AllamErp.Infrastructure.Security;

/// <summary>
/// كلمة سر قاعدة البيانات في الذاكرة أثناء التشغيل بس (بند ٩).
/// مش بتتكتب في أي إعداد ولا في أي ملف نص صريح.
/// </summary>
public sealed class DatabaseSecrets
{
    public string? Passphrase { get; private set; }
    public bool IsUnlocked => !string.IsNullOrEmpty(Passphrase);

    public void Set(string passphrase) => Passphrase = passphrase;
    public void Clear() => Passphrase = null;
}

/// <summary>
/// تشفير قاعدة البيانات بكلمة سر (بند ٩) عبر SQLCipher:
/// تحويل القاعدة الموجودة بأمان (نسخة أمان + sqlcipher_export + تحقق قبل الاستبدال)،
/// تغيير كلمة السر، كود استرجاع بيتحفظ مشفّرًا (لو محمد نسي كلمة السر)،
/// وحد لمحاولات كلمة السر الغلط.
///
/// <para>
/// <b>حدّ القفل بالظبط:</b> عدّاد المحاولات بيتحفظ في ملف جنب القاعدة، و`MemoryAttempts` نسخة
/// في الذاكرة بتغطي فشل/حذف الملف <i>داخل نفس الجلسة</i>. يعني العدّاد
/// <b>مقاوم للعبث داخل الجلسة، ومش مقاوم لإعادة التشغيل مع مسح الملف</b>:
/// اللي يقفل البرنامج، يمسح ملف العدّاد، ويفتح تاني — بيرجع لصفر محاولات.
/// </para>
/// <para>
/// القفل ده بيمنع المحاولة العابرة والخطأ البشري، <b>ومش</b> حد بيحاول بجد على الجهاز نفسه.
/// القفل الحقيقي ضد التخمين المتعمد لازم يكون في طبقة برّه الجهاز (تأخير/قفل على مستوى الحساب
/// أو السيرفر)، وده خارج نطاق الكلاس ده.
/// </para>
/// </summary>
public static class DatabaseEncryption
{
    private const string SqliteHeader = "SQLite format 3";
    public const int MaxAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    /// <summary>
    /// كلمة سر قاعدة البيانات من نص الاتصال الفعلي (لو القاعدة متشفرة). بنقراها من الاتصال
    /// نفسه مش من متغير عام، عشان كل جلسة تشوف الكلمة اللي بتفتح بيها فعلًا.
    /// </summary>
    public static string? PassphraseFrom(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return null;
        foreach (var part in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var index = part.IndexOf('=');
            if (index <= 0) continue;
            if (part[..index].Trim().Equals("Password", StringComparison.OrdinalIgnoreCase))
                return part[(index + 1)..].Trim();
        }

        return null;
    }

    private static int _providerReady;

    /// <summary>
    /// بتتأكد إن المحرك المستخدم هو SQLCipher. الحزمة القديمة (SQLite العادي) ممكن تكون
    /// موجودة في نفس المخرجات، فبنثبّت مشغّل SQLCipher صريح قبل أي اتصال.
    /// </summary>
    public static void EnsureSqlCipher()
    {
        if (Interlocked.Exchange(ref _providerReady, 1) == 1) return;

        try
        {
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_e_sqlcipher());
            SQLitePCL.raw.FreezeProvider();
        }
        catch (Exception)
        {
            // المشغّل اتظبط قبل كده — بنكمّل بيه.
        }
    }

    public static string RecoveryPathFor(string databasePath) => databasePath + ".recovery";
    public static string AttemptsPathFor(string databasePath) => databasePath + ".attempts";

    /// <summary>ملف القاعدة متشفر لو مش بيبدأ بترويسة SQLite المعروفة.</summary>
    public static bool IsEncryptedFile(string databasePath)
    {
        if (!File.Exists(databasePath)) return false;

        // بنقرأ بشارة مشاركة واسعة: الملف ممكن يكون مفتوح في نفس اللحظة (قاعدة شغالة أو تحويل).
        using var stream = new FileStream(databasePath, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        var header = new byte[16];
        var read = stream.Read(header, 0, header.Length);
        if (read < SqliteHeader.Length) return false;

        return !Encoding.ASCII.GetString(header, 0, SqliteHeader.Length).Equals(SqliteHeader, StringComparison.Ordinal);
    }

    /// <summary>
    /// بيضيف كلمة السر لنص الاتصال بتاع SQLite (SQLCipher).
    /// الـpooling شغال عمدًا: المفتاح بيتطبق مرة واحدة عند فتح الاتصال الفيزيائي
    /// (Microsoft.Data.Sqlite بيبعت PRAGMA key من كلمة السر اللي في نص الاتصال)،
    /// والاتصال الراجع للـpool بيحتفظ بالمفتاح وكاش الصفحات. من غير pooling كل
    /// scope جديد (كل شاشة) كان بيدفع تكلفة اشتقاق مفتاح SQLCipher كاملة وكاش بارد.
    /// العمليات اللي بتستبدل ملف القاعدة (تحويل/تغيير كلمة سر/استعادة) بتنادي
    /// ClearAllPools قبل الاستبدال، وعمليات التحقق المؤقتة بتضيف Pooling=False بنفسها.
    /// </summary>
    public static string WithPassword(string connectionString, string? passphrase) =>
        string.IsNullOrEmpty(passphrase) || connectionString.Contains("Password=", StringComparison.OrdinalIgnoreCase)
            ? connectionString
            : connectionString.TrimEnd(';') + $";Password={passphrase}";

    /// <summary>بيفتح القاعدة بكلمة السر ويتأكد إنها فعلاً المفتاح الصح.</summary>
    public static Result VerifyPassphrase(string databasePath, string passphrase)
    {
        if (string.IsNullOrEmpty(passphrase))
            return Result.Failure(new Error("dbpass.empty", "اكتب كلمة سر قاعدة البيانات"));

        try
        {
            EnsureSqlCipher();
            using var connection = new SqliteConnection(WithPassword($"Data Source={databasePath}", passphrase) + ";Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM sqlite_master";
            command.ExecuteScalar();
            return Result.Success();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 26 or 11 or 1)
        {
            return Result.Failure(new Error("dbpass.invalid", "كلمة سر قاعدة البيانات غير صحيحة"));
        }
        catch (Exception ex)
        {
            return Result.Failure(new Error("dbpass.invalid", "تعذر فتح قاعدة البيانات: " + ex.Message));
        }
    }

    /// <summary>رقم إصدار القاعدة (PRAGMA user_version) — بيتنقل يدويًا عند التصدير.</summary>
    private static int ReadUserVersion(string databasePath, string? passphrase = null)
    {
        var connectionString = passphrase is null
            ? $"Data Source={databasePath};Pooling=False"
            : WithPassword($"Data Source={databasePath}", passphrase) + ";Pooling=False";
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void WriteUserVersion(string databasePath, string passphrase, int version)
    {
        if (version <= 0) return;
        using var connection = new SqliteConnection(WithPassword($"Data Source={databasePath}", passphrase) + ";Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version = " + version.ToString(CultureInfo.InvariantCulture);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// تحويل قاعدة موجودة (غير مشفرة) لقاعدة مشفرة:
    /// نسخة أمان أول، تصدير لملف جديد بالمفتاح، تحقق إن الملف الجديد بيفتح، وبعدها استبدال.
    /// </summary>
    public static Result ConvertToEncrypted(string databasePath, string passphrase)
    {
        if (!File.Exists(databasePath))
            return Result.Failure(new Error("dbpass.missing", "ملف قاعدة البيانات غير موجود"));
        if (IsEncryptedFile(databasePath))
            return Result.Failure(new Error("dbpass.already", "قاعدة البيانات مشفرة بالفعل"));
        if (string.IsNullOrWhiteSpace(passphrase))
            return Result.Failure(new Error("dbpass.empty", "اكتب كلمة سر قاعدة البيانات"));

        // الرمز ده بيتعارض مع نص اتصال SQLite، فالقاعدة كانت بتتشفر بكلمة مش قادر يفتحها.
        if (passphrase.Contains(';'))
            return Result.Failure(new Error("dbpass.chars",
                "كلمة سر قاعدة البيانات مينفعش تحتوي علامة «;» — استبدلها برمز تاني."));

        var target = databasePath + ".encrypted";
        var safety = databasePath + $".plain-{DateTime.Now:yyyyMMdd-HHmmss}.bak";

        try
        {
            EnsureSqlCipher();
            if (File.Exists(target)) File.Delete(target);

            // ١) نسخة أمان من القاعدة الأصلية قبل أي حاجة.
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Copy(databasePath, safety, overwrite: false);

            // رقم إصدار القاعدة مش جزء من sqlcipher_export: من غير نقله، الملف المشفّر بيرجع
            // لإصدار صفر، والتطبيق يعيد مسار الترقية كله كل فتحة (نسخة أمان + تحويل أعمدة).
            var sourceVersion = ReadUserVersion(databasePath);

            // ٢) نسخة شغالة نشتغل عليها، وبنشفرها في مكانها بـPRAGMA rekey
            //    (SQLCipher بيقرا قاعدة عادية من غير مفتاح، والـrekey بيشفّرها كلها).
            // ٢) التصدير لملف جديد مفتوح بمفتاح (SQLCipher): sqlcipher_export بيشفّر الوجهة.
            using (var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = $"ATTACH DATABASE {Literal(target)} AS enc KEY {Literal(passphrase)}";
                command.ExecuteNonQuery();
                command.CommandText = "SELECT sqlcipher_export('enc')";
                command.ExecuteNonQuery();
                command.CommandText = "DETACH DATABASE enc";
                command.ExecuteNonQuery();
            }

            // ٢ب) نقل رقم الإصدار للملف المشفّر قبل أي تحقق أو استبدال.
            WriteUserVersion(target, passphrase, sourceVersion);

            // ٣) التحقق: الملف الجديد لازم يتفتح بالمفتاح، ويكون فعلاً مشفّر.
            var verify = VerifyPassphrase(target, passphrase);
            if (verify.IsFailure)
            {
                TryDelete(target);
                return Result.Failure(new Error("dbpass.export", "فشل تحويل القاعدة، ومفيش حاجة اتغيرت: " + verify.Error.Message));
            }

            if (!IsEncryptedFile(target))
            {
                TryDelete(target);
                return Result.Failure(new Error("dbpass.export",
                    "التحويل ماشتغلش: الملف فضل غير مشفّر، والقاعدة الأصلية زي ما هي"));
            }

            // ٤) الاستبدال بعد ما النسخة المشفرة اتأكدت.
            // لازم نفك كل الاتصالات قبل حذف الملف، وإلا ويندوز بيمنع الحذف (file in use).
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(databasePath);
            File.Move(target, databasePath);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            // نسخة الأمان كانت بتفضل جنب القاعدة **غير مشفّرة** (رواتب وأرصدة مقروءة من غير
            // كلمة سر)، وده بيهدّ الغرض من التشفير. التحويل اتأكد إن الملف الجديد بيفتح
            // بالمفتاح، فمفيش داعي نسيب نسخة مكشوفة.
            TryDelete(safety);
            return Result.Success();
        }
        catch (Exception ex)
        {
            TryDelete(target);
            return Result.Failure(new Error("dbpass.export", "فشل تحويل القاعدة، ومفيش حاجة اتغيرت: " + ex.Message));
        }
    }

    /// <summary>
    /// تغيير كلمة سر قاعدة مشفرة: إعادة تصدير بمفتاح جديد بعد نسخة أمان.
    /// بيرجّع كود استرجاع جديد (لو كان فيه كود محفوظ) — الكود القديم كان بيفضل بيشير
    /// للكلمة القديمة فماكانش بيفتح القاعدة بعد التغيير.
    /// </summary>
    public static Result<string> ChangePassphrase(string databasePath, string currentPassphrase, string newPassphrase)
    {
        if (string.IsNullOrWhiteSpace(newPassphrase) || newPassphrase.Length < 8)
            return Result.Failure<string>(new Error("dbpass.weak", "كلمة سر قاعدة البيانات لازم تكون 8 حروف على الأقل"));

        if (newPassphrase.Contains(';'))
            return Result.Failure<string>(new Error("dbpass.chars",
                "كلمة سر قاعدة البيانات مينفعش تحتوي علامة «;» — الرمز ده بيتعارض مع نص الاتصال. استبدله برمز تاني."));

        var verify = VerifyPassphrase(databasePath, currentPassphrase);
        if (verify.IsFailure) return Result.Failure<string>(verify.Error);

        var target = databasePath + ".rekeyed";
        var safety = databasePath + $".before-rekey-{DateTime.Now:yyyyMMdd-HHmmss}.bak";

        try
        {
            EnsureSqlCipher();
            if (File.Exists(target)) File.Delete(target);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Copy(databasePath, safety, overwrite: false);

            // نفس قاعدة التحويل: تغيير الكلمة بيعيد التصدير، فلازم رقم الإصدار ينتقل معاه.
            var sourceVersion = ReadUserVersion(databasePath, currentPassphrase);

            using (var connection = new SqliteConnection(WithPassword($"Data Source={databasePath}", currentPassphrase) + ";Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = $"ATTACH DATABASE {Literal(target)} AS enc KEY {Literal(newPassphrase)}";
                command.ExecuteNonQuery();
                command.CommandText = "SELECT sqlcipher_export('enc')";
                command.ExecuteNonQuery();
                command.CommandText = "DETACH DATABASE enc";
                command.ExecuteNonQuery();
            }

            WriteUserVersion(target, newPassphrase, sourceVersion);

            var check = VerifyPassphrase(target, newPassphrase);
            if (check.IsFailure)
            {
                TryDelete(target);
                return Result.Failure<string>(new Error("dbpass.rekey", "فشل تغيير كلمة السر، والقاعدة زي ما هي"));
            }

            // لازم نفك كل الاتصالات قبل حذف الملف، وإلا ويندوز بيمنع الحذف (file in use).
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(databasePath);
            File.Move(target, databasePath);
            var afterReplace = VerifyPassphrase(databasePath, newPassphrase);
            if (afterReplace.IsFailure) return Result.Failure<string>(afterReplace.Error);

            // نسخة الأمان دي بتتفتح بالكلمة **القديمة** — لو فضلت، أي حد يعرف الكلمة القديمة
            // (موظف قديم مثلًا) يقدر يقرا القاعدة كاملة. بتتشال بعد ما الملف الجديد اتأكد.
            TryDelete(safety);

            // كود الاسترجاع القديم كان ملفوف بالكلمة القديمة، فبيبقى مش بيفتح القاعدة.
            // بنولّد كود جديد بنفس الكلمة الجديدة ونرجّعه للمستخدم يعرضه.
            if (!HasRecoveryCode(databasePath)) return Result.Success(string.Empty);

            var freshCode = GenerateRecoveryCode();
            var rewrite = WriteRecoveryCode(databasePath, newPassphrase, freshCode);
            return rewrite.IsFailure
                ? Result.Failure<string>(rewrite.Error)
                : Result.Success(freshCode);
        }
        catch (Exception ex)
        {
            TryDelete(target);
            return Result.Failure<string>(new Error("dbpass.rekey", "تعذر تغيير كلمة السر: " + ex.Message));
        }
    }

    /// <summary>
    /// كود الاسترجاع: بيتعرض مرة واحدة، وكلمة سر القاعدة بتتحفظ ملفوفة بمفتاح مشتق من الكود
    /// في ملف جنب القاعدة. الكود نفسه مش متخزن، فمحدش يقدر يقرا كلمة السر من الملف لوحده.
    /// </summary>
    public static Result<string> CreateRecoveryCode(string databasePath, string passphrase)
    {
        var code = GenerateRecoveryCode();
        var write = WriteRecoveryCode(databasePath, passphrase, code);
        return write.IsFailure ? Result.Failure<string>(write.Error) : Result.Success(code);
    }

    /// <summary>
    /// كود استرجاع جديد بالشكل اللي بيتعرض للمستخدم (٤ مجموعات × ٥ حروف) — من غير ما يكتب أي ملف.
    /// الشاشة بتعرضه وتستنى تأكيد إنه اتحفظ، وبعدها بتنادي WriteRecoveryCode بنفس الكود.
    /// </summary>
    public static string NewRecoveryCode() => GenerateRecoveryCode();

    /// <summary>بيكتب ملف الاسترجاع (كلمة السر ملفوفة بمفتاح مشتق من الكود) جنب قاعدة البيانات.</summary>
    public static Result WriteRecoveryCode(string databasePath, string passphrase, string code)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(code))
                return Result.Failure(new Error("dbpass.recovery", "كود الاسترجاع فاضي"));

            var salt = RandomNumberGenerator.GetBytes(16);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(NormalizeCode(code)), salt, 120_000,
                HashAlgorithmName.SHA256, 32);

            var plain = Encoding.UTF8.GetBytes(passphrase);
            var cipher = new byte[plain.Length];
            var tag = new byte[16];
            using (var aes = new AesGcm(key, tag.Length))
            {
                aes.Encrypt(nonce, plain, cipher, tag);
            }

            var payload = new RecoveryFile
            {
                Salt = Convert.ToBase64String(salt),
                Nonce = Convert.ToBase64String(nonce),
                Tag = Convert.ToBase64String(tag),
                Cipher = Convert.ToBase64String(cipher),
                MachineId = Licensing.MachineFingerprint.Compute(),
                CreatedAt = DateTime.UtcNow
            };

            File.WriteAllText(RecoveryPathFor(databasePath),
                JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
            return Result.Success();
        }
        catch (Exception ex)
        {
            return Result.Failure(new Error("dbpass.recovery", "تعذر حفظ كود الاسترجاع: " + ex.Message));
        }
    }

    public static bool HasRecoveryCode(string databasePath) => File.Exists(RecoveryPathFor(databasePath));

    /// <summary>بيفك كلمة سر القاعدة بكود الاسترجاع (لو اتنست كلمة السر).</summary>
    public static Result<string> UnlockWithRecoveryCode(string databasePath, string code)
    {
        var path = RecoveryPathFor(databasePath);
        if (!File.Exists(path))
            return Result.Failure<string>(new Error("dbpass.noRecovery",
                "مفيش كود استرجاع محفوظ للجهاز ده. تواصل مع الدعم"));

        try
        {
            var payload = JsonSerializer.Deserialize<RecoveryFile>(File.ReadAllText(path));
            if (payload is null)
                return Result.Failure<string>(new Error("dbpass.recovery", "ملف الاسترجاع غير صالح"));

            var salt = Convert.FromBase64String(payload.Salt);
            var key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(NormalizeCode(code)), salt, 120_000,
                HashAlgorithmName.SHA256, 32);

            var cipher = Convert.FromBase64String(payload.Cipher);
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(key, 16))
            {
                aes.Decrypt(Convert.FromBase64String(payload.Nonce), cipher, Convert.FromBase64String(payload.Tag), plain);
            }

            var passphrase = Encoding.UTF8.GetString(plain);
            var verify = VerifyPassphrase(databasePath, passphrase);
            return verify.IsFailure
                ? Result.Failure<string>(new Error("dbpass.recovery", "كود الاسترجاع لا يفتح قاعدة البيانات دي"))
                : Result.Success(passphrase);
        }
        catch (CryptographicException)
        {
            return Result.Failure<string>(new Error("dbpass.recovery", "كود الاسترجاع غير صحيح"));
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("dbpass.recovery", "تعذر استخدام كود الاسترجاع: " + ex.Message));
        }
    }

    /// <summary>محاولة فاشلة: بيتسجل عددها ووقت آخر محاولة، وبعد ٥ محاولات البرنامج يقفل ١٥ دقيقة.</summary>
    public static Result<int> RecordFailedAttempt(string databasePath)
    {
        var state = ReadAttempts(databasePath);
        state.Count++;
        state.LastAt = DateTime.UtcNow;
        WriteAttempts(databasePath, state);
        return Result.Success(state.Count);
    }

    public static void ClearAttempts(string databasePath)
    {
        // الـmemory بيتفضّى مع الملف، وإلا محاولة ناجحة كانت هتفضل محسوبة.
        MemoryAttempts.TryRemove(databasePath, out _);
        TryDelete(AttemptsPathFor(databasePath));
    }

    public static TimeSpan? LockedFor(string databasePath)
    {
        var state = ReadAttempts(databasePath);
        if (state.Count < MaxAttempts || state.LastAt is null) return null;

        var until = state.LastAt.Value + LockoutDuration;
        var left = until - DateTime.UtcNow;
        return left > TimeSpan.Zero ? left : null;
    }

    public static int AttemptsLeft(string databasePath)
    {
        var state = ReadAttempts(databasePath);
        return Math.Max(0, MaxAttempts - state.Count);
    }

    private static string GenerateRecoveryCode()
    {
        const string alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";
        var bytes = RandomNumberGenerator.GetBytes(20);
        var builder = new StringBuilder();
        for (var i = 0; i < bytes.Length; i++)
        {
            if (i > 0 && i % 5 == 0) builder.Append('-');
            builder.Append(alphabet[bytes[i] % alphabet.Length]);
        }

        return builder.ToString();
    }

    private static string NormalizeCode(string code) =>
        new(code.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>نص SQL آمن: علامة التنصيص الواحدة بتتضاعف.</summary>
    private static string Literal(string value) => "'" + value.Replace("'", "''") + "'";

    /// <summary>
    /// نسخة من عدّاد المحاولات في الذاكرة: لو ملف العدّاد اتقفل أو الكتابة عليه فشلت، القفل لازم
    /// يفضل شغّال. من غير النسخة دي فشل الكتابة = **محاولات غير محدودة** — يعني الحماية مش موجودة
    /// ومحدش عارف. الحل مش لوج: العدّاد نفسه لازم يفضل حي.
    /// <para>
    /// <b>محدودة بالجلسة:</b> الذاكرة بتتفضّي مع إعادة تشغيل البرنامج. بعد إعادة التشغيل مع مسح ملف
    /// العدّاد، `Math.Max` بين الملف (صفر) والذاكرة (فاضية) بيرجّع صفر — يعني العدّاد اتصفّر.
    /// النسخة دي بتحمي من محاولة عابرة، مش من حد بيحاول بجد. التفاصيل في `docs/DataSafety.md`.
    /// </para>
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, AttemptState> MemoryAttempts =
        new(StringComparer.OrdinalIgnoreCase);

    private static AttemptState ReadAttempts(string databasePath)
    {
        var memory = MemoryAttempts.TryGetValue(databasePath, out var cached) ? cached : null;
        try
        {
            var path = AttemptsPathFor(databasePath);
            if (!File.Exists(path)) return memory ?? new AttemptState();

            var stored = JsonSerializer.Deserialize<AttemptState>(File.ReadAllText(path)) ?? new AttemptState();
            if (memory is null) return stored;

            // الأخطر هو الأعلى: ملف اتعدّل أو اتمسح مايفتحش الباب تاني في نفس الجلسة.
            return new AttemptState
            {
                Count = Math.Max(stored.Count, memory.Count),
                LastAt = stored.LastAt is null ? memory.LastAt
                    : memory.LastAt is null ? stored.LastAt
                    : (stored.LastAt > memory.LastAt ? stored.LastAt : memory.LastAt)
            };
        }
        catch (Exception ex)
        {
            AllamErp.Application.Services.Swallow.Note(ex, "DatabaseEncryption.ReadAttempts");
            return memory ?? new AttemptState();
        }
    }

    private static void WriteAttempts(string databasePath, AttemptState state)
    {
        // الذاكرة الأول: لو الملف فشل، القفل بيفضل شغّال في الجلسة الحالية.
        MemoryAttempts[databasePath] = state;
        try
        {
            File.WriteAllText(AttemptsPathFor(databasePath), JsonSerializer.Serialize(state));
        }
        catch (Exception ex)
        {
            AllamErp.Application.Services.Swallow.Note(ex, "DatabaseEncryption.WriteAttempts");
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private sealed class RecoveryFile
    {
        public string Salt { get; set; } = string.Empty;
        public string Nonce { get; set; } = string.Empty;
        public string Tag { get; set; } = string.Empty;
        public string Cipher { get; set; } = string.Empty;
        public string MachineId { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    private sealed class AttemptState
    {
        public int Count { get; set; }
        public DateTime? LastAt { get; set; }
    }

    /// <summary>وصف عربي لحالة القاعدة — بيتعرض في شاشة حالة النظام.</summary>
    public static string Describe(string databasePath) => IsEncryptedFile(databasePath)
        ? "قاعدة البيانات مشفّرة بكلمة سر (SQLCipher)"
        : "قاعدة البيانات غير مشفّرة — فعّل التشفير من إعدادات الأمان";

    public static string FormatLockout(TimeSpan left) =>
        left.TotalMinutes.ToString("0", CultureInfo.InvariantCulture);
}
