using System.Linq.Expressions;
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
                }
                else if (clr == typeof(string))
                {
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
                fk.DeleteBehavior = DeleteBehavior.Restrict;
            }
        }

        modelBuilder.ApplySoftDeleteFilters();
    }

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
        "OldValueJson" or "NewValueJson" or "SignedPayload" or "Body" or "PayloadJson" => 4000,
        _ => 250
    };
}
