using System.Data.Common;

namespace AllamErp.HrBench;

/// <summary>
/// إدخال بيانات القياس بالجملة: بيقرأ أعمدة الجدول من SQLite نفسه (PRAGMA) ويملأ أي عمود
/// إجباري مالوش قيمة افتراضية بقيمة من نوعه — نفس نهج tools/Allam.ReportsBench.
/// </summary>
public sealed class SqlSeeder
{
    private readonly DbConnection _connection;

    public SqlSeeder(DbConnection connection) => _connection = connection;

    public sealed record Column(string Name, string Type, bool NotNull, string? Default, bool IsPrimaryKey);

    public List<Column> Columns(string table)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table}\")";
        using var reader = command.ExecuteReader();
        var columns = new List<Column>();
        while (reader.Read())
        {
            columns.Add(new Column(
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3) == 1,
                reader.IsDBNull(4) ? null : reader.GetValue(4)?.ToString(),
                reader.GetInt32(5) > 0));
        }

        return columns;
    }

    public List<string> Tables()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read()) names.Add(reader.GetString(0));
        return names;
    }

    public int Count(string table)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public decimal? Sum(string from, string where, string column)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT SUM(\"{column}\") FROM {from} {where}";
        var value = command.ExecuteScalar();
        // نفس محوّل الأعمدة العشرية في الموديل (ModelConventions): القيمة متخزنة ×١٠٬٠٠٠،
        // فأي Sum خام لازم يرجع بالجنيه — وإلا المقارنة بين رقم من الـEF ورقم من SQL بتطلع فرق ×١٠٬٠٠٠.
        return value is null or DBNull ? null : Convert.ToDecimal(value) / StorageFactor;
    }

    /// <summary>بيدخل عدد صفوف بنفس مفاتيح القيم. المفاتيح اللي مش موجودة بتتساب للافتراضي.</summary>
    public int Insert(string table, int count, Func<int, IReadOnlyDictionary<string, object?>> row)
    {
        if (count <= 0) return 0;
        var columns = Columns(table);
        var first = row(1);
        var write = new List<Column>();
        foreach (var column in columns)
        {
            if (first.ContainsKey(column.Name))
            {
                write.Add(column);
                continue;
            }

            if (column.IsPrimaryKey) continue;
            if (column.Default is not null) continue;
            if (!column.NotNull) continue;
            write.Add(column);
        }

        var names = string.Join(",", write.Select(c => $"\"{c.Name}\""));
        var parameters = string.Join(",", write.Select((_, index) => $"@p{index}"));
        using var transaction = _connection.BeginTransaction();
        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"INSERT INTO \"{table}\" ({names}) VALUES ({parameters})";
        var holders = new DbParameter[write.Count];
        for (var i = 0; i < write.Count; i++)
        {
            holders[i] = command.CreateParameter();
            holders[i].ParameterName = $"@p{i}";
            command.Parameters.Add(holders[i]);
        }

        var inserted = 0;
        for (var i = 1; i <= count; i++)
        {
            var values = row(i);
            for (var c = 0; c < write.Count; c++)
            {
                var column = write[c];
                object? value;
                if (!values.TryGetValue(column.Name, out value)) value = Default(column.Type);
                holders[c].Value = Scale(value) ?? DBNull.Value;
            }

            command.ExecuteNonQuery();
            inserted++;
        }

        transaction.Commit();
        return inserted;
    }

    /// <summary>
    /// مقياس التخزين للأعمدة العشرية في الموديل (ModelConventions.SqliteScale = ٤): الرقم بيتخزن
    /// مضروب في ١٠٬٠٠٠. أي كتابة خام من الأداة دي لازم تمر من هنا — من غيرها ٦٠٠٠ جنيه بتتقرا
    /// ٠٫٦ جنيه، والتأمينات بتتقلب على الحد الأدنى، وكل المسير بيطلع صافي صفر.
    /// </summary>
    public const decimal StorageFactor = 10_000m;

    private static object? Scale(object? value) => value switch
    {
        decimal money => money * StorageFactor,
        double number => (decimal)number * StorageFactor,
        float number => (decimal)number * StorageFactor,
        _ => value
    };

    private static object Default(string type) => type.ToUpperInvariant() switch
    {
        var t when t.Contains("INT") => 0L,
        var t when t.Contains("REAL") || t.Contains("NUM") || t.Contains("DEC") => 0m,
        var t when t.Contains("BLOB") => Array.Empty<byte>(),
        _ => string.Empty
    };
}
