using System.Globalization;
using AllamErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.AccountingBench;

/// <summary>مقاس قاعدة القياس. الأساس (factor = 1) صغير للتشغيل السريع، والكامل ×٢٠ على الأرقام المطلوبة.</summary>
public sealed record BenchProfile(string Name, int Factor)
{
    public static BenchProfile Of(string name) => name switch
    {
        "full" => new BenchProfile("full", 20),
        "mid" => new BenchProfile("mid", 4),
        _ => new BenchProfile("small", 1)
    };

    public int N(int baseCount) => Math.Max(1, baseCount * Factor);

    public int JournalEntries => N(10_000);
    public int JournalLines => N(30_000);
    public int Accounts => N(2_500);
    public int CashBoxes => N(150);
    public int Customers => N(1_000);
    public int Suppliers => N(500);
    public int Invoices => N(5_000);
    public int SupplierBills => N(5_000);
    public int Vouchers => N(1_500);
    public int Cheques => N(1_000);
    public int FixedAssets => N(250);
    public int CashCounts => N(500);
    public int Reconciliations => N(25);
    public int StatementLines => N(2_500);
}

/// <summary>
/// بيانات قياس محرك الحسابات: حسابات تحليلية، خزائن، أطراف، مستندات، وقيود بثلاث سنوات مالية.
/// كل الإدخال بـSQL مباشر (SqlSeeder) عشان بناء القاعدة نفسها مايبقاش هو اللي بيقيس.
/// </summary>
public sealed class Dataset
{
    public static readonly DateOnly Start = new(2024, 1, 1);
    public static readonly DateOnly End = new(2026, 12, 30);

    private readonly AppDbContext _db;
    private readonly SqlSeeder _sql;
    private readonly BenchProfile _profile;

    public Dataset(AppDbContext db, SqlSeeder sql, BenchProfile profile)
    {
        _db = db;
        _sql = sql;
        _profile = profile;
    }

    public List<int> AccountIds { get; } = new();
    public List<int> CashBoxIds { get; } = new();
    public List<int> CustomerIds { get; } = new();
    public List<int> SupplierIds { get; } = new();
    public int OutputVatAccountId { get; private set; }
    public int InputVatAccountId { get; private set; }
    public int CashAccountId { get; private set; }
    public int PayableAccountId { get; private set; }
    public int ReceivableAccountId { get; private set; }

    public void Seed()
    {
        SeedFiscalYears();
        SeedAccounts();
        SeedParties();
        SeedCashBoxes();
        SeedDocuments();
        SeedJournal();
    }

    private static int Mix(int seed, int salt)
    {
        unchecked
        {
            var x = (uint)(seed * 73856093) ^ (uint)(salt * 19349663);
            x ^= x >> 13;
            x *= 0x5bd1e995;
            x ^= x >> 15;
            return (int)(x & 0x7fffffff);
        }
    }

    private static decimal Money(int seed, int salt, decimal max) =>
        Math.Round((decimal)(Mix(seed, salt) % 100000) / 100000m * max, 2);

    private static DateOnly Day(int i, int total, DateOnly from, DateOnly to)
    {
        var span = to.DayNumber - from.DayNumber;
        var offset = (int)((long)span * i / Math.Max(1, total));
        return from.AddDays(Math.Min(span, Math.Max(0, offset)));
    }

    /// <summary>ثلاث سنوات مالية باثني عشر شهر لكل واحدة.</summary>
    private void SeedFiscalYears()
    {
        var existing = _db.FiscalYears.Select(y => y.YearCode).ToList();
        foreach (var year in new[] { 2024, 2025, 2026 })
        {
            if (existing.Contains(year)) continue;
            _sql.Insert("FiscalYears", 1, _ => new Dictionary<string, object?>
            {
                ["YearCode"] = year,
                ["StartDate"] = new DateOnly(year, 1, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["EndDate"] = new DateOnly(year, 12, 31).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["Status"] = "open"
            });
            var yearId = (int)_sql.Scalar($"SELECT Id FROM FiscalYears WHERE YearCode = {year}")!.Value;
            for (var month = 1; month <= 12; month++)
            {
                var start = new DateOnly(year, month, 1);
                var end = start.AddMonths(1).AddDays(-1);
                _sql.Insert("FiscalPeriods", 1, _ => new Dictionary<string, object?>
                {
                    ["FiscalYearId"] = yearId,
                    ["PeriodNo"] = month,
                    ["NameAr"] = start.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    ["StartDate"] = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["EndDate"] = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["Status"] = "open"
                });
            }
        }
    }

    /// <summary>
    /// حسابات: ٦ رئيسية موجودة من الـseed، وبعدها مجموعات وبنود تحليلية لحد العدد المطلوب.
    /// أول حسابين بند في كل نوع بيتحجزوا لضريبة المخرجات والمدخلات عشان الإقرار يلاقي المفاتيح.
    /// </summary>
    private void SeedAccounts()
    {
        var roots = _db.Accounts.AsNoTracking().Where(a => a.ParentId == null)
            .Select(a => new { a.Id, a.Code, a.AccountType, a.NormalSide }).ToList();
        var rootByType = roots.GroupBy(r => r.AccountType).ToDictionary(g => g.Key, g => g.First());

        var targets = _profile.Accounts;
        var groups = Math.Max(6, targets / 100);
        var now = DateTime.UtcNow;

        var groupIds = new List<int>();
        for (var i = 0; i < groups; i++)
        {
            var type = rootByType.Keys.ElementAt(i % Math.Max(1, rootByType.Count));
            var root = rootByType[type];
            _sql.Insert("Accounts", 1, _ => new Dictionary<string, object?>
            {
                ["Code"] = $"{root.Code}.{i + 1:0000}",
                ["Name"] = $"مجموعة {i + 1} - {type}",
                ["AccountType"] = type,
                ["ParentId"] = root.Id,
                ["NormalSide"] = root.NormalSide,
                ["IsHeader"] = true,
                ["IsActive"] = true,
                ["Balance"] = 0m,
                ["RowVersion"] = Array.Empty<byte>()
            });
            groupIds.Add((int)_sql.Scalar($"SELECT MAX(Id) FROM Accounts")!.Value);
        }

        var leaves = Math.Max(2, targets - groups - roots.Count);
        var typeOrder = rootByType.Keys.ToList();
        for (var i = 0; i < leaves; i++)
        {
            var parentId = groupIds[i % groupIds.Count];
            var type = typeOrder[i % typeOrder.Count];
            var root = rootByType[type];
            _sql.Insert("Accounts", 1, _ => new Dictionary<string, object?>
            {
                ["Code"] = $"9{root.Code}{i + 1:000000}",
                ["Name"] = $"بند تحليلي {i + 1}",
                ["AccountType"] = type,
                ["ParentId"] = parentId,
                ["NormalSide"] = root.NormalSide,
                ["IsHeader"] = false,
                ["IsActive"] = true,
                ["Balance"] = 0m,
                ["RowVersion"] = Array.Empty<byte>()
            });
            AccountIds.Add((int)_sql.Scalar("SELECT MAX(Id) FROM Accounts")!.Value);
        }

        // مفاتيح الترحيل: ضريبة مخرجات/مدخلات/خزينة/موردين/عملاء على بنود حقيقية
        var picks = new[] { "OutputVat", "InputVat", "Cash", "Payable", "Receivable" };
        for (var i = 0; i < picks.Length; i++)
        {
            var accountId = AccountIds[(i * 97) % AccountIds.Count];
            var code = (string)_sql.ScalarText($"SELECT Code FROM Accounts WHERE Id = {accountId}")!;
            var key = picks[i];
            var exists = _sql.Scalar($"SELECT COUNT(*) FROM AccountMappings WHERE MappingKey = '{key}'") ?? 0m;
            if (exists > 0)
            {
                _sql.Execute($"UPDATE AccountMappings SET AccountCode = '{code}' WHERE MappingKey = '{key}'");
            }
            else
            {
                _sql.Insert("AccountMappings", 1, _ => new Dictionary<string, object?>
                {
                    ["MappingKey"] = key,
                    ["AccountCode"] = code,
                    ["Description"] = key,
                    ["RowVersion"] = Array.Empty<byte>()
                });
            }

            switch (key)
            {
                case "OutputVat": OutputVatAccountId = accountId; break;
                case "InputVat": InputVatAccountId = accountId; break;
                case "Cash": CashAccountId = accountId; break;
                case "Payable": PayableAccountId = accountId; break;
                default: ReceivableAccountId = accountId; break;
            }
        }
    }

    private void SeedParties()
    {
        var now = DateTime.UtcNow;
        _sql.Insert("Customers", _profile.Customers, i => new Dictionary<string, object?>
        {
            ["Code"] = $"C{i:000000}",
            ["Name"] = $"عميل {i}",
            ["Phone"] = $"0100{i:0000000}",
            ["PaymentTermsDays"] = 30,
            ["CreditLimit"] = 100_000m,
            ["CreditWarningPct"] = 80m,
            ["GraceDays"] = 0,
            ["IsOnHold"] = false,
            ["Category"] = "retail",
            ["OpeningBalance"] = 0m,
            ["Balance"] = Money(i, 3, 25_000m),
            ["CreditBalance"] = 0m,
            ["DefaultVatTreatment"] = "standard",
            ["IsDeleted"] = false,
            ["CreatedAt"] = now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        });
        _sql.Insert("Suppliers", _profile.Suppliers, i => new Dictionary<string, object?>
        {
            ["Code"] = $"S{i:000000}",
            ["Name"] = $"مورد {i}",
            ["Phone"] = $"0111{i:0000000}",
            ["PaymentTermsDays"] = 45,
            ["Balance"] = Money(i, 5, 40_000m),
            ["WhtRatePct"] = 0m,
            ["WhtApplicable"] = false,
            ["IsActive"] = true,
            ["IsDeleted"] = false,
            ["CreatedAt"] = now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        });

        CustomerIds.AddRange(ReadIds("SELECT Id FROM Customers ORDER BY Id"));
        SupplierIds.AddRange(ReadIds("SELECT Id FROM Suppliers ORDER BY Id"));
    }

    private void SeedCashBoxes()
    {
        _sql.Insert("CashBoxes", _profile.CashBoxes, i => new Dictionary<string, object?>
        {
            ["Code"] = $"B{i:00000}",
            ["Name"] = $"خزينة {i}",
            ["BoxType"] = i % 4 == 0 ? "bank" : "cash",
            ["AccountCode"] = "1110",
            ["Balance"] = Money(i, 7, 50_000m),
            ["Custodian"] = $"أمين {i}",
            ["RowVersion"] = Array.Empty<byte>()
        });
        CashBoxIds.AddRange(ReadIds("SELECT Id FROM CashBoxes ORDER BY Id"));
    }

    /// <summary>المستندات: فواتير بيع وفواتير موردين وسندات وشيكات وأصول وجرد وتسويات — ٢٠٠ ألف مستند في الكامل.</summary>
    private void SeedDocuments()
    {
        var now = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        _sql.Insert("Invoices", _profile.Invoices, i =>
        {
            var date = Day(i, _profile.Invoices, Start, End);
            // أرقام صحيحة: قيد CHECK على الإجمالي بيقارن REAL في SQLite، والكسور بتكسر المساواة.
            var subtotal = Math.Round(Money(i, 11, 20_000m), 0);
            var vat = Math.Round(subtotal * 0.14m, 0);
            return new Dictionary<string, object?>
            {
                ["InvoiceNumber"] = $"INV-{i:0000000}",
                ["CustomerId"] = CustomerIds[i % CustomerIds.Count],
                ["InvoiceDate"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["DueDate"] = date.AddDays(30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["Kind"] = "sales",
                ["Status"] = i % 3 == 0 ? "paid" : "open",
                ["Subtotal"] = subtotal,
                ["DiscountKind"] = "none",
                ["DiscountValue"] = 0m,
                ["DiscountAmount"] = 0m,
                ["AdditionAmount"] = 0m,
                ["VatAmount"] = vat,
                ["VatRatePct"] = 14m,
                ["Total"] = subtotal + vat,
                ["PaidAmount"] = i % 3 == 0 ? subtotal + vat : 0m,
                ["CurrencyCode"] = "EGP",
                ["FxRate"] = 1m,
                ["BaseTotal"] = subtotal + vat,
                ["CogsAmount"] = 0m,
                ["CogsPosted"] = false,
                ["CommissionPct"] = 0m,
                ["CommissionAmount"] = 0m,
                ["InstallmentCount"] = 1,
                ["IsDeleted"] = false,
                ["CreatedAt"] = now,
                ["RowVersion"] = Array.Empty<byte>()
            };
        });

        _sql.Insert("SupplierBills", _profile.SupplierBills, i =>
        {
            var date = Day(i, _profile.SupplierBills, Start, End);
            var subtotal = Math.Round(Money(i, 13, 30_000m), 0);
            var vat = Math.Round(subtotal * 0.14m, 0);
            return new Dictionary<string, object?>
            {
                ["BillNumber"] = $"BILL-{i:0000000}",
                ["SupplierId"] = SupplierIds[i % SupplierIds.Count],
                ["BillDate"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["DueDate"] = date.AddDays(45).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["Subtotal"] = subtotal,
                ["VatAmount"] = vat,
                ["VatTreatment"] = "standard",
                ["Total"] = subtotal + vat,
                ["PaidAmount"] = i % 4 == 0 ? subtotal + vat : 0m,
                ["Status"] = i % 4 == 0 ? "paid" : "open",
                ["CurrencyCode"] = "EGP",
                ["FxRate"] = 1m,
                ["BaseTotal"] = subtotal + vat,
                ["CreatedAt"] = now,
                ["RowVersion"] = Array.Empty<byte>()
            };
        });

        _sql.Insert("Vouchers", _profile.Vouchers, i =>
        {
            var date = Day(i, _profile.Vouchers, Start, End);
            var receipt = i % 2 == 0;
            return new Dictionary<string, object?>
            {
                ["VoucherNumber"] = $"{(receipt ? "RC" : "PY")}-{i:0000000}",
                ["VoucherType"] = receipt ? "receipt" : "payment",
                ["CashBoxId"] = CashBoxIds[i % CashBoxIds.Count],
                ["PartyType"] = receipt ? "customer" : "supplier",
                ["PartyId"] = receipt ? CustomerIds[i % CustomerIds.Count] : SupplierIds[i % SupplierIds.Count],
                ["Amount"] = Money(i, 17, 15_000m),
                ["CurrencyCode"] = "EGP",
                ["FxRate"] = 1m,
                ["BaseAmount"] = Money(i, 17, 15_000m),
                ["WhtAmount"] = 0m,
                ["WhtRatePct"] = 0m,
                ["PaymentMethod"] = "cash",
                ["VoucherDate"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["Status"] = "posted",
                ["CreatedAt"] = now
            };
        });

        _sql.Insert("Cheques", _profile.Cheques, i =>
        {
            var due = Day(i, _profile.Cheques, Start, End.AddDays(60));
            return new Dictionary<string, object?>
            {
                ["ChequeNumber"] = $"CHQ-{i:0000000}",
                ["Direction"] = i % 3 == 0 ? "out" : "in",
                ["BankName"] = $"بنك {i % 40}",
                ["DueDate"] = due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["Amount"] = Money(i, 19, 60_000m),
                ["Status"] = i % 5 == 0 ? "collected" : "pending",
                ["BounceFee"] = 0m,
                ["CashBoxId"] = CashBoxIds[i % CashBoxIds.Count],
                ["CreatedAt"] = now
            };
        });

        _sql.Insert("FixedAssets", _profile.FixedAssets, i =>
        {
            var purchase = Day(i, _profile.FixedAssets, Start, End);
            return new Dictionary<string, object?>
            {
                ["AssetCode"] = $"FA-{i:00000}",
                ["Name"] = $"أصل {i}",
                ["Category"] = "معدات",
                ["Cost"] = Money(i, 23, 500_000m),
                ["ResidualValue"] = 0m,
                ["UsefulLifeMonths"] = 60,
                ["AccumDepreciation"] = 0m,
                ["PurchaseDate"] = purchase.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["AssetAccountCode"] = "1210",
                ["AccumAccountCode"] = "1220",
                ["DeprExpenseAccountCode"] = "5210",
                ["Status"] = "active",
                ["RowVersion"] = Array.Empty<byte>()
            };
        });

        _sql.Insert("CashCounts", _profile.CashCounts, i =>
        {
            var date = Day(i, _profile.CashCounts, End.AddMonths(-6), End);
            var book = Money(i, 29, 20_000m);
            var counted = book + (i % 7 == 0 ? Money(i, 31, 200m) : 0m);
            return new Dictionary<string, object?>
            {
                ["CashBoxId"] = CashBoxIds[i % CashBoxIds.Count],
                ["CountDate"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["BookBalance"] = book,
                ["CountedBalance"] = counted,
                ["Difference"] = counted - book,
                ["Status"] = i % 7 == 0 ? "adjusted" : "matched",
                ["CreatedAt"] = now
            };
        });

        _sql.Insert("BankReconciliations", _profile.Reconciliations, i =>
        {
            var date = Day(i, _profile.Reconciliations, Start, End);
            return new Dictionary<string, object?>
            {
                ["BankAccountCode"] = "1120",
                ["StatementDate"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["StatementClosing"] = Money(i, 37, 1_000_000m),
                ["LedgerBalance"] = Money(i, 41, 1_000_000m),
                ["Difference"] = 0m,
                ["Status"] = i % 3 == 0 ? "closed" : "draft",
                ["CreatedAt"] = now
            };
        });

        var reconciliationIds = ReadIds("SELECT Id FROM BankReconciliations ORDER BY Id");
        _sql.Insert("BankStatementLines", _profile.StatementLines, i =>
        {
            var date = Day(i, _profile.StatementLines, Start, End);
            return new Dictionary<string, object?>
            {
                ["ReconciliationId"] = reconciliationIds[i % reconciliationIds.Count],
                ["TxDate"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["Reference"] = $"TRX-{i:0000000}",
                ["Description"] = $"حركة بنك {i}",
                ["Amount"] = Money(i, 43, 80_000m),
                ["IsCleared"] = i % 3 == 0
            };
        });
    }

    /// <summary>القيود: ٢٠٠ ألف قيد و٦٠٠ ألف سطر متوازنة على ٣ سنوات، وكل قيد مرحّل.</summary>
    private void SeedJournal()
    {
        var entries = _profile.JournalEntries;
        var now = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var leaves = AccountIds;
        var periodByMonth = new Dictionary<int, int>();
        foreach (var row in _sql.Query("SELECT Id, strftime('%Y%m', StartDate) AS Ym FROM FiscalPeriods"))
        {
            if (int.TryParse(row[1], out var ym)) periodByMonth[ym] = int.Parse(row[0]);
        }

        _sql.Insert("JournalEntries", entries, i =>
        {
            var date = Day(i, entries, Start, End);
            var ym = date.Year * 100 + date.Month;
            return new Dictionary<string, object?>
            {
                ["EntryNumber"] = $"JE-{i:0000000}",
                ["JournalType"] = i % 5 == 0 ? "manual" : "auto",
                ["FiscalYear"] = date.Year,
                ["PeriodId"] = periodByMonth.TryGetValue(ym, out var periodId) ? periodId : null,
                ["EntryDate"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["Description"] = $"قيد {i}",
                ["IsPosted"] = true,
                ["CreatedAt"] = now,
                ["RowVersion"] = Array.Empty<byte>()
            };
        });

        var entryIds = ReadIds("SELECT Id FROM JournalEntries ORDER BY Id");
        var lineCount = _profile.JournalLines;
        _sql.Insert("JournalLines", lineCount, i =>
        {
            var entryId = entryIds[(i - 1) / 3];
            var slot = (i - 1) % 3;
            var amount = Math.Max(1m, Money(i, 47, 8_000m));
            var account = leaves[i % leaves.Count];
            return slot switch
            {
                0 => new Dictionary<string, object?>
                {
                    ["JournalEntryId"] = entryId,
                    ["AccountId"] = account,
                    ["Debit"] = amount,
                    ["Credit"] = 0m,
                    ["Description"] = "مدين"
                },
                1 => new Dictionary<string, object?>
                {
                    ["JournalEntryId"] = entryId,
                    ["AccountId"] = leaves[(i * 7 + 3) % leaves.Count],
                    ["Debit"] = amount,
                    ["Credit"] = 0m,
                    ["Description"] = "مدين ٢"
                },
                _ => new Dictionary<string, object?>
                {
                    ["JournalEntryId"] = entryId,
                    ["AccountId"] = leaves[(i * 13 + 5) % leaves.Count],
                    ["Debit"] = 0m,
                    ["Credit"] = Math.Max(1m, Money(i - 1, 47, 8_000m)) + Math.Max(1m, Money(i - 2, 47, 8_000m)),
                    ["Description"] = "دائن"
                }
            };
        });
    }

    /// <summary>إعادة استخدام قاعدة موجودة: بنقرأ المفاتيح اللي اتولدت في البناء الأول.</summary>
    public void LoadExisting()
    {
        AccountIds.Clear();
        AccountIds.AddRange(ReadIds("SELECT Id FROM Accounts WHERE IsHeader = 0 ORDER BY Id"));
        CashBoxIds.Clear();
        CashBoxIds.AddRange(ReadIds("SELECT Id FROM CashBoxes ORDER BY Id"));
        CustomerIds.Clear();
        CustomerIds.AddRange(ReadIds("SELECT Id FROM Customers ORDER BY Id"));
        SupplierIds.Clear();
        SupplierIds.AddRange(ReadIds("SELECT Id FROM Suppliers ORDER BY Id"));
        OutputVatAccountId = (int)(_sql.Scalar("SELECT Id FROM Accounts WHERE Code = (SELECT AccountCode FROM AccountMappings WHERE MappingKey = 'OutputVat')") ?? 0m);
        InputVatAccountId = (int)(_sql.Scalar("SELECT Id FROM Accounts WHERE Code = (SELECT AccountCode FROM AccountMappings WHERE MappingKey = 'InputVat')") ?? 0m);
        CashAccountId = (int)(_sql.Scalar("SELECT Id FROM Accounts WHERE Code = (SELECT AccountCode FROM AccountMappings WHERE MappingKey = 'Cash')") ?? 0m);
        PayableAccountId = (int)(_sql.Scalar("SELECT Id FROM Accounts WHERE Code = (SELECT AccountCode FROM AccountMappings WHERE MappingKey = 'Payable')") ?? 0m);
        ReceivableAccountId = (int)(_sql.Scalar("SELECT Id FROM Accounts WHERE Code = (SELECT AccountCode FROM AccountMappings WHERE MappingKey = 'Receivable')") ?? 0m);
    }

    private List<int> ReadIds(string sql) => _sql.Query(sql).Select(r => int.Parse(r[0])).ToList();
}
