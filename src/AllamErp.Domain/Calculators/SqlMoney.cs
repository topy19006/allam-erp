namespace AllamErp.Domain.Calculators;

/// <summary>مسار القراءة من SQL — بيحدد المعامل اللي بيوصل للكود.</summary>
public enum SqlReadPath
{
    /// <summary>ADO.NET / ExecuteSqlRaw: مفيش محوّل بيقسم.</summary>
    Raw,

    /// <summary>عبر EF: المحوّل DecimalScaleConverter بيقسم مرة واحدة في الآخر.</summary>
    Ef
}

/// <summary>
/// تحويل أرقام الفلوس اللي بترجع من SQL لمبلغ حقيقي.
///
/// الفلوس في SQLite متخزنة أعداد صحيحة بمقياس ٤ (<c>ModelConventions.SqliteScale = 4</c>).
/// العمود اللي مقياسه ٤ بيتضاعف معامله واحد في كل ضرب، فالمعامل بيعتمد على:
/// عدد الأعمدة المضروبة، ومسار القراءة (المحوّل بيقسم مرة واحدة).
///
/// **متقسمش بإيدك — استخدم الدالة دي.** قسمة مكتوبة في الشاشة بتفضل صح لحد أول حد يعدّلها.
/// التفصيل والقياسات في <c>docs/money-in-sql.md</c>.
/// </summary>
public static class SqlMoney
{
    /// <summary>مقياس التخزين: ٤ خانات عشرية ⇒ ١٠٬٠٠٠.</summary>
    public const int Scale = 4;

    /// <summary>١٠٬٠٠٠ — معامل عمود واحد بمقياس ٤.</summary>
    public const decimal Unit = 10_000m;

    /// <summary>
    /// بيحوّل رقم راجع من SQL لمبلغ حقيقي.
    /// </summary>
    /// <param name="raw">الرقم زي ما رجع من SQL.</param>
    /// <param name="scaledColumns">عدد الأعمدة المتخزنة بمقياس ٤ اللي داخلة في الحساب (١ لعمود، ٢ لضرب عمودين).</param>
    /// <param name="path">مسار القراءة: خام أو عبر EF.</param>
    public static decimal From(decimal raw, int scaledColumns, SqlReadPath path)
    {
        if (scaledColumns < 0) throw new ArgumentOutOfRangeException(nameof(scaledColumns));

        // المحوّل بيقسم مرة واحدة، فبيسقط عمود واحد من الحساب.
        var exponent = path == SqlReadPath.Ef ? Math.Max(0, scaledColumns - 1) : scaledColumns;

        var divisor = 1m;
        for (var i = 0; i < exponent; i++) divisor *= Unit;

        return raw / divisor;
    }
}
