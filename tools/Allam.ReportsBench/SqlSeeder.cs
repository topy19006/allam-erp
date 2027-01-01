using System.Data.Common;
using System.Linq;

namespace AllamErp.ReportsBench;

/// <summary>
/// إدخال بيانات القياس بسرعة: بيقرأ أعمدة الجدول من SQLite نفسه (PRAGMA) ويملأ أي عمود
/// إجباري مالهوش قيمة افتراضية بقيمة من نوعه، عشان الأداة تفضل شغالة لو الجدول اتغيّر.
/// </summary>
public sealed class SqlSeeder
{
    private readonly DbConnection _connection;

    public SqlSeeder(DbConnection connection) => _connection = connection;

    /// <summary>
    /// خريطة (جدول، عمود) → عدد المنازل العشرية من موديل الـEF. الأعمدة اللي نوعها في القاعدة
    /// نص مش بتقول الـscale، فالمولّد بياخده من الموديل: المبلغ 4 منازل، الكمية 3.
    /// </summary>
    public IReadOnlyDictionary<(string Table, string Column), int> Scales { get; set; } =
        new Dictionary<(string, string), int>();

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

    /// <summary>
    /// مقياس التخزين على SQLite: كل عمود عشري متخزّن عدد صحيح بوحدة ١٠^-٤ (ModelConventions).
    /// </summary>
    private const decimal ColumnScale = 10000m;

    /// <summary>
    /// جمع عمود عشري واحد بـSQL — المرجع المستقل اللي بنقارن بيه أرقام التقرير.
    /// **عمود واحد بس:** متخزّن ×10^4 فالقسمة على 10^4 مرة واحدة. لو التعبير ضرب عمودين
    /// عشريين المقياس بيبقى ×10^8 — استخدم <see cref="SumProduct"/>. من غير القسمة المرجع
    /// بيطلع مكبّر، والمقارنة بتقبل رقم غلط بدل ما تفشل.
    /// </summary>
    public decimal? Sum(string from, string where, string column)
    {
        if (!IsPlainColumn(column))
            throw new ArgumentException(
                $"«{column}» مش عمود واحد: ضرب عمودين عشريين في SQL بيتخزّن ×10^8 مش ×10^4 — استخدم SumProduct",
                nameof(column));
        return Scalar($"SELECT SUM({column}) FROM {from} {where}", ColumnScale);
    }

    /// <summary>جمع تعبير ضرب عمودين عشريين (كمية × سعر): ×10^8 في التخزين، ÷10^8 مرة واحدة.</summary>
    public decimal? SumProduct(string from, string where, string expression) =>
        Scalar($"SELECT SUM({expression}) FROM {from} {where}", ColumnScale * ColumnScale);

    /// <summary>
    /// أي استعلام بيرجع رقم واحد. **القارئ بيمرّر المقياس**: عمود واحد ÷10^4، ضرب عمودين ÷10^8.
    /// الأداة مش بتعرف نوع التعبير من النص، فالسكوت على المقياس معناه رقم مكبّر بصمت.
    /// </summary>
    public decimal? Scalar(string sql, decimal divisor)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        var value = command.ExecuteScalar();
        if (value is null || value is DBNull) return null;
        var raw = Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture);
        return divisor <= 1m ? raw : raw / divisor;
    }

    private static bool IsPlainColumn(string column) =>
        column.Length > 0 && column.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '"' or '[' or ']');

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
                holders[c].Value = Store(value, column.Type, table, column.Name) ?? DBNull.Value;
            }

            command.ExecuteNonQuery();
            inserted++;
        }

        transaction.Commit();
        return inserted;
    }

    /// <summary>
    /// الأعمدة اللي نوعها decimal(18,4) أو decimal(18,3) بتتخزن في SQLite كعدد صحيح
    /// مضروب في 10^scale (المبلغ ×10000، الكمية ×1000). الإدخال الخام لازم يمشي على نفس
    /// القاعدة — وإلا القيمة ترجع مقسومة على 10000 لما EF يقراها (62.723 بدل 627230).
    /// </summary>
    private object? Store(object? value, string columnType, string table, string column)
    {
        if (value is not decimal number) return value;
        var scale = Scales.TryGetValue((table, column), out var known) && known > 0 ? known : ScaleOf(columnType);
        if (scale <= 0) return value;
        var factor = 1m;
        for (var i = 0; i < scale; i++) factor *= 10m;
        return (long)Math.Round(number * factor, MidpointRounding.AwayFromZero);
    }

    /// <summary>decimal(18,4) → 4 · decimal(18,3) → 3 · أي نوع تاني → 0.</summary>
    private static int ScaleOf(string columnType)
    {
        var open = columnType.IndexOf('(');
        var comma = columnType.IndexOf(',');
        var close = columnType.IndexOf(')');
        if (open < 0 || comma < 0 || close < 0 || comma < open || close < comma) return 0;
        return int.TryParse(columnType[(comma + 1)..close].Trim(), out var scale) && scale > 0 ? scale : 0;
    }

    private static object Default(string type) => type.ToUpperInvariant() switch
    {
        var t when t.Contains("INT") => 0L,
        var t when t.Contains("REAL") || t.Contains("NUM") || t.Contains("DEC") => 0m,
        var t when t.Contains("BLOB") => Array.Empty<byte>(),
        _ => string.Empty
    };
}
