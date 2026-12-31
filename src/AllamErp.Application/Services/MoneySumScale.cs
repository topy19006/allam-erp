using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// معامل قسمة أعمدة الفلوس **جوه SQL** قبل ضرب عمودين عشريين.
///
/// <para>
/// SQLite بيعرّف الأعمدة العشرية كـ«TEXT/NUMERIC» وEF بيخزّنها بعدد صحيح ×١٠^٤
/// (شوف <see cref="RoundingPolicy.SqlStorageScale"/>). أي استعلام بيقرا العمود جوه SQL
/// بيرجع الرقم المضروب، فالمجموع محتاج قسمة على المعامل مرة لكل عامل (÷١٠^٤ مرتين = ÷١٠^٨).
/// </para>
/// <para>
/// SQL Server بيخزّن <c>decimal</c> عشري زي ما هو، فالقسمة عليه بتصغّر الناتج ١٠^٨ مرات:
/// قيمة المخزون كانت بتطلع <c>0.00</c> في اللقطات اللي بتشتغل على LocalDB، مع إن نفس
/// البيانات على SQLite بتطلع ٣٧١٬٧٨٠٫٠٠. المعامل هنا بيتحدد من الـprovider، مش ثابت.
/// </para>
/// <para>
/// Provider مش معروف (fake في اختبار، أو DbContext مش حقيقي) بيرجع معامل SQLite —
/// نفس السلوك القديم بالظبط، عشان الاختبارات اللي بتشتغل على SQLite ماتتغيّرش.
/// </para>
/// </summary>
public static class MoneySumScale
{
    private const string SqliteProvider = "Microsoft.EntityFrameworkCore.Sqlite";

    /// <summary>المعامل من الـprovider الفعلي للـDbContext.</summary>
    public static double For(IAppDbContext db) =>
        For((db as DbContext)?.Database.ProviderName);

    /// <summary>المعامل من اسم الـprovider (مفصول عشان يتختبر من غير قاعدة).</summary>
    public static double For(string? providerName) =>
        providerName is null || providerName.Contains("Sqlite", StringComparison.OrdinalIgnoreCase)
            ? RoundingPolicy.SqlStorageScale
            : 1.0;

    /// <summary>اسم provider الـSQLite زي ما EF بيسجّله — للمقارنات في الاختبارات والتشخيص.</summary>
    public static string SqliteProviderName => SqliteProvider;
}
