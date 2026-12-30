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
    private readonly Dictionary<long, Warehouse> _warehousesByOldId = new();
    private readonly Dictionary<long, Customer> _customersByOldCustomerId = new();
    private readonly Dictionary<long, Customer> _customersByOldPartyId = new();
    private readonly Dictionary<long, Supplier> _suppliersByOldPartyId = new();
    private readonly Dictionary<string, int> _newAccountIdByCode = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _newAccountIdByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _oldKeyByAccountCode = new(StringComparer.Ordinal);
    private readonly Dictionary<long, string> _designNameByOldOrderId = new();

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

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            if (stages.Contains(OldSystemStages.Accounts))
                await ImportAccountsAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Warehouses))
                await ImportWarehousesAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Treasury))
                await ImportCashBoxesAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Parties))
                await ImportPartiesAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Items))
                await ImportItemsAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Stock))
                await ImportStockAsync(old, report, cancellationToken);
            if (options.PostOpeningEntry && stages.Contains(OldSystemStages.Opening))
                await PostOpeningAsync(old, report, cancellationToken);
            if (stages.Contains(OldSystemStages.Orders))
                await ImportOrdersAsync(old, report, cancellationToken);

            await _db.SaveChangesAsync(cancellationToken);
            await WriteImportBatchesAsync(report, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);

            if (options.DryRun) await transaction.RollbackAsync(cancellationToken);
            else await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<OldSystemImportReport>(
                new Error("import.failed", $"الاستيراد اتوقف واترجع كله: {ex.Message}"));
        }

        if (!options.DryRun)
        {
            await _audit.WriteAsync("import.old-system", nameof(ImportBatch), Path.GetFileName(old.Path),
                newValueJson: $"imported={report.TotalImported}; skipped={report.TotalSkipped}; rejected={report.TotalRejected}",
                cancellationToken: cancellationToken);
        }

        return Result.Success(report);
    }

    private void ResetState()
    {
        _itemsByOldId.Clear();
        _warehousesByOldId.Clear();
        _customersByOldCustomerId.Clear();
        _customersByOldPartyId.Clear();
        _suppliersByOldPartyId.Clear();
        _newAccountIdByCode.Clear();
        _newAccountIdByKey.Clear();
        _oldKeyByAccountCode.Clear();
        _designNameByOldOrderId.Clear();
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
            if (balance == 0m)
            {
                var opening = row.Money("opening_balance_int");
                balance = string.Equals(row.Text("opening_balance_type"), "credit", StringComparison.OrdinalIgnoreCase)
                    ? -opening
                    : opening;
            }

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
                        OpeningBalance = balance,
                        Balance = balance,
                        DefaultVatTreatment = MapVatTreatment(row.Text("default_vat_treatment")),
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
                OpeningBalance = balance,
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

            var supplier = new Supplier
            {
                Code = code,
                Name = name,
                Phone = row.Text("phone"),
                Balance = row.Money("balance_int"),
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

            var balance = new StockBalance
            {
                ItemId = item.Id,
                WarehouseId = warehouse.Id,
                Qty = qty,
                AvgCost = item.AvgCost,
                UpdatedAt = _clock.UtcNow
            };
            _db.StockBalances.Add(balance);
            existing[(item.Id, warehouse.Id)] = balance;
            _openingInventory += RoundingPolicy.Money(qty * item.AvgCost);
            stage.Imported++;
        }

        if (custody > 0)
            stage.Notes.Add($"{custody} صف بضاعة أمانة عملاء ما اتنقلش — البضاعة دي ملك العميل ومحتاجة قسم أمانة العملاء");

        await _db.SaveChangesAsync(cancellationToken);
    }

    // ---------------------------------------------------------------- القيد الافتتاحي

    private async Task PostOpeningAsync(OldDatabase old, OldSystemImportReport report,
        CancellationToken cancellationToken)
    {
        var stage = report.Stage(OldSystemStages.Opening);
        stage.Ran = true;

        var existingOpening = await _db.JournalEntries.AsNoTracking()
            .Where(e => e.ReferenceType == "old_system_import")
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
            if (key is AccountKeys.AccountsReceivable or AccountKeys.AccountsPayable or AccountKeys.Inventory)
                coveredCodes.Add(code);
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
            if (balance > 0m)
            {
                if (debitSide) Add(accountId, balance, 0m);
                else Add(accountId, 0m, balance);
            }
            else
            {
                if (debitSide) Add(accountId, 0m, -balance);
                else Add(accountId, -balance, 0m);
            }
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
                    var detail = RoundingPolicy.Money(_openingReceivable - _openingReceivableCredit);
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

            if (department is "silk_screen" or "silkscreen" or "silk" or "printing")
            {
                if (!existingJobs.Add(number))
                {
                    stage.Skipped++;
                    continue;
                }

                var job = new PrintingJob
                {
                    JobNumber = number,
                    CustomerId = customer.Id,
                    DesignName = _designNameByOldOrderId.GetValueOrDefault(row.Id),
                    QtyRequired = qty,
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

            if (department.StartsWith("sewing", StringComparison.Ordinal))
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
    }

    private Customer? ResolveOldCustomer(long? oldCustomerId)
    {
        if (oldCustomerId is null) return null;
        if (_customersByOldCustomerId.TryGetValue(oldCustomerId.Value, out var customer)) return customer;
        if (_customersByOldPartyId.TryGetValue(oldCustomerId.Value, out var byParty)) return byParty;
        return null;
    }

    private static string MapSilkStatus(string status) => status switch
    {
        "new" => PrintingJobStatus.Prep,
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
