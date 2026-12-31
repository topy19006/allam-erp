using System.Globalization;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using Microsoft.Data.Sqlite;

namespace AllamErp.Infrastructure.Import.OldSystem;

/// <summary>
/// صف واحد من قاعدة النظام القديم (Electron + Drizzle). القيم بتتقرا باسم العمود،
/// وأي عمود مش موجود بيرجع null بدل ما يرمي — الفحص بيتم مرة واحدة قبل القراءة.
/// </summary>
public sealed class OldRow
{
    private readonly Dictionary<string, object?> _values;

    public OldRow(Dictionary<string, object?> values) => _values = values;

    public long Id => Long("id") ?? 0;

    public bool Has(string column) => _values.ContainsKey(column);

    public object? Raw(string column) => _values.TryGetValue(column, out var value) ? value : null;

    /// <summary>نص مقصوص؛ فاضي = null.</summary>
    public string? Text(string column)
    {
        var raw = Raw(column);
        var text = raw switch
        {
            null or DBNull => null,
            string s => s,
            byte[] bytes => System.Text.Encoding.UTF8.GetString(bytes),
            _ => Convert.ToString(raw, CultureInfo.InvariantCulture)
        };
        if (text is null) return null;
        text = text.Trim();
        return text.Length == 0 ? null : text;
    }

    public long? Long(string column)
    {
        var raw = Raw(column);
        if (raw is null or DBNull) return null;
        return raw switch
        {
            long l => l,
            int i => i,
            short s => s,
            double d => (long)Math.Round(d, MidpointRounding.AwayFromZero),
            decimal m => (long)Math.Round(m, MidpointRounding.AwayFromZero),
            string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }

    public decimal? Decimal(string column)
    {
        var raw = Raw(column);
        if (raw is null or DBNull) return null;
        return raw switch
        {
            long l => l,
            int i => i,
            double d => (decimal)d,
            decimal m => m,
            string s when decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }

    /// <summary>مبلغ مخزّن في القديم كعدد صحيح بمقياس ×10000 (زي money.ts).</summary>
    public decimal Money(string column) => (Long(column) ?? 0L) / 10000m;

    /// <summary>كمية مخزّنة في القديم كعدد صحيح بمقياس ×1000.</summary>
    public decimal Qty(string column) => (Long(column) ?? 0L) / 1000m;

    /// <summary>تاريخ نصي ISO زي ما القديم بيكتبه؛ بيرجع null لو مش مفهوم.</summary>
    public DateTime? Timestamp(string column)
    {
        var text = Text(column);
        if (text is null) return null;
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
            return parsed;
        return null;
    }

    public DateOnly? Date(string column)
    {
        var text = Text(column);
        if (text is null) return null;
        if (text.Length >= 10 && DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
            return exact;
        if (DateOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return parsed;
        return null;
    }
}

/// <summary>
/// قراءة قاعدة النظام القديم للقراءة فقط (SQLite عادي أو SQLCipher). كل الاستعلامات
/// على أسماء جداول ثابتة جوه الكود — مفيش اسم جدول جاي من المستخدم.
/// </summary>
public sealed class OldDatabase : IDisposable
{
    /// <summary>الجداول اللي من غيرها الملف مش قاعدة النظام القديم خالص.</summary>
    public static readonly string[] CoreTables = { "accounts", "items", "stock_locations", "production_orders" };

    /// <summary>الأعمدة اللي الاستيراد بيعتمد عليها في كل جدول أساسي.</summary>
    private static readonly Dictionary<string, string[]> RequiredColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["accounts"] = new[] { "code", "name", "account_type" },
        ["items"] = new[] { "sku", "name" },
        ["stock_locations"] = new[] { "code", "name_ar" },
        ["production_orders"] = new[] { "order_number", "customer_id", "department", "qty" }
    };

    private readonly SqliteConnection _connection;
    private readonly HashSet<string> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _columns = new(StringComparer.OrdinalIgnoreCase);

    private OldDatabase(SqliteConnection connection, string path)
    {
        _connection = connection;
        Path = path;
    }

    public string Path { get; }

    public IReadOnlyCollection<string> Tables => _tables;

    public static Result<OldDatabase> Open(string path, string? passphrase = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Result.Failure<OldDatabase>(new Error("import.old.path", "مسار قاعدة بيانات النظام القديم مطلوب"));
        if (!File.Exists(path))
            return Result.Failure<OldDatabase>(new Error("import.old.missing", $"ملف قاعدة النظام القديم مش موجود: {path}"));

        try
        {
            // المحرك اللي مسجّل في التطبيق هو SQLCipher؛ بيفتح ملف SQLite العادي عادي،
            // ولو الملف متشفر بيحتاج المفتاح.
            AllamErp.Infrastructure.Security.DatabaseEncryption.EnsureSqlCipher();

            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Shared
            };
            var connection = new SqliteConnection(builder.ToString());
            connection.Open();

            if (!string.IsNullOrEmpty(passphrase))
            {
                using var key = connection.CreateCommand();
                key.CommandText = "PRAGMA key = $key;";
                key.Parameters.AddWithValue("$key", passphrase);
                key.ExecuteNonQuery();
            }

            var database = new OldDatabase(connection, path);
            database.LoadSchema();
            return Result.Success(database);
        }
        catch (SqliteException ex)
        {
            return Result.Failure<OldDatabase>(new Error("import.old.open", $"مش قادر أفتح قاعدة النظام القديم: {ex.Message}"));
        }
    }

    private void LoadSchema()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var name = reader.GetString(0);
            if (!name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase)) _tables.Add(name);
        }
    }

    public bool HasTable(string table) => _tables.Contains(table);

    public bool HasColumn(string table, string column)
    {
        if (!HasTable(table)) return false;
        if (_columns.TryGetValue(table, out var known)) return known.Contains(column);

        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info($table);";
        command.Parameters.AddWithValue("$table", table);
        using var reader = command.ExecuteReader();
        while (reader.Read()) columns.Add(reader.GetString(0));
        _columns[table] = columns;
        return columns.Contains(column);
    }

    /// <summary>
    /// فحص الشكل قبل أي قراءة: لو الملف مش قاعدة النظام القديم أو نسخة أقدم ناقصة أعمدة،
    /// بنقف هنا برسالة بتقول الناقص بالظبط — مش بنخمّن ونستورد غلط.
    /// </summary>
    public Result ValidateSchema()
    {
        var missingTables = CoreTables.Where(t => !HasTable(t)).ToList();

        // لو الملف شكله قاعدة قسم المصنع بس (زي ملفات tests/fixtures في البرنامج القديم):
        // نقول للمستخدم بالظبط إنه مش قاعدة المحاسبة الكاملة، مش بس "ناقصة جداول".
        var factoryShape = HasTable("orders")
            && (HasTable("raw_materials") || HasTable("payments_received") || HasTable("payroll"));
        var factoryHint = factoryShape
            ? " — الملف ده شكله قاعدة قسم المصنع من البرنامج القديم (orders / raw_materials / payroll) ومفيهوش دليل الحسابات؛ المطلوب نسخة قاعدة البرنامج الكاملة (allam.db من مجلد data)"
            : string.Empty;

        if (missingTables.Count == CoreTables.Length)
            return Result.Failure(new Error("import.old.schema",
                "الملف مش قاعدة بيانات النظام القديم — مفيش أي جدول من الجداول المعروفة (accounts, items, stock_locations, production_orders)"
                + factoryHint));

        if (missingTables.Count > 0)
        {
            return Result.Failure(new Error("import.old.schema",
                $"قاعدة النظام القديم ناقصة جداول: {string.Join(", ", missingTables)} — استخدم نسخة كاملة من البرنامج القديم{factoryHint}"));
        }

        var missingColumns = new List<string>();
        foreach (var (table, columns) in RequiredColumns)
        {
            foreach (var column in columns)
            {
                if (!HasColumn(table, column)) missingColumns.Add($"{table}.{column}");
            }
        }

        if (missingColumns.Count > 0)
            return Result.Failure(new Error("import.old.schema",
                $"قاعدة النظام القديم ناقصة أعمدة: {string.Join(", ", missingColumns)} — النسخة دي أقدم من اللي الاستيراد بيفهمها"));

        if (!HasTable("parties") && !HasTable("customers") && !HasTable("suppliers"))
            return Result.Failure(new Error("import.old.schema",
                "قاعدة النظام القديم مفيهاش جداول العملاء/الموردين (parties أو customers/suppliers)"));

        return Result.Success();
    }

    public string Fingerprint()
    {
        var parts = _tables.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).Take(40).ToList();
        return $"tables={_tables.Count}; {string.Join(",", parts)}";
    }

    /// <summary>كل صفوف جدول بالترتيب. جدول مش موجود = قائمة فاضية.</summary>
    public List<OldRow> Rows(string table)
    {
        var rows = new List<OldRow>();
        if (!HasTable(table)) return rows;

        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT * FROM \"{table}\"" + (HasColumn(table, "id") ? " ORDER BY id" : string.Empty);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < reader.FieldCount; index++)
            {
                values[reader.GetName(index)] = reader.IsDBNull(index) ? null : reader.GetValue(index);
            }

            rows.Add(new OldRow(values));
        }

        return rows;
    }

    /// <summary>قيمة واحدة من استعلام تجميعي (SUM/COUNT) — بتستخدم في التحقق بعد الاستيراد.</summary>
    public decimal Scalar(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        var value = command.ExecuteScalar();
        if (value is null or DBNull) return 0m;
        return Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    public void Dispose() => _connection.Dispose();
}
