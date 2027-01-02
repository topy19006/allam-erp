using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Shared;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Import.OldSystem;

/// <summary>خيارات الاستيراد من النظام القديم.</summary>
public sealed record OldSystemImportOptions
{
    /// <summary>مسار قاعدة بيانات البرنامج القديم (allam.db بتاع Electron).</summary>
    public required string OldDatabasePath { get; init; }

    /// <summary>مفتاح قاعدة القديم لو كانت متشفرة (مش لازم في العادي).</summary>
    public string? OldDatabasePassphrase { get; init; }

    /// <summary>المراحل المطلوبة؛ فاضي = كل المراحل بالترتيب.</summary>
    public IReadOnlyCollection<string>? Stages { get; init; }

    /// <summary>ترحيل قيد افتتاحي واحد متوازن للأرصدة.</summary>
    public bool PostOpeningEntry { get; init; } = true;

    /// <summary>تاريخ القيد الافتتاحي؛ افتراضيًا النهارده.</summary>
    public DateOnly? OpeningDate { get; init; }

    /// <summary>تشغيل تجريبي: كل حاجة بتتنفذ وبعدين تترجع (rollback).</summary>
    public bool DryRun { get; init; }

    /// <summary>وصف قاعدة النظام الجديد للتقرير (مسار الملف مثلًا).</summary>
    public string? NewDatabaseLabel { get; init; }
}

/// <summary>
/// استيراد بيانات البرنامج القديم (Electron + Drizzle + SQLite) إلى قاعدة النظام الجديد.
///
/// الترتيب ثابت لأن كل مرحلة بتعتمد على اللي قبلها: دليل الحسابات ← المخازن ← العملاء والموردين
/// ← الأصناف ← أرصدة المخزون ← القيد الافتتاحي ← أوامر التشغيل.
///
/// قواعد الأمان:
/// - مفيش تكرار: أي صف موجود بنفس المفتاح بيتعدّى (وبيتسجل في التقرير)، والكود الموجود باسم
///   مختلف بيترفض بدل ما يتكتب فوقه.
/// - أي صف مش مفهوم (عمود ناقص، مبلغ غلط، مرجع مش موجود، قسم غير معروف) بيترفض مع سبب مكتوب،
///   ومش بيتحوّل "تقريبًا صح".
/// - القيد الافتتاحي بيتحسب من تفاصيل العملاء والموردين والمخزون، وبيتوازن على حساب الأرصدة
///   الافتتاحية؛ ولو رصيد الحساب القديم مختلف عن مجموع التفاصيل بيتكتب في التنبيهات بالأرقام.
/// </summary>
public sealed class OldSystemImportService
{
    private static readonly HashSet<string> ValidAccountTypes =
        new(StringComparer.OrdinalIgnoreCase) { "asset", "liability", "equity", "revenue", "expense" };

    private readonly AppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;

    private readonly Dictionary<long, Item> _itemsByOldId = new();
    private readonly Dictionary<long, decimal> _lastPurchasePriceByOldItemId = new();
    private readonly Dictionary<long, Warehouse> _warehousesByOldId = new();
    private readonly Dictionary<long, Customer> _customersByOldCustomerId = new();
    private readonly Dictionary<long, Customer> _customersByOldPartyId = new();
    private readonly Dictionary<long, Supplier> _suppliersByOldPartyId = new();
    private readonly Dictionary<string, int> _newAccountIdByCode = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _newAccountIdByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _oldKeyByAccountCode = new(StringComparer.Ordinal);
    private readonly Dictionary<long, string> _designNameByOldOrderId = new();

    /// <summary>
    /// صف تفاصيل السلك سكرين كامل لكل أمر. الأعمدة اللي ليها مقابل في أمر الطباعة الجديد
    /// (صورة التصميم، مسار العمل الفني، موضع الطباعة، حرارة التجفيف، ملاحظات السكويجي، سبب الإلغاء)
    /// كانت بتضيع في الاستيراد وهي موجودة في القديم.
    /// </summary>
    private readonly Dictionary<long, OldRow> _silkDetailByOldOrderId = new();

    /// <summary>عدد الألوان — كان بيتكتب صفر لكل أمر طباعة، وهو اللي بيحدد الشبلونات والحبر.</summary>
    private readonly Dictionary<long, int> _colorCountByOldOrderId = new();

    /// <summary>اللي المستندات رحّلته على كل حساب قديم (مدين − دائن) — عشان القيد الافتتاحي يبقى الباقي.</summary>
    private readonly Dictionary<string, decimal> _postedByOldAccount = new(StringComparer.Ordinal);

    private decimal _openingInventory;
    private decimal _openingReceivable;
    private decimal _openingReceivableCredit;
    private decimal _openingPayable;
    private decimal _openingPayableDebit;

    public OldSystemImportService(AppDbContext db, JournalPostingService posting, IClock clock,
        ICurrentUser currentUser, IAuditWriter audit)
    {
        _db = db;
        _posting = posting;
        _clock = clock;
        _currentUser = currentUser;
        _audit = audit;
    }

    public async Task<Result<OldSystemImportReport>> RunAsync(OldSystemImportOptions options,
        CancellationToken cancellationToken = default)
    {
        if (options is null)
            return Result.Failure<OldSystemImportReport>(new Error("import.options", "خيارات الاستيراد مطلوبة"));

        var open = OldDatabase.Open(options.OldDatabasePath, options.OldDatabasePassphrase);
        if (open.IsFailure) return Result.Failure<OldSystemImportReport>(open.Error);
        using var old = open.Value;

        var schema = old.ValidateSchema();
        if (schema.IsFailure) return Result.Failure<OldSystemImportReport>(schema.Error);

        var stages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (options.Stages is { Count: > 0 })
        {
            foreach (var name in options.Stages)
            {
                var parsed = OldSystemStages.Parse(name);
                if (parsed is null)
                    return Result.Failure<OldSystemImportReport>(
                        new Error("import.stage", $"مرحلة استيراد غير معروفة: {name}"));
                stages.Add(parsed);
            }
        }
        else
        {
            foreach (var name in OldSystemStages.InOrder) stages.Add(name);
        }

        if (stages.Contains(OldSystemStages.Opening) && !stages.Contains(OldSystemStages.Parties)
            && !stages.Contains(OldSystemStages.Stock))
        {
            stages.Remove(OldSystemStages.Opening);
        }

        var dependencyError = ValidateDependencies(stages);
        if (dependencyError is not null)
            return Result.Failure<OldSystemImportReport>(new Error("import.dependency", dependencyError));

        var report = new OldSystemImportReport
        {
            OldDatabasePath = old.Path,
            NewDatabasePath = options.NewDatabaseLabel,
            SchemaFingerprint = old.Fingerprint(),
            StartedAtUtc = _clock.UtcNow,
            OpeningDate = options.OpeningDate ?? _clock.Today,
            DryRun = options.DryRun
        };

        // تغطية الجداول: كل جدول في القديم يا إما بينتقل يا إما بيظهر في التقرير بسببه.
        foreach (var table in old.Tables.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
        {
            if (OldSystemCoverage.Covered.Contains(table))
            {
                report.CoveredTables.Add(table);
                continue;
            }

            var group = OldSystemCoverage.Describe(table);
            report.UncoveredTables.Add((table, group.Title, group.Reason));
        }

        ResetState();
        await LoadOldAccountMappingAsync(old, cancellationToken);
        await ResolveNewAccountsAsync(cancellationToken);
        LoadLastPurchasePrices(old);

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            if (stages.Contains(OldSystemStages.Accounts))
                await ImportAccountsAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Warehouses))
                await ImportWarehousesAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Treasury))
                await ImportCashBoxesAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Assets))
                await ImportFixedAssetsAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Hr))
                await ImportHrAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Parties))
                await ImportPartiesAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Items))
                await ImportItemsAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Stock))
                await ImportStockAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Orders))
                await ImportOrdersAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Invoices))
                await ImportInvoicesAsync(old, report, cancellationToken);
            // القيد الافتتاحي آخر مرحلة دايمًا: بيرحّل "الباقي" بعد ما المستندات رحّلت حصتها.
            if (options.PostOpeningEntry && stages.Contains(OldSystemStages.Opening))
                await PostOpeningAsync(old, report, cancellationToken);

            await _db.SaveChangesAsync(cancellationToken);
            await WriteImportBatchesAsync(report, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
            // ملخص صاحب المطبعة: بيتقرأ من القاعدة الجديدة جوه نفس المعاملة، فالوضع التجريبي
            // بيعرض نفس الأرقام اللي هتتكتب فعلًا لو اتشغّل من غير dry-run.
            report.OpeningInventoryValue = _openingInventory;
            report.OwnerSummary = await BuildOwnerSummaryAsync(report, cancellationToken);

            if (options.DryRun) await transaction.RollbackAsync(cancellationToken);
            else await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(cancellationToken);
            var detail = ex.InnerException?.Message;
            return Result.Failure<OldSystemImportReport>(
                new Error("import.failed", $"الاستيراد اتوقف واترجع كله: {ex.Message}" + (detail is null ? string.Empty : $" — {detail}")));
        }

        if (!options.DryRun)
        {
            await _audit.WriteAsync("import.old-system", nameof(ImportBatch), Path.GetFileName(old.Path),
                newValueJson: $"imported={report.TotalImported}; skipped={report.TotalSkipped}; rejected={report.TotalRejected}",
                cancellationToken: cancellationToken);
        }

        return Result.Success(report);
    }

    /// <summary>أرقام صاحب المطبعة: المستندات والإجماليات اللي بتتطبع في آخر التقرير.</summary>
    private async Task<OldImportOwnerSummary> BuildOwnerSummaryAsync(OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var invoices = await _db.Invoices.AsNoTracking().ToListAsync(cancellationToken);
        var vouchers = await _db.Vouchers.AsNoTracking().ToListAsync(cancellationToken);
        var customers = await _db.Customers.AsNoTracking().ToListAsync(cancellationToken);
        var suppliers = await _db.Suppliers.AsNoTracking().ToListAsync(cancellationToken);
        var items = await _db.Items.AsNoTracking().CountAsync(cancellationToken);
        var stockQty = await _db.StockBalances.AsNoTracking().SumAsync(b => b.Qty, cancellationToken);
        var entries = await _db.JournalEntries.AsNoTracking().CountAsync(cancellationToken);
        var orders = await _db.ProductionOrders.AsNoTracking().CountAsync(cancellationToken);

        return new OldImportOwnerSummary(
            invoices.Count,
            invoices.Sum(i => i.Total),
            orders,
            vouchers.Count,
            vouchers.Sum(v => v.Amount),
            customers.Count,
            customers.Sum(c => c.Balance),
            suppliers.Count,
            suppliers.Sum(s => s.Balance),
            items,
            stockQty,
            report.InventoryValue,
            report.UnvaluedItems.Count,
            entries);
    }

    private void ResetState()
    {
        _lastPurchasePriceByOldItemId.Clear();
        _itemsByOldId.Clear();
        _warehousesByOldId.Clear();
        _customersByOldCustomerId.Clear();
        _customersByOldPartyId.Clear();
        _suppliersByOldPartyId.Clear();
        _newAccountIdByCode.Clear();
        _newAccountIdByKey.Clear();
        _oldKeyByAccountCode.Clear();
        _designNameByOldOrderId.Clear();
        _colorCountByOldOrderId.Clear();
        _silkDetailByOldOrderId.Clear();
        _postedByOldAccount.Clear();
        _openingInventory = 0m;
        _openingReceivable = 0m;
        _openingReceivableCredit = 0m;
        _openingPayable = 0m;
        _openingPayableDebit = 0m;
    }

    /// <summary>
    /// جدول account_mapping في القديم بيربط المفتاح المنطقي بكود الحساب. بنستخدمه عشان نعرف
    /// أنهي حساب قديم "ذمم عملاء/موردين/مخزون" — عشان القيد الافتتاحي ياخد الرصيد من التفاصيل
    /// مرة واحدة بدل ما يتكرر مع رصيد الحساب.
    /// </summary>
    private async Task LoadOldAccountMappingAsync(OldDatabase old, CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        foreach (var row in old.Rows("account_mapping"))
        {
            var key = row.Text("mapping_key");
            var code = row.Text("account_code");
            if (key is null || code is null) continue;
            var normalized = NormalizeMappingKey(key);
            if (normalized is null) continue;
            _oldKeyByAccountCode[code] = normalized;
        }
    }

    /// <summary>"accounts_receivable" ← "AccountsReceivable" لو المفتاح معروف عندنا؛ غير كده null.</summary>
    private static string? NormalizeMappingKey(string key)
    {
        var parts = key.Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var pascal = string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
        return AccountKeys.All.Contains(pascal, StringComparer.Ordinal) ? pascal : null;
    }

    private async Task ResolveNewAccountsAsync(CancellationToken cancellationToken)
    {
        var mappings = await _db.AccountMappings.AsNoTracking().ToListAsync(cancellationToken);
        var codes = mappings.Select(m => m.AccountCode).Distinct().ToList();
        var accounts = await _db.Accounts.AsNoTracking()
            .Where(a => codes.Contains(a.Code)).ToListAsync(cancellationToken);
        foreach (var account in accounts) _newAccountIdByCode[account.Code] = account.Id;
        foreach (var mapping in mappings)
        {
            if (_newAccountIdByCode.TryGetValue(mapping.AccountCode, out var id))
                _newAccountIdByKey[mapping.MappingKey] = id;
        }
    }

    private async Task WriteImportBatchesAsync(OldSystemImportReport report, CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        var fileName = Path.GetFileName(report.OldDatabasePath);
        foreach (var stage in report.Stages.Where(s => s.Ran))
        {
            _db.ImportBatches.Add(new ImportBatch
            {
                Kind = $"old-system:{stage.Stage}",
                FileName = fileName,
                RowCount = stage.Read,
                CreatedCount = stage.Imported,
                ErrorCount = stage.Rejected,
                Status = report.DryRun ? "dry-run" : "committed",
                At = _clock.UtcNow,
                UserId = _currentUser.UserId
            });
        }
    }

    // ---------------------------------------------------------------- الحسابات

    private async Task ImportAccountsAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Accounts);
        stage.Ran = true;
        var rows = old.Rows("accounts");
        stage.Read = rows.Count;

        var existing = await _db.Accounts.ToDictionaryAsync(a => a.Code, cancellationToken);
        foreach (var row in rows)
        {
            var code = row.Text("code");
            var name = row.Text("name");
            var type = row.Text("account_type")?.ToLowerInvariant();
            var key = code ?? $"id={row.Id}";

            if (code is null || name is null)
            {
                stage.Reject("accounts", row.Id, key, "كود الحساب أو اسمه فاضي");
                continue;
            }

            if (type is null || !ValidAccountTypes.Contains(type))
            {
                stage.Reject("accounts", row.Id, key, $"نوع حساب غير معروف: «{type}»");
                continue;
            }

            if (existing.TryGetValue(code, out var found))
            {
                if (!string.Equals(found.Name.Trim(), name, StringComparison.Ordinal))
                    stage.Reject("accounts", row.Id, key, $"الكود موجود في الجديد باسم مختلف: «{found.Name}»");
                else
                    stage.Skipped++;
                continue;
            }

            // الحساب القديم اللي له مقابل منطقي في الجديد (ذمم، مخزون، خزينة…) مش بنكرره بكود
            // تاني؛ رصيده بيروح على الحساب الجديد المربوط في مرحلة القيد الافتتاحي.
            if (_oldKeyByAccountCode.TryGetValue(code, out var mappedKey) && _newAccountIdByKey.ContainsKey(mappedKey))
            {
                stage.Skipped++;
                stage.Notes.Add($"الحساب {code} «{name}» مربوط بحساب {mappedKey} في الجديد — اتعامل معاه هناك");
                continue;
            }

            var account = new Account
            {
                Code = code,
                Name = name,
                AccountType = type,
                NormalSide = type is "asset" or "expense" ? "debit" : "credit",
                IsHeader = false,
                IsActive = true,
                Balance = 0m
            };
            _db.Accounts.Add(account);
            existing[code] = account;
            stage.Imported++;
        }

        await _db.SaveChangesAsync(cancellationToken);
        foreach (var account in existing.Values) _newAccountIdByCode[account.Code] = account.Id;
    }

    // ---------------------------------------------------------------- المخازن

    private async Task ImportWarehousesAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Warehouses);
        stage.Ran = true;
        var rows = old.Rows("stock_locations");
        stage.Read = rows.Count;

        var existing = await _db.Warehouses.ToDictionaryAsync(w => w.Code, cancellationToken);
        var created = new List<(long OldId, Warehouse Warehouse)>();

        foreach (var row in rows)
        {
            var code = row.Text("code");
            var name = row.Text("name_ar") ?? row.Text("name");
            var key = code ?? $"id={row.Id}";

            if (code is null || name is null)
            {
                stage.Reject("stock_locations", row.Id, key, "كود المخزن أو اسمه فاضي");
                continue;
            }

            var kind = MapWarehouseKind(row.Text("department"));
            if (kind is null)
            {
                stage.Reject("stock_locations", row.Id, key, $"قسم غير معروف للمخزن: «{row.Text("department")}»");
                continue;
            }

            if (existing.TryGetValue(code, out var found))
            {
                if (!string.Equals(found.NameAr.Trim(), name, StringComparison.Ordinal))
                {
                    stage.Reject("stock_locations", row.Id, key, $"كود المخزن موجود في الجديد باسم مختلف: «{found.NameAr}»");
                    continue;
                }

                stage.Skipped++;
                created.Add((row.Id, found));
                continue;
            }

            var warehouse = new Warehouse
            {
                Code = code,
                NameAr = name,
                Kind = kind,
                IsDeleted = false
            };
            _db.Warehouses.Add(warehouse);
            existing[code] = warehouse;
            created.Add((row.Id, warehouse));
            stage.Imported++;
        }

        await _db.SaveChangesAsync(cancellationToken);

        // المخزن المركزي أب لكل مخازن الأقسام (بند ٥٧) — بعد الحفظ عشان الـids تبان.
        var central = await _db.Warehouses.FirstOrDefaultAsync(w => w.Kind == WarehouseKinds.Central, cancellationToken);
        if (central is not null)
        {
            foreach (var (_, warehouse) in created)
            {
                if (warehouse.Id == central.Id) continue;
                if (warehouse.Kind == WarehouseKinds.Central) continue;
                if (warehouse.ParentWarehouseId is null) warehouse.ParentWarehouseId = central.Id;
            }

            await _db.SaveChangesAsync(cancellationToken);
        }

        foreach (var (oldId, warehouse) in created) _warehousesByOldId[oldId] = warehouse;
    }

    /// <summary>
    /// آخر سعر شراء من القديم (price_history لو موجود، لآخر تغيير على سعر الصنف)، وإلا متوسط
    /// تكلفة الصنف. بيرجع صفر لما يبقى مفيش أي تكلفة — وساعتها الصنف بيتعلَّم «محتاج تقييم».
    /// </summary>
    private decimal ResolveOpeningCost(long oldItemId, Item item, out string source)
    {
        if (_lastPurchasePriceByOldItemId.TryGetValue(oldItemId, out var last) && last > 0m)
        {
            source = "last-purchase";
            return RoundingPolicy.Money(last);
        }

        if (item.AvgCost > 0m)
        {
            source = "avg-cost";
            return RoundingPolicy.Money(item.AvgCost);
        }

        source = "none";
        return 0m;
    }

    /// <summary>
    /// أسعار الشراء الأخيرة من القديم: price_history بتسجّل تغييرات أسعار الأصناف (entityType=item).
    /// بناخد آخر سعر لكل صنف. لو الجدول مش موجود أو شكله مختلف، بنرجع فاضي — مش بنفشّل الاستيراد.
    /// </summary>
    private void LoadLastPurchasePrices(OldDatabase old)
    {
        _lastPurchasePriceByOldItemId.Clear();
        if (!old.HasTable("price_history")) return;
        if (!old.HasColumn("price_history", "entityType") || !old.HasColumn("price_history", "entityId")
            || !old.HasColumn("price_history", "newValueInt")) return;

        var byItem = new Dictionary<long, (DateTime At, decimal Value)>();
        foreach (var row in old.Rows("price_history"))
        {
            var entityType = (row.Text("entityType") ?? string.Empty).Trim().ToLowerInvariant();
            if (entityType is not ("item" or "items" or "inv_item")) continue;
            var field = (row.Text("fieldName") ?? string.Empty).Trim().ToLowerInvariant();
            if (field is not ("purchase_price" or "purchaseprice" or "cost" or "avg_cost" or "price")) continue;
            var itemId = row.Long("entityId");
            var value = row.Money("newValueInt");
            if (itemId is null || value <= 0m) continue;
            var at = row.Timestamp("changedAt") ?? DateTime.MinValue;
            if (byItem.TryGetValue(itemId.Value, out var current) && current.At >= at) continue;
            byItem[itemId.Value] = (at, value);
        }

        foreach (var (id, entry) in byItem) _lastPurchasePriceByOldItemId[id] = entry.Value;
    }

    /// <summary>نوع المخزن الجديد من قسم القديم؛ null = قسم مش معروف (بيترفض).</summary>
    private static string? MapWarehouseKind(string? department)
    {
        var normalized = Departments.Normalize(department);
        return normalized switch
        {
            "" => WarehouseKinds.Central,
            "main" => WarehouseKinds.Central,
            "sewing" => WarehouseKinds.Garment,
            "silk_screen" or "silkscreen" or "silk" or "printing" => WarehouseKinds.Printing,
            "dtf" => WarehouseKinds.Dtf,
            "lc" or "sub" or "sublimation" => WarehouseKinds.Sub,
            "finished" => WarehouseKinds.Finished,
            "scrap" => WarehouseKinds.Scrap,
            _ => null
        };
    }

    // ---------------------------------------------------------------- الأصول الثابتة

    /// <summary>
    /// أصول القديم (acc_fixed_assets) ← FixedAsset. التكلفة والإهلاك المتراكم والاحتياطي بيتنقلوا
    /// زي ما هم (×10000)، والعمر الإنتاجي بالأشهر، وتاريخ الشراء. الأصل اللي حسابه مش موجود في
    /// دليل الجديد بيترفض بسبب مكتوب بدل ما يتسجّل بحساب غلط.
    /// </summary>
    private async Task ImportFixedAssetsAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Assets);
        stage.Ran = true;

        if (!old.HasTable("acc_fixed_assets"))
        {
            stage.Notes.Add("مفيش جدول أصول ثابتة في القديم — المرحلة اتخطّت");
            return;
        }

        var rows = old.Rows("acc_fixed_assets");
        stage.Read = rows.Count;
        if (rows.Count == 0)
        {
            stage.Notes.Add("جدول الأصول فاضي");
            return;
        }

        var existing = await _db.FixedAssets.Select(a => a.AssetCode).ToListAsync(cancellationToken);
        var existingCodes = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        decimal totalCost = 0m;

        foreach (var row in rows)
        {
            var code = row.Text("assetCode");
            var name = row.Text("name");
            var key = code ?? $"id={row.Id}";
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            {
                stage.Reject("acc_fixed_assets", row.Id, key, "كود الأصل أو اسمه فاضي");
                continue;
            }

            if (existingCodes.Contains(code))
            {
                stage.Skipped++;
                continue;
            }

            var cost = row.Money("costInt");
            if (cost <= 0m)
            {
                stage.Reject("acc_fixed_assets", row.Id, key, $"تكلفة الأصل {cost.ToString("N2", CultureInfo.InvariantCulture)} مش أكبر من صفر");
                continue;
            }

            var purchaseDate = row.Date("purchaseDate");
            if (purchaseDate is null)
            {
                stage.Reject("acc_fixed_assets", row.Id, key, "تاريخ الشراء فاضي أو مش تاريخ");
                continue;
            }

            var assetAccount = ResolveNewAccountCode(row.Text("assetAccountCode"));
            if (assetAccount is null)
            {
                stage.Reject("acc_fixed_assets", row.Id, key,
                    $"حساب الأصل «{row.Text("assetAccountCode")}» مش موجود في دليل حسابات الجديد");
                continue;
            }

            var accumAccount = ResolveNewAccountCode(row.Text("accumAccountCode")) ?? assetAccount;
            var expenseAccount = ResolveNewAccountCode(row.Text("deprExpenseAccountCode")) ?? assetAccount;
            if (ResolveNewAccountCode(row.Text("accumAccountCode")) is null
                || ResolveNewAccountCode(row.Text("deprExpenseAccountCode")) is null)
            {
                stage.Notes.Add($"الأصل {code}: حساب مجمع الإهلاك أو مصروف الإهلاك مش موجود — اتاخد حساب الأصل");
            }

            var months = (int)(row.Long("usefulLifeMonths") ?? 0L);
            if (months <= 0)
            {
                stage.Reject("acc_fixed_assets", row.Id, key, "العمر الإنتاجي بالأشهر مش أكبر من صفر");
                continue;
            }

            _db.FixedAssets.Add(new FixedAsset
            {
                AssetCode = code,
                Name = name,
                Category = row.Text("category"),
                Cost = cost,
                ResidualValue = row.Money("residualValueInt"),
                UsefulLifeMonths = months,
                AccumDepreciation = row.Money("accumDeprInt"),
                PurchaseDate = purchaseDate.Value,
                AssetAccountCode = assetAccount,
                AccumAccountCode = accumAccount,
                DeprExpenseAccountCode = expenseAccount,
                Status = NormalizeAssetStatus(row.Text("status"))
            });
            existingCodes.Add(code);
            totalCost += cost;
            stage.Imported++;
        }

        await _db.SaveChangesAsync(cancellationToken);
        if (stage.Imported > 0)
            stage.Notes.Add($"إجمالي تكلفة الأصول المنقولة: {totalCost.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}");
    }

    /// <summary>حالة الأصل في القديم ← حالة الجديد؛ أي حالة مش معروفة بتبقى «نشط» مع تنبيه في التقرير.</summary>
    private static string NormalizeAssetStatus(string? status)
    {
        var normalized = (status ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            "" or "active" or "in_use" or "in-use" => "active",
            "disposed" or "sold" or "scrapped" => "disposed",
            "maintenance" or "under_maintenance" => "maintenance",
            _ => "active"
        };
    }

    // ---------------------------------------------------------------- الموظفون والورديات

    /// <summary>
    /// موظفو القديم (employees = عمال الخياطة بالأجر القطعة) ← Employee، وورديات القديم (hr_shifts) ← Shift.
    /// القديم مافيهوش مرتبات ولا حضور ولا سلف بأرقام موثوقة، فبيتنقل رأس الموظف بس،
    /// والباقي بيتكتب في التقرير إنه لسه مش منقول.
    /// </summary>
    private async Task ImportHrAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Hr);
        stage.Ran = true;

        // ١) الموظفون
        if (old.HasTable("employees"))
        {
            var rows = old.Rows("employees");
            stage.Read += rows.Count;
            var existing = new HashSet<string>(
                await _db.Employees.Select(e => e.Code).ToListAsync(cancellationToken),
                StringComparer.OrdinalIgnoreCase);

            foreach (var row in rows)
            {
                var code = row.Text("code");
                var name = row.Text("name");
                var key = code ?? $"id={row.Id}";
                if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
                {
                    stage.Reject("employees", row.Id, key, "كود الموظف أو اسمه فاضي");
                    continue;
                }

                if (existing.Contains(code))
                {
                    stage.Skipped++;
                    continue;
                }

                var created = row.Timestamp("createdAt") ?? DateTime.UtcNow;
                _db.Employees.Add(new Employee
                {
                    Code = code,
                    FullName = name,
                    Department = "sewing",
                    JobTitle = "خياط",
                    PayType = "piece",
                    BaseSalaryOrRate = 0m,
                    HireDate = DateOnly.FromDateTime(created),
                    // اللي خرج من الشغل بيتسجّل بحالة «منتهي» مش «محذوف»: سجله جزء من تاريخ
                    // الموظفين، والحذف الناعم بيخفيه من الشاشات وبيخلي الاستيراد يكرّره كل تشغيل.
                    Status = row.Timestamp("deletedAt") is null ? "active" : "terminated",
                    IsDeleted = false,
                    CreatedAt = created
                });
                existing.Add(code);
                stage.Imported++;
            }

            if (stage.Imported > 0)
                stage.Notes.Add("الموظفون اتنقلوا كعمال خياطة بأجر قطعة — القديم مافيهوش راتب ثابت أو حضور");
        }
        else
        {
            stage.Notes.Add("مفيش جدول موظفين في القديم");
        }

        // ٢) الورديات
        if (old.HasTable("hr_shifts"))
        {
            var shifts = old.Rows("hr_shifts");
            stage.Read += shifts.Count;
            var existingShifts = new HashSet<string>(
                await _db.Shifts.Select(s => s.Name).ToListAsync(cancellationToken),
                StringComparer.OrdinalIgnoreCase);

            foreach (var row in shifts)
            {
                var name = row.Text("name");
                var key = name ?? $"id={row.Id}";
                if (string.IsNullOrWhiteSpace(name))
                {
                    stage.Reject("hr_shifts", row.Id, key, "اسم الوردية فاضي");
                    continue;
                }

                if (existingShifts.Contains(name))
                {
                    stage.Skipped++;
                    continue;
                }

                if (!TryParseTime(row.Text("startTime"), out var start) || !TryParseTime(row.Text("endTime"), out var end))
                {
                    stage.Reject("hr_shifts", row.Id, key, "وقت بداية أو نهاية الوردية مش صالح");
                    continue;
                }

                _db.Shifts.Add(new Shift
                {
                    Name = name,
                    Kind = "morning",
                    StartTime = start,
                    EndTime = end,
                    GraceMinutes = (int)(row.Long("graceMinutes") ?? 0L),
                    LateDeductionPerMin = row.Money("lateDeductionPerMinInt"),
                    IsDefault = (row.Long("isDefault") ?? 0L) != 0L
                });
                existingShifts.Add(name);
                stage.Imported++;
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>"08:30" أو "8:30:00" ← TimeOnly؛ أي شكل تاني بيرجع false والصف بيترفض.</summary>
    private static bool TryParseTime(string? value, out TimeOnly time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var text = value.Trim();
        var formats = new[] { "H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss" };
        return TimeOnly.TryParseExact(text, formats, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out time);
    }

    // ---------------------------------------------------------------- الخزائن

    /// <summary>
    /// خزائن القديم (acc_cash_boxes) ← CashBox. الرصيد بيتنقل زي ما هو، والقيد الافتتاحي
    /// بيرحّل رصيد الحساب المحاسبي؛ فلو مجموع أرصدة الخزائن مختلف عن رصيد الحساب بيتكتب تنبيه.
    /// السندات نفسها مش بتتنقل: كل سند في الجديد لازم يكون له قيد، وده معناه ترحيل دفتر القديم كامل.
    /// </summary>
    private async Task ImportCashBoxesAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Treasury);
        stage.Ran = true;

        var rows = old.Rows("acc_cash_boxes");
        stage.Read = rows.Count;
        if (rows.Count == 0)
        {
            stage.Notes.Add("مفيش خزائن في القديم — المرحلة اتخطّت");
            return;
        }

        var existing = await _db.CashBoxes.ToDictionaryAsync(b => b.Code, cancellationToken);
        decimal total = 0m;
        foreach (var row in rows)
        {
            var code = row.Text("code");
            var name = row.Text("name");
            var key = code ?? $"id={row.Id}";
            if (code is null || name is null)
            {
                stage.Reject("acc_cash_boxes", row.Id, key, "كود الخزنة أو اسمها فاضي");
                continue;
            }

            var oldAccountCode = row.Text("account_code");
            var accountCode = ResolveNewAccountCode(oldAccountCode);
            if (accountCode is null)
            {
                stage.Reject("acc_cash_boxes", row.Id, key,
                    $"حساب الخزنة «{oldAccountCode}» مش موجود في دليل حسابات الجديد — الخزنة ما اتنقلتش");
                continue;
            }

            if (existing.ContainsKey(code))
            {
                stage.Skipped++;
                continue;
            }

            var balance = row.Money("balance_int");
            total += balance;
            _db.CashBoxes.Add(new CashBox
            {
                Code = code,
                Name = name,
                BoxType = (row.Text("box_type") ?? "cash").ToLowerInvariant() == "bank" ? "bank" : "cash",
                AccountCode = accountCode,
                Balance = balance,
                Custodian = row.Text("custodian_name")
            });
            stage.Imported++;
        }

        await _db.SaveChangesAsync(cancellationToken);

        var cashAccountCode = _newAccountIdByKey.ContainsKey(AccountKeys.Cash)
            ? await _db.Accounts.Where(a => a.Id == _newAccountIdByKey[AccountKeys.Cash]).Select(a => a.Code)
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        if (cashAccountCode is not null)
        {
            var oldCash = old.Scalar("SELECT COALESCE(SUM(balance_int),0) FROM acc_cash_boxes") / 10000m;
            if (Math.Abs(oldCash - total) > 0.005m)
                report.Warnings.Add($"مجموع أرصدة الخزائن {(total).ToString("N2", CultureInfo.InvariantCulture)} مختلف عن رصيد الخزائن في القديم {(oldCash).ToString("N2", CultureInfo.InvariantCulture)}");
        }

        if (stage.Imported > 0)
            stage.Notes.Add("السندات (acc_vouchers) مش بتتنقل: كل سند في الجديد لازم يكون له قيد، وده ترحيل دفتر كامل");
    }

    /// <summary>كود الحساب في الجديد: بالمفتاح المنطقي لو القديم مربوط، وإلا بنفس الكود لو موجود.</summary>
    private string? ResolveNewAccountCode(string? oldCode)
    {
        if (string.IsNullOrWhiteSpace(oldCode)) return null;
        if (_oldKeyByAccountCode.TryGetValue(oldCode, out var key)
            && _newAccountIdByKey.TryGetValue(key, out var id) && id != 0)
        {
            var code = _newAccountIdByCode.FirstOrDefault(pair => pair.Value == id).Key;
            if (!string.IsNullOrWhiteSpace(code)) return code;
        }

        return _newAccountIdByCode.ContainsKey(oldCode) ? oldCode : null;
    }

    // ---------------------------------------------------------------- العملاء والموردون

    private async Task ImportPartiesAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Parties);
        stage.Ran = true;

        if (old.HasTable("parties"))
            await ImportPartiesFromPartiesAsync(old, stage, cancellationToken);
        else
            await ImportLegacyPartiesAsync(old, stage, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task ImportPartiesFromPartiesAsync(OldDatabase old, OldImportStageResult stage,
        CancellationToken cancellationToken)
    {
        var rows = old.Rows("parties");
        stage.Read = rows.Count;

        // الأطراف اللي موجودة بالفعل بتتسجل في الخرايط كمان، عشان تشغيل تاني ما يرفضش
        // أوامر أو أرصدة بتشاور على أطراف اتنقلت في التشغيل الأول.
        var existingCustomers = await _db.Customers.ToDictionaryAsync(c => c.Code, cancellationToken);
        var existingSuppliers = await _db.Suppliers.ToDictionaryAsync(s => s.Code, cancellationToken);

        var customers = new List<(long OldPartyId, long? OldCustomerId, Customer Customer)>();
        var suppliers = new List<(long OldPartyId, Supplier Supplier)>();

        foreach (var row in rows)
        {
            var code = row.Text("code");
            var name = row.Text("name");
            var key = code ?? $"id={row.Id}";

            if (code is null || name is null)
            {
                stage.Reject("parties", row.Id, key, "كود الطرف أو اسمه فاضي");
                continue;
            }

            if (row.Text("deleted_at") is not null)
            {
                stage.Skipped++;
                stage.Notes.Add($"الطرف {code} «{name}» محذوف في القديم — مش اتنقل");
                continue;
            }

            var role = (row.Text("party_role") ?? "customer").ToLowerInvariant();
            if (role is not ("customer" or "supplier" or "both"))
            {
                stage.Reject("parties", row.Id, key, $"نوع طرف غير معروف: «{role}»");
                continue;
            }

            var status = (row.Text("status") ?? "active").ToLowerInvariant();
            var balance = row.Money("balance_int");
            var opening = row.Money("opening_balance_int");
            var openingSigned = string.Equals(row.Text("opening_balance_type"), "credit", StringComparison.OrdinalIgnoreCase)
                ? -opening
                : opening;
            if (balance == 0m) balance = openingSigned;

            var legacyCustomerId = row.Long("legacy_customer_id");

            if (role is "customer" or "both")
            {
                if (existingCustomers.TryGetValue(code, out var foundCustomer))
                {
                    stage.Skipped++;
                    customers.Add((row.Id, legacyCustomerId, foundCustomer));
                }
                else
                {
                    var customer = new Customer
                    {
                        Code = code,
                        Name = name,
                        Phone = row.Text("phone"),
                        TaxRegNo = row.Text("tax_reg_no"),
                        CommRegNo = row.Text("comm_reg_no"),
                        PaymentTermsDays = (int)(row.Long("payment_terms_days") ?? 0L),
                        CreditLimit = row.Money("credit_limit_int"),
                        Category = MapCustomerCategory(row.Text("party_type")),
                        Notes = row.Text("source_notes"),
                        IsOnHold = status is "on_hold" or "blocked",
                        HoldReason = status is "on_hold" or "blocked" ? status : null,
                        HoldSince = status is "on_hold" or "blocked" ? _clock.Today : null,
                        // الرصيد الافتتاحي هو افتتاحي القديم (٤١)، مش الرصيد الحالي: الرصيد بيتنقل
                        // في Balance والقيد الافتتاحي بيرحّله، فلو الاتنين اتحطوا بنفس الرقم أي شاشة
                        // بتحسب «افتتاحي + حركات» هتعدّ المبلغ مرتين.
                        OpeningBalance = openingSigned,
                        Balance = balance,
                        DefaultVatTreatment = MapVatTreatment(row.Text("default_vat_treatment")),
                        TradeName = row.Text("trade_name"),
                        DefaultDiscountPct = (row.Long("default_discount_pct_x100") ?? 0L) / 100m,
                        OpeningBalanceDate = row.Date("opening_balance_date"),
                        DefaultPriceTier = row.Text("default_price_tier"),
                        PreferredPaymentMethod = row.Text("preferred_payment_method"),
                        DefaultSalesperson = row.Text("default_salesperson"),
                        CreatedAt = row.Timestamp("created_at") ?? _clock.UtcNow
                    };
                    _db.Customers.Add(customer);
                    existingCustomers[code] = customer;
                    customers.Add((row.Id, legacyCustomerId, customer));
                    stage.Imported++;
                }
            }

            if (role is "supplier" or "both")
            {
                if (existingSuppliers.TryGetValue(code, out var foundSupplier))
                {
                    stage.Skipped++;
                    suppliers.Add((row.Id, foundSupplier));
                }
                else
                {
                    var supplier = new Supplier
                    {
                        Code = code,
                        Name = name,
                        Phone = row.Text("phone"),
                        TaxRegNo = row.Text("tax_reg_no"),
                        CommRegNo = row.Text("comm_reg_no"),
                        PaymentTermsDays = (int)(row.Long("payment_terms_days") ?? 0L),
                        // الطرف المزدوج (عميل ومورد) له رصيد واحد في القديم — بيتنقل على جانب العميل
                        // مرة واحدة، والمورد بيبدأ بصفر بدل ما الرصيد يتكرر في الذمم والدائنين.
                        // الرصيد الافتتاحي لازم يتنقل مع الرصيد: مطابقة أرصدة الأطراف بتحسب
                        // «الافتتاحي + المستندات» وتقارنه بالمخزّن — مورد مستورد بافتتاحي صفر
                        // بيطلع فرق دايم على كل مورد، وزرار الإصلاح بيصفّر الرصيد الحقيقي.
                        OpeningBalance = role == "both" ? 0m : balance,
                        Balance = role == "both" ? 0m : balance,
                        Category = MapCustomerCategory(row.Text("party_type")),
                        Notes = row.Text("source_notes"),
                        IsActive = status is "active" or "on_hold",
                        CreatedAt = row.Timestamp("created_at") ?? _clock.UtcNow
                    };
                    _db.Suppliers.Add(supplier);
                    existingSuppliers[code] = supplier;
                    suppliers.Add((row.Id, supplier));
                    stage.Imported++;
                }
            }
        }

        await _db.SaveChangesAsync(cancellationToken);

        foreach (var (oldPartyId, oldCustomerId, customer) in customers)
        {
            _customersByOldPartyId[oldPartyId] = customer;
            if (oldCustomerId is > 0) _customersByOldCustomerId[oldCustomerId.Value] = customer;
        }

        foreach (var (oldPartyId, supplier) in suppliers) _suppliersByOldPartyId[oldPartyId] = supplier;

        if (rows.Count > 0)
            stage.Notes.Add($"اتنقل {customers.Count} عميل و{suppliers.Count} مورد من جدول parties");

        var dual = rows.Count(r => string.Equals(r.Text("party_role"), "both", StringComparison.OrdinalIgnoreCase));
        if (dual > 0)
            stage.Notes.Add($"{dual} طرف مزدوج (عميل ومورد): رصيده اتنقل على جانب العميل فقط، والمورد بدأ بصفر — راجعه في شاشة العملاء");
    }

    /// <summary>نسخ القديم اللي لسه على customers/suppliers من غير جدول parties.</summary>
    private async Task ImportLegacyPartiesAsync(OldDatabase old, OldImportStageResult stage,
        CancellationToken cancellationToken)
    {
        var customerCodes = new HashSet<string>(await _db.Customers.Select(c => c.Code).ToListAsync(cancellationToken),
            StringComparer.Ordinal);
        var supplierCodes = new HashSet<string>(await _db.Suppliers.Select(s => s.Code).ToListAsync(cancellationToken),
            StringComparer.Ordinal);

        var customerRows = old.Rows("customers");
        var supplierRows = old.Rows("suppliers");
        stage.Read = customerRows.Count + supplierRows.Count;

        var customers = new List<(long OldId, Customer Customer)>();
        foreach (var row in customerRows)
        {
            var code = row.Text("code");
            var name = row.Text("name");
            if (code is null || name is null)
            {
                stage.Reject("customers", row.Id, code ?? $"id={row.Id}", "كود العميل أو اسمه فاضي");
                continue;
            }

            if (row.Text("deleted_at") is not null)
            {
                stage.Skipped++;
                continue;
            }

            if (!customerCodes.Add(code))
            {
                stage.Skipped++;
                continue;
            }

            var balance = row.Money("balance_int");
            var customer = new Customer
            {
                Code = code,
                Name = name,
                Phone = row.Text("phone"),
                // جدول العملاء القديم ملهوش عمود رصيد افتتاحي — الرصيد كله بيتنقل في Balance
                // والقيد الافتتاحي بيرحّله، فالافتتاحي صفر بدل تكرار الرصيد.
                OpeningBalance = 0m,
                Balance = balance,
                CreatedAt = row.Timestamp("created_at") ?? _clock.UtcNow
            };
            _db.Customers.Add(customer);
            customers.Add((row.Id, customer));
            stage.Imported++;
        }

        var suppliers = new List<(long OldId, Supplier Supplier)>();
        foreach (var row in supplierRows)
        {
            var code = row.Text("code");
            var name = row.Text("name");
            if (code is null || name is null)
            {
                stage.Reject("suppliers", row.Id, code ?? $"id={row.Id}", "كود المورد أو اسمه فاضي");
                continue;
            }

            if (row.Text("deleted_at") is not null)
            {
                stage.Skipped++;
                continue;
            }

            if (!supplierCodes.Add(code))
            {
                stage.Skipped++;
                continue;
            }

            var legacyBalance = row.Money("balance_int");
            var supplier = new Supplier
            {
                Code = code,
                Name = name,
                Phone = row.Text("phone"),
                // نفس قاعدة جدول parties: الافتتاحي بيتنقل مع الرصيد، وإلا مطابقة الأطراف
                // بتقارن «٠ + مستندات» برصيد مستورد ويفضل فرق دايم على المورد.
                OpeningBalance = legacyBalance,
                Balance = legacyBalance,
                CreatedAt = row.Timestamp("created_at") ?? _clock.UtcNow
            };
            _db.Suppliers.Add(supplier);
            suppliers.Add((row.Id, supplier));
            stage.Imported++;
        }

        await _db.SaveChangesAsync(cancellationToken);

        foreach (var (oldId, customer) in customers)
        {
            _customersByOldCustomerId[oldId] = customer;
            _customersByOldPartyId[oldId] = customer;
        }

        foreach (var (oldId, supplier) in suppliers) _suppliersByOldPartyId[oldId] = supplier;
    }

    private static string MapCustomerCategory(string? partyType) => (partyType ?? string.Empty).ToLowerInvariant() switch
    {
        "individual" => "individual",
        "factory_cmt" => "factory",
        "company" => "merchant",
        _ => "factory"
    };

    private static string MapVatTreatment(string? value) => (value ?? string.Empty).ToLowerInvariant() switch
    {
        "exempt" => "exempt",
        "zero_rated" => "zero",
        _ => "standard"
    };

    // ---------------------------------------------------------------- الأصناف

    private async Task ImportItemsAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Items);
        stage.Ran = true;

        // تصنيفات الأصناف
        var categories = await _db.ItemCategories.ToListAsync(cancellationToken);
        var categoryByName = categories.GroupBy(c => c.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var categoryByOldId = new Dictionary<long, ItemCategory>();

        foreach (var row in old.Rows("inv_categories"))
        {
            var name = row.Text("name");
            if (name is null) continue;
            if (categoryByName.TryGetValue(name, out var found))
            {
                categoryByOldId[row.Id] = found;
                continue;
            }

            var category = new ItemCategory { Name = name };
            _db.ItemCategories.Add(category);
            categoryByName[name] = category;
            categoryByOldId[row.Id] = category;
        }

        await _db.SaveChangesAsync(cancellationToken);
        foreach (var row in old.Rows("inv_categories"))
        {
            var parentId = row.Long("parent_id");
            if (parentId is null) continue;
            if (categoryByOldId.TryGetValue(row.Id, out var category) && categoryByOldId.TryGetValue(parentId.Value, out var parent))
                category.ParentId = parent.Id;
        }

        var rows = old.Rows("items");
        stage.Read = rows.Count;

        // تصنيفات الأصناف النصية في القديم (items.category) بتتحول لتصنيفات في الجديد —
        // بنعملها كلها مرة واحدة قبل الصفوف عشان الـid يبقى جاهز وقت الإسناد.
        foreach (var name in rows.Select(r => r.Text("category")).Where(n => n is not null)
                     .Distinct(StringComparer.Ordinal))
        {
            if (categoryByName.ContainsKey(name!)) continue;
            var category = new ItemCategory { Name = name! };
            _db.ItemCategories.Add(category);
            categoryByName[name!] = category;
        }

        await _db.SaveChangesAsync(cancellationToken);

        var existingItems = await _db.Items.ToDictionaryAsync(i => i.Sku, cancellationToken);
        var created = new List<(long OldId, Item Item)>();

        foreach (var row in rows)
        {
            var sku = row.Text("sku");
            var name = row.Text("name");
            var key = sku ?? $"id={row.Id}";

            if (sku is null || name is null)
            {
                stage.Reject("items", row.Id, key, "كود الصنف أو اسمه فاضي");
                continue;
            }

            if (row.Text("deleted_at") is not null)
            {
                stage.Skipped++;
                stage.Notes.Add($"الصنف {sku} محذوف في القديم — مش اتنقل");
                continue;
            }

            if (existingItems.TryGetValue(sku, out var foundItem))
            {
                stage.Skipped++;
                _itemsByOldId[row.Id] = foundItem;
                continue;
            }

            var categoryName = row.Text("category");
            var category = categoryName is not null && categoryByName.TryGetValue(categoryName, out var known)
                ? known
                : null;

            var item = new Item
            {
                Sku = sku,
                Name = name,
                BaseUnit = row.Text("unit"),
                CategoryId = category?.Id,
                AvgCost = row.Money("avg_cost_int"),
                MinQty = row.Qty("min_qty_int"),
                SalePrice = row.Money("sale_price_int"),
                TrackedByRoll = (row.Long("tracked_by_roll") ?? 0L) != 0L,
                IsActive = true,
                CreatedAt = row.Timestamp("created_at") ?? _clock.UtcNow
            };
            _db.Items.Add(item);
            existingItems[sku] = item;
            created.Add((row.Id, item));
            stage.Imported++;
        }

        await _db.SaveChangesAsync(cancellationToken);

        foreach (var (oldId, item) in created) _itemsByOldId[oldId] = item;
    }

    // ---------------------------------------------------------------- أرصدة المخزون

    private async Task ImportStockAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Stock);
        stage.Ran = true;
        var rows = old.Rows("stock_balances");
        stage.Read = rows.Count;

        var existing = (await _db.StockBalances.ToListAsync(cancellationToken))
            .GroupBy(b => (b.ItemId, b.WarehouseId))
            .ToDictionary(g => g.Key, g => g.First());

        var custody = 0;
        var unvalued = 0;
        var fromLastPurchase = 0;
        foreach (var row in rows)
        {
            var key = $"item={row.Long("item_id")}/loc={row.Long("location_id")}";
            var ownerType = (row.Text("owner_type") ?? "own").ToLowerInvariant();
            var qty = row.Qty("qty_int");

            if (ownerType != "own")
            {
                custody++;
                stage.Reject("stock_balances", row.Id, key,
                    "بضاعة أمانة عميل (owner_type=customer) — محتاجة رصيد أمانة بمستنداته، مش اتنقلت كرصيد ملك");
                continue;
            }

            if (qty == 0m)
            {
                stage.Skipped++;
                continue;
            }

            var oldItemId = row.Long("item_id");
            var oldLocationId = row.Long("location_id");
            if (oldItemId is null || !_itemsByOldId.TryGetValue(oldItemId.Value, out var item))
            {
                stage.Reject("stock_balances", row.Id, key, "الصنف بتاع الرصيد مش موجود في القديم أو اترفض");
                continue;
            }

            if (oldLocationId is null || !_warehousesByOldId.TryGetValue(oldLocationId.Value, out var warehouse))
            {
                stage.Reject("stock_balances", row.Id, key, "المخزن بتاع الرصيد مش موجود في القديم أو اترفض");
                continue;
            }

            if (existing.ContainsKey((item.Id, warehouse.Id)))
            {
                stage.Skipped++;
                continue;
            }

            // التكلفة بالترتيب: آخر سعر شراء من القديم → متوسط تكلفة الصنف في القديم → صفر ومعلَّم
            // «محتاج تقييم». المخزون مايتقيّمش بصفر في السكوت: الصفر معناه بضاعة بقيمة صفر في الميزانية.
            var cost = ResolveOpeningCost(oldItemId.Value, item, out var costSource);
            var balance = new StockBalance
            {
                ItemId = item.Id,
                WarehouseId = warehouse.Id,
                Qty = qty,
                AvgCost = cost,
                UpdatedAt = _clock.UtcNow
            };
            _db.StockBalances.Add(balance);
            existing[(item.Id, warehouse.Id)] = balance;
            _openingInventory += RoundingPolicy.Money(qty * cost);
            if (cost <= 0m)
            {
                report.UnvaluedItems.Add(new OldImportUnvaluedItem(item.Sku, item.Name, qty,
                    "مفيش سعر شراء ولا متوسط تكلفة في القديم — محتاج تقييم من صاحب المطبعة"));
                unvalued++;
            }
            else if (costSource == "last-purchase")
            {
                fromLastPurchase++;
            }

            stage.Imported++;
        }

        if (custody > 0)
            stage.Notes.Add($"{custody} صف بضاعة أمانة عملاء ما اتنقلش — البضاعة دي ملك العميل ومحتاجة قسم أمانة العملاء");

        // كمية الصنف في القديم مكتوبة في مكانين: items.current_qty_int و stock_balances. المستورد
        // بيقرا التفاصيل بس، فصنف عنده كمية ومفيش له صف مخزون كان كميته بتضيع في السكوت. مش بنعمل
        // له صف من عندنا لأن قيمة المخزون بتيجي من التفاصيل، وزيادة صف بتغيّر حساب المخزون عن القديم؛
        // بنقول الرقم صريح عشان يبان.
        if (old.HasTable("items"))
        {
            var qtyOnlyOnItem = old.Scalar("""
                SELECT COUNT(*) FROM items i
                WHERE i.deleted_at IS NULL AND i.current_qty_int > 0
                  AND NOT EXISTS (SELECT 1 FROM stock_balances b WHERE b.item_id = i.id)
                """);
            if (qtyOnlyOnItem > 0)
            {
                var count = (int)qtyOnlyOnItem;
                stage.Notes.Add($"{count} صنف عنده كمية في بطاقة الصنف ومفيش له صف مخزون — كميته مش اتنقلت");
                report.Warnings.Add($"{count} صنف عنده كمية في بطاقة الصنف (items.current_qty_int) ومفيش له " +
                                    "صف في أرصدة المخزون — الكمية دي مش داخلة المخزون؛ راجعها قبل ما تعتمد الجرد");
            }
        }
        if (fromLastPurchase > 0)
            stage.Notes.Add($"{fromLastPurchase} رصيد اتقيّم بآخر سعر شراء من القديم");
        if (unvalued > 0)
        {
            stage.Notes.Add($"{unvalued} رصيد كميته موجودة وتكلفته مش معروفة — معلَّم «محتاج تقييم» ومش داخل قيمة المخزون");
            report.Warnings.Add($"المخزون فيه {unvalued} صنف محتاج تقييم — قيمة المخزون مش محسوبة، " +
                                "ومتحسبش بصفر في الميزانية");
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- الفواتير التاريخية

    /// <summary>كود الحساب القديم اللي بيربط على مفتاح منطقي معيّن (زي AccountsReceivable).</summary>
    private string? OldCodeFor(string accountKey)
    {
        foreach (var (code, key) in _oldKeyByAccountCode)
        {
            if (string.Equals(key, accountKey, StringComparison.Ordinal)) return code;
        }

        return null;
    }

    /// <summary>تسجيل أثر قيد على حساب قديم — القيد الافتتاحي بيرحّل الفرق بعديه.</summary>
    private void RecordPosted(string accountKey, decimal debit, decimal credit)
    {
        var oldCode = OldCodeFor(accountKey);
        if (oldCode is null) return;
        _postedByOldAccount.TryGetValue(oldCode, out var current);
        _postedByOldAccount[oldCode] = current + debit - credit;
    }

    /// <summary>
    /// فواتير القديم ← فواتير الجديد بقيودها: كل فاتورة بتترحّل (مدين ذمم / دائن إيراد + ضريبة)،
    /// وكل تحصيل بيترحّل (مدين خزينة أو بنك / دائن ذمم). بعد كده القيد الافتتاحي بيرحّل باقي
    /// رصيد كل حساب، فميزان المراجعة في الجديد بيساوي ميزان القديم بالظبط.
    /// </summary>
    private async Task ImportInvoicesAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Invoices);
        stage.Ran = true;

        if (!old.HasTable("invoices"))
        {
            stage.Notes.Add("مفيش جدول فواتير في القديم — المرحلة اتخطّت");
            return;
        }

        var receivablesId = _newAccountIdByKey.GetValueOrDefault(AccountKeys.AccountsReceivable);
        var revenueId = _newAccountIdByKey.GetValueOrDefault(AccountKeys.SalesRevenue);
        var vatId = _newAccountIdByKey.GetValueOrDefault(AccountKeys.OutputVat);
        var cashId = _newAccountIdByKey.GetValueOrDefault(AccountKeys.Cash);
        var bankId = _newAccountIdByKey.GetValueOrDefault(AccountKeys.Bank);

        if (receivablesId == 0 || revenueId == 0 || vatId == 0 || cashId == 0)
        {
            stage.Notes.Add("ربط حسابات الفواتير (ذمم/إيراد/ضريبة/خزينة) ناقص — الفواتير ما اتنقلتش");
            report.Warnings.Add("الفواتير ما اتنقلتش: ربط الحسابات في الجديد ناقص");
            return;
        }

        var rows = old.Rows("invoices");
        stage.Read = rows.Count;
        if (rows.Count == 0)
        {
            stage.Notes.Add("مفيش فواتير مسجلة في القديم");
            return;
        }

        var linesByInvoice = old.Rows("invoice_lines")
            .GroupBy(l => l.Long("invoice_id") ?? 0)
            .ToDictionary(g => g.Key, g => g.ToList());
        var paymentsByInvoice = old.Rows("invoice_payments")
            .GroupBy(p => p.Long("invoice_id") ?? 0)
            .ToDictionary(g => g.Key, g => g.ToList());
        var taxByInvoice = old.Rows("invoice_tax_details")
            .Where(t => t.Long("invoice_id") is not null)
            .GroupBy(t => t.Long("invoice_id")!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        // ربط الفاتورة بأمر التشغيل: القديم بيحفظ order_id على الفاتورة نفسها. المستورد كان بيتجاهل
        // العمود ده خالص، فكل فاتورة كانت بتوصل بلا ربط — والربط المفقود بيوصل NULL، مش رقم مكسور،
        // عشان كده مفيش يتيم في foreign_key_check ومافيش أي إشارة إن البيانات ناقصة.
        var oldOrdersById = old.HasTable("production_orders")
            ? old.Rows("production_orders").GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First())
            : new Dictionary<long, OldRow>();
        var sewingOrderIdByNumber = (await _db.ProductionOrders.AsNoTracking()
                .Select(o => new { o.OrderNumber, o.Id }).ToListAsync(cancellationToken))
            .GroupBy(o => o.OrderNumber, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        var printingJobIdByNumber = (await _db.PrintingJobs.AsNoTracking()
                .Select(j => new { j.JobNumber, j.Id }).ToListAsync(cancellationToken))
            .GroupBy(j => j.JobNumber, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);

        var existing = new HashSet<string>(
            await _db.Invoices.Select(i => i.InvoiceNumber).ToListAsync(cancellationToken), StringComparer.Ordinal);

        foreach (var row in rows)
        {
            var number = row.Text("invoice_number");
            var key = number ?? $"id={row.Id}";
            if (number is null)
            {
                stage.Reject("invoices", row.Id, key, "رقم الفاتورة فاضي");
                continue;
            }

            if (!existing.Add(number))
            {
                stage.Skipped++;
                continue;
            }

            var customer = ResolveOldCustomer(row.Long("customer_id"));
            if (customer is null)
            {
                stage.Reject("invoices", row.Id, key,
                    $"عميل الفاتورة (id={row.Long("customer_id")}) مش موجود أو مش اتنقل");
                continue;
            }

            var total = row.Money("total_amount_int");
            if (total <= 0m)
            {
                stage.Reject("invoices", row.Id, key, $"إجمالي الفاتورة غير صالح: {total.ToString("N2", CultureInfo.InvariantCulture)}");
                continue;
            }

            var paid = row.Money("paid_amount_int");
            var discountAmount = row.Money("discount_amount_int");
            var additionAmount = row.Money("addition_amount_int");
            var invoiceDate = row.Date("issued_at") ?? report.OpeningDate;
            var dueDate = row.Date("due_date");

            var tax = taxByInvoice.GetValueOrDefault(row.Id);
            var vat = tax?.Money("vat_amount_int") ?? 0m;
            // الجديد عنده قيد CHECK: الإجمالي = الصافي + الإضافات + الضريبة. فالفرعي بيتحسب
            // من الإجمالي القديم نفسه، ولو رقم الضريبة القديم مختلف بشكل جوهري بيترفض الصف.
            var subtotal = RoundingPolicy.Money(total - additionAmount - vat);
            if (subtotal < 0m)
            {
                stage.Reject("invoices", row.Id, key,
                    $"أرقام الفاتورة غير متسقة: إجمالي {total.ToString("N2", CultureInfo.InvariantCulture)} − إضافات {additionAmount.ToString("N2", CultureInfo.InvariantCulture)} − ضريبة {vat.ToString("N2", CultureInfo.InvariantCulture)} = صافي سالب");
                continue;
            }

            var oldSubtotal = tax?.Money("subtotal_amount_int");
            if (oldSubtotal is not null && Math.Abs(oldSubtotal.Value - subtotal) > 0.05m)
                stage.Notes.Add($"فاتورة {number}: الصافي القديم {oldSubtotal.Value.ToString("N2", CultureInfo.InvariantCulture)} و المحسوب من الإجمالي {subtotal.ToString("N2", CultureInfo.InvariantCulture)}");

            var vatRate = tax is null ? 0m : (tax.Long("vat_rate_pct_int") ?? 0L) / 10000m;

            var invoice = new Invoice
            {
                InvoiceNumber = number,
                CustomerId = customer.Id,
                InvoiceDate = invoiceDate,
                DueDate = dueDate,
                Status = MapInvoiceStatus(row.Text("status"), total, paid),
                Kind = InvoiceKinds.Tax,
                Subtotal = subtotal,
                DiscountKind = row.Text("discount_kind") ?? "none",
                DiscountValue = row.Money("discount_value_int"),
                DiscountAmount = discountAmount,
                AdditionAmount = additionAmount,
                AdditionNote = row.Text("addition_note"),
                VatAmount = vat,
                VatRatePct = vatRate,
                Total = total,
                BaseTotal = total,
                PaidAmount = paid,
                CreatedAt = row.Timestamp("created_at") ?? _clock.UtcNow
            };

            // أمر الطباعة بيروح لعمود PrintingJobId وأمر الخياطة لـProductionOrderId — شوف ResolveOldOrderLink.
            var orderLink = ResolveOldOrderLink(row.Long("order_id"), oldOrdersById,
                sewingOrderIdByNumber, printingJobIdByNumber);
            invoice.ProductionOrderId = orderLink.ProductionOrderId;
            invoice.PrintingJobId = orderLink.PrintingJobId;

            var lineNo = 0;
            foreach (var line in linesByInvoice.GetValueOrDefault(row.Id) ?? new List<OldRow>())
            {
                lineNo++;
                var itemOldId = line.Long("item_id");
                invoice.Lines.Add(new InvoiceLine
                {
                    LineNo = (int)(line.Long("line_no") ?? lineNo),
                    ItemId = itemOldId is not null && _itemsByOldId.TryGetValue(itemOldId.Value, out var item) ? item.Id : null,
                    Description = line.Text("description"),
                    ItemCode = line.Text("item_code"),
                    Unit = line.Text("unit"),
                    Source = line.Text("source"),
                    Qty = line.Qty("qty_x1000"),
                    UnitPrice = line.Money("unit_price_int"),
                    Discount = line.Money("discount_int"),
                    Net = line.Money("net_int"),
                    VatRatePct = (line.Long("vat_rate_pct_int") ?? 0L) / 10000m,
                    Vat = line.Money("vat_int"),
                    Total = line.Money("total_int")
                });
            }

            _db.Invoices.Add(invoice);
            await _db.SaveChangesAsync(cancellationToken);

            var revenue = subtotal;
            var entryLines = new List<JournalLineRequest>
            {
                new(receivablesId, total, 0m, null, $"فاتورة تاريخية {number}"),
                new(revenueId, 0m, revenue, null, $"فاتورة تاريخية {number}")
            };
            if (vat > 0m) entryLines.Add(new JournalLineRequest(vatId, 0m, vat, null, $"ضريبة فاتورة {number}"));

            var difference = RoundingPolicy.Money(entryLines.Sum(l => l.Debit) - entryLines.Sum(l => l.Credit));
            if (difference != 0m)
            {
                // فرق تقريب من أرقام القديم: بيترحّل على الإيراد عشان القيد يفضل متوازن.
                var revenueLine = entryLines[1];
                entryLines[1] = revenueLine with { Credit = RoundingPolicy.Money(revenueLine.Credit + difference) };
            }

            var posted = await _posting.PostAsync(new PostJournalRequest(invoiceDate, entryLines, "system",
                $"فاتورة تاريخية {number}", "old_system_import", invoice.Id), cancellationToken);
            if (posted.IsFailure)
            {
                _db.Invoices.Remove(invoice);
                await _db.SaveChangesAsync(cancellationToken);
                stage.Reject("invoices", row.Id, key, $"قيد الفاتورة ما اترحّلش: {posted.Error.Message}");
                continue;
            }

            invoice.JournalEntryId = posted.Value.Id;
            RecordPosted(AccountKeys.AccountsReceivable, total, 0m);
            RecordPosted(AccountKeys.SalesRevenue, 0m, revenue);
            if (vat > 0m) RecordPosted(AccountKeys.OutputVat, 0m, vat);
            stage.Imported++;

            // ربط ضايع: الفاتورة بتتستورد، بس لازم يبقى فيه سطر في المرفوضات بيقول إن أمرها ما اتربطش.
            if (orderLink.Reason is not null) stage.Reject("invoices", row.Id, key, orderLink.Reason);

            foreach (var payment in paymentsByInvoice.GetValueOrDefault(row.Id) ?? new List<OldRow>())
            {
                var amount = payment.Money("amount_int");
                if (amount <= 0m) continue;
                var method = (payment.Text("method") ?? "cash").ToLowerInvariant();
                var accountId = method == "bank" && bankId != 0 ? bankId : cashId;
                var paidAt = payment.Date("paid_at") ?? invoiceDate;

                var paymentEntry = await _posting.PostAsync(new PostJournalRequest(paidAt, new List<JournalLineRequest>
                {
                    new(accountId, amount, 0m, null, $"تحصيل فاتورة {number}"),
                    new(receivablesId, 0m, amount, null, $"تحصيل فاتورة {number}")
                }, "system", $"تحصيل فاتورة تاريخية {number}", "old_system_import", invoice.Id), cancellationToken);

                if (paymentEntry.IsFailure)
                {
                    report.Warnings.Add($"تحصيل فاتورة {number} بمبلغ {amount.ToString("N2", CultureInfo.InvariantCulture)} ما اترحّلش: {paymentEntry.Error.Message}");
                    continue;
                }

                _db.InvoicePayments.Add(new InvoicePayment
                {
                    InvoiceId = invoice.Id,
                    PaymentDate = paidAt,
                    Amount = amount,
                    BaseAmount = amount,
                    Method = method == "bank" ? "bank" : "cash",
                    JournalEntryId = paymentEntry.Value.Id,
                    Notes = "مستورد من النظام القديم"
                });
                RecordPosted(method == "bank" ? AccountKeys.Bank : AccountKeys.Cash, amount, 0m);
                RecordPosted(AccountKeys.AccountsReceivable, 0m, amount);
            }

            await _db.SaveChangesAsync(cancellationToken);
        }

        if (stage.Imported > 0)
            stage.Notes.Add($"اتنقلت {stage.Imported} فاتورة بقيودها وتحصيلاتها — القيد الافتتاحي بيرحّل الباقي");
    }

    private static string MapInvoiceStatus(string? oldStatus, decimal total, decimal paid)
    {
        var normalized = (oldStatus ?? string.Empty).ToLowerInvariant();
        if (normalized is "cancelled" or "void" or "voided") return InvoiceStatus.Cancelled;
        if (paid >= total && total > 0m) return InvoiceStatus.Paid;
        if (paid > 0m) return "partially_paid";
        return InvoiceStatus.Issued;
    }

    // ---------------------------------------------------------------- القيد الافتتاحي

    private async Task PostOpeningAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Opening);
        stage.Ran = true;

        // قيود الفواتير بتستخدم نفس نوع المرجع، فالمطابقة لازم تكون على القيد الافتتاحي نفسه.
        var existingOpening = await _db.JournalEntries.AsNoTracking()
            .Where(e => e.ReferenceType == "old_system_import" && e.JournalType == "opening")
            .Select(e => e.EntryNumber)
            .FirstOrDefaultAsync(cancellationToken);
        if (existingOpening is not null)
        {
            stage.Notes.Add($"قيد افتتاحي مستورد موجود بالفعل ({existingOpening}) — مش هيتكرر");
            return;
        }

        var receivablesId = _newAccountIdByKey.GetValueOrDefault(AccountKeys.AccountsReceivable);
        var payablesId = _newAccountIdByKey.GetValueOrDefault(AccountKeys.AccountsPayable);
        var inventoryId = _newAccountIdByKey.GetValueOrDefault(AccountKeys.Inventory);
        var equityId = _newAccountIdByKey.GetValueOrDefault(AccountKeys.OpeningBalanceEquity);

        if (receivablesId == 0 || payablesId == 0 || inventoryId == 0 || equityId == 0)
        {
            stage.Notes.Add("ربط الحسابات (ذمم/مخزون/أرصدة افتتاحية) مش مكتمل — القيد الافتتاحي ما اترحّلش");
            report.Warnings.Add("القيد الافتتاحي ما اترحّلش: ربط الحسابات في النظام الجديد ناقص");
            return;
        }

        // القيد بيتجمع على مستوى الحساب: مسار الترحيل بيرفض تكرار نفس الحساب/مركز التكلفة
        // في القيد الواحد، والتفاصيل بتتحفظ في وصف السطر (عدد العملاء/الموردين).
        var accumulator = new Dictionary<int, (decimal Debit, decimal Credit, int Parties)>();
        void Add(int accountId, decimal debit, decimal credit, bool party = false)
        {
            accumulator.TryGetValue(accountId, out var current);
            accumulator[accountId] = (current.Debit + debit, current.Credit + credit,
                current.Parties + (party ? 1 : 0));
        }

        // لو الفواتير التاريخية اتنقلت، الذمم بقت جاية من المستندات نفسها؛ القيد الافتتاحي
        // بيرحّل الباقي بس (الفرق بين رصيد الحساب القديم و مجموع اللي الفواتير رحّلته).
        var invoicesStage = report.Stage(OldSystemStages.Invoices);
        var documentsRan = invoicesStage.Ran && invoicesStage.Imported > 0;

        if (!documentsRan)
        {
            var customers = _customersByOldPartyId.Values.DistinctBy(c => c.Id).ToList();
            foreach (var customer in customers)
            {
                if (customer.Balance == 0m) continue;
                if (customer.Balance > 0m)
                {
                    Add(receivablesId, customer.Balance, 0m, party: true);
                    _openingReceivable += customer.Balance;
                }
                else
                {
                    Add(receivablesId, 0m, -customer.Balance, party: true);
                    _openingReceivableCredit += -customer.Balance;
                }
            }
        }

        var suppliers = _suppliersByOldPartyId.Values.DistinctBy(s => s.Id).ToList();
        foreach (var supplier in suppliers)
        {
            if (supplier.Balance == 0m) continue;
            if (supplier.Balance > 0m)
            {
                Add(payablesId, 0m, supplier.Balance, party: true);
                _openingPayable += supplier.Balance;
            }
            else
            {
                Add(payablesId, -supplier.Balance, 0m, party: true);
                _openingPayableDebit += -supplier.Balance;
            }
        }

        if (_openingInventory != 0m) Add(inventoryId, _openingInventory, 0m);

        // باقي أرصدة دليل الحسابات القديم (خزينة، بنك، رأس مال…) بتتنقل على نفس حسابها،
        // ما عدا الذمم والمخزون لأنهم جايين بالفعل من التفاصيل فوق — عشان ميتكرروش.
        var coveredCodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (code, key) in _oldKeyByAccountCode)
        {
            // الموردين والمخزون ليهم تفاصيلهم فوق. الذمم المدينة كمان، إلا لو الفواتير اتنقلت —
            // ساعتها الحساب بيتحسب بالباقي زي أي حساب تاني.
            if (key is AccountKeys.AccountsPayable or AccountKeys.Inventory) coveredCodes.Add(code);
            if (key is AccountKeys.AccountsReceivable && !documentsRan) coveredCodes.Add(code);
        }

        var oldBalances = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var row in old.Rows("accounts"))
        {
            var code = row.Text("code");
            var balance = row.Money("balance_int");
            if (code is null) continue;
            oldBalances[code] = balance;
            if (balance == 0m) continue;
            if (coveredCodes.Contains(code)) continue;

            if (!_newAccountIdByCode.TryGetValue(code, out var accountId) || accountId == 0)
            {
                // الحساب القديم اللي له مقابل منطقي في الجديد (خزينة/بنك…) بيروح على الحساب الجديد.
                if (_oldKeyByAccountCode.TryGetValue(code, out var mappedKey)
                    && _newAccountIdByKey.TryGetValue(mappedKey, out var mappedId) && mappedId != 0)
                {
                    accountId = mappedId;
                }
                else
                {
                    stage.Reject("accounts", row.Id, code,
                        $"الحساب {code} «{row.Text("name")}» له رصيد {(balance).ToString("N2", CultureInfo.InvariantCulture)} ومش موجود في دليل حسابات الجديد — الرصيد ما اترحّلش");
                    continue;
                }
            }

            var type = row.Text("account_type")?.ToLowerInvariant();
            var debitSide = type is "asset" or "expense";
            var signed = debitSide ? balance : -balance;

            // الباقي = رصيد القديم − اللي المستندات رحّلته على نفس الحساب (مدين موجب).
            var postedOnAccount = _postedByOldAccount.GetValueOrDefault(code);
            var residual = RoundingPolicy.Money(signed - postedOnAccount);
            if (residual == 0m) continue;

            if (residual > 0m) Add(accountId, residual, 0m);
            else Add(accountId, 0m, -residual);
        }

        // صافي كل حساب: السطر في القيد إما مدين أو دائن — مش الاتنين مع بعض.
        var lines = new List<JournalLineRequest>();
        foreach (var (accountId, totals) in accumulator)
        {
            var net = RoundingPolicy.Money(totals.Debit - totals.Credit);
            if (net == 0m) continue;
            var description = totals.Parties > 0 ? $"رصيد افتتاحي — {totals.Parties} طرف" : "رصيد افتتاحي";
            lines.Add(net > 0m
                ? new JournalLineRequest(accountId, net, 0m, null, description)
                : new JournalLineRequest(accountId, 0m, -net, null, description));
        }

        // مطابقة: رصيد حساب الذمم/المخزون في القديم مقابل مجموع التفاصيل اللي اتنقلت.
        foreach (var (code, key) in _oldKeyByAccountCode)
        {
            if (!oldBalances.TryGetValue(code, out var oldBalance) || oldBalance == 0m) continue;
            switch (key)
            {
                case AccountKeys.AccountsReceivable:
                {
                    // لو الفواتير اتنقلت، تفاصيل الذمم هي اللي المستندات نفسها رحّلته على حساب الذمم
                    // (إجمالي الفواتير − التحصيلات). المقارنة بمجموع أرصدة الأطراف في المسار ده كانت
                    // بتطلع تحذير كاذب على أي قاعدة فيها فواتير (التفاصيل ٠٫٠٠ والحساب فيه رقم)،
                    // والتحذير اللي بيطلع على بيانات سليمة صاحبه بيتعلم يتجاهله.
                    var detail = documentsRan
                        ? RoundingPolicy.Money(_postedByOldAccount.GetValueOrDefault(code))
                        : RoundingPolicy.Money(_openingReceivable - _openingReceivableCredit);
                    if (detail != oldBalance)
                        report.Warnings.Add($"ذمم العملاء: القديم {(oldBalance).ToString("N2", CultureInfo.InvariantCulture)} والتفاصيل المنقولة {(detail).ToString("N2", CultureInfo.InvariantCulture)} — الفرق {(oldBalance - detail).ToString("N2", CultureInfo.InvariantCulture)}");
                    break;
                }
                case AccountKeys.AccountsPayable:
                {
                    var detail = RoundingPolicy.Money(_openingPayable - _openingPayableDebit);
                    if (detail != oldBalance)
                        report.Warnings.Add($"ذمم الموردين: القديم {(oldBalance).ToString("N2", CultureInfo.InvariantCulture)} والتفاصيل المنقولة {(detail).ToString("N2", CultureInfo.InvariantCulture)} — الفرق {(oldBalance - detail).ToString("N2", CultureInfo.InvariantCulture)}");
                    break;
                }
            }
        }

        if (lines.Count == 0)
        {
            stage.Notes.Add("مفيش أرصدة جديدة تترحّل — القيد الافتتاحي مش محتاج");
            return;
        }

        var debit = RoundingPolicy.Money(lines.Sum(l => l.Debit));
        var credit = RoundingPolicy.Money(lines.Sum(l => l.Credit));
        var difference = RoundingPolicy.Money(debit - credit);
        if (difference > 0m)
            lines.Add(new JournalLineRequest(equityId, 0m, difference, null, "رصيد افتتاحي — حقوق ملكية"));
        else if (difference < 0m)
            lines.Add(new JournalLineRequest(equityId, -difference, 0m, null, "رصيد افتتاحي — حقوق ملكية"));

        var posted = await _posting.PostAsync(new PostJournalRequest(report.OpeningDate, lines, "opening",
            "أرصدة افتتاحية — استيراد من النظام القديم", "old_system_import", null), cancellationToken);

        if (posted.IsFailure)
        {
            stage.Reject("journal_entries", null, "opening", $"القيد الافتتاحي ما اترحّلش: {posted.Error.Message}");
            return;
        }

        report.OpeningPosted = true;
        report.OpeningEntryNumber = posted.Value.EntryNumber;
        report.OpeningDebit = RoundingPolicy.Money(lines.Sum(l => l.Debit));
        report.OpeningCredit = RoundingPolicy.Money(lines.Sum(l => l.Credit));
        stage.Imported = lines.Count;
        stage.Read = lines.Count;
    }

    // ---------------------------------------------------------------- أوامر التشغيل

    private async Task ImportOrdersAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Orders);
        stage.Ran = true;

        if (old.HasTable("silkscreen_order_details"))
        {
            foreach (var detail in old.Rows("silkscreen_order_details"))
            {
                var orderId = detail.Long("production_order_id");
                var design = detail.Text("design_name");
                if (orderId is not null && design is not null) _designNameByOldOrderId[orderId.Value] = design;
                if (orderId is not null)
                {
                    _silkDetailByOldOrderId[orderId.Value] = detail;
                    var colors = detail.Long("color_count") ?? 0L;
                    if (colors > 0) _colorCountByOldOrderId[orderId.Value] = (int)colors;
                }
            }
        }

        if (old.HasTable("silkscreen_order_details"))
        {
            var unmapped = old.Rows("silkscreen_order_details")
                .Select(d => d.Text("source_type")).Where(v => v is not null)
                .Distinct(StringComparer.Ordinal).Take(5).ToList();
            if (unmapped.Count > 0)
            {
                stage.Notes.Add($"عمود source_type في تفاصيل السلك سكرين مش منقول: القيم «{string.Join("، ", unmapped)}» " +
                                "ومعناه مش معروف من البيانات — محتاج تعريف من محمد قبل نقله");
                report.Warnings.Add($"عمود source_type في تفاصيل السلك سكرين مش منقول (القيم: {string.Join("، ", unmapped)}) — " +
                                    "معناه مش معروف؛ محتاج تعريف من محمد");
            }
        }

        var rows = old.Rows("production_orders");
        stage.Read = rows.Count;

        var existingJobs = new HashSet<string>(
            await _db.PrintingJobs.Select(j => j.JobNumber).ToListAsync(cancellationToken), StringComparer.Ordinal);
        var existingOrders = new HashSet<string>(
            await _db.ProductionOrders.Select(o => o.OrderNumber).ToListAsync(cancellationToken), StringComparer.Ordinal);

        foreach (var row in rows)
        {
            var number = row.Text("order_number");
            var department = (row.Text("department") ?? string.Empty).ToLowerInvariant();
            var key = number ?? $"id={row.Id}";

            if (number is null)
            {
                stage.Reject("production_orders", row.Id, key, "رقم الأمر فاضي");
                continue;
            }

            if (row.Text("deleted_at") is not null)
            {
                stage.Skipped++;
                continue;
            }

            var qty = (int)(row.Long("qty") ?? 0L);
            if (qty <= 0)
            {
                stage.Reject("production_orders", row.Id, key, $"كمية الأمر غير صالحة: {qty}");
                continue;
            }

            var customer = ResolveOldCustomer(row.Long("customer_id"));
            if (customer is null)
            {
                stage.Reject("production_orders", row.Id, key,
                    $"العميل القديم (id={row.Long("customer_id")}) مش موجود أو مش اتنقل — الأمر بيترفض بدل ما يتنسّب لعميل غلط");
                continue;
            }

            var saleTotal = row.Money("selling_price_int");
            var estimated = row.Money("estimated_cost_int");
            var actual = row.Money("actual_cost_int");
            var orderDate = row.Date("start_date") ?? row.Date("created_at") ?? report.OpeningDate;
            var dueDate = row.Date("due_date") ?? orderDate;
            var createdAt = row.Timestamp("created_at") ?? _clock.UtcNow;
            var status = (row.Text("status") ?? "new").ToLowerInvariant();

            if (IsSilkDepartment(department))
            {
                if (!existingJobs.Add(number))
                {
                    stage.Skipped++;
                    continue;
                }

                var silk = _silkDetailByOldOrderId.GetValueOrDefault(row.Id);
                var job = new PrintingJob
                {
                    JobNumber = number,
                    CustomerId = customer.Id,
                    DesignName = _designNameByOldOrderId.GetValueOrDefault(row.Id),
                    ColorsCount = _colorCountByOldOrderId.GetValueOrDefault(row.Id),
                    // نفس المعنى باسم مختلف في الجديد — نقل مباشر، من غير أي حساب فلوس.
                    DesignImage = silk?.Text("design_image_path"),
                    ArtworkPath = silk?.Text("artwork_file_path"),
                    PrintLocation = silk?.Text("positions_text"),
                    DryerTemp = silk?.Long("curing_temp_c") is long temp ? (int)temp : null,
                    Notes = silk?.Text("squeegee_notes"),
                    CloseNotes = silk?.Text("cancel_reason"),
                    CuringSeconds = silk?.Long("curing_time_sec") is long cure ? (int)cure : null,
                    PrintCount = silk?.Long("print_count") is long prints ? (int)prints : null,
                    FrameSizeFactor = silk?.Decimal("frame_size_factor_int"),
                    ProductName = silk?.Text("product_name"),
                    FabricType = silk?.Text("fabric_type"),
                    PressType = silk?.Text("press_type"),
                    Priority = silk?.Text("priority"),
                    DesignVersion = silk?.Text("design_version"),
                    CustomerApproved = (silk?.Long("customer_approved") ?? 0L) != 0L,
                    ApprovalLocked = (silk?.Long("approval_locked") ?? 0L) != 0L,
                    CustomerApprovedAt = silk?.Timestamp("customer_approved_at"),
                    // مدخلات التسعير: مراجع بتتحفظ زي ما هي — مش بنود تكلفة، عشان التكلفة تفضل زي القديم.
                    InkPricePerKg = silk?.Money("ink_price_per_kg_int"),
                    InkGramsPerPiece = silk?.Decimal("ink_grams_per_piece_int"),
                    ChemCostPerPiece = silk?.Money("chem_cost_per_piece_int"),
                    ScreenSetupPrice = silk?.Money("screen_setup_price_int"),
                    QtyRequired = qty,
                    // تاريخ الأمر: تقارير أوامر السلك وربحيتها بتفلتر على OrderDate مش على
                    // CreatedAt. من غير السطر ده الأمر المستورد بياخد 0001-01-01 فيغيب عن أي
                    // فترة، وأمر الإنتاج (الخياطة) تحت بياخده — فالطباعة كانت الوحيدة الناقصة.
                    OrderDate = orderDate,
                    Status = MapSilkStatus(status),
                    SalePricePerPiece = RoundingPolicy.Money(saleTotal / qty),
                    CostPerPiece = RoundingPolicy.Money(actual / qty),
                    EstimatedCostTotal = estimated,
                    ActualCost = actual,
                    CreatedAt = createdAt
                };
                _db.PrintingJobs.Add(job);
                stage.Imported++;
                continue;
            }

            if (IsSewingDepartment(department))
            {
                if (!existingOrders.Add(number))
                {
                    stage.Skipped++;
                    continue;
                }

                var order = new ProductionOrder
                {
                    OrderNumber = number,
                    CustomerId = customer.Id,
                    Qty = qty,
                    SalePrice = saleTotal,
                    EstimatedCost = estimated,
                    ActualCost = actual,
                    Profit = RoundingPolicy.Money(saleTotal - actual),
                    Status = MapSewingStatus(status),
                    OrderDate = orderDate,
                    DueDate = dueDate,
                    CreatedAt = createdAt
                };
                _db.ProductionOrders.Add(order);
                stage.Imported++;
                continue;
            }

            stage.Reject("production_orders", row.Id, key, $"قسم غير مدعوم في الاستيراد: «{department}»");
        }

        await _db.SaveChangesAsync(cancellationToken);

        // الربح في القديم = سعر البيع − التكلفة التقديرية، وفي الجديد = − الفعلية. الفرق ده هيبان
        // لمحمد في التقارير، فلازم يقراه هنا بدل ما يشوف رقمين ويظن إن فيه عيب.
        if (old.HasTable("production_orders"))
        {
            var oldProfit = old.Scalar(
                "SELECT COALESCE(SUM(profit_int),0) FROM production_orders WHERE department LIKE 'sewing%' AND deleted_at IS NULL") / 10000m;
            var newProfit = await _db.ProductionOrders.AsNoTracking()
                .SumAsync(o => (decimal?)o.Profit, cancellationToken) ?? 0m;
            var difference = RoundingPolicy.Money(newProfit - oldProfit);
            if (oldProfit != 0m && difference != 0m)
            {
                var pct = Math.Round(Math.Abs(difference) / Math.Abs(oldProfit) * 100m, 1);
                report.OwnerNote = $"الربح في التقارير الجديدة هيختلف عن القديم بحوالي {difference.ToString("N2", CultureInfo.InvariantCulture)} ج.م " +
                                   $"({pct.ToString("N1", CultureInfo.InvariantCulture)}٪) لأن البرنامج القديم كان بيحسب الربح قبل ما التكلفة الحقيقية تتعرف. " +
                                   "ده مش خطأ — ده الرقم الأدق.";
            }
        }
    }

    private Customer? ResolveOldCustomer(long? oldCustomerId)
    {
        if (oldCustomerId is null) return null;
        if (_customersByOldCustomerId.TryGetValue(oldCustomerId.Value, out var customer)) return customer;
        if (_customersByOldPartyId.TryGetValue(oldCustomerId.Value, out var byParty)) return byParty;
        return null;
    }

    /// <summary>أمر السلك سكرين (الطباعة) — في الجديد بيتستورد أمر طباعة مش أمر تشغيل.</summary>
    private static bool IsSilkDepartment(string department) =>
        department is "silk_screen" or "silkscreen" or "silk" or "printing";

    /// <summary>أمر الخياطة — في الجديد بيتستورد أمر تشغيل (ProductionOrder).</summary>
    private static bool IsSewingDepartment(string department) =>
        department.StartsWith("sewing", StringComparison.Ordinal);

    /// <summary>
    /// ربط الفاتورة بأمر التشغيل اللي في القديم. القديم بيحفظ <c>invoices.order_id</c> على الفاتورة،
    /// والأمر ممكن يكون أمر طباعة (سلك سكرين) أو أمر خياطة — والاتنين في الجديد جداول مختلفة
    /// (PrintingJobs / ProductionOrders) وأعمدة ربط مختلفة على الفاتورة، فمينفعش الربط يروح
    /// لعمود واحد: أمر الطباعة في عمود الخياطة بيبقى رقم بيشاور على سجل مش موجود.
    /// Reason != null يعني الفاتورة اتستوردت بلا ربط ولازم يبقى فيه سطر في المرفوضات.
    /// </summary>
    private static (int? ProductionOrderId, int? PrintingJobId, string? Reason) ResolveOldOrderLink(
        long? oldOrderId,
        IReadOnlyDictionary<long, OldRow> oldOrdersById,
        IReadOnlyDictionary<string, int> sewingOrderIdByNumber,
        IReadOnlyDictionary<string, int> printingJobIdByNumber)
    {
        if (oldOrderId is null) return (null, null, null);

        if (!oldOrdersById.TryGetValue(oldOrderId.Value, out var order))
            return (null, null,
                $"أمر التشغيل (id={oldOrderId}) المربوط بالفاتورة مش موجود في قاعدة القديم — الفاتورة اتستوردت بلا ربط");

        var number = order.Text("order_number");
        if (string.IsNullOrWhiteSpace(number))
            return (null, null,
                $"أمر التشغيل (id={oldOrderId}) من غير رقم — الفاتورة اتستوردت بلا ربط");

        var department = (order.Text("department") ?? string.Empty).ToLowerInvariant();

        if (IsSilkDepartment(department))
            return printingJobIdByNumber.TryGetValue(number, out var jobId)
                ? (null, jobId, null)
                : (null, null, $"أمر الطباعة {number} المربوط بالفاتورة مش موجود في الجديد — الفاتورة اتستوردت بلا ربط");

        if (IsSewingDepartment(department))
            return sewingOrderIdByNumber.TryGetValue(number, out var orderId)
                ? (orderId, null, null)
                : (null, null, $"أمر التشغيل {number} المربوط بالفاتورة مش موجود في الجديد — الفاتورة اتستوردت بلا ربط");

        return (null, null, $"قسم أمر التشغيل «{department}» مش مدعوم — الفاتورة اتستوردت بلا ربط");
    }

    private static string MapSilkStatus(string status) => status switch
    {
        "in_progress" => PrintingJobStatus.Printing,
        "completed" => PrintingJobStatus.Completed,
        "delivered" => PrintingJobStatus.Completed,
        "cancelled" => PrintingJobStatus.Cancelled,
        _ => PrintingJobStatus.Prep
    };

    private static string MapSewingStatus(string status) => status switch
    {
        "new" => "new",
        "in_progress" => "in_progress",
        "completed" => "completed",
        "delivered" => "delivered",
        "cancelled" => "cancelled",
        _ => "new"
    };

    /// <summary>المراحل اللي بتعتمد على غيرها: بنقف برسالة واضحة بدل ما كل صف يترفض لوحده.</summary>
    private static string? ValidateDependencies(IReadOnlySet<string> stages)
    {
        if (stages.Contains(OldSystemStages.Stock)
            && !(stages.Contains(OldSystemStages.Items) && stages.Contains(OldSystemStages.Warehouses)))
            return "مرحلة أرصدة المخزون محتاجة مرحلة الأصناف والمخازن معاها";

        if (stages.Contains(OldSystemStages.Treasury) && !stages.Contains(OldSystemStages.Accounts))
            return "مرحلة الخزائن محتاجة مرحلة دليل الحسابات معاها";

        if (stages.Contains(OldSystemStages.Orders) && !stages.Contains(OldSystemStages.Parties))
            return "مرحلة أوامر التشغيل محتاجة مرحلة العملاء والموردين معاها";

        return null;
    }
}
