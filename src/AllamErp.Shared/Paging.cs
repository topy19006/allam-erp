namespace AllamErp.Shared;

/// <summary>
/// طلب صفحة من السيرفر (بند ٧١–٧٢): الترقيم بيتحسب في SQL، مش بعد تحميل كل الصفوف.
/// </summary>
public sealed record PageRequest(int Page = 1, int PageSize = 50)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 500;

    /// <summary>رقم الصفحة بعد التصحيح: أول صفحة على الأقل.</summary>
    public int SafePage => Page < 1 ? 1 : Page;

    /// <summary>حجم الصفحة بعد التصحيح: بين ١ و٥٠٠، والافتراضي ٥٠.</summary>
    public int SafeSize => PageSize is < 1 or > MaxPageSize ? DefaultPageSize : PageSize;

    public int Skip => (SafePage - 1) * SafeSize;

    public static PageRequest First(int pageSize = DefaultPageSize) => new(1, pageSize);

    public PageRequest Next() => this with { Page = SafePage + 1 };
}

/// <summary>نتيجة صفحة: الصفوف + الإجمالي + هل فيه صفحة تانية.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize)
{
    public static PagedResult<T> Empty(int page = 1, int pageSize = PageRequest.DefaultPageSize) =>
        new(Array.Empty<T>(), 0, page, pageSize);

    public int PageCount => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    /// <summary>فيه صفوف لسه ما اتحملتش — زرار «حمّل المزيد» بيظهر عليه.</summary>
    public bool HasMore => Page * PageSize < TotalCount;

    public int LoadedCount => Items.Count;

    public string Summary =>
        TotalCount == 0
            ? "مفيش نتائج"
            : $"بيبان {Items.Count} من {TotalCount} — صفحة {Page} من {Math.Max(PageCount, 1)}";

    public PagedResult<T> Append(PagedResult<T> next) =>
        new(Items.Concat(next.Items).ToList(), next.TotalCount, next.Page, next.PageSize);
}
