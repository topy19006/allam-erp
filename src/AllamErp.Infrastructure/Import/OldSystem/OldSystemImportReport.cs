using System.Globalization;
using System.Text;

namespace AllamErp.Infrastructure.Import.OldSystem;

/// <summary>مراحل الاستيراد بالترتيب اللي بيحترم التبعيات: حسابات ← مخازن ← أطراف ← أصناف ← أرصدة ← قيد افتتاحي ← أوامر.</summary>
public static class OldSystemStages
{
    public const string Accounts = "accounts";
    public const string Warehouses = "warehouses";
    public const string Treasury = "treasury";
    public const string Assets = "assets";
    public const string Hr = "hr";
    public const string Parties = "parties";
    public const string Items = "items";
    public const string Stock = "stock";
    public const string Invoices = "invoices";
    public const string Opening = "opening";
    public const string Orders = "orders";

    public static readonly IReadOnlyList<string> InOrder = new[]
    {
        Accounts, Warehouses, Treasury, Assets, Hr, Parties, Items, Stock, Orders, Invoices, Opening
    };

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(InOrder, StringComparer.OrdinalIgnoreCase);

    public static string Title(string stage) => stage switch
    {
        Accounts => "دليل الحسابات",
        Warehouses => "المخازن",
        Treasury => "الخزائن",
        Assets => "الأصول الثابتة",
        Hr => "الموظفون والورديات",
        Parties => "العملاء والموردون",
        Items => "الأصناف والتصنيفات",
        Stock => "أرصدة المخزون",
        Invoices => "الفواتير التاريخية",
        Opening => "القيد الافتتاحي",
        Orders => "أوامر التشغيل",
        _ => stage
    };

    /// <summary>بيحوّل "accounts,items" لاسم مرحلة؛ بيرجع null لو مش معروف.</summary>
    public static string? Parse(string value)
    {
        var normalized = (value ?? string.Empty).Trim().ToLowerInvariant();
        return All.Contains(normalized) ? normalized : null;
    }
}

/// <summary>صف اترفض: من أنهي جدول، أنهي id، والمفتاح اللي بيتعرف بيه، وليه اترفض.</summary>
public sealed record OldImportRejection(string Stage, string SourceTable, long? SourceId, string Key, string Reason);

public sealed class OldImportStageResult
{
    public OldImportStageResult(string stage)
    {
        Stage = stage;
        Title = OldSystemStages.Title(stage);
    }

    public string Stage { get; }
    public string Title { get; }
    public int Read { get; set; }
    public int Imported { get; set; }
    public int Skipped { get; set; }
    public List<OldImportRejection> Rejections { get; } = new();
    public List<string> Notes { get; } = new();
    public int Rejected => Rejections.Count;
    public bool Ran { get; set; }

    public void Reject(string table, long? sourceId, string key, string reason) =>
        Rejections.Add(new OldImportRejection(Stage, table, sourceId, key, reason));
}

/// <summary>صنف اتنقلت كميته من غير تكلفة: محتاج صاحب المطبعة يدخل تكلفته قبل ما قيمة المخزون تتحسب.</summary>
public sealed record OldImportUnvaluedItem(string ItemCode, string ItemName, decimal Qty, string Note);

/// <summary>
/// ملخص لصاحب المطبعة بعد الاستيراد: عدد المستندات والإجماليات اللي تهمه، من غير ما يفتح شاشة.
/// </summary>
public sealed record OldImportOwnerSummary(
    int Invoices,
    decimal InvoicesTotal,
    int Orders,
    int Vouchers,
    decimal VouchersTotal,
    int Customers,
    decimal CustomerBalances,
    int Suppliers,
    decimal SupplierBalances,
    int Items,
    decimal StockQty,
    /// <summary>قيمة المخزون بعد التقييم؛ null معناها فيه أصناف لسه محتاجة تقييم.</summary>
    decimal? InventoryValue,
    int UnvaluedItems,
    int JournalEntries);

/// <summary>تقرير الاستيراد: أرقام كل مرحلة، الصفوف المرفوضة وأسبابها، والقيد الافتتاحي.</summary>
public sealed class OldSystemImportReport
{
    public string OldDatabasePath { get; set; } = string.Empty;
    public string? NewDatabasePath { get; set; }
    public string SchemaFingerprint { get; set; } = string.Empty;
    public DateTime StartedAtUtc { get; set; }
    public DateOnly OpeningDate { get; set; }
    public bool DryRun { get; set; }
    public bool OpeningPosted { get; set; }
    public string? OpeningEntryNumber { get; set; }
    public decimal OpeningDebit { get; set; }
    public decimal OpeningCredit { get; set; }
    public List<OldImportStageResult> Stages { get; } = new();
    public List<string> Warnings { get; } = new();

    /// <summary>ملخص صاحب المطبعة: بيتحسب من القاعدة الجديدة بعد الترحيل (وفي الوضع التجريبي جوه المعاملة).</summary>
    public OldImportOwnerSummary? OwnerSummary { get; set; }

    /// <summary>
    /// ملاحظة تعريفية لمحمد (مش تحذير): زي إن أرقام الربح في الجديد بتتحسب على التكلفة الفعلية
    /// والقديم كان على التقديرية، فالتقارير هتختلف بالفرق ده.
    /// </summary>
    public string? OwnerNote { get; set; }

    /// <summary>أصناف اتنقلت كميتها من غير تكلفة — قيمة المخزون مش بتتحسب غير لما كلهم يتقيّموا.</summary>
    public List<OldImportUnvaluedItem> UnvaluedItems { get; } = new();

    /// <summary>قيمة المخزون الافتتاحي بعد التقييم؛ null = لسه فيه أصناف محتاجة تقييم.</summary>
    public decimal? InventoryValue => UnvaluedItems.Count > 0 ? null : OpeningInventoryValue;

    /// <summary>قيمة المخزون اللي اتحسبت من التكاليف المتاحة (بتتحسب كاملة بس لو مفيش أصناف محتاجة تقييم).</summary>
    public decimal OpeningInventoryValue { get; set; }

    /// <summary>جداول القاعدة القديمة اللي الاستيراد بيغطيها فعلًا.</summary>
    public List<string> CoveredTables { get; } = new();

    /// <summary>جداول موجودة في القديم ومش مغطاة — بالمجموعة وسبب الاستبعاد.</summary>
    public List<(string Table, string Group, string Reason)> UncoveredTables { get; } = new();

    public OldImportStageResult Stage(string stage)
    {
        var existing = Stages.FirstOrDefault(s => s.Stage == stage);
        if (existing is not null) return existing;
        var created = new OldImportStageResult(stage);
        Stages.Add(created);
        return created;
    }

    public int TotalImported => Stages.Sum(s => s.Imported);
    public int TotalSkipped => Stages.Sum(s => s.Skipped);
    public int TotalRejected => Stages.Sum(s => s.Rejected);
    public int TotalRead => Stages.Sum(s => s.Read);

    private static string Money(decimal value) =>
        value.ToString("N2", CultureInfo.InvariantCulture);

    public string ToMarkdown()
    {
        var text = new StringBuilder();
        text.AppendLine("# تقرير استيراد بيانات النظام القديم");
        text.AppendLine();
        text.AppendLine($"- **ملف النظام القديم:** `{OldDatabasePath}`");
        if (!string.IsNullOrWhiteSpace(NewDatabasePath)) text.AppendLine($"- **قاعدة النظام الجديد:** `{NewDatabasePath}`");
        text.AppendLine($"- **تاريخ التشغيل:** {StartedAtUtc:yyyy-MM-dd HH:mm} UTC");
        text.AppendLine($"- **تاريخ القيد الافتتاحي:** {OpeningDate:yyyy-MM-dd}");
        text.AppendLine($"- **وضع تجريبي (من غير حفظ):** {(DryRun ? "أيوه — كل حاجة اترجعت" : "لأ")}");
        text.AppendLine($"- **بصمة الشكل:** `{SchemaFingerprint}`");
        text.AppendLine();
        text.AppendLine("## الحصيلة");
        text.AppendLine();
        text.AppendLine("| المرحلة | اتقرأ | اتستورد | اتعدّى (موجود) | اترفض |");
        text.AppendLine("| --- | ---: | ---: | ---: | ---: |");
        foreach (var stage in Stages.Where(s => s.Ran))
        {
            text.AppendLine($"| {stage.Title} | {stage.Read} | {stage.Imported} | {stage.Skipped} | {stage.Rejected} |");
        }

        text.AppendLine($"| **الإجمالي** | **{TotalRead}** | **{TotalImported}** | **{TotalSkipped}** | **{TotalRejected}** |");
        text.AppendLine();

        if (CoveredTables.Count > 0 || UncoveredTables.Count > 0)
        {
            text.AppendLine("## تغطية جداول القديم");
            text.AppendLine();
            text.AppendLine($"- جداول في القاعدة القديمة: **{CoveredTables.Count + UncoveredTables.Count}**");
            text.AppendLine($"- مغطاة في الاستيراد: **{CoveredTables.Count}**");
            text.AppendLine($"- مش مغطاة: **{UncoveredTables.Count}**");
            text.AppendLine();
            if (UncoveredTables.Count > 0)
            {
                text.AppendLine("| المجموعة | عدد الجداول | ليه مش داخلة | الجداول |");
                text.AppendLine("| --- | ---: | --- | --- |");
                foreach (var group in UncoveredTables.GroupBy(t => t.Group))
                {
                    var tables = string.Join(" · ", group.Select(t => "`" + t.Table + "`"));
                    text.AppendLine($"| {group.Key} | {group.Count()} | {Escape(group.First().Reason)} | {tables} |");
                }

                text.AppendLine();
            }
        }

        // تقييم المخزون: الرقم مايتعرضش على إنه قيمة المخزون لو فيه أصناف لسه محتاجة تقييم.
        if (InventoryValue is { } inventoryValue)
        {
            text.AppendLine("## تقييم المخزون الافتتاحي");
            text.AppendLine();
            text.AppendLine($"- **قيمة المخزون بعد التقييم: {Money(inventoryValue)}**");
            text.AppendLine();
        }
        else
        {
            text.AppendLine("## تقييم المخزون الافتتاحي");
            text.AppendLine();
            text.AppendLine($"- **قيمة المخزون مش محسوبة:** {UnvaluedItems.Count} صنف محتاج تقييم.");
            text.AppendLine("- المخزون مش داخل في قيمة القيد الافتتاحي، ومش بيتعرض بصفر — الأصناف دي محتاجة " +
                            "تكلفة من صاحب المطبعة (الكمية × التكلفة اللي هيدخلها) وبعدها يتشغّل الاستيراد تاني.");
            text.AppendLine();
            text.AppendLine("| كود الصنف | الصنف | الكمية | ملاحظة |");
            text.AppendLine("| --- | --- | ---: | --- |");
            foreach (var item in UnvaluedItems)
            {
                text.AppendLine($"| {Escape(item.ItemCode)} | {Escape(item.ItemName)} | " +
                                $"{item.Qty.ToString("N3", CultureInfo.InvariantCulture)} | {Escape(item.Note)} |");
            }

            text.AppendLine();
        }

        if (OwnerSummary is { } owner)
        {
            text.AppendLine("## ملخص لصاحب المطبعة");
            text.AppendLine();
            text.AppendLine("| البند | العدد | الإجمالي |");
            text.AppendLine("| --- | ---: | ---: |");
            text.AppendLine($"| فواتير مستوردة | {owner.Invoices} | {Money(owner.InvoicesTotal)} |");
            text.AppendLine($"| سندات قبض/صرف | {owner.Vouchers} | {Money(owner.VouchersTotal)} |");
            text.AppendLine($"| أوامر تشغيل | {owner.Orders} | — |");
            text.AppendLine($"| عملاء | {owner.Customers} | {Money(owner.CustomerBalances)} |");
            text.AppendLine($"| موردون | {owner.Suppliers} | {Money(owner.SupplierBalances)} |");
            text.AppendLine($"| أصناف | {owner.Items} | كمية بالمخزن: {owner.StockQty.ToString("N3", CultureInfo.InvariantCulture)} |");
            text.AppendLine(owner.InventoryValue is { } value
                ? $"| قيمة المخزون بعد التقييم | — | {Money(value)} |"
                : $"| قيمة المخزون | — | **مش محسوبة — {owner.UnvaluedItems} صنف محتاج تقييم** |");
            text.AppendLine($"| قيود محاسبية | {owner.JournalEntries} | — |");
            text.AppendLine();
            text.AppendLine($"- صفوف اتقرأت: **{TotalRead}** · اتستوردت: **{TotalImported}** · " +
                            $"اتعدّت لأنها موجودة: **{TotalSkipped}** · اترفضت: **{TotalRejected}**");
            if (!string.IsNullOrWhiteSpace(OwnerNote))
            {
                text.AppendLine();
                text.AppendLine($"> {OwnerNote}");
            }

            text.AppendLine();
        }

        if (OpeningPosted)
        {
            text.AppendLine("## القيد الافتتاحي");
            text.AppendLine();
            text.AppendLine($"- رقم القيد: `{OpeningEntryNumber}`");
            text.AppendLine($"- إجمالي المدين: {Money(OpeningDebit)}");
            text.AppendLine($"- إجمالي الدائن: {Money(OpeningCredit)}");
            text.AppendLine($"- الفرق: {Money(OpeningDebit - OpeningCredit)}");
            text.AppendLine();
        }

        if (Warnings.Count > 0)
        {
            text.AppendLine("## تنبيهات");
            text.AppendLine();
            foreach (var warning in Warnings) text.AppendLine($"- {warning}");
            text.AppendLine();
        }

        var rejected = Stages.Where(s => s.Ran && s.Rejections.Count > 0).ToList();
        if (rejected.Count > 0)
        {
            text.AppendLine("## الصفوف المرفوضة وأسبابها");
            text.AppendLine();
            text.AppendLine("| المرحلة | الجدول | id في القديم | المفتاح | السبب |");
            text.AppendLine("| --- | --- | ---: | --- | --- |");
            foreach (var stage in rejected)
            {
                foreach (var rejection in stage.Rejections)
                {
                    text.AppendLine(
                        $"| {stage.Title} | {rejection.SourceTable} | {rejection.SourceId?.ToString(CultureInfo.InvariantCulture) ?? "-"} | {Escape(rejection.Key)} | {Escape(rejection.Reason)} |");
                }
            }

            text.AppendLine();
        }

        var notes = Stages.Where(s => s.Ran && s.Notes.Count > 0).ToList();
        if (notes.Count > 0)
        {
            text.AppendLine("## ملاحظات المراحل");
            text.AppendLine();
            foreach (var stage in notes)
            {
                foreach (var note in stage.Notes) text.AppendLine($"- **{stage.Title}:** {note}");
            }

            text.AppendLine();
        }

        return text.ToString();
    }

    /// <summary>ملف الصفوف المرفوضة — نفس الأسباب بصيغة CSV تفتح في إكسل.</summary>
    public string ToRejectedCsv()
    {
        var csv = new StringBuilder();
        csv.AppendLine("stage,source_table,source_id,key,reason");
        foreach (var stage in Stages)
        {
            foreach (var rejection in stage.Rejections)
            {
                csv.Append(Csv(stage.Stage)).Append(',')
                    .Append(Csv(rejection.SourceTable)).Append(',')
                    .Append(rejection.SourceId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append(',')
                    .Append(Csv(rejection.Key)).Append(',')
                    .Append(Csv(rejection.Reason)).AppendLine();
            }
        }

        return csv.ToString();
    }

    private static string Escape(string value) => value.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");

    private static string Csv(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }
}
