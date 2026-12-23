using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Performance;

/// <summary>
/// ترقيم حقيقي على السيرفر (بند ٧١–٧٢): العدّاد + Skip/Take بيتبعتوا لـSQL،
/// مش بنحمّل كل الصفوف وبعدها نقص في الذاكرة.
/// </summary>
public static class PagingExtensions
{
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(this IQueryable<T> query, PageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(request);

        var total = await query.CountAsync(cancellationToken);
        var items = total == 0
            ? new List<T>()
            : await query.Skip(request.Skip).Take(request.SafeSize).ToListAsync(cancellationToken);

        return new PagedResult<T>(items, total, request.SafePage, request.SafeSize);
    }

    /// <summary>نفس الترقيم لكن بعد إسقاط الأعمدة (Projection) — أخف على الشبكة والذاكرة.</summary>
    public static async Task<PagedResult<TResult>> ToPagedResultAsync<TSource, TResult>(this IQueryable<TSource> query,
        PageRequest request, System.Linq.Expressions.Expression<Func<TSource, TResult>> projection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(projection);

        var total = await query.CountAsync(cancellationToken);
        var items = total == 0
            ? new List<TResult>()
            : await query.Skip(request.Skip).Take(request.SafeSize).Select(projection).ToListAsync(cancellationToken);

        return new PagedResult<TResult>(items, total, request.SafePage, request.SafeSize);
    }

    /// <summary>تطبيق فلتر بحث نصي على أي استعلام قبل الترقيم (بند ٨٢: البحث على السيرفر).</summary>
    public static IQueryable<T> WhereIf<T>(this IQueryable<T> query, bool condition,
        System.Linq.Expressions.Expression<Func<T, bool>> predicate) =>
        condition ? query.Where(predicate) : query;
}
