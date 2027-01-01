using System.Linq.Expressions;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// Global column conventions from the ERD: money DECIMAL(18,4), quantities DECIMAL(18,3),
/// percentages DECIMAL(5,2)/(9,2), dates DATE, timestamps DATETIME2(0), rowversion, restrict deletes.
/// </summary>
public static class ModelConventions
{
    private static readonly string[] QuantityNames =
    {
        "Qty", "Quantity", "ReceivedQty", "AcceptedQty", "RejectedQty", "QtyIn", "QtyOut", "QtyRemaining",
        "SystemQty", "CountedQty", "VarianceQty", "QtyGood", "QtyDefect", "QtyRework", "QtyCompleted",
        "QtyRequired", "QtyPrinted", "MinutesWorked", "InstallmentCount", "Days", "LateMinutes", "OvertimeHours"
    };

    /// <summary>
    /// بند ٥١: كل كيان فيه IsDeleted بياخد فلتر عام على مستوى الـDbContext،
    /// فأي استعلام ناسي الفلتر اليدوي مش بيرجّع محذوفات في التقارير والإجماليات.
    /// </summary>
    public static void ApplySoftDeleteFilters(this ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.IsOwned()) continue;
            var property = entityType.FindProperty("IsDeleted");
            if (property is null || property.ClrType != typeof(bool)) continue;

            var parameter = Expression.Parameter(entityType.ClrType, "e");
            var body = Expression.Equal(
                Expression.Call(typeof(EF), nameof(EF.Property), new[] { typeof(bool) }, parameter,
                    Expression.Constant("IsDeleted")),
                Expression.Constant(false));
            modelBuilder.Entity(entityType.ClrType).HasQueryFilter(Expression.Lambda(body, parameter));
        }
    }

    /// <summary>
    /// بند ٦٧: الولاد اللي ملك للأب — بنود تكلفة أمر الطباعة وألوانه ومقاساته وأقمشته وسطورها،
    /// وسطور توريد المورد. دول بيتشالوا مع الأب (Cascade).
    /// اللي مش هنا بيفضل Restrict: الدفعات والتسويات وصرف الخامات فلوس وحركة مخزن،
    /// ومستندات تاريخية ممنوعة تتمسح مع الأب. الحذف النهائي بيتنفّذ من AppDbContext
    /// اللي بيقرا القايمة دي من الموديل، فمفيش خدمة محتاجة تفتكر تشيل ولد بإيديها.
    /// </summary>
    private static readonly (Type Child, Type Parent)[] OwnedChildren =
    {
        (typeof(PrintingCostLine), typeof(PrintingJob)),
        (typeof(PrintingJobColor), typeof(PrintingJob)),
        (typeof(PrintingJobSize), typeof(PrintingJob)),
        (typeof(PrintingFabricColor), typeof(PrintingJob)),
        (typeof(PrintingFabricColorLine), typeof(PrintingFabricColor)),
        (typeof(SupplierItem), typeof(Supplier))
    };

    private static bool IsOwnedChild(Type child, Type parent) =>
        OwnedChildren.Any(pair => pair.Child == child && pair.Parent == parent);

    public static void ApplyConventions(this ModelBuilder modelBuilder, bool isSqlite = false)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.IsOwned()) continue;

            foreach (var property in entityType.GetProperties())
            {
                var clr = property.ClrType;
                var name = property.Name;

                if (clr == typeof(decimal) || clr == typeof(decimal?))
                {
                    if (name.Contains("Pct", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Percent", StringComparison.OrdinalIgnoreCase))
                    {
                        var wide = name is "TargetMarginPct" or "VariancePct" or "MarginPct";
                        property.SetPrecision(wide ? 9 : 5);
                        property.SetScale(2);
                    }
                    else if (QuantityNames.Any(q => name.Contains(q, StringComparison.OrdinalIgnoreCase)))
                    {
                        property.SetPrecision(18);
                        property.SetScale(3);
                    }
                    else
                    {
                        property.SetPrecision(18);
                        property.SetScale(4);
                    }

                    // SQLite مابيعرفش decimal: بيخزنه نص، وكل جمع/مقارنة بتحتاج تحويل لنص→رقم
                    // (قياس: ١٤٠ ألف صف = ~٢٧٠ms لمجرد جمع عمود). بنخزنه عدد صحيح بالقروش
                    // (١٠^scale) — الموديل والكود بيفضلوا decimal زي ما هما، والتغيير في التخزين بس.
                    // SQL Server بيخزن decimal أصلاً وبسرعة، فمش محتاج التحويل ده.
                    if (isSqlite) property.SetValueConverter(DecimalScaleConverter());
                }
                else if (clr == typeof(string))
                {
                    // أعمدة JSON والنصوص الحرة اللي طولها مش معروف مقدّمًا بتفضل بلا حد:
                    // أي حد رقمي بيتكسر على أول قيمة أطول منه (SQL Server بيرمي 2628
                    // «String or binary data would be truncated»، وSQLite بيعديها فيختفي العيب
                    // على جهاز التطوير ويظهر أول تشغيل على قاعدة SQL فاضية).
                    if (!IsUnboundedText(name))
                        property.SetMaxLength(MaxLengthFor(name));
                }
                else if (clr == typeof(DateOnly) || clr == typeof(DateOnly?))
                {
                    if (!isSqlite) property.SetColumnType("date");
                }
                else if (clr == typeof(DateTime) || clr == typeof(DateTime?))
                {
                    if (!isSqlite) property.SetColumnType("datetime2(0)");
                }
                else if (clr == typeof(TimeOnly) || clr == typeof(TimeOnly?))
                {
                    if (!isSqlite) property.SetColumnType("time(0)");
                }
                else if (clr == typeof(byte[]) && name == "RowVersion")
                {
                    // SQLite has no rowversion column: keep it as a concurrency token whose value the
                    // context regenerates on every save.
                    if (isSqlite)
                    {
                        property.IsConcurrencyToken = true;
                        property.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
                    }
                    else
                    {
                        property.SetColumnType("rowversion");
                        property.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.OnAddOrUpdate;
                        property.IsConcurrencyToken = true;
                    }
                }
            }

            foreach (var fk in entityType.GetForeignKeys())
            {
                // بند ٦٧: الولد اللي ملك للأب بيتحذف معاه، وأي علاقة تانية ممنوعة (Restrict).
                fk.DeleteBehavior = IsOwnedChild(entityType.ClrType, fk.PrincipalEntityType.ClrType)
                    ? DeleteBehavior.Cascade
                    : DeleteBehavior.Restrict;
            }
        }

        modelBuilder.ApplySoftDeleteFilters();
    }

    /// <summary>
    /// عدد خانات التخزين لكل الأعمدة العشرية على SQLite: ٤ (١٠^٤). رقم واحد لكل الأعمدة —
    /// كده أي ضرب بين عمودين في SQL بيتحوّل بنفس المعامل، والقاعدة بتبقى واحدة مش معادلة
    /// لكل عمود. الأعمدة نفسها على SQL Server محتفظة بدقتها المعلنة (٤ للفلوس، ٣ للكميات، ٢ للنسب).
    /// </summary>
    public const int SqliteScale = 4;

    /// <summary>
    /// قاعدة لازم تتقرا قبل أي استعلام: جمع عمود عشري واحد آمن — المحوّل بيتطبّق مرة وقت القراءة.
    /// ضرب عمودين عشريين جوه SQL بيطلع ×١٠^٨، والمحوّل بيقسم مرة → ×١٠^٤ صافي. أي Sum/SumAsync
    /// جواه a * b لازم ينتهي بـ / 1m (زي InventoryService.StockValueAsync): القسمة على 1m
    /// بتتترجم /10000 في SQL وبتعوّض الضرب الزايد. من غيرها الرقم بيطلع مكبّر ١٠٬٠٠٠ مرة —
    /// حصل فعلاً في سيدر اللقطات: رصيد مورد طلع ٩٫٣ مليار بدل ٩٢٩٬٩٧٨٫٧٣.
    ///
    /// محوّل decimal → عدد صحيح بوحدة ١٠^-٤: ١٢٣٫٤٥٦٧ بيتخزن ١٢٣٤٥٦٧. الرجوع بيقسم على نفس
    /// الرقم فالدورة ذهاب وعودة دقيقة. القيمة اللي مش داخلة في ٦٤ بت أصلًا (أكبر من ~٩٢٢
    /// تريليون) بترمي رسالة واضحة باسم العمود بدل OverflowException مبهمة.
    /// </summary>
    private static Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter DecimalScaleConverter()
    {
        var factor = StorageFactor;
        return new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<decimal, long>(
            value => ToScaled(value, factor),
            stored => stored / factor);
    }

    private static long ToScaled(decimal value, decimal factor)
    {
        var scaled = value * factor;
        if (scaled > long.MaxValue || scaled < long.MinValue)
        {
            throw new InvalidOperationException(
                $"القيمة {value} أكبر من أقصى رقم يقدر النظام يخزنه ({long.MaxValue / factor}). " +
                "راجع الكمية أو السعر في السطر ده.");
        }

        return (long)Math.Round(scaled, MidpointRounding.AwayFromZero);
    }

    /// <summary>معامل التخزين الفعلي على SQLite (١٠^٤).</summary>
    public static decimal StorageFactor => (decimal)Math.Pow(10, SqliteScale);

    /// <summary>
    /// الأعمدة اللي بتاخد JSON أو نص حر طويل: إعدادات الشاشات (AppSetting.Value)، حمولات
    /// الموافقات والسجلات (…Json)، ترخيص موقّع، نص رسائل، ورسالة/تفاصيل خطأ.
    /// </summary>
    private static bool IsUnboundedText(string name) =>
        name.EndsWith("Json", StringComparison.Ordinal)
        || name is "Value" or "SignedPayload" or "Body" or "Message" or "Details";

    private static int MaxLengthFor(string name) => name switch
    {
        "Name" or "FullName" or "NameAr" => 200,
        "Code" or "Sku" or "UserName" or "ModuleKey" or "MappingKey" or "Key" => 60,
        "Phone" => 30,
        "TaxRegNo" or "CommRegNo" or "NationalId" or "WhtCertNo" => 40,
        "Address" or "FilePath" or "ArtworkPath" or "AttachmentPath" or "StoredPath" => 400,
        "Description" or "Notes" or "Note" => 500,
        "Reason" or "ReopenReason" or "RejectReason" or "VarianceReason" => 400,
        "Status" or "AccountType" or "NormalSide" or "PayType" or "MovementType" or "JournalType"
            or "VoucherType" or "PartyType" or "PaymentMethod" or "Direction" or "BoxType" or "Kind"
            or "Department" or "ProductionMode" or "DiscountKind" or "VatTreatment" or "BlanksSource"
            or "DataType" or "TriggerType" or "SourceType" or "TargetType" or "ReferenceType"
            or "LeaveType" or "IssueType" or "MatchType" or "Category" or "Stage" or "Month" => 30,
        _ => 250
    };
}
