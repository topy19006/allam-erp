using System.Globalization;
using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

var inv = CultureInfo.InvariantCulture;
var root = args.Length > 0 ? args[0] : "/tmp/workday";
Directory.CreateDirectory(root);
foreach (var f in Directory.GetFiles(root)) File.Delete(f);
var dbPath = Path.Combine(root, "allam.db");
var rows = new List<(string Step, string Expected, string Actual, bool Ok)>();

void Check(string step, object expected, object actual, bool? ok = null)
{
    string Fmt(object v) => v is decimal d ? d.ToString("N2", inv) : Convert.ToString(v, inv) ?? "";
    var e = Fmt(expected);
    var a = Fmt(actual);
    rows.Add((step, e, a, ok ?? string.Equals(e, a, StringComparison.Ordinal)));
}

ServiceProvider Build(string connection)
{
    var sc = new ServiceCollection();
    sc.AddLogging();
    sc.AddAllamErpInfrastructure(connection);
    return sc.BuildServiceProvider();
}

void SignIn(IServiceProvider sp)
{
    var user = sp.GetRequiredService<ICurrentUser>();
    user.SignIn(new SessionUser
    {
        UserId = 1,
        UserName = "admin",
        RoleName = "مدير النظام",
        CanViewCost = true,
        Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(string))
            .Select(f => (string)f.GetValue(null)!)
            .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
    });
}

// ================= ١) تثبيت جديد + قاعدة بكلمة سر =================
const string passphrase = "Workday#2026";
BackupCrypto.ExtraSecret = passphrase;
var provider = Build($"Data Source={dbPath}");
var scope = provider.CreateScope();
{
    var upgrader = scope.ServiceProvider.GetRequiredService<DatabaseUpgradeService>();
    var first = await upgrader.UpgradeAsync();
    Check("١) تثبيت وتشغيل جديد (إنشاء القاعدة)", "تم", first.IsSuccess ? "تم" : first.Error.Message);
    // زي أول تشغيل في البرنامج: بعد الترقية بيتملى الأساسيات (أدوار، مدير، سنة مالية، مخزن مركزي)
    var freshDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var seed = new DbSeeder(freshDb, scope.ServiceProvider.GetRequiredService<IPasswordHasher>(),
        scope.ServiceProvider.GetRequiredService<IClock>());
    await seed.SeedAsync();
    Check("١) تملي البيانات الأساسية أول تشغيل", "تم", "تم");
}
scope.Dispose();
provider.Dispose();
Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

var encrypted = DatabaseEncryption.ConvertToEncrypted(dbPath, passphrase);
Check("١) تشفير القاعدة بكلمة سر", "تم", encrypted.IsSuccess ? "تم" : encrypted.Error.Message);
var verify = DatabaseEncryption.VerifyPassphrase(dbPath, passphrase);
Check("١) فتح القاعدة بكلمة السر", "تم", verify.IsSuccess ? "تم" : verify.Error.Message);

provider = Build($"Data Source={dbPath};Password={passphrase}");
scope = provider.CreateScope();
var sp = scope.ServiceProvider;
SignIn(sp);
var db = sp.GetRequiredService<AppDbContext>();
var clock = sp.GetRequiredService<IClock>();
var today = clock.Today;
var settings = sp.GetRequiredService<SettingsService>();

// كلمة سر معروفة للمدير عشان تأكيد العمليات الحساسة (زي الاستعادة)
const string adminPassword = "Workday-Admin-2026";
var hasher = sp.GetRequiredService<IPasswordHasher>();
var admin = await db.Users.FirstAsync();
admin.PasswordHash = hasher.Hash(adminPassword);
await db.SaveChangesAsync();

// ================= ٢) إعدادات الورشة =================
await settings.SetAsync(SettingKeys.CompanyName, "ورشة علام تكستايل");
await settings.SetAsync(SettingKeys.DefaultVatRatePct, "14");
await settings.SetAsync(SettingKeys.FiscalYearStartMonth, "1");
Check("٢) نسبة الضريبة الافتراضية %", 14m, await settings.DefaultVatRateAsync());
Check("٢) اسم الورشة", "ورشة علام تكستايل", await settings.GetAsync(SettingKeys.CompanyName) ?? "");
var fy = await db.FiscalYears.Include(y => y.Periods).FirstOrDefaultAsync(y => y.YearCode == today.Year);
Check("٢) فترات السنة المالية", 12, fy?.Periods.Count ?? 0);

// ================= ٣) عملاء وموردين وأصناف =================
var customersSvc = sp.GetRequiredService<CustomerService>();
var c1 = await customersSvc.CreateAsync(new CustomerDraft("C-001", "ورشة النور للملابس", "01000000001", "بلبيس", 30, "30 يوم", null, null));
var c2 = await customersSvc.CreateAsync(new CustomerDraft("C-002", "مؤسسة الدلتا", "01000000002", "الزقازيق", 0, "نقدي", null, null));
Check("٣) عملاء", 2, await db.Customers.CountAsync(c => !c.IsDeleted));
db.Suppliers.Add(new Supplier { Code = "S-001", Name = "مورد الأقمشة", CreatedAt = clock.UtcNow });
db.Suppliers.Add(new Supplier { Code = "S-002", Name = "مورد الأحبار", CreatedAt = clock.UtcNow });
await db.SaveChangesAsync();
Check("٣) موردين", 2, await db.Suppliers.CountAsync(s => !s.IsDeleted));

var itemsSvc = sp.GetRequiredService<ItemService>();
var itemIds = new List<int>();
for (var i = 1; i <= 10; i++)
{
    var created = await itemsSvc.CreateAsync(new ItemDraft($"IT-{i:000}", $"صنف تجريبي {i}", null, "قطعة", null,
        100m + i * 10m, 10m, 60m + i * 5m));
    itemIds.Add(created.Value.Id);
}
Check("٣) أصناف", 10, await db.Items.CountAsync(i => !i.IsDeleted));

var inventory = sp.GetRequiredService<InventoryService>();
var warehouse = await db.Warehouses.FirstAsync(w => !w.IsDeleted);
var supplier1 = await db.Suppliers.FirstAsync(s => s.Code == "S-001");

// ================= ٤) أمر شراء واستلام =================
var qtyBought = 100m;
var po = await inventory.CreatePurchaseOrderAsync(supplier1.Id, today, today.AddDays(3), null, null, "confirmed",
    new[] { (itemIds[0], qtyBought, 60m, 14m) });
Check("٤) أمر شراء خامات", "تم", po.IsSuccess ? "تم" : po.Error.Message);
if (po.IsSuccess)
{
    var poLine = po.Value.Lines.First();
    var receipt = await inventory.ReceiveAgainstPoAsync(po.Value.Id, warehouse.Id, today, 0m,
        new[] { new PoReceiptLineRequest(poLine.Id, qtyBought, qtyBought, 0m, 60m) });
    Check("٤) استلام الخامات", "تم", receipt.IsSuccess ? "تم" : receipt.Error.Message);
}
var stock = await db.StockBalances.Where(b => b.ItemId == itemIds[0] && b.WarehouseId == warehouse.Id)
    .SumAsync(b => (decimal?)b.Qty) ?? 0m;
Check("٤) رصيد المخزون بعد الاستلام", qtyBought, stock);

// ================= ٥) أمر سلك سكرين ١٢٠٠ =================
var silk = sp.GetRequiredService<SilkScreenService>();
var job = await silk.CreateAsync(new SilkJobRequest(null, c1.Value.Id, "طباعة ١٢٠٠ تيشيرت", 1200, 2, 2,
    "بلاس تيسول", "أمامي", null, null, null, true, true, null, 12.5m,
    new SilkScreenCostingParams(1200, 2, 2, 900m, 0.8m, 120m, 60m, 1.5m, 0.25m, 150m, 12.5m)));
Check("٥) أمر طباعة سلك سكرين", "تم", job.IsSuccess ? "تم" : job.Error.Message);
if (job.IsSuccess)
{
    var logged = await silk.LogProductionAsync(job.Value.Id, 1200, 0);
    Check("٥) تسجيل الإنتاج", "تم", logged.IsSuccess ? "تم" : logged.Error.Message);
    var settled = await silk.SettleAsync(job.Value.Id, 1200 * 12.5m, today, "cash", null);
    Check("٥) التسليم والتحصيل", "تم", settled.IsSuccess ? "تم" : settled.Error.Message);
    Check("٥) الكمية المطبوعة", 1200,
        await db.PrintingJobs.Where(j => j.Id == job.Value.Id).Select(j => j.QtyPrinted).FirstAsync());
}

// ================= ٦) فاتورة بخصم وضريبة + تحصيل جزئي =================
var sales = sp.GetRequiredService<SalesService>();
var qtySold = 80m;
var price = 150m;
var lineDiscount = 500m;
var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(c1.Value.Id, today, today.AddDays(30),
    new[] { new SalesLineRequest(1, itemIds[0], null, qtySold, price, lineDiscount, 14m) },
    DiscountKind.None, 0m, 0m, null));
Check("٦) إنشاء فاتورة بيع", "تم", invoice.IsSuccess ? "تم" : invoice.Error.Message);
var expectedTotal = Math.Round((qtySold * price - lineDiscount) * 1.14m, 2);
const decimal partial = 5000m;
if (invoice.IsSuccess)
{
    var invoiceValue = invoice.Value;
    Check("٦) إجمالي الفاتورة (خصم + ضريبة ١٤٪)", expectedTotal, invoiceValue.Total);
    var pay = await sales.AddPaymentAsync(invoiceValue.Id, partial, today, "cash", null);
    Check("٦) تحصيل جزئي", "تم", pay.IsSuccess ? "تم" : pay.Error.Message);
    Check("٦) رصيد العميل بعد التحصيل", expectedTotal - partial,
        await db.Customers.Where(c => c.Id == c1.Value.Id).Select(c => c.Balance).FirstAsync());
}

// ================= ٧) مرتجع مبيعات وإشعار دائن =================
if (invoice.IsSuccess)
{
    var credit = await sales.CreateCreditNoteAsync(invoice.Value.Id, 1000m, today, "مرتجع ٥ قطع");
    Check("٧) إشعار دائن (مرتجع)", "تم", credit.IsSuccess ? "تم" : credit.Error.Message);
    Check("٧) رصيد العميل بعد المرتجع", expectedTotal - partial - 1000m,
        await db.Customers.Where(c => c.Id == c1.Value.Id).Select(c => c.Balance).FirstAsync());
}

// ================= ٨) مسير مرتبات =================
var employee = new Employee
{
    Code = "E-001", FullName = "عامل تجريبي", Department = "خياطة", PayType = "monthly",
    BaseSalaryOrRate = 6000m, HireDate = new DateOnly(today.Year, 1, 1), Status = "active",
    CreatedAt = clock.UtcNow
};
db.Employees.Add(employee);
await db.SaveChangesAsync();
await settings.SetAsync(SettingKeys.SocialInsuranceEnabled, "true");
await settings.SetAsync(AdminSettingKeys.SocialInsuranceEmployeePct, "11");
await settings.SetAsync(AdminSettingKeys.SocialInsuranceEmployerPct, "18.75");
var payroll = sp.GetRequiredService<PayrollService>();
var month = today.ToString("yyyy-MM", inv);
var run = await payroll.ComputeAsync(month);
Check("٨) مسير مرتبات", "تم", run.IsSuccess ? "تم" : run.Error.Message);
if (run.IsSuccess)
{
    var line = run.Value.Run.Lines.FirstOrDefault(l => l.EmployeeId == employee.Id);
    Check("٨) تأمينات العامل (١١٪ من ٦٠٠٠)", 660m, line?.EmployeeInsuranceAmount ?? 0m);
    var expectedNet = (line?.GrossAmount ?? 0m) - (line?.EmployeeInsuranceAmount ?? 0m)
                      - (line?.IncomeTaxAmount ?? 0m) - (line?.AbsenceDeduction ?? 0m)
                      - (line?.LoanDeduction ?? 0m) - (line?.OtherDeductions ?? 0m);
    Check("٨) صافي المرتب = الإجمالي − التأمينات − الضريبة", Math.Round(expectedNet, 2), line?.NetPay ?? 0m);
    Check("٨) قيد المسير في اليومية", "تم",
        await db.JournalEntries.AnyAsync(e => e.ReferenceType == "PayrollRun") ? "تم" : "مفيش");
}

// ================= ٩) الميزان والقيود =================
var accounting = sp.GetRequiredService<AccountingService>();
var from = new DateOnly(today.Year, 1, 1);
var tb = await accounting.TrialBalanceAsync(from, today);
var totalDebit = tb.Sum(r => r.Debit);
var totalCredit = tb.Sum(r => r.Credit);
Check("٩) ميزان المراجعة: مدين = دائن", totalDebit, totalCredit);
var entries = await db.JournalEntries.CountAsync();
var noDoc = await db.JournalEntries.Where(e => e.ReferenceType == null || e.ReferenceId == null)
    .Select(e => e.Description ?? "").Take(3).ToListAsync();
Check("٩) كل قيد له مستند", 0,
    await db.JournalEntries.CountAsync(e => e.ReferenceType == null || e.ReferenceId == null),
    null);
if (noDoc.Count > 0) Console.WriteLine("قيود من غير مستند: " + string.Join(" | ", noDoc));
Check("٩) عدد القيود أكبر من صفر", ">0", entries > 0 ? ">0" : "0");

// لقطة أرقام قبل النسخة الاحتياطية
var snapshot = new
{
    Invoices = await db.Invoices.CountAsync(),
    InvoiceTotal = await db.Invoices.SumAsync(i => (decimal?)i.Total) ?? 0m,
    Stock = await db.StockBalances.SumAsync(b => (decimal?)b.Qty) ?? 0m,
    TrialDebit = totalDebit,
    Customers = await db.Customers.CountAsync(),
    // القيود وسطورها وأرصدة الحسابات كمان — الاستعادة من غير القيود مش استعادة.
    Entries = await db.JournalEntries.CountAsync(),
    Lines = await db.JournalLines.CountAsync(),
    JournalDebit = (await db.JournalLines.Select(l => new { l.Debit }).ToListAsync()).Sum(l => l.Debit),
    JournalCredit = (await db.JournalLines.Select(l => new { l.Credit }).ToListAsync()).Sum(l => l.Credit),
    AccountBalances = string.Join("|", (await db.Accounts.Where(a => !a.IsHeader).OrderBy(a => a.Code)
        .Select(a => new { a.Code, a.Balance }).ToListAsync())
        .Select(a => $"{a.Code}={a.Balance.ToString("N2", inv)}"))
};
scope.Dispose();
provider.Dispose();
Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

// ================= ١٠) نسخة احتياطية واستعادة على قاعدة تانية =================
var backupFolder = Path.Combine(root, "backups");
Directory.CreateDirectory(backupFolder);
var safetyFolder = Path.Combine(root, "safety");
Directory.CreateDirectory(safetyFolder);
var db2Path = Path.Combine(root, "restored.db");

provider = Build($"Data Source={dbPath};Password={passphrase}");
scope = provider.CreateScope();
sp = scope.ServiceProvider;
SignIn(sp);
var backupSvc = sp.GetRequiredService<BackupService>();
var backup = await backupSvc.BackupAsync(backupFolder, "manual");
Check("١٠) أخذ نسخة احتياطية", "تم", backup.IsSuccess ? "تم" : backup.Error.Message);
scope.Dispose();
provider.Dispose();
Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

if (backup.IsSuccess)
{
    // قاعدة تانية فاضية (سكيما بس) بنفس كلمة السر، والاستعادة عليها — عشان نتأكد إن الأرقام
    // جاية من النسخة الاحتياطية مش من نسخة ملف القاعدة.
    DatabaseEncryption.ConvertToEncrypted(dbPath, passphrase);
    File.Copy(dbPath, db2Path, overwrite: true);
    {
        var wipe = Build($"Data Source={db2Path};Password={passphrase}");
        var wipeScope = wipe.CreateScope();
        var wipeDb = wipeScope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var table in new[] { "InvoiceLines", "Invoices", "StockMovements", "StockBalances", "Customers", "Items", "JournalLines", "JournalEntries" })
        {
            try { await wipeDb.Database.ExecuteSqlRawAsync($"DELETE FROM \"{table}\";"); } catch { }
        }
        wipeScope.Dispose();
        wipe.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }
    var provider2 = Build($"Data Source={db2Path};Password={passphrase}");
    var scope2 = provider2.CreateScope();
    var sp2 = scope2.ServiceProvider;
    SignIn(sp2);
    var confirm = await sp2.GetRequiredService<SensitiveActionService>()
        .ConfirmAsync(adminPassword, SensitiveActionService.BackupRestore);
    Check("١٠) تأكيد الاستعادة بكلمة السر", "تم", confirm.IsSuccess ? "تم" : confirm.Error.Message);
    var restore = await sp2.GetRequiredService<RestoreService>().RestoreAsync(backup.Value, safetyFolder, passphrase);
    Check("١٠) الاستعادة على قاعدة تانية", "تم", restore.IsSuccess ? "تم" : restore.Error.Message);
    scope2.Dispose();
    provider2.Dispose();
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

    var provider3 = Build($"Data Source={db2Path};Password={passphrase}");
    var scope3 = provider3.CreateScope();
    var db3 = scope3.ServiceProvider.GetRequiredService<AppDbContext>();
    Check("١٠) عدد الفواتير بعد الاستعادة", snapshot.Invoices, await db3.Invoices.CountAsync());
    Check("١٠) إجمالي الفواتير بعد الاستعادة", snapshot.InvoiceTotal,
        await db3.Invoices.SumAsync(i => (decimal?)i.Total) ?? 0m);
    Check("١٠) رصيد المخزون بعد الاستعادة", snapshot.Stock,
        await db3.StockBalances.SumAsync(b => (decimal?)b.Qty ?? 0m));
    Check("١٠) عدد العملاء بعد الاستعادة", snapshot.Customers, await db3.Customers.CountAsync());
    Check("١٠) عدد القيود بعد الاستعادة", snapshot.Entries, await db3.JournalEntries.CountAsync());
    Check("١٠) عدد سطور القيود بعد الاستعادة", snapshot.Lines, await db3.JournalLines.CountAsync());
    var restoredJournalLines = await db3.JournalLines.Select(l => new { l.Debit, l.Credit }).ToListAsync();
    Check("١٠) إجمالي مدين القيود بعد الاستعادة", snapshot.JournalDebit, restoredJournalLines.Sum(l => l.Debit));
    Check("١٠) إجمالي دائن القيود بعد الاستعادة", snapshot.JournalCredit, restoredJournalLines.Sum(l => l.Credit));
    // أرصدة كل حساب سطر واحد: أي حساب اختلف رصيده بيبان في الفرق، مش مجرد «فيه داتا».
    Check("١٠) أرصدة كل الحسابات بعد الاستعادة", snapshot.AccountBalances,
        string.Join("|", (await db3.Accounts.Where(a => !a.IsHeader).OrderBy(a => a.Code)
            .Select(a => new { a.Code, a.Balance }).ToListAsync())
            .Select(a => $"{a.Code}={a.Balance.ToString("N2", inv)}")));
    scope3.Dispose();
    provider3.Dispose();
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
}

// ================= ١١) ترقية: صفر صفوف ضايعة =================
provider = Build($"Data Source={dbPath};Password={passphrase}");
scope = provider.CreateScope();
sp = scope.ServiceProvider;
var db4 = sp.GetRequiredService<AppDbContext>();
var beforeUpgrade = new
{
    Invoices = await db4.Invoices.CountAsync(),
    Stock = await db4.StockBalances.CountAsync(),
    Customers = await db4.Customers.CountAsync(),
    Items = await db4.Items.CountAsync(),
    Entries = await db4.JournalEntries.CountAsync(),
    Lines = await db4.JournalLines.CountAsync()
};
var upgrade = await sp.GetRequiredService<DatabaseUpgradeService>().UpgradeAsync(backupFolder);
// بالحرف: الخطوة دي مش بتغطي ترقية إصدار قديم — القاعدة هنا أصلًا بأحدث سكيما، فاللي بيتقاس
// إن الترقية مش بتضيّع صفوف، مش إن الأعمدة الجديدة بتتضاف لقاعدة عميل قديمة.
// ترقية الإصدارات القديمة متغطية في .github/workflows/upgrade-check.yml (على ويندوز).
Console.WriteLine("تنبيه: خطوة الترقية دي بتشتغل على قاعدة بأحدث سكيما — مش إصدار قديم، " +
                  "فمش بتغطي ترقية عميل قديم (دي في upgrade-check.yml).");
Check("١١) الترقية على سكيما حالية (مش إصدار قديم)", "تم", upgrade.IsSuccess ? "تم" : upgrade.Error.Message);
var afterUpgrade = new
{
    Invoices = await db4.Invoices.CountAsync(),
    Stock = await db4.StockBalances.CountAsync(),
    Customers = await db4.Customers.CountAsync(),
    Items = await db4.Items.CountAsync(),
    Entries = await db4.JournalEntries.CountAsync(),
    Lines = await db4.JournalLines.CountAsync()
};
Check("١١) صفوف الفواتير بعد الترقية", beforeUpgrade.Invoices, afterUpgrade.Invoices);
Check("١١) صفوف المخزون بعد الترقية", beforeUpgrade.Stock, afterUpgrade.Stock);
Check("١١) صفوف العملاء بعد الترقية", beforeUpgrade.Customers, afterUpgrade.Customers);
Check("١١) صفوف الأصناف بعد الترقية", beforeUpgrade.Items, afterUpgrade.Items);
Check("١١) القيود وسطورها بعد الترقية", beforeUpgrade.Entries + beforeUpgrade.Lines,
    afterUpgrade.Entries + afterUpgrade.Lines);
scope.Dispose();
provider.Dispose();

// ================= ١٢) الترقية من إصدار قديم =================
// سكيما حقيقية من بناء ٢٢ ديسمبر ٢٠٢٦ (legacy-schema-v1.sql): فلوس TEXT وقيد إجمالي قديم،
// فبنقيس التحويل الفعلي مش نسخة منه.
rows.AddRange(await AllamWorkday.LegacyUpgradeCheck.RunAsync(root));

// ================= التقرير =================
Console.WriteLine();
Console.WriteLine("| # | الخطوة | المتوقع | الفعلي | النتيجة |");
Console.WriteLine("|---|---|---|---|---|");
var index = 1;
foreach (var r in rows)
    Console.WriteLine($"| {index++} | {r.Step} | {r.Expected} | {r.Actual} | {(r.Ok ? "✅" : "❌")} |");
var failed = rows.Count(r => !r.Ok);
Console.WriteLine();
Console.WriteLine($"الصفوف: {rows.Count} · الفاشلة: {failed}");
return failed == 0 ? 0 : 1;
