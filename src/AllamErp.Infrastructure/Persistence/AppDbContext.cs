using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AllamErp.Infrastructure.Persistence;

public partial class AppDbContext : DbContext, IAppDbContext
{

    /// <summary>الترانزاكشن المفتوح حالياً — عشان الخدمات تشاركه بدل ما تفتح واحد جديد.</summary>
    public IDbContextTransaction? CurrentTransaction => Database.CurrentTransaction;

    private readonly IPermissionEnforcer? _permissionEnforcer;
    private readonly ILicenseWriteGate? _licenseGate;

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    /// <summary>
    /// الحاجز الأخير قبل الحفظ: لو المستخدم الحالي مش عنده صلاحية على القسم اللي بيتكتب فيه،
    /// الحفظ بيتمنع برسالة عربية — حتى لو الشاشة نسيت تفحص. الكونتكست اللي بيتعمل من غير
    /// مستخدم (اختبارات، أدوات، تهيئة) بيفضل شغال عادي.
    /// </summary>
    public AppDbContext(DbContextOptions<AppDbContext> options, IPermissionEnforcer? permissionEnforcer)
        : this(options, permissionEnforcer, null)
    {
    }

    /// <summary>
    /// نفس الحاجز + بوابة الترخيص: لما السيريال يتلغي أو مهلة الأوفلاين تخلص، الحفظ بيتمنع
    /// برسالة عربية مفهومة. الترخيص الأوفلاين (ملف/كود) مابيتأثرش — رسالة بس زي الأول.
    /// </summary>
    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public AppDbContext(DbContextOptions<AppDbContext> options, IPermissionEnforcer? permissionEnforcer,
        ILicenseWriteGate? licenseGate)
        : base(options)
    {
        _permissionEnforcer = permissionEnforcer;
        _licenseGate = licenseGate;
    }

    public Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default) => Database.BeginTransactionAsync(cancellationToken);

    /// <summary>
    /// سجل التدقيق إضافة بس: مفيش تعديل على صف موجود، ومفيش حذف غير من سياسة الاحتفاظ
    /// (اللي بتصدّر الصفوف لملف الأول). التصحيح بيتكتب كصف جديد.
    /// </summary>
    public bool AllowAuditTrim { get; set; }

    /// <summary>بند ٥٨: عدد محاولات إعادة الحفظ لو القاعدة كانت مقفولة مؤقتًا.</summary>
    private const int LockRetries = 5;

    public override int SaveChanges()
    {
        EnforcePostedEntries();
        EnforceLicense();
        EnforceAuditAppendOnly();
        EnforcePermissions();
        RefreshRowVersions();
        SyncMonthlySummaries();
        CascadeOwnedChildren();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return base.SaveChanges();
            }
            catch (DbUpdateConcurrencyException ex)
            {
                throw ConcurrencyConflictException.For(FirstAffectedEntity(ex));
            }
            catch (DbUpdateException ex) when (IsBlockedDelete(ex))
            {
                throw BlockedDelete();
            }
            catch (DbUpdateException ex) when (IsTransientLock(ex) && attempt < LockRetries)
            {
                Thread.Sleep(Backoff(attempt));
                RefreshRowVersions();
            }
        }
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnforcePostedEntries();
        EnforceLicense();
        EnforceAuditAppendOnly();
        EnforcePermissions();
        RefreshRowVersions();
        SyncMonthlySummaries();
        CascadeOwnedChildren();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await base.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                throw ConcurrencyConflictException.For(FirstAffectedEntity(ex));
            }
            catch (DbUpdateException ex) when (IsBlockedDelete(ex))
            {
                throw BlockedDelete();
            }
            catch (DbUpdateException ex) when (IsTransientLock(ex) && attempt < LockRetries)
            {
                await Task.Delay(Backoff(attempt), cancellationToken);
                RefreshRowVersions();
            }
        }
    }

    /// <summary>
    /// بند ٦٧: الحذف النهائي بيمشي على اللي الموديل بيقوله، مش على شروط مكتوبة في كل خدمة.
    /// العلاقة اللي معرّفة Cascade (بنود التكلفة، الألوان، المقاسات، الأقمشة، سطور التوريد)
    /// بنشيل ولادها قبل الأب — بـSQL على الجدول نفسه، لأن قواعد العملاء اتعملت بـRestrict
    /// على مستوى الـDDL فـEF لوحده مش هيعرف يشيل ولد مش متتبَّع.
    /// العلاقة اللي فاضلة Restrict القاعدة بترفض الحذف، والرفض بيتحوّل لرسالة عربية في الكاتش تحت
    /// بدل «FOREIGN KEY constraint failed» اللي كان بيطلع بانر «حدث خطأ غير متوقع» برقم مرجعي.
    /// </summary>
    private void CascadeOwnedChildren()
    {
        var deleted = ChangeTracker.Entries().Where(e => e.State == EntityState.Deleted).ToList();
        if (deleted.Count == 0) return;

        foreach (var principal in deleted)
        {
            var primaryKey = principal.Metadata.FindPrimaryKey();
            if (primaryKey is null || primaryKey.Properties.Count != 1) continue;
            var key = principal.Property(primaryKey.Properties[0].Name).CurrentValue;
            if (key is null) continue;

            foreach (var fk in principal.Metadata.GetReferencingForeignKeys())
            {
                if (fk.DeleteBehavior != DeleteBehavior.Cascade || fk.Properties.Count != 1) continue;

                var child = fk.DeclaringEntityType;
                var childTable = child.GetTableName();
                var childColumn = fk.Properties[0].GetColumnName();
                var childKeyColumn = child.FindPrimaryKey()?.Properties.FirstOrDefault()?.GetColumnName();
                if (childTable is null || childColumn is null) continue;
                // الخدمة لو شايلة الولاد بنفسها، مانشيلهمش من تحت إيديها.
                if (ChangeTracker.Entries().Any(e => e.State == EntityState.Deleted && e.Metadata == child)) continue;

                // ولاد الولد الأول، وبعدين الولاد.
                foreach (var grandChild in child.GetReferencingForeignKeys())
                {
                    if (grandChild.DeleteBehavior != DeleteBehavior.Cascade || grandChild.Properties.Count != 1) continue;
                    var grandChildTable = grandChild.DeclaringEntityType.GetTableName();
                    var grandChildColumn = grandChild.Properties[0].GetColumnName();
                    if (grandChildTable is null || grandChildColumn is null || childKeyColumn is null) continue;
                    Database.ExecuteSqlRaw(
                        "DELETE FROM \"" + grandChildTable + "\" WHERE \"" + grandChildColumn + "\" IN (SELECT \"" +
                        childKeyColumn + "\" FROM \"" + childTable + "\" WHERE \"" + childColumn + "\" = {0})", key);
                }

                Database.ExecuteSqlRaw(
                    "DELETE FROM \"" + childTable + "\" WHERE \"" + childColumn + "\" = {0}", key);
            }
        }
    }

    /// <summary>الحذف اترفض من القاعدة لأن عليه سجلات تابعة (Restrict) — بنترجمها لرسالة مفهومة.</summary>
    private bool IsBlockedDelete(DbUpdateException ex) =>
        ChangeTracker.Entries().Any(e => e.State == EntityState.Deleted) && IsForeignKeyViolation(ex);

    private static DomainException BlockedDelete() =>
        new("مينفعش يتحذف نهائي: السجل ده عليه مستندات أو حركة في مكان تاني. " +
            "الحذف النهائي للحاجات اللي اتسجلت بالغلط بس — اللي عليه حركة بيتشال بالحذف الناعم.");

    /// <summary>خطأ مفتاح أجنبي من القاعدة: SQLite كود ١٩، وSQL Server رقم ٥٤٧.</summary>
    private static bool IsForeignKeyViolation(DbUpdateException ex)
    {
        for (Exception? inner = ex; inner is not null; inner = inner.InnerException)
        {
            if (inner is Microsoft.Data.Sqlite.SqliteException sqlite
                && sqlite.SqliteErrorCode == 19
                && sqlite.Message.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase))
                return true;
            if (inner is Microsoft.Data.SqlClient.SqlException sql && sql.Number == 547) return true;
        }

        return false;
    }

    /// <summary>
    /// بند ١٤: القيد المرحّل مايتعدلش ومايتمسحش من أي مسار في البرنامج.
    /// الاستثناء الوحيد هو ربط القيد العكسي بالقيد الأصلي (ReversedEntryId).
    /// </summary>
    private void EnforcePostedEntries()
    {
        foreach (var entry in ChangeTracker.Entries<JournalEntry>())
        {
            // الحكم على القيمة الأصلية في القاعدة مش الحالية: مسودة لسه ماترحّلتش تتمسح عادي
            // (DeleteDraftAsync)، وقيد مرحّل ماينفعش يتهرّب من الحماية بقلب IsPosted في نفس الحفظة.
            var wasPosted = entry.Property(nameof(JournalEntry.IsPosted)).OriginalValue is true;

            if (entry.State == EntityState.Deleted && wasPosted)
            {
                throw new InvalidOperationException(
                    $"القيد {entry.Entity.EntryNumber} مرحّل وممنوع يتمسح. الصح: قيد عكسي بتاريخ الإلغاء.");
            }

            if (entry.State != EntityState.Modified) continue;

            var illegal = entry.Properties
                .Where(p => p.IsModified)
                .Select(p => p.Metadata.Name)
                // الحقول المسموح تتغير على قيد مرحّل: ربط العكس، سبب العكس، الاعتماد، رقم القيد، والتوكن.
                // المبالغ والتواريخ والسطور تفضل ممنوعة — التصحيح بقيد عكسي بس.
                .Where(name => name is not (nameof(JournalEntry.ReversedEntryId) or nameof(JournalEntry.RowVersion)
                    or nameof(JournalEntry.ReversalReason) or nameof(JournalEntry.ApprovedAt)
                    or nameof(JournalEntry.ApprovedByUserId) or nameof(JournalEntry.IsPosted)
                    or nameof(JournalEntry.EntryNumber)))
                .ToList();

            if (wasPosted && illegal.Count > 0)
            {
                throw new InvalidOperationException(
                    $"القيد {entry.Entity.EntryNumber} مرحّل وممنوع يتعدل ({string.Join(", ", illegal)}). " +
                    "الصح: قيد عكسي بتاريخ الإلغاء مربوط بالقيد الأصلي.");
            }
        }
    }

    /// <summary>
    /// بوابة الترخيص: لما الترخيص يبقى مش ساري (سيريال ملغي، أو مهلة الأوفلاين خلصت)،
    /// أي كتابة بيانات بتتمنع برسالة عربية. اللي مسموح دايمًا: سجل الترخيص نفسه،
    /// الإعدادات، سجل الأخطاء والتدقيق، والمستخدمين — عشان العميل يقدر يدخل ويطلع بياناته.
    /// </summary>
    private static readonly HashSet<string> LicenseExemptTypes = new(StringComparer.Ordinal)
    {
        "LicenseRecord", "AppSetting", "AppErrorLog", "AuditLog", "User", "UserSession",
        "SupportAccount", "LoginAttempt"
    };

    private void EnforceLicense()
    {
        var reason = _licenseGate?.BlockReason;
        if (string.IsNullOrWhiteSpace(reason)) return;

        List<Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> blocked = new();
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (LicenseExemptTypes.Contains(entry.Metadata.ClrType.Name))
            {
                // الإعدادات مش استثناء مفتوح: مسموح بس مفاتيح الترخيص نفسها (علامة آخر ظهور،
                // رقم الجهاز، السيريال). باقي إعدادات الورشة (أسعار، ضرائب، شعار) كتابة عادية،
                // وكانت بتعدّي في وضع القراءة لأن الجدول كله كان مستثنى.
                if (entry.Entity is AppSetting setting
                    && !setting.Key.StartsWith("license.", StringComparison.OrdinalIgnoreCase))
                {
                    blocked.Add(entry);
                }

                continue;
            }

            blocked.Add(entry);
        }

        if (blocked.Count == 0) return;

        // الكتابة المرفوضة لازم تختفي من الـChangeTracker، مش تفضل معلّقة: قبل كده أي حفظ ناجح
        // بعد التجديد كان بيودّي معاه الكتابات اللي اترفضت وقت وضع القراءة — يعني شغل اتكتب
        // والعميل فاكر إنه مرفوض.
        foreach (var entry in blocked)
        {
            entry.State = EntityState.Detached;
        }

        throw new LicenseWriteBlockedException(reason);
    }

    /// <summary>
    /// سجل التدقيق إضافة بس: أي محاولة تعديل صف موجود بترمي، وأي حذف بترمي إلا لو العلم
    /// AllowAuditTrim مفتوح من سياسة الاحتفاظ (اللي بتأرشف الأول).
    /// </summary>
    private void EnforceAuditAppendOnly()
    {
        foreach (var entry in ChangeTracker.Entries<AuditLog>())
        {
            if (entry.State == EntityState.Modified)
                throw new InvalidOperationException(
                    "سجل التدقيق إضافة بس — مفيش تعديل على صف موجود. التصحيح بيتكتب كصف جديد.");

            if (entry.State == EntityState.Deleted && !AllowAuditTrim)
                throw new InvalidOperationException(
                    "سجل التدقيق إضافة بس — الحذف مسموح بس من سياسة الاحتفاظ بعد أرشفة الصفوف.");
        }
    }

    /// <summary>كل كتابة معلّقة بتتحول لطلب صلاحية واحد قبل أي حفظ.</summary>
    private void EnforcePermissions()    {
        if (_permissionEnforcer is null) return;

        var writes = new List<PendingWrite>();
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;

            var kind = entry.State switch
            {
                EntityState.Added => WriteKind.Create,
                EntityState.Deleted => WriteKind.Delete,
                _ => WriteKind.Edit
            };

            // الحذف الناعم (IsDeleted = true) عملية حذف، مش تعديل.
            if (entry.State == EntityState.Modified
                && entry.Metadata.FindProperty("IsDeleted") is not null
                && entry.Property("IsDeleted") is { IsModified: true, CurrentValue: true })
            {
                kind = WriteKind.Delete;
            }

            var changed = entry.State == EntityState.Modified
                ? entry.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).ToList()
                : new List<string>();

            writes.Add(new PendingWrite(entry.Entity.GetType(), kind, changed, ReadId(entry)));
        }

        if (writes.Count > 0) _permissionEnforcer.EnsureAllowed(writes);
    }

    private static int? ReadId(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
    {
        var property = entry.Metadata.FindProperty("Id");
        if (property is null || property.ClrType != typeof(int)) return null;
        var value = entry.Property("Id").CurrentValue;
        return value is int id && id > 0 ? id : null;
    }

    /// بند ٥٨: «database is locked» مش خطأ مستخدم — بنستنى شوية ونعيد المحاولة
    /// قبل ما نعرض رسالة فشل. الكود ٥ مقفول و٦ القفل على الجدول.
    /// </summary>
    private static bool IsTransientLock(DbUpdateException ex)
    {
        for (Exception? inner = ex; inner is not null; inner = inner.InnerException)
        {
            if (inner is Microsoft.Data.Sqlite.SqliteException sqlite && sqlite.SqliteErrorCode is 5 or 6)
                return true;
        }

        return false;
    }

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromMilliseconds(120 * attempt * attempt);

    private static string? FirstAffectedEntity(DbUpdateConcurrencyException ex) =>
        ex.Entries.Count == 0 ? null : ex.Entries[0].Metadata.ClrType.Name;

    /// <summary>SQLite has no rowversion column, so the token is regenerated on every save.</summary>
    private void RefreshRowVersions()
    {
        if (!Database.IsSqlite()) return;

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;
            var property = entry.Metadata.FindProperty("RowVersion");
            if (property is null || property.ClrType != typeof(byte[])) continue;
            entry.Property("RowVersion").CurrentValue = Guid.NewGuid().ToByteArray();
        }
    }

    /// <summary>
    /// بند ٦٥: فهرس فريد جزئي — الكود الفريد بيتحرر لما السجل يتحذف ناعم،
    /// فمش بنمنع إنشاء صنف/عميل جديد بنفس الكود القديم.
    /// </summary>
    private string SoftDeleteIndexFilter => Database.IsSqlite() ? "\"IsDeleted\" = 0" : "[IsDeleted] = 0";

    /// <summary>
    /// فلتر حذف ناعم لكل كيان فيه <c>IsDeleted</c> — مفروض من الموديل نفسه، مش من كل استعلام.
    /// قبل كده القاعدة كانت "كل استعلام يفتكر يكتب !IsDeleted"، و٣٦٤ استعلام من ٧٧٨ كانوا ناسيينها.
    /// </summary>
    private static void ApplySoftDeleteFilters(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var property = entityType.ClrType.GetProperty("IsDeleted");
            if (property is null || property.PropertyType != typeof(bool)) continue;
            if (entityType.GetQueryFilter() is not null) continue; // فلتر مخصص موجود بالفعل

            var parameter = System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "entity");
            var body = System.Linq.Expressions.Expression.Equal(
                System.Linq.Expressions.Expression.Property(parameter, property),
                System.Linq.Expressions.Expression.Constant(false));

            modelBuilder.Entity(entityType.ClrType)
                .HasQueryFilter(System.Linq.Expressions.Expression.Lambda(body, parameter));
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // تحذير لأي حد بيفكر في compiled model (`dotnet ef dbcontext optimize`):
        // الموديل ده **بيتفرّع على الموفّر** — الفهارس والفلترة والحسابات تحت بتفرّق بين
        // SQLite وSQL Server (شوف SoftDeleteIndexFilter وApplyConventions وCAST تحت).
        // يعني compiled model واحد بيبقى غلط على الموفّر التانى: محتاج **موديلين** واختيار
        // بالموفّر، + حارس CI بيعيد التوليد ويفشل لو الملف بقى قديم — وإلا بيفضل قديم بصمت
        // ويطلع SQL غلط من غير أي استثناء.
        modelBuilder.ApplyConventions(Database.IsSqlite());
        // قسم DTF — الفهارس والعلاقات في ملف لوحده (AppDbContext.DtfModel.cs).
        ConfigureDtfModel(modelBuilder);
        // مفاتيح أجنبية الأرصدة والفلوس (AppDbContext.MoneyForeignKeys.cs).
        ConfigureMoneyForeignKeys(modelBuilder);
        // مستندات المبيعات والمشتريات والمخزون والموظفين (AppDbContext.DocumentForeignKeys.cs).
        ConfigureDocumentForeignKeys(modelBuilder);
        // القيود والأوامر (AppDbContext.LedgerForeignKeys.cs).
        ConfigureLedgerForeignKeys(modelBuilder);
        // الفلوس بين المستندات (AppDbContext.CashForeignKeys.cs).
        ConfigureCashForeignKeys(modelBuilder);
        // الملخصات الشهرية والموظف (AppDbContext.SummaryForeignKeys.cs).
        ConfigureSummaryForeignKeys(modelBuilder);
        // الحضور وتاريخ الموظف (AppDbContext.HrForeignKeys.cs).
        ConfigureHrForeignKeys(modelBuilder);
        // السند والتحويل بين المخازن (AppDbContext.VoucherForeignKeys.cs).
        ConfigureVoucherForeignKeys(modelBuilder);
        // المراحل وأسعارها (AppDbContext.StageForeignKeys.cs).
        ConfigureStageForeignKeys(modelBuilder);

        // الحذف الناعم: أي كيان فيه IsDeleted بيتستثنى تلقائيًا من كل استعلام.
        // اللي محتاج يشوف المحذوف (حذف نهائي، سجل تدقيق، جلب اسم لفاتورة قديمة)
        // بيستخدم IgnoreQueryFilters() بشكل صريح.
        ApplySoftDeleteFilters(modelBuilder);

        // Composite and unique keys required by the ERD.
        // الملخصات الشهرية: صف واحد لكل شهر/قسم ولكل شهر/صنف/مخزن.
        modelBuilder.Entity<MonthlyDepartmentSummary>().HasIndex(x => new { x.Month, x.Department }).IsUnique();
        modelBuilder.Entity<MonthlyItemFlowSummary>().HasIndex(x => new { x.Month, x.ItemId, x.WarehouseId }).IsUnique();
        modelBuilder.Entity<MonthlyCustomerBalanceSummary>().HasIndex(x => new { x.Month, x.CustomerId }).IsUnique();

        modelBuilder.Entity<Role>().HasIndex(x => x.Name).IsUnique();
        modelBuilder.Entity<User>().HasIndex(x => x.UserName).IsUnique();
        modelBuilder.Entity<RolePermission>().HasIndex(x => new { x.RoleId, x.ModuleKey }).IsUnique();
        modelBuilder.Entity<DocSequence>().HasKey(x => new { x.DocType, x.Year });
        modelBuilder.Entity<AppSetting>().HasKey(x => x.Key);
        modelBuilder.Entity<FiscalYear>().HasIndex(x => x.YearCode).IsUnique();
        modelBuilder.Entity<FiscalPeriod>().HasIndex(x => new { x.FiscalYearId, x.PeriodNo }).IsUnique();
        modelBuilder.Entity<Customer>().HasIndex(x => x.Code).IsUnique().HasFilter(SoftDeleteIndexFilter);
        modelBuilder.Entity<Supplier>().HasIndex(x => x.Code).IsUnique().HasFilter(SoftDeleteIndexFilter);
        // المورد القديم بعد الترقية لازم يفضل مفعّل (الافتراضي في SQL = 1 مش 0).
        modelBuilder.Entity<Supplier>().Property(x => x.IsActive).HasDefaultValue(true);
        modelBuilder.Entity<Item>().HasIndex(x => x.Sku).IsUnique().HasFilter(SoftDeleteIndexFilter);
        modelBuilder.Entity<Warehouse>().HasIndex(x => x.Code).IsUnique().HasFilter(SoftDeleteIndexFilter);
        modelBuilder.Entity<StockBalance>().HasIndex(x => new { x.ItemId, x.WarehouseId }).IsUnique();
        modelBuilder.Entity<PurchaseOrder>().HasIndex(x => x.PoNumber).IsUnique();
        modelBuilder.Entity<GoodsReceipt>().HasIndex(x => x.ReceiptNumber).IsUnique();
        modelBuilder.Entity<SupplierReturn>().HasIndex(x => x.ReturnNumber).IsUnique();
        modelBuilder.Entity<StockCount>().HasIndex(x => x.SessionNumber).IsUnique();
        modelBuilder.Entity<ProductionOrder>().HasIndex(x => x.OrderNumber).IsUnique();
        modelBuilder.Entity<OrderStageProgress>().HasIndex(x => new { x.ProductionOrderId, x.StageId }).IsUnique();
        modelBuilder.Entity<MaterialIssue>().HasIndex(x => x.IssueNumber).IsUnique();
        modelBuilder.Entity<DeliveryNote>().HasIndex(x => x.DeliveryNumber).IsUnique();
        modelBuilder.Entity<PrintingJob>().HasIndex(x => x.JobNumber).IsUnique();
        modelBuilder.Entity<Design>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Design>().HasIndex(x => x.Name);
        modelBuilder.Entity<Design>().HasIndex(x => x.CustomerId);
        modelBuilder.Entity<DesignUsage>().HasIndex(x => new { x.DesignId, x.PrintingJobId });
        // سجل استخدام الرسمة مستند تاريخي (أنهي أمر طباعة استخدمها وإمتى): حذف الرسمة
        // ممنوع يمسح السجل — القيد Restrict والحذف بيترفض بدل ما ياخد التاريخ معاه.
        modelBuilder.Entity<DesignUsage>()
            .HasOne(x => x.Design).WithMany(x => x.Usages)
            .HasForeignKey(x => x.DesignId).OnDelete(Microsoft.EntityFrameworkCore.DeleteBehavior.Restrict);
        modelBuilder.Entity<Quote>().HasIndex(x => x.QuoteNumber).IsUnique();
        modelBuilder.Entity<Invoice>().HasIndex(x => x.InvoiceNumber).IsUnique();
        modelBuilder.Entity<CreditNote>().HasIndex(x => x.NoteNumber).IsUnique();
        // الإشعار الدائن كان بيشاور على الفاتورة والعميل بأرقام مجرّدة: استيراد قديم أو تعديل
        // مباشر يقدر يحط إشعار بفاتورة مش موجودة ومحدش يمنع، والحساب بيختل من غير ما حد يعرف.
        // القيد هنا بيتحوّل لمفتاح أجنبي في القاعدة، ومسار الترقية بيضيفه للقواعد القديمة
        // ويتخطاه لو فيه صفوف يتيمة (وبيقول كام صف) بدل ما يوقف البرنامج.
        modelBuilder.Entity<CreditNote>()
            .HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CreditNote>()
            .HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Employee>().HasIndex(x => x.Code).IsUnique().HasFilter(SoftDeleteIndexFilter);
        modelBuilder.Entity<Attendance>().HasIndex(x => new { x.EmployeeId, x.WorkDate }).IsUnique();
        modelBuilder.Entity<EmployeeStageRate>().HasIndex(x => new { x.EmployeeId, x.StageId }).IsUnique();
        modelBuilder.Entity<PayrollRun>().HasIndex(x => x.Month).IsUnique();
        modelBuilder.Entity<PayrollLine>().HasIndex(x => new { x.PayrollRunId, x.EmployeeId }).IsUnique();
        modelBuilder.Entity<Account>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<AccountMapping>().HasIndex(x => x.MappingKey).IsUnique();
        modelBuilder.Entity<CostCenter>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<JournalEntry>().HasIndex(x => x.EntryNumber).IsUnique();
        modelBuilder.Entity<JournalLine>().HasIndex(x => new { x.JournalEntryId, x.AccountId, x.CostCenterId }).IsUnique();
        modelBuilder.Entity<CashBox>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Voucher>().HasIndex(x => x.VoucherNumber).IsUnique();
        modelBuilder.Entity<SupplierBill>().HasIndex(x => x.BillNumber).IsUnique();
        modelBuilder.Entity<FixedAsset>().HasIndex(x => x.AssetCode).IsUnique();
        modelBuilder.Entity<LicenseRecord>().HasIndex(x => x.LicenseKey).IsUnique();

        // ERD section 7: constraints enforced by the database itself.
        // SQLite stores decimals as TEXT, so numeric comparisons need an explicit CAST there.
        var d = Database.IsSqlite() ? "CAST({0} AS REAL)" : "{0}";
        string C(string column) => string.Format(d, column);

        modelBuilder.Entity<JournalLine>().ToTable(t => t.HasCheckConstraint(
            "CK_JournalLines_DebitCredit",
            $"{C("[Debit]")} >= 0 AND {C("[Credit]")} >= 0 AND (({C("[Debit]")} > 0 AND {C("[Credit]")} = 0) OR ({C("[Credit]")} > 0 AND {C("[Debit]")} = 0))"));
        // قيد الإجمالي كان بيقارن بالمساواة بعد CAST لـREAL، والـREAL مش بيمثل الكسور العشرية
        // بالظبط (0.1 + 0.2 != 0.3) — فكان بيرفض ~٢٣٪ من الفواتير السليمة. بقى بمقارنة بسماحية
        // قرش واحد، والفحص الدقيق (decimal) بيتم في الكود قبل الحفظ.
        // على SQLite الأعمدة المالية بقت عدد صحيح بوحدة ١٠^-٤ (٤ خانات)، فسماحية القرش
        // الواحد (0.01) بقت ١٠٠ وحدة تخزين. على SQL Server القيمة زي ما هي.
        var centTolerance = Database.IsSqlite() ? "100" : "0.01";
        modelBuilder.Entity<Invoice>().ToTable(t => t.HasCheckConstraint(
            "CK_Invoices_Total",
            $"ABS({C("[Total]")} - ({C("[Subtotal]")} + {C("[AdditionAmount]")} + {C("[VatAmount]")})) <= {centTolerance}"));
        modelBuilder.Entity<StockMovement>().ToTable(t => t.HasCheckConstraint("CK_StockMovements_Qty", $"{C("[Qty]")} <> 0"));
        modelBuilder.Entity<CostLayer>().ToTable(t => t.HasCheckConstraint("CK_CostLayers_QtyRemaining", $"{C("[QtyRemaining]")} >= 0"));

        // Reporting indexes from the ERD.
        modelBuilder.Entity<JournalEntry>().HasIndex(x => x.EntryDate);
        modelBuilder.Entity<JournalEntry>().HasIndex(x => new { x.ReferenceType, x.ReferenceId });
        modelBuilder.Entity<Invoice>().HasIndex(x => new { x.CustomerId, x.InvoiceDate });
        modelBuilder.Entity<StockMovement>().HasIndex(x => new { x.ItemId, x.CreatedAt });
        modelBuilder.Entity<ProductionOrder>().HasIndex(x => new { x.Status, x.DueDate });
        modelBuilder.Entity<ProductionLog>().HasIndex(x => new { x.ProductionOrderId, x.WorkDate });
        modelBuilder.Entity<Expense>().HasIndex(x => x.ExpenseDate);
        modelBuilder.Entity<BankStatementLine>().HasIndex(x => new { x.ReconciliationId, x.IsCleared });

        // ===== بند ٧٣: فهارس مركبة على استعلامات التقارير =====
        // التقارير بتفلتر بالتاريخ + الطرف أو بالحالة + التاريخ، فالفهرس المركب بيغطي الفلتر والترتيب
        // في نفس الممر بدل مسح الجدول. القياس قبل/بعد في scripts/measure-indexes.sh و tests/PerformanceIndexTests.
        modelBuilder.Entity<Invoice>().HasIndex(x => new { x.InvoiceDate, x.CustomerId });
        modelBuilder.Entity<Invoice>().HasIndex(x => new { x.Status, x.InvoiceDate });
        modelBuilder.Entity<Invoice>().HasIndex(x => new { x.CustomerId, x.Status, x.InvoiceDate });
        modelBuilder.Entity<InvoicePayment>().HasIndex(x => new { x.PaymentDate, x.InvoiceId });
        modelBuilder.Entity<JournalEntry>().HasIndex(x => new { x.EntryDate, x.IsPosted });
        modelBuilder.Entity<JournalEntry>().HasIndex(x => new { x.EntryDate, x.JournalType });
        modelBuilder.Entity<Voucher>().HasIndex(x => new { x.VoucherDate, x.CashBoxId });
        modelBuilder.Entity<Voucher>().HasIndex(x => new { x.VoucherType, x.VoucherDate });
        modelBuilder.Entity<StockMovement>().HasIndex(x => new { x.WarehouseId, x.CreatedAt });
        modelBuilder.Entity<StockMovement>().HasIndex(x => new { x.CreatedAt, x.ItemId });
        modelBuilder.Entity<PurchaseOrder>().HasIndex(x => new { x.OrderDate, x.SupplierId });
        modelBuilder.Entity<PurchaseOrder>().HasIndex(x => new { x.Status, x.ExpectedDate });
        // المشتريات على الحجم الكبير: ترتيب الشاشة (تاريخ الأمر ثم الرقم) وفلتر الحالة،
        // وسطور الأمر لوحده (الفهرس المركّب (ItemId, PoId) مش بيفيد «سطور أمر معين»).
        modelBuilder.Entity<PurchaseOrder>().HasIndex(x => new { x.OrderDate, x.Id });
        modelBuilder.Entity<PurchaseOrder>().HasIndex(x => new { x.Status, x.OrderDate });
        modelBuilder.Entity<PurchaseOrderLine>().HasIndex(x => x.PoId);
        modelBuilder.Entity<SupplierItemLastPrice>().HasIndex(x => new { x.SupplierId, x.ItemId }).IsUnique();
        modelBuilder.Entity<SupplierItemLastPrice>().HasIndex(x => x.ItemId);
        modelBuilder.Entity<Expense>().HasIndex(x => new { x.ExpenseDate, x.CashBoxId });
        modelBuilder.Entity<Cheque>().HasIndex(x => new { x.DueDate, x.Status });
        modelBuilder.Entity<ProductionOrder>().HasIndex(x => new { x.CustomerId, x.OrderDate });
        modelBuilder.Entity<StockTransfer>().HasIndex(x => new { x.TransferDate, x.Status });
        modelBuilder.Entity<PurchaseRequest>().HasIndex(x => new { x.RequestDate, x.Status });
        modelBuilder.Entity<WorkshopCustody>().HasIndex(x => new { x.IssueDate, x.Status });
        modelBuilder.Entity<ItemBatch>().HasIndex(x => new { x.ExpiryDate, x.ItemId });

        // ===== بند ٨٩: الترقيم =====
        // المفتاح الأساسي (DocType, Year) بيغطي القراءة السنوية، والفهرس ده بيخدم تقرير الفجوات
        // اللي بيقرأ سنة كاملة عبر كل الأنواع، ومؤشر الأداء بيتقاس في DocumentSequenceService.
        modelBuilder.Entity<DocSequence>().HasIndex(x => new { x.Year, x.DocType });

        // ===== بند ١٨٣: الفروع =====
        modelBuilder.Entity<Branch>().HasIndex(x => x.Code).IsUnique();
        modelBuilder.Entity<Warehouse>().HasIndex(x => x.BranchId);
        modelBuilder.Entity<CashBox>().HasIndex(x => x.BranchId);
        modelBuilder.Entity<Warehouse>().HasIndex(x => x.ParentWarehouseId);

        // ===== أمانة قماش العملاء: فهارس السندات وورق الجرد =====
        ApplyCustomerFabricIndexes(modelBuilder);

        // ===== مراجعة موديل البيانات (٢٥ ديسمبر ٢٠٢٦): فهارس المفاتيح اللي مفيهاش علاقة EF =====
        AppDbContextIndexes.ApplyHotPathIndexes(modelBuilder);
    }
}
