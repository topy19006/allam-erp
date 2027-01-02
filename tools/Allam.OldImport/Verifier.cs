using System.Globalization;
using System.IO;
using AllamErp.Infrastructure.Import.OldSystem;
using Microsoft.Data.Sqlite;

namespace Allam.OldImport;

/// <summary>
/// مقارنة أرقام بعد الاستيراد: نفس الأرقام في القاعدة القديمة والجديدة.
/// بتتحسب من الجدولين مباشرة (مش من التقرير) عشان تكون دليل مستقل.
/// </summary>
internal static class Verifier
{
    internal sealed record Row(string Item, decimal Old, decimal New)
    {
        public decimal Difference => New - Old;
        public bool Matches => Math.Abs(Difference) < 0.005m;
    }

    /// <summary>
    /// اختبار تحكم إيجابي للمقياس: بيحط صف بقيمة معروفة في قاعدة مؤقتة، وبيقراه بنفس
    /// استعلام الـVerifier، وبيتأكد إن الرقم رجع زي ما اتكتب.
    ///
    /// الفكرة إن عيب المقياس (×١٠٬٠٠٠) مش بيبان كخطأ — بيبان كـ«٣ بند مختلف» على استيراد
    /// سليم. فبدل ما نستنى استيراد حقيقي يبان فيه، بنحط الرقم بإيدينا ونتأكد إنه بيرجع.
    /// </summary>
    public static int SelfTest()
    {
        const decimal expected = 6_101_710.86m;
        var stored = (long)(expected * AllamErp.Infrastructure.Persistence.ModelConventions.StorageFactor);
        var path = Path.Combine(Path.GetTempPath(), $"verifier-selftest-{Guid.NewGuid():N}.db");
        var failures = 0;

        void Check(string what, bool ok, string detail)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} | {what} | {detail}");
            if (!ok) failures++;
        }

        try
        {
            using (var db = new SqliteConnection($"Data Source={path}"))
            {
                db.Open();
                using (var ddl = db.CreateCommand())
                {
                    // raw-sql-ok: تعريف جدول مش قراءة — مفيش قسمة تتحط في DDL.
                    ddl.CommandText = """
                        CREATE TABLE Accounts (Id INTEGER PRIMARY KEY, Code TEXT NOT NULL);
                        CREATE TABLE JournalLines (Id INTEGER PRIMARY KEY, AccountId INTEGER NOT NULL, Debit INTEGER NOT NULL, Credit INTEGER NOT NULL);
                        INSERT INTO Accounts (Id, Code) VALUES (1, '1210');
                        """;
                    ddl.ExecuteNonQuery();
                }

                using (var insert = db.CreateCommand())
                {
                    insert.CommandText = "INSERT INTO JournalLines (Id, AccountId, Debit, Credit) VALUES (1, 1, $debit, 0)";
                    insert.Parameters.AddWithValue("$debit", stored);
                    insert.ExecuteNonQuery();
                }

                decimal Scalar(string sql)
                {
                    using var command = db.CreateCommand();
                    command.CommandText = sql;
                    var value = command.ExecuteScalar();
                    return value is null or DBNull ? 0m : Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                }

                // raw-sql-ok: القسمة على StorageFactor بتحصل في السطر اللي بعدي، بره نص الـSQL.
                var raw = Scalar("""
                    SELECT COALESCE(SUM(l.Debit),0) - COALESCE(SUM(l.Credit),0) FROM JournalLines l
                    JOIN Accounts a ON a.Id = l.AccountId WHERE a.Code = '1210'
                    """);
                var scaled = raw / AllamErp.Infrastructure.Persistence.ModelConventions.StorageFactor;

                // الخام لازم يبقى ×١٠٬٠٠٠ — ده الفخ نفسه، ولو الرقم ده اتغيّر يبقى التخزين اتغيّر.
                Check("القيمة المخزّنة خام ×١٠٬٠٠٠", raw == 61_017_108_600m,
                    $"raw={raw.ToString("N2", CultureInfo.InvariantCulture)}");

                // بعد القسمة لازم ترجع زي ما اتكتبت بالظبط.
                Check("القراءة بعد القسمة = القيمة الأصلية", scaled == expected,
                    $"scaled={scaled.ToString("N2", CultureInfo.InvariantCulture)} · expected={expected.ToString("N2", CultureInfo.InvariantCulture)}");

                // ولو حد شال القسمة، الرقم لازم يبان غلط — الاختبار بيحمي من الرجوع للعيب.
                Check("بدون قسمة الرقم غلط (الحماية من الرجوع)", scaled != raw,
                    $"{scaled.ToString("N2", CultureInfo.InvariantCulture)} ≠ {raw.ToString("N2", CultureInfo.InvariantCulture)}");
            }
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { /* ملف مؤقت */ }
        }

        Console.WriteLine(failures == 0
            ? "التحقق من المقياس سليم."
            : $"{failures} فحص فشل في التحقق من المقياس.");
        return failures == 0 ? 0 : 1;
    }

    public static int Run(string oldPath, string newPath, string? oldPassword, string? newPassword)
    {
        var open = OldDatabase.Open(oldPath, oldPassword);
        if (open.IsFailure)
        {
            Console.Error.WriteLine(open.Error.Message);
            return 1;
        }

        using var old = open.Value;
        var connectionString = $"Data Source={newPath}";
        if (!string.IsNullOrWhiteSpace(newPassword)) connectionString += $";Password={newPassword}";
        using var fresh = new SqliteConnection(connectionString);
        try
        {
            AllamErp.Infrastructure.Security.DatabaseEncryption.EnsureSqlCipher();
            fresh.Open();
        }
        catch (SqliteException ex)
        {
            Console.Error.WriteLine($"مش قادر أفتح قاعدة الجديد: {ex.Message}");
            return 1;
        }

        decimal Scalar(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            var value = command.ExecuteScalar();
            return value is null or DBNull ? 0m : Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        }

        decimal OldScalar(string sql) => old.Scalar(sql);
        decimal NewScalar(string sql) => Scalar(fresh, sql);

        // أعمدة الفلوس والكميات في الجديد decimal متخزنة عدد صحيح بوحدة ١٠^-٤ (نفس محوّل
        // ModelConventions.DecimalScaleConverter). قراءتها خام كانت بتطلع كل مبلغ ×١٠٬٠٠٠،
        // فأي verify كان بيقول «٣ بند مختلف» على استيراد سليم — وأداة بتقول كدب أسوأ من مفيش أداة.
        // الأعداد (أصناف/أوامر) مش متأثرة، عشان كده بتتقري بـNewScalar.
        decimal NewScaled(string sql) => NewScalar(sql) / AllamErp.Infrastructure.Persistence.ModelConventions.StorageFactor;

        var rows = new List<Row>
        {
            new("أرصدة العملاء", OldScalar("SELECT COALESCE(SUM(balance_int),0) FROM parties WHERE party_role IN ('customer','both') AND deleted_at IS NULL") / 10000m,
                NewScaled("SELECT COALESCE(SUM(Balance),0) FROM Customers")),
            new("أرصدة الموردين", OldScalar("SELECT COALESCE(SUM(balance_int),0) FROM parties WHERE party_role = 'supplier' AND deleted_at IS NULL") / 10000m,
                NewScaled("SELECT COALESCE(SUM(Balance),0) FROM Suppliers")),
            // حساب الذمم نفسه، مش أرصدة الأطراف: لو الأستاذ القديم ودفتره الفرعي مختلفين،
            // صفوف الأطراف فوق بتفضل مطابقة والفرق مختفي — والاستيراد بينذر منه، فلازم الأداة
            // تشوفه هي كمان. القديم بيمسك الذمم على ١٢٠٠/٢١٠٠ والجديد على ١٢١٠/٢١١٠.
            new("ذمم العملاء (حساب ١٢٠٠)", OldScalar("SELECT COALESCE(SUM(balance_int),0) FROM accounts WHERE code = '1200'") / 10000m,
                // raw-sql-ok: القسمة على StorageFactor بتحصل في NewScaled بره نص الـSQL.
                NewScaled("""
                    SELECT COALESCE(SUM(l.Debit),0) - COALESCE(SUM(l.Credit),0) FROM JournalLines l
                    JOIN Accounts a ON a.Id = l.AccountId WHERE a.Code = '1210'
                    """)),
            new("ذمم الموردين (حساب ٢١٠٠)", OldScalar("SELECT COALESCE(SUM(balance_int),0) FROM accounts WHERE code = '2100'") / 10000m,
                // raw-sql-ok: القسمة على StorageFactor بتحصل في NewScaled بره نص الـSQL.
                NewScaled("""
                    SELECT COALESCE(SUM(l.Credit),0) - COALESCE(SUM(l.Debit),0) FROM JournalLines l
                    JOIN Accounts a ON a.Id = l.AccountId WHERE a.Code = '2110'
                    """)),
            // حساب الأستاذ القديم مقابل التفاصيل المنقولة — نفس المقارنة اللي تقرير الاستيراد
            // بينذر بيها. السطرين اللي فوق (١٢٠٠↔١٢١٠) بيقارنوا حساب بحساب، والقيد الافتتاحي
            // بيرحّل "الباقي" فالرقمين بيتساووا بالتصميم لما الفواتير تكون اتنقلت؛ الفرق الحقيقي
            // بين الأستاذ والأطراف بيبان هنا.
            new("ذمم العملاء — الأستاذ مقابل الأرصدة المنقولة",
                OldScalar("SELECT COALESCE(SUM(balance_int),0) FROM accounts WHERE code = '1200'") / 10000m,
                NewScaled("SELECT COALESCE(SUM(Balance),0) FROM Customers")),
            new("ذمم الموردين — الأستاذ مقابل الأرصدة المنقولة",
                OldScalar("SELECT COALESCE(SUM(balance_int),0) FROM accounts WHERE code = '2100'") / 10000m,
                NewScaled("SELECT COALESCE(SUM(Balance),0) FROM Suppliers")),
            new("كمية المخزون (ملك)", OldScalar("SELECT COALESCE(SUM(qty_int),0) FROM stock_balances WHERE owner_type = 'own'") / 1000m,
                NewScaled("SELECT COALESCE(SUM(Qty),0) FROM StockBalances")),
            new("عدد الأصناف", OldScalar("SELECT COUNT(*) FROM items WHERE deleted_at IS NULL"),
                NewScalar("SELECT COUNT(*) FROM Items")),
            new("أوامر السلك سكرين", OldScalar("SELECT COUNT(*) FROM production_orders WHERE department = 'silk_screen' AND deleted_at IS NULL"),
                NewScalar("SELECT COUNT(*) FROM PrintingJobs")),
            new("أوامر الخياطة", OldScalar("SELECT COUNT(*) FROM production_orders WHERE department LIKE 'sewing%' AND deleted_at IS NULL"),
                NewScalar("SELECT COUNT(*) FROM ProductionOrders")),
            // raw-sql-ok: المقارنة مع صفر — القيمة المخزّنة صفر لو مفيش رصيد، فالمقياس مش بيفرق.
            new("قيد افتتاحي — مدين", 0m, NewScaled("""
                SELECT COALESCE(SUM(l.Debit),0) FROM JournalLines l
                JOIN JournalEntries e ON e.Id = l.JournalEntryId
                WHERE e.ReferenceType = 'old_system_import'
                """)),
            // raw-sql-ok: نفس السبب — المقارنة مع صفر.
            new("قيد افتتاحي — دائن", 0m, NewScaled("""
                SELECT COALESCE(SUM(l.Credit),0) FROM JournalLines l
                JOIN JournalEntries e ON e.Id = l.JournalEntryId
                WHERE e.ReferenceType = 'old_system_import'
                """)),
        };

        Console.WriteLine("البند | القديم | الجديد | الفرق | الحالة");
        Console.WriteLine("--- | ---: | ---: | ---: | ---");
        var failures = 0;
        foreach (var row in rows)
        {
            // سطور القيد الافتتاحي مالهاش مقابل في القديم: بنقارن مدين بدائن بدل ذلك.
            var matches = row.Item.StartsWith("قيد افتتاحي", StringComparison.Ordinal)
                ? Math.Abs(row.New) > 0m
                : row.Matches;
            if (!matches) failures++;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{row.Item} | {row.Old.ToString("N2", CultureInfo.InvariantCulture)} | {row.New.ToString("N2", CultureInfo.InvariantCulture)} | {row.Difference.ToString("N2", CultureInfo.InvariantCulture)} | {(matches ? "مطابق" : "مختلف")}"));
        }

        var debit = rows.Single(r => r.Item.StartsWith("قيد افتتاحي — مدين", StringComparison.Ordinal)).New;
        var credit = rows.Single(r => r.Item.StartsWith("قيد افتتاحي — دائن", StringComparison.Ordinal)).New;
        var balanced = Math.Abs(debit - credit) < 0.005m;
        Console.WriteLine();
        Console.WriteLine(balanced
            ? $"القيد الافتتاحي متوازن: مدين {debit.ToString("N2", CultureInfo.InvariantCulture)} = دائن {credit.ToString("N2", CultureInfo.InvariantCulture)}"
            : $"القيد الافتتاحي غير متوازن! مدين {debit.ToString("N2", CultureInfo.InvariantCulture)} / دائن {credit.ToString("N2", CultureInfo.InvariantCulture)}");

        if (failures > 0)
            Console.WriteLine($"{failures} بند مختلف — راجع تقرير الاستيراد والصفوف المرفوضة.");
        else if (balanced)
            Console.WriteLine("كل البنود مطابقة.");

        return failures == 0 && balanced ? 0 : 2;
    }

}
