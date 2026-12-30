using System.Data.Common;

namespace AllamErp.ProductionBench;

/// <summary>
/// إدخال بيانات القياس بسرعة: بيقرأ أعمدة الجدول من SQLite نفسه (PRAGMA) ويملأ أي عمود
/// إجباري مالهوش قيمة افتراضية بقيمة من نوعه، عشان الأداة تفضل شغالة لو الجدول اتغيّر.
/// </summary>
public sealed class SqlSeeder
{
    private readonly DbConnection _connection;

    private readonly Dictionary<string, Dictionary<string, string>> _clr = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// SQLite بيخزن decimal كعدد صحيح ×١٠^٤ (ModelConventions.SqliteScale). الإدخال هنا بـSQL
    /// خام فبيتخطى المحوّل، فلازم نضرب بنفس المعامل وإحنا بنكتب، ونقسم عليه وإحنا بنقارن.
    /// </summary>
    private const decimal StorageFactor = 10000m;

    public SqlSeeder(DbConnection connection) => _connection = connection;

    /// <summary>أنواع الأعمدة من موديل EF — عشان العمود الناقص ياخد صفر/تاريخ صح مش نص فاضي.</summary>
    public void RegisterTypes(string table, IReadOnlyDictionary<string, string> columns) => _clr[table] = new(columns);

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

    /// <summary>جمع/قيمة عمود decimal مخزّن بعدد صحيح ×١٠^٤ — بيرجعها decimal زي ما الكود شايفها.</summary>
    public decimal? ScaledScalar(string sql)
    {
        var raw = Scalar(sql);
        return raw is null ? null : raw.Value / StorageFactor;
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
                if (!values.TryGetValue(column.Name, out value)) value = Default(table, column);
                // decimal بيتكتب مخزّن بعدد صحيح ×١٠^٤ — نفس اللي المحوّل بيعمله على مسار EF.
                if (value is decimal decimalValue)
                {
                    value = (long)Math.Round(decimalValue * StorageFactor, MidpointRounding.AwayFromZero);
                }

                holders[c].Value = value ?? DBNull.Value;
            }

            command.ExecuteNonQuery();
            inserted++;
        }

        transaction.Commit();
        return inserted;
    }

    private object Default(string table, Column column)
    {
        if (_clr.TryGetValue(table, out var map) && map.TryGetValue(column.Name, out var clr))
        {
            return clr switch
            {
                "decimal" => 0m,
                "int" => 0L,
                "bool" => 0L,
                "datetime" => "0001-01-01 00:00:00",
                "dateonly" => "0001-01-01",
                "bytes" => Array.Empty<byte>(),
                _ => string.Empty
            };
        }

        return Default(column.Type);
    }

    private static object Default(string type) => type.ToUpperInvariant() switch
    {
        var t when t.Contains("INT") => 0L,
        var t when t.Contains("REAL") || t.Contains("NUM") || t.Contains("DEC") => 0m,
        var t when t.Contains("BLOB") => Array.Empty<byte>(),
        _ => string.Empty
    };
}
