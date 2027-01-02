using System.Globalization;
using System.Text;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>نتيجة ترقية قاعدة البيانات (بند ٦٣).</summary>
public sealed record UpgradeReport(
    bool Upgraded,
    int FromVersion,
    int ToVersion,
    string? BackupPath,
    IReadOnlyList<string> Steps,
    string? Note = null,
    /// <summary>
    /// حاجات المستخدم لازم يشوفها بعد الترقية (مش تفاصيل للمهندس): مثلًا خلايا مالية كانت
    /// نص مش رقم واتحوّلت لصفر. الترقية بتكمّل عادي — بس القيمة دي لازم تظهر للعميل.
    /// </summary>
    IReadOnlyList<string>? Warnings = null)
{
    public bool Skipped => !Upgraded && Note is not null;
}

/// <summary>
/// بند ٦٣: ترقية قاعدة البيانات بأمان.
/// - بيعرف إصدار القاعدة قبل أي حاجة (PRAGMA user_version على SQLite، والترحيلات على SQL Server).
/// - بياخد نسخة احتياطية تلقائية قبل أي ترقية، ولو النسخة فشلت الترقية مش بتكمل.
/// - بيضيف الجداول والفهارس الناقصة من الموديل نفسه، فالترقية بتفضل متطابقة مع الكود.
/// - لو الترقية فشلت، الرسالة بتقول ملف النسخة اللي ترجّع منه وخطوات الرجوع.
/// </summary>
public sealed class DatabaseUpgradeService
{
    /// <summary>إصدار المخطط اللي الكود الحالي بيتوقعه. أي جدول/فهرس جديد لازم يرفع الرقم ده.</summary>
    public const int CurrentVersion = 21;

    private readonly AppDbContext _db;
    private readonly IClock _clock;

    /// <summary>تحذيرات الترقية اللي بتظهر للمستخدم في الآخر (خلايا مش أرقام اتحوّلت لصفر).</summary>
    private readonly List<string> _warnings = new();

    public DatabaseUpgradeService(AppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>
    /// بيتنادى بعد ما نسخة الأمان تتعمل وقبل أول تغيير في المخطط (اسم الخطوة + التوكن).
    /// الاختبارات بتستخدمه عشان تقطع الترقية في نقطة معروفة بالظبط بدل مهل زمنية بتتقلب على الرانر.
    /// </summary>
    public Func<string, CancellationToken, Task>? BeforeStep { get; set; }

    /// <summary>مجلد النسخ الافتراضي: مجلد «backups» جنب ملف القاعدة.</summary>
    public static string DefaultBackupFolder(string databasePath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(databasePath)) ?? ".";
        return Path.Combine(folder, "backups");
    }

    public async Task<Result<UpgradeReport>> UpgradeAsync(string? backupFolder = null,
        CancellationToken cancellationToken = default)
    {
        if (!_db.Database.IsSqlite())
            return await UpgradeServerAsync(backupFolder, cancellationToken);

        var databasePath = _db.Database.GetDbConnection().DataSource;
        var from = await ReadVersionAsync(cancellationToken);
        var hasTables = await HasAnyTableAsync(cancellationToken);

        if (!hasTables)
        {
            // قاعدة جديدة خالص: بتتبني من الموديل زي ما هي، والإصدار بيتحط على آخر إصدار.
            await _db.Database.EnsureCreatedAsync(cancellationToken);
            await WriteVersionAsync(CurrentVersion, cancellationToken);
            return Result.Success(new UpgradeReport(true, 0, CurrentVersion, null,
                new[] { "إنشاء قاعدة جديدة من الموديل" }));
        }

        // قاعدة قديمة اتعملت بـEnsureCreated قبل وجود الإصدارات: الأساس = ١.
        var current = from == 0 ? 1 : from;
        if (current >= CurrentVersion)
            return Result.Success(new UpgradeReport(false, current, CurrentVersion, null,
                Array.Empty<string>(), "القاعدة محدثة بالفعل"));

        var folder = backupFolder;
        if (string.IsNullOrWhiteSpace(folder))
        {
            folder = DefaultBackupFolder(databasePath);
        }

        var backupPath = await SafetyBackupAsync(databasePath, folder, current, cancellationToken);
        if (backupPath.IsFailure)
        {
            return Result.Failure<UpgradeReport>(new Error("upgrade.backup",
                "مش هنرقّي القاعدة من غير نسخة احتياطية: " + backupPath.Error.Message));
        }

        var steps = new List<string>();
        try
        {
            // نقطة قطع معروفة: جوه الـtry عشان الإلغاء يرجع Result فاشل برسالة العميل
            // بدل ما يطلع استثناء للكولر.
            if (BeforeStep is not null)
                await BeforeStep("schema", cancellationToken);

            await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

            var addedTables = await CreateMissingSchemaAsync(cancellationToken);
            steps.AddRange(addedTables);

            var fixedIndexes = await ReplaceLegacyUniqueIndexesAsync(cancellationToken);
            steps.AddRange(fixedIndexes);

            var fixedNames = await FixLegacyNamesAsync(cancellationToken);
            steps.AddRange(fixedNames);

            await transaction.CommitAsync(cancellationToken);

            // الأعمدة العشرية على القواعد القديمة نص (TEXT) — بقت عدد صحيح ×١٠^٤، والتحويل
            // لازم يتم مرة واحدة لكل جدول فيه أعمدة عشرية. بعد الكوميت زي إعادة بناء قيد
            // الفاتورة: إعادة بناء الجدول في SQLite محتاجة اتصال من غير معاملة مفتوحة.
            steps.AddRange(await ConvertDecimalColumnsToScaledIntegersAsync(cancellationToken));

            // قيد إجمالي الفاتورة لازم يتصلح على القواعد الموجودة (بعد الكوميت: إعادة بناء الجدول
            // في SQLite محتاجة اتصال من غير معاملة مفتوحة).
            steps.AddRange(await FixInvoiceTotalConstraintAsync(cancellationToken));

            // مفاتيح أجنبية الأرصدة والفلوس — بعد إعادة بناء قيد الفاتورة، وكل جدول في معاملته.
            steps.AddRange(await AddMoneyForeignKeysAsync(cancellationToken));
        }
        catch (Exception ex)
        {
            // رسالة للعميل مش للمبرمج: إيه اللي حصل، بياناتك فين، وإيه اللي تعمله بالظبط.
            var safetyFolder = Path.GetDirectoryName(backupPath.Value) ?? ".";
            return Result.Failure<UpgradeReport>(new Error("upgrade.failed",
                "التحديث وقف قبل ما يكمّل، وبياناتك زي ما هي — مفيش حاجة اتغيرت أو ضاعت. " +
                $"خدنا نسخة أمان كاملة قبل ما نبدأ وهي محفوظة في: {safetyFolder} " +
                $"(الملف: {Path.GetFileName(backupPath.Value)}). " +
                "اللي تعمله: اقفل البرنامج وافتحه تاني — لو التحديث نجح المرة الجاية هتلاقي كل حاجة زي ما هي. " +
                "ولو وقف تاني، ابعت الرسالة دي للدعم ومعاها اسم الملف اللي فوق، وهم هيرجّعوا النسخة مكانها. " +
                $"تفاصيل تقنية للدعم: {ex.GetType().Name}: {ex.Message}"));
        }

        var check = await QuickIntegrityAsync(cancellationToken);
        if (!check.IsSuccess)
        {
            // الترقية كتبت حاجات الملف مش مستحملها: بنرجّع نسخة الأمان تلقائيًا بدل ما
            // نسيب المستخدم يشتغل على قاعدة مش نضيفة.
            var rolled = await RestoreSafetyAsync(backupPath.Value, databasePath, cancellationToken);
            return Result.Failure<UpgradeReport>(new Error("upgrade.integrity",
                rolled
                    ? "الترقية اتمت بس فحص الملف طلع مش نضيف، فرجّعنا نسخة الأمان تلقائيًا والقاعدة زي ما كانت. " + check.Error.Message
                    : $"الترقية اتمت بس فحص الملف مش نضيف، والرجوع التلقائي فشل — رجّع نسخة الأمان {backupPath.Value} بإيدك. " + check.Error.Message));
        }

        // أوامر السلك القديمة بتاخد أمر إنتاج بأربع مراحل زي الجديدة — مرة واحدة عند الترقية.
        if (BeforeStep is not null)
            await BeforeStep("silk-stages", cancellationToken);
        var linkedJobs = await new SilkProductionOrderLinker(_db, _clock).BackfillAsync(cancellationToken);
        steps.Add($"ربط أوامر السلك بأوامر إنتاج ({linkedJobs} أمر)");

        // تاريخ الأمر للأوامر القديمة = تاريخ تسجيلها (مفيش تاريخ تاني متاح)، فالأرقام ما تتغيّرش.
        var datedJobs = await BackfillJobOrderDatesAsync(cancellationToken);
        if (datedJobs > 0) steps.Add($"تاريخ الأمر لأوامر الطباعة و DTF ({datedJobs})");

        // حماية القفل على مستوى القاعدة: تريجر بيرفض أي قيد بيتكتب في فترة مش مفتوحة.
        // بيوصل القواعد الموجودة كلها، مش الجديدة بس — والفحص في الكود لوحده ما بيحميش من
        // جهاز بيقفل الشهر في نفس لحظة التسجيل.
        if (await SchemaTriggers.EnsureClosedPeriodTriggerAsync(_db, cancellationToken))
            steps.Add("إضافة حماية القفل: قيد في فترة مقفولة يترفض من القاعدة");

        await WriteVersionAsync(CurrentVersion, cancellationToken);
        steps.Add($"تحديث إصدار القاعدة إلى {CurrentVersion}");

        return Result.Success(new UpgradeReport(true, current, CurrentVersion, backupPath.Value, steps,
            Warnings: _warnings.Count == 0 ? null : _warnings.ToList()));
    }

    /// <summary>
    /// ملخص «آخر سعر» لكل (مورد، صنف) من سطور أوامر الشراء السارية — آخر سطر لكل ثنائية.
    /// بيتنفّذ مرة واحدة وقت الترقية (أو أول ما الجدول يبقى فاضي) عشان شاشة مقارنة الأسعار
    /// تلاقي بيانات جاهزة من غير ما تجمّع كل السطور في كل فتحة.
    /// </summary>
    private const string BackfillSupplierItemLastPricesSql = @"
INSERT INTO SupplierItemLastPrices (SupplierId, ItemId, LastPrice, LastDate, LastPoLineId, UpdatedAt)
SELECT po.SupplierId, l.ItemId, l.UnitPrice, po.OrderDate, l.Id, CURRENT_TIMESTAMP
FROM PurchaseOrderLines l
JOIN PurchaseOrders po ON po.Id = l.PoId
WHERE po.IsDeleted = 0 AND po.Status <> 'cancelled'
  AND l.Id = (SELECT MAX(l2.Id) FROM PurchaseOrderLines l2
              JOIN PurchaseOrders po2 ON po2.Id = l2.PoId
              WHERE l2.ItemId = l.ItemId AND po2.SupplierId = po.SupplierId
                AND po2.IsDeleted = 0 AND po2.Status <> 'cancelled')";

    /// <summary>بيملا ملخص آخر سعر لو الجدول فاضي — آمن يتنفّذ أكتر من مرة.</summary>
    private async Task<int> BackfillSupplierItemLastPricesAsync(CancellationToken cancellationToken)
    {
        if (await _db.SupplierItemLastPrices.AnyAsync(cancellationToken)) return 0;
        return await _db.Database.ExecuteSqlRawAsync(BackfillSupplierItemLastPricesSql, cancellationToken);
    }

    /// <summary>SQL Server: الترقية بالترحيلات، وبنسخة أمان قبلها.</summary>
    private async Task<Result<UpgradeReport>> UpgradeServerAsync(string? backupFolder,
        CancellationToken cancellationToken)
    {
        if (!_db.Database.GetMigrations().Any())
        {
            await _db.Database.EnsureCreatedAsync(cancellationToken);
            return Result.Success(new UpgradeReport(true, 0, 0, null, new[] { "إنشاء قاعدة جديدة من الموديل" }));
        }

        var pending = (await _db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        if (pending.Count == 0)
        {
            // الترقية على السيرفر مش بتمر على نفس نقطة مسار SQLite، فلو الـbackfill سايب هنا
            // العميل اللي على SQL Server هياخد نسخة جديدة وأوامر السلك القديمة من غير مراحل.
            // الـbackfill آمن يتنادى كل مرة (بيلمس الأوامر اللي مالهاش أمر إنتاج بس).
            var linkedOnServer = await new SilkProductionOrderLinker(_db, _clock).BackfillAsync(cancellationToken);
            await BackfillJobOrderDatesAsync(cancellationToken);
            return Result.Success(new UpgradeReport(false, 0, 0, null,
                linkedOnServer > 0 ? new[] { $"ربط أوامر السلك بأوامر إنتاج ({linkedOnServer} أمر)" } : Array.Empty<string>(),
                "مفيش ترحيلات معلقة"));
        }

        string? backupPath = null;
        if (!string.IsNullOrWhiteSpace(backupFolder) && Directory.Exists(backupFolder))
        {
            var name = $"pre-upgrade_{_clock.UtcNow:yyyyMMdd_HHmmss}.bak";
            var path = Path.Combine(backupFolder, name);
            try
            {
                var database = _db.Database.GetDbConnection().Database.Replace("]", "]]");
                var escaped = path.Replace("'", "''");
                await _db.Database.ExecuteSqlRawAsync(
                    $"BACKUP DATABASE [{database}] TO DISK = N'{escaped}' WITH INIT, CHECKSUM, COMPRESSION",
                    cancellationToken);
                backupPath = path;
            }
            catch (Exception ex)
            {
                return Result.Failure<UpgradeReport>(new Error("upgrade.backup",
                    "مش هنرقّي القاعدة من غير نسخة احتياطية: " + ex.Message));
            }
        }

        try
        {
            await _db.Database.MigrateAsync(cancellationToken);

            // نفس تصحيح الأسماء القديمة اللي بيمشي على SQLite، عشان العميل اللي على SQL Server
            // ما يفضلش شايف «سبلميشن» في شاشته.
            var renamed = await _db.Database.ExecuteSqlRawAsync(
                "UPDATE Warehouses SET NameAr = {0} WHERE NameAr = {1}",
                "مخزن السبليميشن", "مخزن السبلميشن");
            if (renamed > 0)
                pending.Add($"تصحيح اسم المخزن: «مخزن السبلميشن» ← «مخزن السبليميشن» ({renamed})");
            if (pending.Any(p => p.Contains("SupplierItemLastPrice", StringComparison.OrdinalIgnoreCase)))
            {
                var filled = await BackfillSupplierItemLastPricesAsync(cancellationToken);
                if (filled > 0) pending.Add($"حساب آخر سعر لكل مورد وصنف ({filled})");
            }

            // نفس الـbackfill بتاع مسار SQLite — بعد الترحيل، وقبل ما نرجّع نجاح.
            var linkedAfterMigrate = await new SilkProductionOrderLinker(_db, _clock).BackfillAsync(cancellationToken);
            if (linkedAfterMigrate > 0)
                pending.Add($"ربط أوامر السلك بأوامر إنتاج ({linkedAfterMigrate} أمر)");

            var datedAfterMigrate = await BackfillJobOrderDatesAsync(cancellationToken);
            if (datedAfterMigrate > 0)
                pending.Add($"تاريخ الأمر لأوامر الطباعة و DTF ({datedAfterMigrate})");
        }
        catch (Exception ex)
        {
            return Result.Failure<UpgradeReport>(new Error("upgrade.failed",
                "الترقية فشلت." + (backupPath is null
                    ? " مفيش نسخة أمان — كلّم الدعم قبل أي محاولة تانية."
                    : $" رجّع نسخة الأمان من {backupPath} ثم شغّل البرنامج تاني.") + $" التفاصيل: {ex.Message}"));
        }

        return Result.Success(new UpgradeReport(true, 0, 0, backupPath, pending));
    }

    /// <summary>
    /// تاريخ الأمر للأوامر القديمة اللي اتسجلت قبل وجود العمود: بياخده من تاريخ التسجيل،
    /// فتقارير الشهر ما تتغيّرش على الأوامر اللي موجودة. آمن يتنادى أكتر من مرة.
    /// </summary>
    private async Task<int> BackfillJobOrderDatesAsync(CancellationToken cancellationToken)
    {
        var empty = new DateOnly(1, 1, 1);

        var jobs = await _db.PrintingJobs.Where(j => j.OrderDate == empty).ToListAsync(cancellationToken);
        foreach (var job in jobs) job.OrderDate = DateOnly.FromDateTime(job.CreatedAt.ToLocalTime());

        var dtfOrders = await _db.DtfOrders.Where(o => o.OrderDate == empty).ToListAsync(cancellationToken);
        foreach (var order in dtfOrders) order.OrderDate = DateOnly.FromDateTime(order.CreatedAt.ToLocalTime());

        if (jobs.Count + dtfOrders.Count > 0) await _db.SaveChangesAsync(cancellationToken);
        return jobs.Count + dtfOrders.Count;
    }

    /// <summary>
    /// بيقرأ سكربت الإنشاء من الموديل وينفّذ الجداول/الفهارس اللي مش موجودة.
    /// كده أي جدول جديد في الكود بيوصل للقواعد القديمة من غير سكربت مكتوب بالإيد.
    /// </summary>
    private async Task<List<string>> CreateMissingSchemaAsync(CancellationToken cancellationToken)
    {
        var added = new List<string>();
        var creator = _db.GetService<IRelationalDatabaseCreator>();
        var script = creator.GenerateCreateScript();
        var statements = SplitStatements(script).ToList();

        // ١) الجداول الناقصة الأول — قاعدة قديمة ممكن تكون من غير جداول اتضافت بعد كده.
        foreach (var statement in statements)
        {
            var (kind, name) = ParseCreate(statement);
            if (kind != "table" || name is null) continue;
            if (await ExistsAsync("table", name, cancellationToken)) continue;

            await _db.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            added.Add($"إضافة جدول {name}");
        }

        // ٢) الأعمدة الناقصة جوه الجداول القديمة. الترقية زمان كانت بتضيف جداول وفهارس بس،
        // فأي عمود جديد على جدول موجود كان بيوقّع البرنامج بـ«no such column».
        foreach (var statement in statements)
        {
            var (kind, name) = ParseCreate(statement);
            if (kind != "table" || name is null) continue;

            foreach (var column in ParseColumns(statement))
            {
                if (await ColumnExistsAsync(name, column.Name, cancellationToken)) continue;

                var clrType = _db.Model.GetEntityTypes()
                    .Where(e => string.Equals(e.GetTableName(), name, StringComparison.OrdinalIgnoreCase))
                    .SelectMany(e => e.GetProperties())
                    .FirstOrDefault(p => string.Equals(p.GetColumnName(), column.Name,
                        StringComparison.OrdinalIgnoreCase))?.ClrType;
                var definition = ColumnForAlter(column.Definition, clrType);
                try
                {
                    await _db.Database.ExecuteSqlRawAsync(
                        $"ALTER TABLE \"{name}\" ADD COLUMN {definition}", cancellationToken);
                }
                catch (Exception ex)
                {
                    // رسالة بتقول العمود اللي فشل بالظبط بدل «SQLite Error 1» بلا سياق.
                    throw new InvalidOperationException(
                        $"فشل إضافة العمود {name}.{column.Name} ({definition}): {ex.Message}", ex);
                }
                added.Add($"إضافة عمود {name}.{column.Name}");
            }
        }

        // ٢ب) ترحيل بيانات: صفوف الأرصدة القديمة بتاخد متوسط الصنف مرة واحدة وقت الترقية،
        // فقيمتها تفضل زي ما كانت بالظبط وبعد كده متوسط المخزن بيتحرك باستلاماته هو.
        if (added.Any(a => a.Contains("StockBalances.AvgCost", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var backfilled = await _db.Database.ExecuteSqlRawAsync(
                    "UPDATE StockBalances SET AvgCost = (SELECT Items.AvgCost FROM Items WHERE Items.Id = StockBalances.ItemId) WHERE AvgCost IS NULL",
                    cancellationToken);
                if (backfilled > 0) added.Add($"تقييم {backfilled} رصيد قديم بمتوسط الصنف");
            }
            catch (Exception ex)
            {
                // القارئ بيرجع لمتوسط الصنف لو العمود فاضي، فالفشل هنا مش خطر على الأرقام.
                added.Add("تعذّر ترحيل متوسط المخزن: " + ex.Message);
            }
        }

        // ٢ج) ملخص «آخر سعر»: جدول جديد بيتحسب مرة واحدة من أوامر الشراء الموجودة،
        // عشان شاشة مقارنة الأسعار تبقى جاهزة من أول فتحة بعد الترقية.
        if (added.Any(a => a.Contains("SupplierItemLastPrices", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var filled = await BackfillSupplierItemLastPricesAsync(cancellationToken);
                if (filled > 0) added.Add($"حساب آخر سعر لكل مورد وصنف ({filled})");
            }
            catch (Exception ex)
            {
                added.Add("تعذّر حساب ملخص آخر سعر: " + ex.Message);
            }
        }

        // ٣) الفهارس في الآخر — فهرس على عمود جديد لازم يتعمل بعد ما العمود يبقى موجود.
        foreach (var statement in statements)
        {
            var (kind, name) = ParseCreate(statement);
            if (kind != "index" || name is null) continue;
            if (await ExistsAsync("index", name, cancellationToken)) continue;

            await _db.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            added.Add($"إضافة فهرس {name}");
        }

        return added;
    }

    /// <summary>أعمدة جدول من جملة CREATE TABLE اللي الموديل بيولّدها (بيتجاهل قيود الجدول).</summary>
    public static IEnumerable<(string Name, string Definition)> ParseColumns(string createTable)
    {
        var open = createTable.IndexOf('(');
        var close = createTable.LastIndexOf(')');
        if (open < 0 || close <= open) yield break;

        var body = createTable[(open + 1)..close];
        var depth = 0;
        var current = new StringBuilder();
        foreach (var ch in body)
        {
            if (ch == '(') depth++;
            else if (ch == ')') depth--;
            if (ch == ',' && depth == 0)
            {
                var part = current.ToString().Trim();
                current.Clear();
                var parsed = ParseColumn(part);
                if (parsed is not null) yield return parsed.Value;
                continue;
            }

            current.Append(ch);
        }

        var last = current.ToString().Trim();
        var tail = ParseColumn(last);
        if (tail is not null) yield return tail.Value;
    }

    private static (string Name, string Definition)? ParseColumn(string part)
    {
        if (part.Length == 0) return null;

        var upper = part.ToUpperInvariant();
        if (upper.StartsWith("CONSTRAINT") || upper.StartsWith("PRIMARY KEY") || upper.StartsWith("UNIQUE")
            || upper.StartsWith("CHECK") || upper.StartsWith("FOREIGN KEY"))
            return null;

        if (!part.StartsWith('"')) return null;
        var end = part.IndexOf('"', 1);
        if (end < 0) return null;

        var name = part[1..end];
        return (name, part);
    }

    /// <summary>
    /// عمود جديد لازم يكون له قيمة افتراضية لو NOT NULL — SQLite بيرفض إضافة عمود إجباري
    /// من غير افتراضي على جدول فيه صفوف.
    /// </summary>
    public static string ColumnForAlter(string definition) => ColumnForAlter(definition, null);

    /// <summary>
    /// <paramref name="clrType"/> بيحدد القيمة الافتراضية للعمود الجديد: نص → ''، تاريخ → تاريخ فاضي،
    /// وأي رقم/بوليان → 0. من غيرها العمود الرقمي المخزّن كنص بياخد '' والقراءة بتفشل.
    /// </summary>
    public static string ColumnForAlter(string definition, Type? clrType)
    {
        var text = definition.Trim().TrimEnd(',');

        // اسم العمود ممكن يكون فيه كلمة DEFAULT (زي DefaultPieceRate) — الفحص لازم يكون
        // على التعريف بعد الاسم، وإلا العمود يتحسب «ليه DEFAULT» ونضيفه NOT NULL بدون قيمة
        // فـSQLite يرفض الترقية كلها.
        var body = text;
        if (body.StartsWith('"'))
        {
            var closing = body.IndexOf('"', 1);
            if (closing > 0) body = body[(closing + 1)..];
        }

        var upper = body.ToUpperInvariant();
        var isPrimaryKey = upper.Contains("PRIMARY KEY", StringComparison.Ordinal);
        if (isPrimaryKey) text = text.Replace("PRIMARY KEY", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();

        var hasNotNull = upper.Contains("NOT NULL", StringComparison.Ordinal);
        var hasDefault = upper.Contains("DEFAULT", StringComparison.Ordinal);
        if (!hasNotNull || hasDefault) return text.Trim();

        var fallback = FallbackFor(clrType, upper);
        return text.Trim() + $" DEFAULT {fallback}";
    }

    private static string FallbackFor(Type? clrType, string upperDefinition)
    {
        if (clrType is null)
            return upperDefinition.Contains("TEXT", StringComparison.Ordinal) ? "''" : "0";

        var type = Nullable.GetUnderlyingType(clrType) ?? clrType;
        if (type == typeof(string)) return "''";
        if (type == typeof(DateTime)) return "'0001-01-01 00:00:00'";
        if (type == typeof(DateOnly)) return "'0001-01-01'";
        if (type == typeof(Guid)) return "'00000000-0000-0000-0000-000000000000'";
        return "0";
    }

    private async Task<bool> ColumnExistsAsync(string table, string column, CancellationToken cancellationToken)
    {
        var connection = _db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table}\")";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>
    /// بند ٦٥ على قاعدة موجودة: الفهرس الفريد القديم على الأكواد بيتستبدل بفهرس جزئي
    /// (WHERE IsDeleted = 0) عشان الكود يتحرر لما السجل يتحذف ناعم.
    /// </summary>
    /// <summary>
    /// تصحيح أسماء قديمة اتكتبت غلط في البيانات: «مخزن السبلميشن» (ب دون ياء) بقى «مخزن السبليميشن».
    /// بيشتغل مرة واحدة لكل قاعدة (الإصدار بيقفلها)، وآمن لو اتشغّل تاني: مفيش صف بالاسم القديم يبقى مفيش خطوة.
    /// </summary>
    private async Task<List<string>> FixLegacyNamesAsync(CancellationToken cancellationToken)
    {
        var steps = new List<string>();
        const string oldName = "مخزن السبلميشن";
        const string newName = "مخزن السبليميشن";

        var renamed = await _db.Database.ExecuteSqlRawAsync(
            "UPDATE Warehouses SET NameAr = {0} WHERE NameAr = {1}", newName, oldName);
        if (renamed > 0)
            steps.Add($"تصحيح اسم المخزن: «{oldName}» ← «{newName}» ({renamed})");

        return steps;
    }

    private async Task<List<string>> ReplaceLegacyUniqueIndexesAsync(CancellationToken cancellationToken)
    {
        var changed = new List<string>();
        foreach (var (table, index, column) in SoftDeleteIndexes)
        {
            var sql = await ScalarAsync(
                $"SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '{index}'", cancellationToken);
            if (sql is null) continue;                        // الفهرس مش موجود — هيتعمل في خطوة الجداول
            if (sql.Contains("WHERE", StringComparison.OrdinalIgnoreCase)) continue;   // جزئي بالفعل

            await _db.Database.ExecuteSqlRawAsync($"DROP INDEX IF EXISTS \"{index}\"", cancellationToken);
            await _db.Database.ExecuteSqlRawAsync(
                $"CREATE UNIQUE INDEX \"{index}\" ON \"{table}\" (\"{column}\") WHERE \"IsDeleted\" = 0",
                cancellationToken);
            changed.Add($"فهرس {index} بقى جزئي (بيتجاهل المحذوف)");
        }

        return changed;
    }

    private static readonly (string Table, string Index, string Column)[] SoftDeleteIndexes =
    {
        ("Items", "IX_Items_Sku", "Sku"),
        ("Customers", "IX_Customers_Code", "Code"),
        ("Suppliers", "IX_Suppliers_Code", "Code"),
        ("Warehouses", "IX_Warehouses_Code", "Code"),
        ("Employees", "IX_Employees_Code", "Code")
    };

    /// <summary>
    /// القيد القديم كان بيقارن إجمالي الفاتورة بالمساواة بعد CAST لـREAL، وكان بيرفض فواتير
    /// سليمة (REAL مش بيمثل الكسور العشرية بالظبط). القيد الجديد بسماحية قرش. SQLite مش بتعدّل
    /// قيد في مكانه، فبنعمل إعادة بناء للجدول بنفس تعريف الموديل الجديد وننسخ الصفوف زي ما هي.
    /// </summary>

    /// <summary>
    /// الأعمدة العشرية على SQLite كانت بتتخزن نص، وكل جمع/مقارنة كانت بتحوّل نص→رقم في كل صف
    /// (قياس: ١٤٠ ألف صف = ~٢٧٠ms لمجرد جمع عمود). بقت عدد صحيح بوحدة ١٠^-٤ — نفس القيمة
    /// بالظبط لأي رقم ≤ ٤ خانات، والزيادة بتتقرّب لأقرب ٤ خانات (نفس دقة الموديل).
    /// الخطوة دي بتحوّل القواعد القديمة مرة واحدة، وبتقيس مجموع كل عمود قبل وبعد وبتقول الفرق
    /// في تقرير الترقية — مش تحويل أعمى.
    /// </summary>
    private async Task<List<string>> ConvertDecimalColumnsToScaledIntegersAsync(CancellationToken cancellationToken)
    {
        var steps = new List<string>();
        var script = _db.Database.GenerateCreateScript();
        var databasePath = _db.Database.GetDbConnection().DataSource;

        // جدول → أعمدة عشرية (من الموديل، مش من نص القاعدة).
        var tables = _db.Model.GetEntityTypes()
            .Where(e => e.GetTableName() is not null)
            .GroupBy(e => e.GetTableName()!)
            .ToDictionary(
                g => g.Key,
                g => g.SelectMany(e => e.GetProperties())
                    .Where(p => p.ClrType == typeof(decimal) || p.ClrType == typeof(decimal?))
                    .Select(p => p.GetColumnName())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList());

        // بنستخدم نفس نص الاتصال بتاع القاعدة (فيه كلمة السر لو مشفّرة) — الاتصال بالمسار
        // لوحده بيفتح ملف مشفّر كأنه تالف: «file is not a database».
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            _db.Database.GetDbConnection().ConnectionString);
        await connection.OpenAsync(cancellationToken);
        RegisterNumberFunction(connection);

        var factor = ModelConventions.StorageFactor;

        foreach (var (table, decimalColumns) in tables)
        {
            if (decimalColumns.Count == 0) continue;
            if (!await TableExistsAsync(connection, table, cancellationToken)) continue;

            var current = await ColumnTypesAsync(connection, table, cancellationToken);
            var toConvert = decimalColumns
                .Where(c => current.TryGetValue(c, out var type) &&
                            !type.StartsWith("INTEGER", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (toConvert.Count == 0) continue;

            var tableCreate = ExtractStatement(script, $"CREATE TABLE \"{table}\"");
            if (tableCreate is null) continue;

            // خلايا مالية مش أرقام (زي 'N/A') بتتحوّل صفر في صمت وقت التحويل. بنعدّها قبل التحويل
            // عشان المستخدم يعرف إن قيمة محاسبية اتغيّرت، بدل ما الفرق يبان في مجموع عمود بس.
            foreach (var column in toConvert)
            {
                var (badCount, samples) = await CountNonNumericAsync(connection, table, column, cancellationToken);
                if (badCount <= 0) continue;
                var sampleText = samples.Count == 0 ? "" : " — أمثلة: " + string.Join(" · ", samples.Select(v => $"'{v}'"));
                _warnings.Add($"⚠️ {badCount} خلية في {table}.{column} كانت نص مش رقم واتحوّلت لصفر{sampleText}");
            }

            // قياس قبل: مجموع كل عمود مالي بالقيمة الحقيقية (العمود نص دلوقتي).
            var before = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);
            foreach (var column in toConvert)
            {
                before[column] = await ScalarDecimalAsync(connection,
                    $"SELECT TOTAL(CAST(\"{column}\" AS REAL)) FROM \"{table}\"", cancellationToken);
            }

            var rebuilt = tableCreate.Replace($"CREATE TABLE \"{table}\"", $"CREATE TABLE \"{table}_rebuild\"",
                StringComparison.Ordinal);
            var indexes = ExtractStatements(script, "CREATE INDEX", $"\"{table}\"");

            var columns = await ColumnNamesAsync(connection, table, cancellationToken);
            var selectList = string.Join(", ", columns.Select(c =>
                toConvert.Contains(c, StringComparer.OrdinalIgnoreCase)
                    ? $"CAST(ROUND(CAST(COALESCE(allam_number(\"{c}\"), '0') AS REAL) * {factor.ToString(System.Globalization.CultureInfo.InvariantCulture)}) AS INTEGER) AS \"{c}\""
                    : $"\"{c}\""));
            var columnList = string.Join(", ", columns.Select(c => $"\"{c}\""));

            await ExecuteAsync(connection, "PRAGMA foreign_keys=OFF;", cancellationToken);
            await ExecuteAsync(connection, "BEGIN;", cancellationToken);
            try
            {
                await ExecuteAsync(connection, $"DROP TABLE IF EXISTS \"{table}_rebuild\";", cancellationToken);
                await ExecuteAsync(connection, rebuilt + ";", cancellationToken);
                await ExecuteAsync(connection,
                    $"INSERT INTO \"{table}_rebuild\" ({columnList}) SELECT {selectList} FROM \"{table}\";",
                    cancellationToken);
                await ExecuteAsync(connection, $"DROP TABLE \"{table}\";", cancellationToken);
                await ExecuteAsync(connection, $"ALTER TABLE \"{table}_rebuild\" RENAME TO \"{table}\";",
                    cancellationToken);
                foreach (var index in indexes) await ExecuteAsync(connection, index + ";", cancellationToken);
                await ExecuteAsync(connection, "COMMIT;", cancellationToken);
            }
            catch (Exception ex)
            {
                await ExecuteAsync(connection, "ROLLBACK;", cancellationToken);
                throw new InvalidOperationException(
                    $"فشل تحويل الأعمدة العشرية في الجدول {table} ({string.Join(", ", toConvert)}): {ex.Message}", ex);
            }
            finally
            {
                await ExecuteAsync(connection, "PRAGMA foreign_keys=ON;", cancellationToken);
            }

            // سطر واحد للمستخدم في تقرير الترقية: العدد الكلي والأعمدة المتأثرة.
            if (_warnings.Count > 0)
                steps.Add($"⚠️ {_warnings.Count} عمود فيه خلايا نص مش رقم اتحوّلت لصفر — راجع التحذيرات في تقرير الترقية");

            // قياس بعد: نفس المجاميع على الأعداد الصحيحة ÷ ١٠^٤.
            foreach (var column in toConvert)
            {
                var after = await ScalarDecimalAsync(connection,
                    $"SELECT TOTAL(\"{column}\") / {factor.ToString(System.Globalization.CultureInfo.InvariantCulture)} FROM \"{table}\"",
                    cancellationToken);
                var diff = (after ?? 0m) - (before[column] ?? 0m);
                var beforeText = (before[column] ?? 0m).ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
                var afterText = (after ?? 0m).ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
                var diffText = diff.ToString("N4", System.Globalization.CultureInfo.InvariantCulture);
                steps.Add($"تحويل {table}.{column} لعدد صحيح ×١٠^٤ — المجموع قبل {beforeText} وبعد {afterText} (فرق {diffText})");
            }
        }

        return steps;
    }

    private static async Task<bool> TableExistsAsync(Microsoft.Data.Sqlite.SqliteConnection connection, string table,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name;";
        command.Parameters.AddWithValue("$name", table);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) > 0;
    }

    /// <summary>
    /// بيطبّع النص الرقمي قبل أي تحويل: أرقام عربي-هندي (٠-٩) وفارسي (۰-۹) بتبقى 0-9،
    /// والفاصلة العشرية العربية «٫» بتبقى «.»، وفاصل الآلاف «٬» بيتشال.
    /// كمان فاصل الآلاف الإنجليزي بيتشال لو النص متجمّع بيه صح (1,500.00) — «12,5» مش بتتلمس
    /// لأنها مش تجميع آلاف، فبتفضل مش رقم وتتحسب في التحذير بدل ما تتحوّل 125 بالغلط.
    /// بترجع null لو النص مش رقم صالح بعد التطبيع.
    /// </summary>
    public static string? NormalizeNumberText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var builder = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            builder.Append(ch switch
            {
                >= '\u0660' and <= '\u0669' => (char)('0' + (ch - '\u0660')),
                >= '\u06F0' and <= '\u06F9' => (char)('0' + (ch - '\u06F0')),
                '\u066B' => '.',
                '\u066C' => '\u0000',
                _ => ch
            });
        }

        var text = builder.ToString().Replace("\u0000", "", StringComparison.Ordinal).Trim();
        if (text.Length == 0) return null;

        // فاصل آلاف إنجليزي بس لما يكون تجميع ثلاثات صحيح — مش أي فاصلة.
        if (text.Contains(',') && System.Text.RegularExpressions.Regex.IsMatch(text, @"^[+-]?\d{1,3}(,\d{3})+(\.\d+)?$"))
            text = text.Replace(",", "", StringComparison.Ordinal);

        return decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out _) ? text : null;
    }

    /// <summary>
    /// عدد الخلايا اللي CAST هيرجّعها صفر **وهي أصلًا مش صفر ومش فاضية** — يعني نص مش رقم.
    /// «فاضي» مش نص مش رقم: خلية فاضية معناها مفيش قيمة، مش قيمة اتلغت.
    /// الأرقام العربية (١٢٣) SQLite مش بتفهمها، فهي بتقع في العدّاد — وده المقصود: القيمة دي بتضيع.
    /// </summary>
    public static async Task<(int Count, IReadOnlyList<string> Samples)> CountNonNumericAsync(
        Microsoft.Data.Sqlite.SqliteConnection connection, string table, string column,
        CancellationToken cancellationToken = default)
    {
        RegisterNumberFunction(connection);
        // النص اللي بيتطبّع لرقم صالح مش خسارة — التحويل نفسه بقى بيطبّعه. اللي يتحسب هو اللي
        // فعلاً مش رقم بعد التطبيع (N/A، رموز، نص).
        var filter = $@"allam_number(""{column}"") IS NULL AND TRIM(""{column}"") <> ''";

        await using var count = connection.CreateCommand();
        count.CommandText = $"SELECT COUNT(*) FROM \"{table}\" WHERE {filter}";
        var total = Convert.ToInt32(await count.ExecuteScalarAsync(cancellationToken) ?? 0, System.Globalization.CultureInfo.InvariantCulture);
        if (total == 0) return (0, Array.Empty<string>());

        await using var sample = connection.CreateCommand();
        sample.CommandText = $"SELECT DISTINCT \"{column}\" FROM \"{table}\" WHERE {filter} LIMIT 3";
        await using var reader = await sample.ExecuteReaderAsync(cancellationToken);
        var samples = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
            samples.Add(reader.IsDBNull(0) ? "" : Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture) ?? "");
        return (total, samples);
    }

    /// <summary>
    /// بيسجّل دالة التطبيع على الاتصال عشان SQL يستخدمها في التحويل والعدّ — نفس القواعد بالظبط
    /// في الاتنين، مش نسختين ممكن يختلفوا.
    /// </summary>
    private static void RegisterNumberFunction(Microsoft.Data.Sqlite.SqliteConnection connection) =>
        connection.CreateFunction<string?, string?>("allam_number", NormalizeNumberText);

    private static async Task<Dictionary<string, string>> ColumnTypesAsync(
        Microsoft.Data.Sqlite.SqliteConnection connection, string table, CancellationToken cancellationToken)
    {
        var types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name, type FROM pragma_table_info($table);";
        command.Parameters.AddWithValue("$table", table);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) types[reader.GetString(0)] = reader.GetString(1);
        return types;
    }

    private static async Task<decimal?> ScalarDecimalAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull ? null : Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<List<string>> FixInvoiceTotalConstraintAsync(CancellationToken cancellationToken)
    {
        var steps = new List<string>();
        var tableSql = await ScalarAsync(
            "SELECT sql FROM sqlite_master WHERE type='table' AND name='Invoices'", cancellationToken);
        if (string.IsNullOrWhiteSpace(tableSql)) return steps;
        // الشكل القديم: مساواة صارمة (CAST) من غير سماحية. الشكل الجديد بيستخدم ABS(...) <= 0.01.
        if (!tableSql.Contains("CK_Invoices_Total", StringComparison.OrdinalIgnoreCase)) return steps;
        if (tableSql.Contains("ABS(", StringComparison.OrdinalIgnoreCase)) return steps;

        var databasePath = _db.Database.GetDbConnection().DataSource;
        var script = _db.Database.GenerateCreateScript();
        var tableCreate = ExtractStatement(script, "CREATE TABLE \"Invoices\"");
        if (tableCreate is null) return steps;

        var rebuilt = tableCreate.Replace("CREATE TABLE \"Invoices\"", "CREATE TABLE \"Invoices_rebuild\"", StringComparison.Ordinal);
        var indexes = ExtractStatements(script, "CREATE INDEX", "\"Invoices\"");

        // بنستخدم نفس نص الاتصال بتاع القاعدة (فيه كلمة السر لو مشفّرة) — الاتصال بالمسار
        // لوحده بيفتح ملف مشفّر كأنه تالف: «file is not a database».
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            _db.Database.GetDbConnection().ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, "PRAGMA foreign_keys=OFF;", cancellationToken);
        await ExecuteAsync(connection, "BEGIN;", cancellationToken);
        try
        {
            await ExecuteAsync(connection, "DROP TABLE IF EXISTS \"Invoices_rebuild\";", cancellationToken);
            await ExecuteAsync(connection, rebuilt + ";", cancellationToken);
            var columns = await ColumnNamesAsync(connection, "Invoices", cancellationToken);
            var columnList = string.Join(", ", columns.Select(c => "\"" + c + "\""));
            await ExecuteAsync(connection,
                $"INSERT INTO \"Invoices_rebuild\" ({columnList}) SELECT {columnList} FROM \"Invoices\";", cancellationToken);
            await ExecuteAsync(connection, "DROP TABLE \"Invoices\";", cancellationToken);
            await ExecuteAsync(connection, "ALTER TABLE \"Invoices_rebuild\" RENAME TO \"Invoices\";", cancellationToken);
            foreach (var index in indexes) await ExecuteAsync(connection, index + ";", cancellationToken);
            await ExecuteAsync(connection, "COMMIT;", cancellationToken);
            steps.Add("تصحيح قيد إجمالي الفاتورة (سماحية قرش بدل مساواة REAL)");
        }
        catch
        {
            await ExecuteAsync(connection, "ROLLBACK;", cancellationToken);
            throw;
        }
        finally
        {
            await ExecuteAsync(connection, "PRAGMA foreign_keys=ON;", cancellationToken);
        }

        return steps;
    }

    /// <summary>
    /// المفاتيح الأجنبية اللي بتحمي الأرصدة والفلوس: حركة المخزن ورصيده وطبقة تكلفته وحجزه وتسويته
    /// على الصنف والمخزن، وسطر القيد على الحساب، ودفعة الفاتورة على الخزنة/الشيك/القيد/السند،
    /// وسطر الفاتورة وأمر الشراء والاستلام وفاتورة المورد على الصنف، وسطر المرتب على الموظف.
    ///
    /// SQLite مش بتضيف قيد في مكانه: الجدول بيتعاد بناؤه بنفس تعريفه الحالي + القيد الجديد،
    /// والصفوف بتتنسخ زي ما هي، والفهارس بتتعاد بأسمائها.
    /// قبل القيد: القيمة اليتيمة في عمود يقبل NULL بتتحوّل NULL — الصف بيفضل، الرابط الميت بس هو
    /// اللي بيتشال. والعمود الإلزامي اللي فيه يتامى ماياخدش قيد، وبيتسجّل في تقرير الترقية بدل ما
    /// الترقية تفشل.
    /// بعد كل جدول: عدد الصفوف زي ما كان، والفهارس زي ما كانت، وصفر يتامى (PRAGMA foreign_key_check).
    /// أي واحدة تفشل = استثناء، ومعاملة الجدول بتتراجع، فالقاعدة تفضل على حالها.
    /// </summary>
    private async Task<List<string>> AddMoneyForeignKeysAsync(CancellationToken cancellationToken)
    {
        var steps = new List<string>();
        var plan = new (string Table, string Column)[]
        {
            ("StockMovements", "ItemId"), ("StockMovements", "WarehouseId"), ("StockMovements", "ToWarehouseId"),
            ("StockBalances", "ItemId"), ("StockBalances", "WarehouseId"),
            ("CostLayers", "ItemId"),
            ("StockReservations", "ItemId"), ("StockReservations", "WarehouseId"),
            ("StockAdjustments", "ItemId"), ("StockAdjustments", "WarehouseId"),
            ("JournalLines", "AccountId"),
            ("InvoicePayments", "CashBoxId"), ("InvoicePayments", "ChequeId"),
            ("InvoicePayments", "JournalEntryId"), ("InvoicePayments", "VoucherId"),
            ("InvoiceLines", "ItemId"),
            ("PurchaseOrderLines", "ItemId"),
            ("GoodsReceiptLines", "ItemId"),
            ("SupplierBillLines", "ItemId"),
            ("PayrollLines", "EmployeeId"),
            // الدفعة التانية: مستندات المبيعات والمشتريات والمخزون والموظفين.
            ("Invoices", "CustomerId"), ("Quotes", "CustomerId"), ("QuoteLines", "ItemId"),
            ("CreditNotes", "CustomerId"), ("CreditNotes", "InvoiceId"), ("CreditNoteLines", "ItemId"),
            ("DeliveryNotes", "ProductionOrderId"), ("InvoiceAttachments", "InvoiceId"),
            ("PurchaseOrders", "SupplierId"), ("GoodsReceipts", "PoId"), ("GoodsReceipts", "SupplierId"),
            ("SupplierBills", "SupplierId"), ("SupplierReturns", "SupplierId"), ("SupplierReturns", "ItemId"),
            ("PurchaseRequestLines", "ItemId"), ("SupplierItems", "ItemId"),
            ("SupplierItemPrices", "SupplierId"), ("SupplierItemPrices", "ItemId"),
            ("ItemBatches", "ItemId"), ("ItemBatches", "WarehouseId"),
            ("StockTransferLines", "ItemId"), ("StockCountLines", "ItemId"),
            ("MaterialIssueLines", "ItemId"), ("MaterialIssues", "WarehouseId"),
            ("WorkshopCustodyLines", "ItemId"),
            ("EmployeeContracts", "EmployeeId"), ("LeaveRequests", "EmployeeId"), ("Loans", "EmployeeId"),
            ("EmployeeAdjustments", "EmployeeId"), ("EmployeeStageRates", "EmployeeId"),
            // الدفعة التالتة: القيود والأوامر.
            ("Cheques", "JournalEntryId"), ("CashCounts", "JournalEntryId"), ("Expenses", "JournalEntryId"),
            ("Vouchers", "JournalEntryId"), ("DepreciationEntries", "JournalEntryId"),
            ("RoundingEntries", "JournalEntryId"), ("SupplierBills", "JournalEntryId"),
            ("SupplierReturns", "JournalEntryId"), ("PayrollRuns", "JournalEntryId"), ("Loans", "JournalEntryId"),
            ("WhtCertificates", "JournalEntryId"), ("CreditNotes", "JournalEntryId"), ("CreditNotes", "WarehouseId"),
            ("ProductionOrders", "CustomerId"), ("ProductionLogs", "ProductionOrderId"),
            ("ProductionScheduleSlots", "ProductionOrderId"), ("StockMovements", "ProductionOrderId"),
            ("OrderComponents", "ProductionOrderId"),
            ("PrintingJobs", "ProductionOrderId"), ("DtfOrders", "ProductionOrderId"),
            ("SublimationOrders", "ProductionOrderId"), ("WasteLogs", "ProductionOrderId"),
            ("StageTimeEntries", "ProductionOrderId"),
            ("StockAdjustments", "JournalEntryId"), ("StockAdjustments", "StockCountId"),
            ("StockCounts", "WarehouseId"), ("StockCountSchedules", "WarehouseId"),
            ("PrintingMaterialIssues", "WarehouseId"), ("WorkshopCustodies", "WarehouseId"),
            // الدفعة الرابعة: الفلوس بين المستندات.
            ("ExpensePayments", "ExpenseId"), ("ExpensePayments", "CashBoxId"),
            ("FieldCollections", "CustomerId"), ("FieldCollections", "InvoiceId"), ("FieldCollections", "JournalEntryId"),
            ("CustomerCustodies", "CustomerId"), ("CustomerCustodies", "WarehouseId"),
            ("CustomerCustodyVouchers", "CustomerId"), ("CustomerCustodyVouchers", "ProductionOrderId"),
            ("CustomerCustodyCounts", "CustomerId"), ("PrintingOrderPayments", "JournalEntryId"),
            ("EtaDocuments", "InvoiceId"), ("EtaDocuments", "CreditNoteId"), ("EtaSubmissions", "InvoiceId"),
            ("EtaItemCodes", "ItemId"), ("PaymentMethods", "DefaultCashBoxId"), ("LoanInstallments", "PayrollRunId"),
            ("DtfConsumables", "ItemId"), ("ItemBarcodes", "ItemId"), ("ItemUnitConversions", "ItemId"),
            ("PriceChangeLogs", "ItemId"), ("OrderCostLines", "ItemId"),
            ("SupplierItemLastPrices", "SupplierId"), ("SupplierItemLastPrices", "ItemId"),
            ("WhtCertificates", "SupplierId"),
            ("PrintingJobs", "CustomerId"), ("DtfOrders", "CustomerId"), ("SublimationOrders", "CustomerId"),
            ("Designs", "CustomerId"),
            // الدفعة الخامسة: الملخصات الشهرية والموظف.
            ("MonthlyItemFlowSummaries", "ItemId"), ("MonthlyItemFlowSummaries", "WarehouseId"),
            ("MonthlyCustomerBalanceSummaries", "CustomerId"),
            ("EmployeeDocuments", "EmployeeId"), ("LeaveBalances", "EmployeeId"),
            ("DtfMaintenanceLogs", "PrinterId"),
            // الدفعة السادسة: الحضور وتاريخ الموظف.
            ("Attendance", "EmployeeId"), ("EmployeeEvaluations", "EmployeeId"),
            ("EmployeeJobHistory", "EmployeeId"), ("EmployeeSalaryChanges", "EmployeeId"),
            ("EtaSubmissionAttempts", "EtaDocumentRecordId"), ("DashboardCardPreferences", "UserId"),
            // الدفعة السابعة: السند والتحويل بين المخازن.
            ("Vouchers", "CashBoxId"), ("CashCounts", "CashBoxId"),
            ("SupplierBillLines", "BillId"), ("SupplierBillMatches", "BillId"),
            ("StockTransfers", "FromWarehouseId"), ("StockTransfers", "ToWarehouseId"),
            // الدفعة الثامنة: المراحل وأسعارها.
            ("StagePieceRates", "EmployeeId"), ("StagePieceRates", "StageId"),
            ("EmployeeStageRates", "StageId"), ("StageCapacities", "StageId"),
            ("ProductionScheduleSlots", "StageId"), ("StageTimeEntries", "StageId")
        };

        // من الموديل نفسه: (الجدول، العمود) → الجدول الأصلي + هل العمود إلزامي.
        var model = new Dictionary<(string, string), (string Principal, bool Required)>();
        foreach (var entity in _db.Model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            if (table is null) continue;
            foreach (var fk in entity.GetForeignKeys())
            {
                if (fk.Properties.Count != 1) continue;
                var column = fk.Properties[0].GetColumnName();
                var principal = fk.PrincipalEntityType.GetTableName();
                if (principal is null) continue;
                model[(table, column)] = (principal, !fk.Properties[0].IsNullable);
            }
        }

        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            _db.Database.GetDbConnection().ConnectionString);
        await connection.OpenAsync(cancellationToken);

        foreach (var group in plan.GroupBy(p => p.Table))
        {
            var table = group.Key;
            if (!await TableExistsAsync(connection, table, cancellationToken)) continue;

            var live = await ScalarAsync(
                $"SELECT sql FROM sqlite_master WHERE type='table' AND name='{table}'", cancellationToken);
            if (string.IsNullOrWhiteSpace(live)) continue;

            var already = await ForeignKeyColumnsAsync(connection, table, cancellationToken);
            var clauses = new List<string>();
            var columns = new List<string>();
            var cleaned = 0;

            foreach (var (_, column) in group)
            {
                if (already.Contains(column)) continue;
                if (!model.TryGetValue((table, column), out var fk)) continue;

                var orphans = await CountOrphansAsync(connection, table, column, fk.Principal, cancellationToken);
                if (orphans > 0)
                {
                    if (fk.Required)
                    {
                        _warnings.Add($"⚠️ {table}.{column}: {orphans} صف بيشاور على {fk.Principal} مش موجود، " +
                                      "والعمود إلزامي فمينفعش يتفرّغ — القيد مااتحطش على العمود ده");
                        continue;
                    }

                    cleaned += await ExecuteCountAsync(connection,
                        $"UPDATE \"{table}\" SET \"{column}\" = NULL WHERE \"{column}\" IS NOT NULL " +
                        $"AND NOT EXISTS (SELECT 1 FROM \"{fk.Principal}\" p WHERE p.\"Id\" = \"{table}\".\"{column}\")",
                        cancellationToken);
                }

                clauses.Add($"CONSTRAINT \"FK_{table}_{fk.Principal}_{column}\" FOREIGN KEY (\"{column}\") " +
                            $"REFERENCES \"{fk.Principal}\" (\"Id\") ON DELETE RESTRICT");
                columns.Add(column);
            }

            if (clauses.Count == 0)
            {
                if (cleaned > 0) steps.Add($"{table}: تفريغ {cleaned} رابط يتيم");
                continue;
            }

            var rowsBefore = await CountRowsAsync(connection, table, cancellationToken);
            var indexSql = await IndexSqlAsync(connection, table, cancellationToken);
            var indexNames = await IndexNamesAsync(connection, table, cancellationToken);
            var allColumns = await ColumnNamesAsync(connection, table, cancellationToken);
            var columnList = string.Join(", ", allColumns.Select(c => $"\"{c}\""));

            var trimmed = live.TrimEnd().TrimEnd(';');
            var close = trimmed.LastIndexOf(')');
            if (close < 0) continue;
            var rebuilt = trimmed[..close] + ",\n  " + string.Join(",\n  ", clauses) + "\n)" + trimmed[(close + 1)..];
            var temp = table + "_fk_rebuild";
            rebuilt = rebuilt.Replace($"CREATE TABLE \"{table}\"", $"CREATE TABLE \"{temp}\"", StringComparison.Ordinal);
            if (!rebuilt.Contains(temp, StringComparison.Ordinal))
                rebuilt = rebuilt.Replace($"CREATE TABLE {table}", $"CREATE TABLE \"{temp}\"", StringComparison.Ordinal);

            await ExecuteAsync(connection, "PRAGMA foreign_keys=OFF;", cancellationToken);
            await ExecuteAsync(connection, "BEGIN;", cancellationToken);
            try
            {
                await ExecuteAsync(connection, $"DROP TABLE IF EXISTS \"{temp}\";", cancellationToken);
                await ExecuteAsync(connection, rebuilt + ";", cancellationToken);
                await ExecuteAsync(connection,
                    $"INSERT INTO \"{temp}\" ({columnList}) SELECT {columnList} FROM \"{table}\";", cancellationToken);
                await ExecuteAsync(connection, $"DROP TABLE \"{table}\";", cancellationToken);
                await ExecuteAsync(connection, $"ALTER TABLE \"{temp}\" RENAME TO \"{table}\";", cancellationToken);
                foreach (var index in indexSql) await ExecuteAsync(connection, index + ";", cancellationToken);
                await ExecuteAsync(connection, "COMMIT;", cancellationToken);
            }
            catch
            {
                await ExecuteAsync(connection, "ROLLBACK;", cancellationToken);
                throw;
            }

            // التحقق: الصفوف زي ما كانت، والفهارس زي ما كانت، وصفر يتامى على الأعمدة اللي اتقيدت.
            var rowsAfter = await CountRowsAsync(connection, table, cancellationToken);
            if (rowsAfter != rowsBefore)
                throw new InvalidOperationException(
                    $"{table}: عدد الصفوف اتغير بعد إعادة البناء ({rowsBefore} → {rowsAfter}) — الترقية اتوقفت.");

            var namesAfter = await IndexNamesAsync(connection, table, cancellationToken);
            if (!new HashSet<string>(indexNames, StringComparer.OrdinalIgnoreCase)
                    .SetEquals(namesAfter))
                throw new InvalidOperationException(
                    $"{table}: الفهارس اتغيرت بعد إعادة البناء ({string.Join(", ", indexNames)} → {string.Join(", ", namesAfter)}) — الترقية اتوقفت.");

            var leftovers = 0;
            foreach (var column in columns)
            {
                if (!model.TryGetValue((table, column), out var fk)) continue;
                leftovers += await CountOrphansAsync(connection, table, column, fk.Principal, cancellationToken);
            }

            if (leftovers != 0)
                throw new InvalidOperationException(
                    $"{table}: لسه فيه {leftovers} صف يتيم بعد القيد — الترقية اتوقفت والجدول رجع لحاله.");

            steps.Add($"{table}: ربط {clauses.Count} عمود بمفتاح أجنبي" +
                      (cleaned > 0 ? $" وتفريغ {cleaned} رابط يتيم" : ""));
        }

        return steps;
    }

    private static async Task<HashSet<string>> ForeignKeyColumnsAsync(
        Microsoft.Data.Sqlite.SqliteConnection connection, string table, CancellationToken cancellationToken)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT \"from\" FROM pragma_foreign_key_list('{table}');";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) columns.Add(reader.GetString(0));
        return columns;
    }

    private static async Task<int> CountOrphansAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        string table, string column, string principal, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT COUNT(*) FROM \"{table}\" t WHERE t.\"{column}\" IS NOT NULL " +
            $"AND NOT EXISTS (SELECT 1 FROM \"{principal}\" p WHERE p.\"Id\" = t.\"{column}\");";
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is long l ? (int)l : Convert.ToInt32(value ?? 0);
    }

    private static async Task<int> CountRowsAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        string table, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{table}\";";
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is long l ? (int)l : Convert.ToInt32(value ?? 0);
    }

    private static async Task<List<string>> IndexSqlAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        string table, CancellationToken cancellationToken)
    {
        var statements = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT sql FROM sqlite_master WHERE type='index' AND tbl_name=$table AND sql IS NOT NULL;";
        command.Parameters.AddWithValue("$table", table);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) statements.Add(reader.GetString(0));
        return statements;
    }

    private static async Task<List<string>> IndexNamesAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        string table, CancellationToken cancellationToken)
    {
        var names = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type='index' AND tbl_name=$table;";
        command.Parameters.AddWithValue("$table", table);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) names.Add(reader.GetString(0));
        return names;
    }

    private static async Task<int> ExecuteCountAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(Microsoft.Data.Sqlite.SqliteConnection connection, string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<List<string>> ColumnNamesAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        string table, CancellationToken cancellationToken)
    {
        var names = new List<string>();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info($table);";
        command.Parameters.AddWithValue("$table", table);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) names.Add(reader.GetString(0));
        return names;
    }

    private static string? ExtractStatement(string script, string header)
    {
        var start = script.IndexOf(header, StringComparison.Ordinal);
        if (start < 0) return null;
        var end = script.IndexOf(");", start, StringComparison.Ordinal);
        return end < 0 ? null : script[start..(end + 2)];
    }

    private static List<string> ExtractStatements(string script, string prefix, string contains)
    {
        var statements = new List<string>();
        foreach (var line in script.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (!trimmed.Contains(contains, StringComparison.Ordinal)) continue;
            statements.Add(trimmed.TrimEnd(';'));
        }

        return statements;
    }

    private async Task<Result<string>> SafetyBackupAsync(string databasePath, string folder, int fromVersion,
        CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(folder);
            // الاسم بالثانية كان بيصطدم لو الترقية اتعادت في نفس الثانية (محاولة مقطوعة اتجربت
            // تاني فورًا): VACUUM INTO بيرفض ملف موجود، فالترقية كانت تفشل بـ«output file
            // already exists» قبل ما تبدأ. بنختار أول اسم فاضي.
            var stamp = _clock.UtcNow.ToString("yyyyMMdd_HHmmss");
            var path = Path.Combine(folder, $"allam_pre-upgrade_v{fromVersion}_{stamp}.db");
            for (var attempt = 1; File.Exists(path) && attempt <= 99; attempt++)
                path = Path.Combine(folder, $"allam_pre-upgrade_v{fromVersion}_{stamp}_{attempt}.db");
            var escaped = path.Replace("'", "''");
            await _db.Database.ExecuteSqlRawAsync($"VACUUM INTO '{escaped}'", cancellationToken);

            var log = new BackupLog
            {
                FilePath = path,
                SizeBytes = new FileInfo(path).Length,
                TriggerType = "pre-upgrade",
                At = _clock.UtcNow,
                IntegrityOk = true,
                Note = $"قبل ترقية القاعدة من إصدار {fromVersion} إلى {CurrentVersion}"
            };
            _db.BackupLogs.Add(log);
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Success(path);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("backup.failed", ex.Message));
        }
    }

    /// <summary>نسخة الأمان بتتحط مكان القاعدة تاني بعد فشل الترقية. بترجع true لو نجح الرجوع.</summary>
    private async Task<bool> RestoreSafetyAsync(string safetyPath, string databasePath,
        CancellationToken cancellationToken)
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            await _db.Database.CloseConnectionAsync();
            foreach (var sidecar in new[] { databasePath + "-wal", databasePath + "-shm", databasePath + "-journal" })
            {
                try { if (File.Exists(sidecar)) File.Delete(sidecar); } catch (IOException) { }
            }

            File.Copy(safetyPath, databasePath, overwrite: true);
            _db.ChangeTracker.Clear();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task<Result> QuickIntegrityAsync(CancellationToken cancellationToken)
    {
        var result = await ScalarAsync("PRAGMA quick_check", cancellationToken);
        return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase)
            ? Result.Success()
            : Result.Failure(new Error("db.integrity", result ?? "فحص الملف رجع نتيجة غير معروفة"));
    }

    private async Task<int> ReadVersionAsync(CancellationToken cancellationToken)
    {
        var value = await ScalarAsync("PRAGMA user_version", cancellationToken);
        return int.TryParse(value, out var version) ? version : 0;
    }

    private Task WriteVersionAsync(int version, CancellationToken cancellationToken) =>
        _db.Database.ExecuteSqlRawAsync($"PRAGMA user_version = {version}", cancellationToken);

    private async Task<bool> HasAnyTableAsync(CancellationToken cancellationToken)
    {
        var count = await ScalarAsync(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'", cancellationToken);
        return int.TryParse(count, out var value) && value > 0;
    }

    private async Task<bool> ExistsAsync(string kind, string name, CancellationToken cancellationToken)
    {
        var sql = kind == "table"
            ? "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @n"
            : "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = @n";

        var connection = _db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@n";
        parameter.Value = name;
        command.Parameters.Add(parameter);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(value) > 0;
    }

    private async Task<string?> ScalarAsync(string sql, CancellationToken cancellationToken)
    {
        var connection = _db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (await command.ExecuteScalarAsync(cancellationToken))?.ToString();
    }

    /// <summary>سكربت الإنشاء بيطلع جمل منفصلة بـ«;» في آخر السطر — بنقسّمه من غير ما نلمس النصوص.</summary>
    public static IEnumerable<string> SplitStatements(string script)
    {
        var builder = new StringBuilder();
        foreach (var line in script.Split('\n'))
        {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.TrimStart().StartsWith("--", StringComparison.Ordinal)) continue;
            builder.AppendLine(trimmed);
            if (!trimmed.TrimEnd().EndsWith(";", StringComparison.Ordinal)) continue;

            var statement = builder.ToString().Trim().TrimEnd(';').Trim();
            builder.Clear();
            if (statement.Length > 0) yield return statement;
        }
    }

    private static (string? Kind, string? Name) ParseCreate(string statement)
    {
        var text = statement.TrimStart();
        var upper = text.ToUpperInvariant();
        if (upper.StartsWith("CREATE TABLE", StringComparison.Ordinal))
            return ("table", Identifier(text, "CREATE TABLE"));
        if (upper.StartsWith("CREATE UNIQUE INDEX", StringComparison.Ordinal))
            return ("index", Identifier(text, "CREATE UNIQUE INDEX"));
        if (upper.StartsWith("CREATE INDEX", StringComparison.Ordinal))
            return ("index", Identifier(text, "CREATE INDEX"));
        return (null, null);
    }

    private static string? Identifier(string statement, string keyword)
    {
        var rest = statement[keyword.Length..].Trim();
        if (rest.StartsWith("IF NOT EXISTS", StringComparison.OrdinalIgnoreCase))
            rest = rest["IF NOT EXISTS".Length..].Trim();

        var name = new string(rest.TakeWhile(c => !char.IsWhiteSpace(c) && c != '(').ToArray());
        return name.Trim('"', '[', ']', '`');
    }
}
