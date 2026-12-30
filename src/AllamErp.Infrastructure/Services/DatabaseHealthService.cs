using System.Globalization;
using System.Diagnostics;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

/// <summary>نتيجة فحص سلامة ملف القاعدة (بنود ٦٨ و٦٤).</summary>
public sealed record DatabaseIntegrityResult(bool Ok, string Message, int DurationMs, bool Full);

/// <summary>حجم جدول واحد في تقرير الحجم (بند ٧٠).</summary>
public sealed record TableSize(string Table, long Rows, long Bytes);

/// <summary>تقرير حجم القاعدة (بند ٧٠).</summary>
public sealed record DatabaseSizeReport(long FileBytes, long PageCount, long FreePages, long RowCount,
    IReadOnlyList<TableSize> Tables, bool OverLimit, int LimitMegabytes, string? ArchiveSuggestion)
{
    public long FileMegabytes => FileBytes / (1024 * 1024);
}

/// <summary>نتيجة «جرّب الاستعادة» (بند ٥٥).</summary>
public sealed record RestoreTestResult(bool Ok, string Message, int TableCount, long RowCount, int DurationMs);

/// <summary>
/// فحص صحة ملف القاعدة، وتجربة الاستعادة، ومراقبة الحجم (بنود ٥٥ و٦٤ و٦٨ و٧٠).
/// كل فحص بيتسجل بنتيجته عشان يبقى فيه أثر بدل «آخر مرة عملناه امتى».
/// </summary>
public sealed class DatabaseHealthService
{
    /// <summary>حد التنبيه الافتراضي لحجم القاعدة.</summary>
    public const int DefaultLimitMegabytes = 2048;

    public const string LimitKey = "Data.SizeLimitMegabytes";

    private readonly AppDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;

    public DatabaseHealthService(AppDbContext db, IClock clock, ICurrentUser currentUser)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
    }

    /// <summary>بند ٦٨: فحص سلامة الملف — سريع كل أسبوع، وفحص كامل عند الطلب.</summary>
    public async Task<DatabaseIntegrityResult> CheckFileAsync(bool full = false,
        CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        string message;
        var ok = true;

        try
        {
            if (_db.Database.IsSqlite())
            {
                var pragma = full ? "PRAGMA integrity_check" : "PRAGMA quick_check";
                var result = await ScalarAsync(pragma, cancellationToken);
                ok = string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
                message = ok ? "ملف القاعدة سليم" : (result ?? "الفحص رجع نتيجة غير معروفة");
            }
            else
            {
                var database = _db.Database.GetDbConnection().Database.Replace("]", "]]");
                var result = await ScalarAsync($"DBCC CHECKDB(N'[{database}]') WITH NO_INFOMSGS", cancellationToken);
                ok = true;
                message = string.IsNullOrWhiteSpace(result) ? "فحص SQL Server خلص بدون أخطاء" : result;
            }
        }
        catch (Exception ex)
        {
            ok = false;
            // التفاصيل التقنية بتتسجل في اللوج، والمستخدم بيشوف رسالة عربية مفهومة بس.
            System.Diagnostics.Debug.WriteLine($"database check failed: {ex}");
            message = "الفحص التلقائي ما اكتملش — جرّبه من شاشة الأدوات";
        }

        watch.Stop();
        await RecordAsync("database", ok ? 0 : 1, ok ? "ok" : "danger",
            ok ? "ملف القاعدة سليم" : "مشكلة في ملف القاعدة", message, watch.ElapsedMilliseconds, cancellationToken);

        return new DatabaseIntegrityResult(ok, message, (int)watch.ElapsedMilliseconds, full);
    }

    /// <summary>بند ٧٠: حجم الملف وحجم كل جدول، وتنبيه لو عدّى الحد.</summary>
    public async Task<DatabaseSizeReport> SizeAsync(CancellationToken cancellationToken = default)
    {
        long fileBytes = 0;
        long pageCount = 0;
        long freePages = 0;

        var dataSource = _db.Database.GetDbConnection().DataSource;
        if (!_db.Database.IsSqlite())
        {
            var size = await ScalarAsync("SELECT SUM(size) * 8 * 1024 FROM sys.database_files", cancellationToken);
            long.TryParse(size, out fileBytes);
        }
        else
        {
            if (File.Exists(dataSource)) fileBytes = new FileInfo(dataSource).Length;
            long.TryParse(await ScalarAsync("PRAGMA page_count", cancellationToken), out pageCount);
            long.TryParse(await ScalarAsync("PRAGMA freelist_count", cancellationToken), out freePages);
        }

        var tables = new List<TableSize>();
        long totalRows = 0;
        foreach (var table in await TableNamesAsync(cancellationToken))
        {
            var rows = await CountRowsAsync(table, cancellationToken);
            var bytes = await TableBytesAsync(table, cancellationToken);
            totalRows += rows;
            if (rows > 0 || bytes > 0) tables.Add(new TableSize(table, rows, bytes));
        }

        var limitMb = DefaultLimitMegabytes;
        var configured = await _db.AppSettings.AsNoTracking()
            .Where(s => s.Key == LimitKey).Select(s => s.Value).FirstOrDefaultAsync(cancellationToken);
        if (int.TryParse(configured, out var parsed) && parsed > 0) limitMb = parsed;

        var biggest = tables.OrderByDescending(t => t.Bytes).FirstOrDefault();
        var suggestion = biggest is null || biggest.Rows == 0
            ? null
            : $"أكبر جدول هو {biggest.Table} ({(biggest.Rows).ToString("N0", CultureInfo.InvariantCulture)} صف). لو المستندات القديمة كتير، " +
              "أرشفها من شاشة الأدوات (أرشفة المرفقات) وبعدها اعمل VACUUM.";

        return new DatabaseSizeReport(fileBytes, pageCount, freePages, totalRows,
            tables.OrderByDescending(t => t.Bytes).Take(30).ToList(),
            fileBytes >= (long)limitMb * 1024 * 1024, limitMb, suggestion);
    }

    /// <summary>
    /// بند ٥٥: «جرّب الاستعادة» — بنفتح النسخة على ملف مؤقت ونتأكد إنها سليمة وفيها بيانات،
    /// من غير ما نلمس قاعدة الشغل.
    /// </summary>
    public async Task<Result<RestoreTestResult>> TestRestoreAsync(string backupPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath))
            return Result.Failure<RestoreTestResult>(new Error("restoretest.missing", "ملف النسخة مش موجود"));

        var watch = Stopwatch.StartNew();
        var temp = Path.Combine(Path.GetTempPath(), $"allam-restore-test-{Guid.NewGuid():N}.db");
        var tables = 0;
        long rows = 0;
        var ok = true;
        var message = "النسخة سليمة وقابلة للاستعادة";

        try
        {
            // النسخة المشفّرة بتتفك لملف مؤقت قبل الفحص (بند ١٠).
            if (AllamErp.Infrastructure.Backup.BackupCrypto.IsEncryptedFile(backupPath))
            {
                var plain = await AllamErp.Infrastructure.Backup.BackupCrypto.DecryptToFileAsync(backupPath,
                    AllamErp.Infrastructure.Backup.BackupCrypto.DefaultKeyMaterial(), cancellationToken);
                File.Copy(plain, temp, overwrite: true);
                try { File.Delete(plain); } catch { /* مؤقت */ }
            }
            else
            {
                File.Copy(backupPath, temp, overwrite: true);
            }

            // قاعدة مشفّرة (SQLCipher): بعد فك تشفير النسخة لازم نفتحها بكلمة سر القاعدة نفسها،
            // وإلا الفحص بيرجع «file is not a database» على نسخة سليمة.
            var databasePassword = AllamErp.Infrastructure.Backup.BackupCrypto.ExtraSecret;
            if (!string.IsNullOrWhiteSpace(databasePassword))
                AllamErp.Infrastructure.Security.DatabaseEncryption.EnsureSqlCipher();

            // Pooling=False للملف المؤقت بس: الاتصال بيقفل فعليًا مع الـdispose
            // فيتمسح الملف، من غير ما نمسح Pool اتصال التطبيق الرئيسي.
            await using var connection = new SqliteConnection(AllamErp.Infrastructure.Security.DatabaseEncryption
                .WithPassword($"Data Source={temp};Mode=ReadOnly", databasePassword) + ";Pooling=False");
            await connection.OpenAsync(cancellationToken);

            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA integrity_check";
                var result = (await command.ExecuteScalarAsync(cancellationToken))?.ToString();
                ok = string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
                if (!ok) message = "فحص النسخة رجع: " + (result ?? "غير معروف");
            }

            if (ok)
            {
                var names = new List<string>();
                await using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
                    await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                    while (await reader.ReadAsync(cancellationToken)) names.Add(reader.GetString(0));
                }

                tables = names.Count;
                foreach (var name in names.Take(200))
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = $"SELECT COUNT(*) FROM \"{name.Replace("\"", "\"\"")}\"";
                    rows += Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken) ?? 0L);
                }

                if (tables == 0 || rows == 0)
                {
                    ok = false;
                    message = "النسخة بتفتح بس مفيهاش بيانات — مش نسخة صالحة للاستعادة";
                }
            }
        }
        catch (Exception ex)
        {
            // الرسالة العامة كانت بتخفي السبب الحقيقي (قفل ملف، كلمة سر، ملف ناقص)، فالتست
            // والتشخيص عند العميل كانوا بيقفوا عند «مش قابلة للاستعادة» من غير أي دليل.
            ok = false;
            // السبب الحقيقي (قفل ملف، كلمة سر، ملف تالف) بيتسجل مع الرسالة العربية —
            // من غير كده كل فشل بيبان «النسخة مش قابلة للاستعادة» ومحدش يعرف ليه.
            message = "النسخة مش قابلة للاستعادة — جرّب نسخة تانية أو اعمل نسخة جديدة (" + ex.GetType().Name + ": " + ex.Message + ")";
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* الملف المؤقت بيتسيب للنظام */ }
        }

        watch.Stop();
        _db.RestoreTestRuns.Add(new RestoreTestRun
        {
            At = _clock.UtcNow,
            FilePath = backupPath,
            Ok = ok,
            SizeBytes = new FileInfo(backupPath).Length,
            TableCount = tables,
            RowCount = rows,
            DurationMs = (int)watch.ElapsedMilliseconds,
            Note = Cut(message),
            UserName = _currentUser.UserName
        });
        await _db.SaveChangesAsync(cancellationToken);

        var result2 = new RestoreTestResult(ok, message, tables, rows, (int)watch.ElapsedMilliseconds);
        return ok ? Result.Success(result2) : Result.Failure<RestoreTestResult>(new Error("restoretest.failed", message));
    }

    /// <summary>بند ٥٥: تجربة الاستعادة الشهرية — آخر نسخة ناجحة، مرة كل شهر.</summary>
    public async Task<Result<RestoreTestResult>> RunMonthlyTestIfDueAsync(CancellationToken cancellationToken = default)
    {
        var last = await _db.RestoreTestRuns.AsNoTracking().OrderByDescending(r => r.At)
            .FirstOrDefaultAsync(cancellationToken);
        if (last is not null && (_clock.UtcNow - last.At).TotalDays < 30)
            return Result.Failure<RestoreTestResult>(new Error("restoretest.recent",
                $"آخر تجربة استعادة من {last.At:dd/MM/yyyy}"));

        var backup = await _db.BackupLogs.AsNoTracking()
            .Where(b => b.IntegrityOk && b.TriggerType != "restore" && b.TriggerType != "mirror")
            .OrderByDescending(b => b.At).FirstOrDefaultAsync(cancellationToken);
        if (backup is null || !File.Exists(backup.FilePath))
            return Result.Failure<RestoreTestResult>(new Error("restoretest.nobackup", "مفيش نسخة احتياطية نجحت لسه"));

        return await TestRestoreAsync(backup.FilePath, cancellationToken);
    }

    public Task<RestoreTestRun?> LastRestoreTestAsync(CancellationToken cancellationToken = default) =>
        _db.RestoreTestRuns.AsNoTracking().OrderByDescending(r => r.At).FirstOrDefaultAsync(cancellationToken);

    private async Task RecordAsync(string scope, int issues, string severity, string title, string detail, long ms,
        CancellationToken cancellationToken)
    {
        _db.IntegrityCheckRuns.Add(new IntegrityCheckRun
        {
            At = _clock.UtcNow,
            TriggerType = "database",
            Scope = scope,
            IssueCount = issues,
            DangerCount = severity == "danger" ? 1 : 0,
            WarnCount = severity == "warn" ? 1 : 0,
            DurationMs = (int)ms,
            Summary = Cut(title + ": " + detail),
            UserName = _currentUser.UserName
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task<List<string>> TableNamesAsync(CancellationToken cancellationToken)
    {
        var names = new List<string>();
        if (!_db.Database.IsSqlite()) return names;

        var connection = _db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) names.Add(reader.GetString(0));
        return names;
    }

    private async Task<long> CountRowsAsync(string table, CancellationToken cancellationToken)
    {
        try
        {
            var value = await ScalarAsync($"SELECT COUNT(*) FROM \"{table.Replace("\"", "\"\"")}\"", cancellationToken);
            return long.TryParse(value, out var rows) ? rows : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>حجم الجدول من dbstat؛ لو مش متاح في بناء SQLite بنرجع صفر بدل ما الفحص يفشل.</summary>
    private async Task<long> TableBytesAsync(string table, CancellationToken cancellationToken)
    {
        if (!_db.Database.IsSqlite()) return 0;
        try
        {
            var value = await ScalarAsync(
                $"SELECT SUM(pgsize) FROM dbstat WHERE name = '{table.Replace("'", "''")}'", cancellationToken);
            return long.TryParse(value, out var bytes) ? bytes : 0;
        }
        catch
        {
            return 0;
        }
    }

    private async Task<string?> ScalarAsync(string sql, CancellationToken cancellationToken)
    {
        var connection = _db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (await command.ExecuteScalarAsync(cancellationToken))?.ToString();
    }

    private static string Cut(string value) => value.Length <= 250 ? value : value[..250];
}
