using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

public sealed record ImportIssue(int Row, string Message);

public sealed record ImportPreview(string Kind, string FileName, int Rows, IReadOnlyList<ImportIssue> Errors,
    IReadOnlyList<string> Headers, IReadOnlyList<string[]> Sample);

/// <summary>
/// معالج الاستيراد من Excel (١٣.٢) وترحيل الأرصدة الافتتاحية (١٣.٤):
/// قالب لكل نوع، فحص كل صف قبل الحفظ، وبعد الحفظ بيترحّل قيد افتتاحي واحد للأرصدة.
/// </summary>
public sealed class ExcelImportService
{
    public const string KindItems = "items";
    public const string KindCustomers = "customers";
    public const string KindSuppliers = "suppliers";
    public const string KindOpening = "opening";

    private static readonly Dictionary<string, string[]> Headers = new()
    {
        [KindItems] = new[] { "SKU", "Name", "Unit", "SalePrice", "MinQty", "AvgCost" },
        [KindCustomers] = new[] { "Code", "Name", "Phone", "Address", "OpeningBalance", "PaymentTermsDays", "TaxRegNo" },
        [KindSuppliers] = new[] { "Code", "Name", "Phone", "Address", "OpeningBalance", "PaymentTermsDays" },
        [KindOpening] = new[] { "Type", "Code", "Name", "Amount" }
    };

    private static readonly Dictionary<string, string[]> ArabicHeaders = new()
    {
        [KindItems] = new[] { "الكود", "الاسم", "الوحدة", "سعر البيع", "حد الطلب", "متوسط التكلفة" },
        [KindCustomers] = new[] { "الكود", "الاسم", "الهاتف", "العنوان", "رصيد افتتاحي", "أيام السداد", "الرقم الضريبي" },
        [KindSuppliers] = new[] { "الكود", "الاسم", "الهاتف", "العنوان", "رصيد افتتاحي", "أيام السداد" },
        [KindOpening] = new[] { "النوع", "الكود", "الاسم", "المبلغ" }
    };

    private readonly AppDbContext _db;
    private readonly AccountingService _accounting;
    private readonly JournalPostingService _posting;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;

    public ExcelImportService(AppDbContext db, AccountingService accounting, JournalPostingService posting,
        IClock clock, ICurrentUser currentUser, IAuditWriter audit)
    {
        _db = db;
        _accounting = accounting;
        _posting = posting;
        _clock = clock;
        _currentUser = currentUser;
        _audit = audit;
    }

    public static string KindTitle(string kind) => kind switch
    {
        KindItems => "أصناف",
        KindCustomers => "عملاء",
        KindSuppliers => "موردون",
        KindOpening => "أرصدة افتتاحية",
        _ => kind
    };

    public async Task<Result<string>> WriteTemplateAsync(string kind, string folder,
        CancellationToken cancellationToken = default)
    {
        if (!Headers.TryGetValue(kind, out var headers))
            return Result.Failure<string>(new Error("import.kind", "نوع الاستيراد غير معروف"));
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return Result.Failure<string>(new Error("import.folder", "المجلد غير موجود"));

        var path = Path.Combine(folder, $"import-{kind}-template.xlsx");
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(KindTitle(kind));

        for (var index = 0; index < headers.Length; index++)
        {
            sheet.Cell(1, index + 1).Value = headers[index];
            sheet.Cell(1, index + 1).Style.Font.Bold = true;
            sheet.Cell(2, index + 1).Value = ArabicHeaders[kind][index];
            sheet.Cell(2, index + 1).Style.Font.FontColor = XLColor.Gray;
        }

        sheet.SheetView.FreezeRows(2);
        sheet.Columns().AdjustToContents(1, 50);
        workbook.SaveAs(path);

        await Task.CompletedTask;
        return Result.Success(path);
    }

    public async Task<Result<ImportPreview>> PreviewAsync(string kind, string filePath,
        CancellationToken cancellationToken = default)
    {
        var read = await ReadRowsAsync(kind, filePath, cancellationToken);
        if (read.IsFailure) return Result.Failure<ImportPreview>(read.Error);

        var (headers, rows) = read.Value;
        var errors = await ValidateAsync(kind, rows, cancellationToken);

        // الصفوف الغلط بتتكتب في ملف تقرير جنب ملف الاستيراد: المستخدم بيصلح منه
        // بدل ما يقرأ رسالة واحدة ويخمّن الباقي.
        if (errors.Count > 0) await WriteErrorReportAsync(filePath, errors, cancellationToken);

        var sample = rows.Take(10).Select(row => row.Values.Values.ToArray()).ToList();
        return Result.Success(new ImportPreview(kind, Path.GetFileName(filePath), rows.Count, errors, headers, sample));
    }

    private sealed record RawRow(int RowNumber, Dictionary<string, string> Values);

    private async Task<Result<(List<string> Headers, List<RawRow> Rows)>> ReadRowsAsync(string kind, string filePath,
        CancellationToken cancellationToken)
    {
        await Task.CompletedTask;

        if (!Headers.TryGetValue(kind, out var expected))
            return Result.Failure<(List<string>, List<RawRow>)>(new Error("import.kind", "نوع الاستيراد غير معروف"));
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return Result.Failure<(List<string>, List<RawRow>)>(new Error("import.file", "الملف غير موجود"));

        // CSV بنفس القواعد: أول صف عناوين، والباقي بيانات — بترميز UTF-8 مع BOM.
        if (string.Equals(Path.GetExtension(filePath), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            var csvRows = await CsvCodec.ReadAsync(filePath, cancellationToken);
            if (csvRows.Count == 0)
                return Result.Failure<(List<string>, List<RawRow>)>(new Error("import.empty", "الملف فاضي"));
            return MapRows(kind, expected, csvRows);
        }

        using var workbook = new XLWorkbook(filePath);
        var sheet = workbook.Worksheets.FirstOrDefault();
        if (sheet is null)
            return Result.Failure<(List<string>, List<RawRow>)>(new Error("import.sheet", "الملف مفيهوش أي شيت"));

        var used = sheet.RangeUsed();
        if (used is null)
            return Result.Failure<(List<string>, List<RawRow>)>(new Error("import.empty", "الملف فاضي"));

        var lastColumn = used.LastColumn().ColumnNumber();
        var lastRow = used.LastRow().RowNumber();
        var table = new List<string[]>();
        for (var rowNumber = 1; rowNumber <= lastRow; rowNumber++)
        {
            var cells = new string[lastColumn];
            for (var column = 1; column <= lastColumn; column++)
                cells[column - 1] = sheet.Cell(rowNumber, column).GetString();
            table.Add(cells);
        }

        var mapped = MapRows(kind, expected, table);
        if (mapped.IsFailure) return mapped;
        var (_, rows) = mapped.Value;

        return Result.Success((expected.ToList(), rows));
    }

    /// <summary>
    /// تحويل جدول نصي (من Excel أو CSV) لصفوف بأسماء الأعمدة الثابتة. الأعمدة الناقصة
    /// بترجع خطأ بالاسم، والأعمدة الزيادة بتتجاهل بهدوء.
    /// </summary>
    private static Result<(List<string> Headers, List<RawRow> Rows)> MapRows(string kind,
        string[] expected, List<string[]> table)
    {
        if (table.Count == 0)
            return Result.Failure<(List<string>, List<RawRow>)>(new Error("import.empty", "الملف فاضي"));

        var headerRow = table[0];
        var columnMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (var column = 0; column < headerRow.Length; column++)
        {
            var header = headerRow[column].Trim();
            if (string.IsNullOrWhiteSpace(header)) continue;

            var index = Array.FindIndex(expected, h => string.Equals(h, header, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                index = Array.FindIndex(ArabicHeaders[kind], h => string.Equals(h, header, StringComparison.Ordinal));

            if (index >= 0) columnMap[expected[index]] = column;
        }

        var missing = expected.Where(h => !columnMap.ContainsKey(h)).ToList();
        if (missing.Count > 0)
            return Result.Failure<(List<string>, List<RawRow>)>(new Error("import.headers",
                $"أعمدة ناقصة: {string.Join(", ", missing)}"));

        var rows = new List<RawRow>();
        for (var index = 1; index < table.Count; index++)
        {
            var cells = table[index];
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var empty = true;
            foreach (var (key, column) in columnMap)
            {
                var text = column < cells.Length ? (cells[column] ?? string.Empty).Trim() : string.Empty;
                values[key] = text;
                if (!string.IsNullOrWhiteSpace(text)) empty = false;
            }

            if (!empty) rows.Add(new RawRow(index + 1, values));
        }

        return Result.Success((expected.ToList(), rows));
    }

    /// <summary>
    /// تقرير الصفوف الغلط: ملف CSV بترميز UTF-8 مع BOM (يفتح في إكسل بعربي سليم)،
    /// عمود للصف وعمود للسبب. بيتكتب جنب ملف الاستيراد.
    /// </summary>
    public static async Task<string> WriteErrorReportAsync(string sourcePath, IReadOnlyList<ImportIssue> errors,
        CancellationToken cancellationToken = default)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(sourcePath)) ?? ".";
        var name = Path.GetFileNameWithoutExtension(sourcePath);
        var path = Path.Combine(folder, $"{name}-errors.csv");

        var rows = errors
            .OrderBy(e => e.Row)
            .Select(e => (IReadOnlyList<string>)new[] { e.Row.ToString(CultureInfo.InvariantCulture), e.Message })
            .ToList();
        await CsvCodec.WriteAsync(path, new[] { "الصف", "السبب" }, rows, cancellationToken);
        return path;
    }

    private async Task<List<ImportIssue>> ValidateAsync(string kind, List<RawRow> rows,
        CancellationToken cancellationToken)
    {
        var issues = new List<ImportIssue>();

        switch (kind)
        {
            case KindItems:
            {
                var existing = await _db.Items.Select(i => i.Sku).ToListAsync(cancellationToken);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in rows)
                {
                    var sku = Value(row, "SKU");
                    if (string.IsNullOrWhiteSpace(sku)) issues.Add(new ImportIssue(row.RowNumber, "الكود مطلوب"));
                    else if (existing.Contains(sku) || !seen.Add(sku))
                        issues.Add(new ImportIssue(row.RowNumber, $"الكود {sku} مكرر أو موجود بالفعل"));
                    if (string.IsNullOrWhiteSpace(Value(row, "Name")))
                        issues.Add(new ImportIssue(row.RowNumber, "الاسم مطلوب"));
                    if (!IsNumber(Value(row, "SalePrice"), out _))
                        issues.Add(new ImportIssue(row.RowNumber, "سعر البيع لازم يكون رقم"));
                }

                break;
            }
            case KindCustomers:
            case KindSuppliers:
            {
                var existing = kind == KindCustomers
                    ? await _db.Customers.Select(c => c.Code).ToListAsync(cancellationToken)
                    : await _db.Suppliers.Select(s => s.Code).ToListAsync(cancellationToken);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in rows)
                {
                    var code = Value(row, "Code");
                    if (string.IsNullOrWhiteSpace(code)) issues.Add(new ImportIssue(row.RowNumber, "الكود مطلوب"));
                    else if (existing.Contains(code) || !seen.Add(code))
                        issues.Add(new ImportIssue(row.RowNumber, $"الكود {code} مكرر أو موجود بالفعل"));
                    if (string.IsNullOrWhiteSpace(Value(row, "Name")))
                        issues.Add(new ImportIssue(row.RowNumber, "الاسم مطلوب"));
                    if (!IsNumber(Value(row, "OpeningBalance"), out _))
                        issues.Add(new ImportIssue(row.RowNumber, "الرصيد الافتتاحي لازم يكون رقم"));
                }

                break;
            }
            case KindOpening:
            {
                foreach (var row in rows)
                {
                    var type = Value(row, "Type").ToLowerInvariant();
                    if (type is not ("customer" or "supplier" or "item"))
                        issues.Add(new ImportIssue(row.RowNumber, "النوع لازم يكون customer أو supplier أو item"));
                    if (string.IsNullOrWhiteSpace(Value(row, "Code")))
                        issues.Add(new ImportIssue(row.RowNumber, "الكود مطلوب"));
                    if (!IsNumber(Value(row, "Amount"), out _))
                        issues.Add(new ImportIssue(row.RowNumber, "المبلغ لازم يكون رقم"));
                }

                break;
            }
            default:
                issues.Add(new ImportIssue(0, "نوع الاستيراد غير معروف"));
                break;
        }

        return issues;
    }

    public async Task<Result<int>> CommitAsync(string kind, string filePath,
        CancellationToken cancellationToken = default)
    {
        var read = await ReadRowsAsync(kind, filePath, cancellationToken);
        if (read.IsFailure) return Result.Failure<int>(read.Error);

        var (_, rows) = read.Value;
        var errors = await ValidateAsync(kind, rows, cancellationToken);
        if (errors.Count > 0)
        {
            var report = await WriteErrorReportAsync(filePath, errors, cancellationToken);
            return Result.Failure<int>(new Error("import.invalid",
                $"الملف فيه {errors.Count} خطأ — مفيش صف اتسجل. التقرير الكامل: {report}. " +
                $"أول خطأ: {errors[0].Message} (صف {errors[0].Row})"));
        }

        // قيد الأرصدة الافتتاحية بيرحّل قيده بنفسه، فمفيش معاملة خارجية حواليه (SQLite مايقبلش تداخل).
        await using var transaction = kind == KindOpening
            ? null
            : await _db.BeginTransactionAsync(cancellationToken);
        var created = 0;

        try
        {
            switch (kind)
            {
                case KindItems:
                    foreach (var row in rows)
                    {
                        _db.Items.Add(new Item
                        {
                            Sku = Value(row, "SKU"),
                            Name = Value(row, "Name"),
                            BaseUnit = NullIfEmpty(Value(row, "Unit")),
                            SalePrice = Number(Value(row, "SalePrice")),
                            MinQty = Number(Value(row, "MinQty")),
                            AvgCost = Number(Value(row, "AvgCost")),
                            CreatedAt = _clock.UtcNow
                        });
                        created++;
                    }

                    break;

                case KindCustomers:
                    foreach (var row in rows)
                    {
                        var opening = Number(Value(row, "OpeningBalance"));
                        _db.Customers.Add(new Customer
                        {
                            Code = Value(row, "Code"),
                            Name = Value(row, "Name"),
                            Phone = NullIfEmpty(Value(row, "Phone")),
                            Address = NullIfEmpty(Value(row, "Address")),
                            OpeningBalance = opening,
                            Balance = opening,
                            PaymentTermsDays = (int)Number(Value(row, "PaymentTermsDays")),
                            TaxRegNo = NullIfEmpty(Value(row, "TaxRegNo")),
                            CreatedAt = _clock.UtcNow
                        });
                        created++;
                    }

                    break;

                case KindSuppliers:
                    foreach (var row in rows)
                    {
                        var opening = Number(Value(row, "OpeningBalance"));
                        _db.Suppliers.Add(new Supplier
                        {
                            Code = Value(row, "Code"),
                            Name = Value(row, "Name"),
                            Phone = NullIfEmpty(Value(row, "Phone")),
                            Address = NullIfEmpty(Value(row, "Address")),
                            Balance = opening,
                            PaymentTermsDays = (int)Number(Value(row, "PaymentTermsDays")),
                            CreatedAt = _clock.UtcNow
                        });
                        created++;
                    }

                    break;

                case KindOpening:
                {
                    var posted = await CommitOpeningAsync(rows, cancellationToken);
                    if (posted.IsFailure) return posted;
                    created = posted.Value;
                    break;
                }
            }

            _db.ImportBatches.Add(new ImportBatch
            {
                Kind = kind,
                FileName = Path.GetFileName(filePath),
                RowCount = rows.Count,
                CreatedCount = created,
                ErrorCount = 0,
                Status = "committed",
                At = _clock.UtcNow,
                UserId = _currentUser.UserId
            });

            await _db.SaveChangesAsync(cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<int>(new Error("import.failed", $"الاستيراد فشل: {ex.Message}"));
        }

        await _audit.WriteAsync("import.commit", nameof(ImportBatch), kind,
            newValueJson: $"{Path.GetFileName(filePath)}; rows={created}", cancellationToken: cancellationToken);
        return Result.Success(created);
    }

    /// <summary>ترحيل الأرصدة الافتتاحية بقيد افتتاحي واحد (١٣.٤).</summary>
    private async Task<Result<int>> CommitOpeningAsync(List<RawRow> rows, CancellationToken cancellationToken)
    {
        var receivablesId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        var payablesId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        var equityId = await _posting.ResolveAccountIdAsync(AccountKeys.OpeningBalanceEquity, cancellationToken);
        if (receivablesId is null || payablesId is null || inventoryId is null || equityId is null)
            return Result.Failure<int>(new Error("import.mapping", "ربط حسابات الأرصدة الافتتاحية غير مكتمل"));

        var customerLines = new List<JournalLineRequest>();
        var supplierLines = new List<JournalLineRequest>();
        var itemLines = new List<JournalLineRequest>();
        var equityDebit = 0m;
        var equityCredit = 0m;
        var created = 0;

        var defaultWarehouse = await _db.Warehouses.OrderBy(w => w.Id).Select(w => w.Id)
            .FirstOrDefaultAsync(cancellationToken);

        // الأرصدة الافتتاحية: عميل/مورد/صنف/رصيد لكل سطر. استيراد ٥٠٠ سطر كان بيعمل
        // أكتر من ألف استعلام. بقى استعلام لكل نوع على أكواد الملف نفسه.
        var codes = rows.Select(r => Value(r, "Code")).Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct().ToList();
        var customersByCode = codes.Count == 0
            ? new Dictionary<string, Customer>(StringComparer.Ordinal)
            : (await _db.Customers.Where(c => codes.Contains(c.Code)).ToListAsync(cancellationToken))
                .GroupBy(c => c.Code, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var suppliersByCode = codes.Count == 0
            ? new Dictionary<string, Supplier>(StringComparer.Ordinal)
            : (await _db.Suppliers.Where(s => codes.Contains(s.Code)).ToListAsync(cancellationToken))
                .GroupBy(s => s.Code, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var itemsBySku = codes.Count == 0
            ? new Dictionary<string, Item>(StringComparer.Ordinal)
            : (await _db.Items.Where(i => codes.Contains(i.Sku)).ToListAsync(cancellationToken))
                .GroupBy(i => i.Sku, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var importedItemIds = itemsBySku.Values.Select(i => i.Id).ToList();
        var balancesByItem = importedItemIds.Count == 0 || defaultWarehouse == 0
            ? new Dictionary<int, StockBalance>()
            : (await _db.StockBalances
                    .Where(b => importedItemIds.Contains(b.ItemId) && b.WarehouseId == defaultWarehouse)
                    .ToListAsync(cancellationToken))
                .ToDictionary(b => b.ItemId);

        foreach (var row in rows)
        {
            var type = Value(row, "Type").ToLowerInvariant();
            var code = Value(row, "Code");
            var amount = Number(Value(row, "Amount"));
            if (amount == 0m) continue;

            switch (type)
            {
                case "customer":
                {
                    customersByCode.TryGetValue(code, out var customer);
                    if (customer is null)
                        return Result.Failure<int>(new Error("import.missing", $"العميل {code} غير موجود"));
                    // الرصيد الافتتاحي بيتغيّر بالفرق مش بالاستبدال: الرصيد مشتق من
                    // الافتتاحي + مستندات العميل، فالاستبدال بيمسح اللي المستندات كتبته.
                    customer.Balance = RoundingPolicy.Money(customer.Balance - customer.OpeningBalance + amount);
                    customer.OpeningBalance = amount;
                    if (amount > 0m) customerLines.Add(new JournalLineRequest(receivablesId.Value, amount, 0m, null, "رصيد افتتاحي"));
                    else equityDebit += -amount;
                    created++;
                    break;
                }
                case "supplier":
                {
                    suppliersByCode.TryGetValue(code, out var supplier);
                    if (supplier is null)
                        return Result.Failure<int>(new Error("import.missing", $"المورد {code} غير موجود"));
                    supplier.Balance = RoundingPolicy.Money(supplier.Balance - supplier.OpeningBalance + amount);
                    supplier.OpeningBalance = amount;
                    if (amount > 0m) supplierLines.Add(new JournalLineRequest(payablesId.Value, 0m, amount, null, "رصيد افتتاحي"));
                    else equityCredit += -amount;
                    created++;
                    break;
                }
                case "item":
                {
                    itemsBySku.TryGetValue(code, out var item);
                    if (item is null)
                        return Result.Failure<int>(new Error("import.missing", $"الصنف {code} غير موجود"));
                    item.AvgCost = amount;
                    balancesByItem.TryGetValue(item.Id, out var balance);
                    if (balance is null && defaultWarehouse > 0)
                    {
                        balance = new StockBalance
                        {
                            ItemId = item.Id, WarehouseId = defaultWarehouse, Qty = 0m, UpdatedAt = _clock.UtcNow
                        };
                        _db.StockBalances.Add(balance);
                        balancesByItem[item.Id] = balance;
                    }

                    itemLines.Add(new JournalLineRequest(inventoryId.Value, amount, 0m, null, "رصيد افتتاحي مخزون"));
                    created++;
                    break;
                }
            }
        }

        var lines = new List<JournalLineRequest>();
        lines.AddRange(customerLines);
        lines.AddRange(supplierLines);
        lines.AddRange(itemLines);

        var debit = lines.Sum(l => l.Debit) + equityDebit;
        var credit = lines.Sum(l => l.Credit) + equityCredit;
        var difference = RoundingPolicy.Money(debit - credit);

        if (difference > 0m) lines.Add(new JournalLineRequest(equityId.Value, 0m, difference, null, "رصيد افتتاحي - حقوق ملكية"));
        else if (difference < 0m) lines.Add(new JournalLineRequest(equityId.Value, -difference, 0m, null, "رصيد افتتاحي - حقوق ملكية"));

        if (lines.Count >= 2)
        {
            var posted = await _posting.PostAsync(new PostJournalRequest(_clock.Today, lines, "opening",
                "أرصدة افتتاحية"), cancellationToken);
            if (posted.IsFailure) return Result.Failure<int>(posted.Error);
        }

        return Result.Success(created);
    }

    private static string Value(RawRow row, string key) =>
        row.Values.TryGetValue(key, out var value) ? value.Trim() : string.Empty;

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// رقم من الخلية: بيفهم العربي-الهندي (٠١٢٣)، الفاصلة العشرية العربية، الفاصلة الألفية،
    /// والسالبة بين قوسين. الأرقام الكبيرة بتتقرأ decimal كامل مش double، فمفيش فقدان دقة.
    /// </summary>
    private static bool IsNumber(string text, out decimal value) =>
        CsvCodec.TryParseDecimal(text, out value);

    private static decimal Number(string text) => IsNumber(text, out var value) ? value : 0m;
}
