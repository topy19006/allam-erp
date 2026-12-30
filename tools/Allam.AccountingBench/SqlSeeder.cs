using System.Data.Common;

namespace AllamErp.AccountingBench;

/// <summary>
/// إدخال بيانات القياس بسرعة: بيقرأ أعمدة الجدول من SQLite نفسه (PRAGMA) ويملأ أي عمود
/// إجباري مالهوش قيمة افتراضية بقيمة من نوعه، عشان الأداة تفضل شغالة لو الجدول اتغيّر.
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

    /// <summary>جمع عمود بـSQL — المرجع المستقل اللي بنقارن بيه أرقام التقرير.</summary>
    public decimal? Sum(string from, string where, string column)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT SUM({column}) FROM {from} {where}";
        var value = command.ExecuteScalar();
        return value is null || value is DBNull ? null : Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>أي استعلام بيرجع رقم واحد — للمراجع المستقلة.</summary>
    public decimal? Scalar(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        var value = command.ExecuteScalar();
        return value is null || value is DBNull ? null : Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    public int Count(string table)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
        return Convert.ToInt32(command.ExecuteScalar());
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
                holders[c].Value = value ?? DBNull.Value;
            }

            command.ExecuteNonQuery();
            inserted++;
        }

        transaction.Commit();
        return inserted;
    }

    /// <summary>نص من استعلام بيرجع قيمة واحدة (زي كود حساب).</summary>
    public string? ScalarText(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        var value = command.ExecuteScalar();
        return value is null || value is DBNull ? null : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>تنفيذ أمر كتابة بسيط (تحديث مفاتيح الترحيل مثلاً).</summary>
    public void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>قراءة صفوف نصية — للمفاتيح اللي بنحتاجها بعد الإدخال.</summary>
    public List<string[]> Query(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<string[]>();
        while (reader.Read())
        {
            var row = new string[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
                row[i] = reader.IsDBNull(i) ? string.Empty : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
            rows.Add(row);
        }

        return rows;
    }

    private static object Default(string type) => type.ToUpperInvariant() switch
    {
        var t when t.Contains("INT") => 0L,
        var t when t.Contains("REAL") || t.Contains("NUM") || t.Contains("DEC") => 0m,
        var t when t.Contains("BLOB") => Array.Empty<byte>(),
        _ => string.Empty
    };
}
