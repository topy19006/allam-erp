using System.Globalization;
using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

// مسار كامل بأرقام ثابتة: صنف ← أمر شراء ← استلام ← فاتورة ← قيد ← تقرير.
// مفيش DateTime.Today ومفيش عشوائية: كل تاريخ مكتوب، وكل رقم متوقع مكتوب جنب الفعلي.
// أي خطوة تفشل بتوقف المسار وبتطبع رسالة الخطأ الحقيقية بالنص، مش "unexpected error".
// ٢٧ خطوة: المسار التجاري الكامل + متوسط المخزن ومتوسط الصنف على مخزنين (٨٠ و١٢٠ → الصنف ١٠٠).

var inv = CultureInfo.InvariantCulture;
var root = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "fullcycle");
Directory.CreateDirectory(root);
foreach (var f in Directory.GetFiles(root)) File.Delete(f);
var dbPath = Path.Combine(root, "allam.db");
var rows = new List<(string Step, string Expected, string Actual, bool Ok)>();

void Check(string step, object expected, object actual, bool? ok = null)
{
    string Fmt(object v) => v is decimal d ? d.ToString("N2", inv) : Convert.ToString(v, inv) ?? "";
    var e = Fmt(expected);
    var a = Fmt(actual);
    // ">0" معناها فحص رقمي مش مقارنة نص: أي رقم أكبر من صفر يعدّي.
    if (ok is null && e == ">0")
        ok = decimal.TryParse(a, NumberStyles.Any, inv, out var pv) && pv > 0m;
    rows.Add((step, e, a, ok ?? string.Equals(e, a, StringComparison.Ordinal)));
}

void Guard(string step, bool ok, string? error)
{
    var msg = ok ? "تم" : (string.IsNullOrWhiteSpace(error) ? "فشل" : error!);
    Check(step, "تم", msg, ok);
    if (!ok) throw new StopCycle(step, msg);
}

void Print()
{
    Console.WriteLine();
    Console.WriteLine("| # | الخطوة | المتوقع | الفعلي | النتيجة |");
    Console.WriteLine("|---|---|---|---|---|");
    var i = 1;
    foreach (var r in rows) Console.WriteLine($"| {i++} | {r.Step} | {r.Expected} | {r.Actual} | {(r.Ok ? "OK" : "FAIL")} |");
    var failed = rows.Count(r => !r.Ok);
    Console.WriteLine($"\nالصفوف: {rows.Count} · الفاشلة: {failed}");
    Console.WriteLine("FULLCYCLE-SUMMARY rows=" + rows.Count.ToString(inv) + " failed=" + failed.ToString(inv));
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

// التاريخ الثابت الوحيد اللي المسار كله بيمشي عليه.
var day = new DateOnly(2026, 6, 15);
var yearStart = new DateOnly(2026, 1, 1);

try
{
    var provider = Build($"Data Source={dbPath}");
    var sp = provider.CreateScope().ServiceProvider;

    var up = await sp.GetRequiredService<DatabaseUpgradeService>().UpgradeAsync();
    Guard("١) قاعدة جديدة + ترقية", up.IsSuccess, up.IsSuccess ? null : up.Error.Message);

    var db = sp.GetRequiredService<AppDbContext>();
    var clock = sp.GetRequiredService<IClock>();
    var seeder = new DbSeeder(db, sp.GetRequiredService<IPasswordHasher>(), clock);
    await seeder.SeedAsync();
    SignIn(sp);

    var settings = sp.GetRequiredService<SettingsService>();
    await settings.SetAsync(SettingKeys.DefaultVatRatePct, "14");

    // ٢) سنة مالية بتغطي التاريخ الثابت — مش سنة «النهاردة».
    var covered = await db.FiscalYears.AnyAsync(y => y.StartDate <= day && y.EndDate >= day);
    if (!covered)
    {
        var fy = new FiscalYear
        {
            YearCode = day.Year,
            StartDate = yearStart,
            EndDate = new DateOnly(day.Year, 12, 31),
            Status = FiscalStatus.Open
        };
        for (var m = 1; m <= 12; m++)
        {
            var s = new DateOnly(day.Year, m, 1);
            fy.Periods.Add(new FiscalPeriod
            {
                PeriodNo = m,
                NameAr = "شهر " + m.ToString(inv),
                StartDate = s,
                EndDate = s.AddMonths(1).AddDays(-1),
                Status = FiscalStatus.Open
            });
        }

        db.FiscalYears.Add(fy);
        await db.SaveChangesAsync();
    }

    var covering = await db.FiscalYears.AsNoTracking().FirstOrDefaultAsync(y => y.StartDate <= day && y.EndDate >= day);
    Check("٢) سنة مالية تغطي 2026-06-15", "موجودة", covering is null ? "مش موجودة" : "موجودة");
    if (covering is null) throw new StopCycle("٢) سنة مالية تغطي 2026-06-15", "لا توجد سنة مالية تغطي تاريخ القيد");

    // ٣) صنف بأرقام ثابتة: بيع 120، تكلفة 80.
    var items = sp.GetRequiredService<ItemService>();
    var itemRes = await items.CreateAsync(new ItemDraft("FG-TSHIRT", "تيشيرت قطن أبيض", null, "قطعة", null, 120m, 0m, 80m));
    Guard("٣) صنف جديد (بيع 120 · تكلفة 80)", itemRes.IsSuccess, itemRes.IsSuccess ? null : itemRes.Error.Message);
    var itemId = itemRes.Value.Id;
    Check("٣) سعر بيع الصنف", 120m, itemRes.Value.SalePrice);
    Check("٣) متوسط تكلفة الصنف", 80m, itemRes.Value.AvgCost);

    // ٤) مورد ومخزن.
    var warehouse = await db.Warehouses.FirstAsync(w => !w.IsDeleted);
    var supplier = new Supplier { Code = "SUP-900", Name = "مورد القماش", CreatedAt = clock.UtcNow };
    db.Suppliers.Add(supplier);
    await db.SaveChangesAsync();
    Check("٤) مورد", "SUP-900", supplier.Code);

    // ٥) أمر شراء: 50 × 80 + 14% = 4,560
    var inventory = sp.GetRequiredService<InventoryService>();
    var poRes = await inventory.CreatePurchaseOrderAsync(supplier.Id, day, day.AddDays(7), null, null, "confirmed",
        new[] { (itemId, 50m, 80m, 14m) });
    Guard("٥) أمر شراء 50 × 80 + 14%", poRes.IsSuccess, poRes.IsSuccess ? null : poRes.Error.Message);
    var po = poRes.Value;
    Check("٥) إجمالي أمر الشراء (50×80×1.14)", 4560m, po.Total);
    Check("٥) سطور أمر الشراء", 1m, (decimal)po.Lines.Count);

    // ٦) استلام كامل → المخزون 50 بمتوسط 80.
    var line = po.Lines.First();
    var recRes = await inventory.ReceiveAgainstPoAsync(po.Id, warehouse.Id, day, 0m,
        new[] { new PoReceiptLineRequest(line.Id, 50m, 50m, 0m, 80m) });
    Guard("٦) استلام 50 قطعة", recRes.IsSuccess, recRes.IsSuccess ? null : recRes.Error.Message);
    var bal = await db.StockBalances.AsNoTracking().FirstOrDefaultAsync(b => b.ItemId == itemId && b.WarehouseId == warehouse.Id);
    Check("٦) رصيد المخزن بعد الاستلام", 50m, bal?.Qty ?? -1m);
    Check("٦) متوسط التكلفة بعد الاستلام", 80m, bal?.AvgCost ?? -1m);

    // ٧) عميل بأرقام ثابتة.
    var customers = sp.GetRequiredService<CustomerService>();
    var custRes = await customers.CreateAsync(new CustomerDraft("C-900", "عميل المسار", "01000000900", "طنطا", 30, "30 يوم", null, null));
    Guard("٧) عميل جديد", custRes.IsSuccess, custRes.IsSuccess ? null : custRes.Error.Message);
    var customerId = custRes.Value.Id;

    // ٨) فاتورة: 20 × 120 + 14% = 2,736، وتكلفة البضاعة 20 × 80 = 1,600.
    var sales = sp.GetRequiredService<SalesService>();
    var invRes = await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, day, day.AddDays(30),
        new[] { new SalesLineRequest(1, itemId, "تيشيرت قطن أبيض", 20m, 120m, 0m, 14m) },
        DiscountKind.None, 0m, 0m, null));
    Guard("٨) فاتورة 20 × 120 + 14%", invRes.IsSuccess, invRes.IsSuccess ? null : invRes.Error.Message);
    var invoice = invRes.Value;
    Check("٨) إجمالي الفاتورة (2,400 + 14%)", 2736m, invoice.Total);
    Check("٨) تكلفة البضاعة المبيعة (20 × 80)", 1600m, invoice.CogsAmount);
    Check("٨) الإيراد قبل الضريبة", 2400m, invoice.Subtotal);

    // ٩) المخزون بعد البيع: 30.
    var balAfter = await db.StockBalances.AsNoTracking().FirstAsync(b => b.ItemId == itemId && b.WarehouseId == warehouse.Id);
    Check("٩) رصيد المخزن بعد بيع 20", 30m, balAfter.Qty);

    // ١٠) القيود: ميزان المراجعة متوازن، وفيه قيد للفاتورة وقيد للاستلام.
    var accounting = sp.GetRequiredService<AccountingService>();
    var tb = await accounting.TrialBalanceAsync(yearStart, day);
    Check("١٠) ميزان المراجعة مدين = دائن", tb.Sum(r => r.Debit), tb.Sum(r => r.Credit));
    var entryCount = await db.JournalEntries.CountAsync();
    Check("١٠) عدد القيود المرحّلة", ">0", (decimal)entryCount);
    var apRow = tb.FirstOrDefault(r => r.Code == "2110");
    Console.WriteLine("سطر الموردين (2110): " + (apRow is null ? "مش موجود" : apRow.Name + " · رصيد=" + apRow.Closing.ToString("N2", inv)));
    var arRow = tb.FirstOrDefault(r => r.Code == "1210");
    Console.WriteLine("سطر العملاء (1210): " + (arRow is null ? "مش موجود" : arRow.Name + " · رصيد=" + arRow.Closing.ToString("N2", inv)));

    // ١١) التقرير: إيراد 2,400 · تكلفة مبيعات 1,600 · ربح إجمالي 800.
    var reports = sp.GetService<FinancialReportsService>()
        ?? ActivatorUtilities.CreateInstance<FinancialReportsService>(sp);
    var inc = await reports.IncomeStatementAsync(yearStart, day);
    Check("١١) الإيراد في قائمة الدخل", 2400m, inc.RevenueTotal);
    Check("١١) تكلفة المبيعات", 1600m, inc.CostOfSalesTotal);
    Check("١١) الربح الإجمالي", 800m, inc.GrossProfit);

    // ١٢) الدفعة: الفاتورة تتقفل بالكامل.
    var pay = await sales.AddPaymentAsync(invoice.Id, 2736m, day, "cash", null);
    Guard("١٢) دفعة 2,736", pay.IsSuccess, pay.IsSuccess ? null : pay.Error.Message);
    var paid = await db.Invoices.AsNoTracking().Where(i => i.Id == invoice.Id).Select(i => i.PaidAmount).FirstAsync();
    Check("١٢) مدفوع الفاتورة بعد الدفعة", 2736m, paid);

    // ١٣) الميزانية: الأصول = الخصوم + الملكية.
    var bs = await reports.BalanceSheetAsync(day);
    Check("١٣) الميزانية متوازنة", "متوازنة", bs.IsBalanced ? "متوازنة" : "مش متوازنة");

    // ١٤) متوسط المخزن ومتوسط الصنف: صنف واحد، مخزنين، استلام ٥٠×٨٠ و٥٠×١٢٠.
    // المفروض كل مخزن ياخد متوسطه، ومتوسط الصنف يبقى ١٠٠، وتقييم الاتنين ١٠٬٠٠٠.
    var secondWarehouse = await db.Warehouses.Where(w => !w.IsDeleted && w.Id != warehouse.Id).OrderBy(w => w.Id).FirstOrDefaultAsync();
    Check("١٤) مخزن تاني موجود", "موجود", secondWarehouse is null ? "مش موجود" : "موجود");
    if (secondWarehouse is not null)
    {
        var item2Res = await items.CreateAsync(new ItemDraft("FG-WC-2", "قماش تكلفتين", null, "متر", null, 200m, 0m, 0m));
        Guard("١٤) صنف تاني للتكلفتين", item2Res.IsSuccess, item2Res.IsSuccess ? null : item2Res.Error.Message);
        var item2Id = item2Res.Value.Id;

        async Task ReceiveIntoAsync(int warehouseId, decimal unitPrice)
        {
            var poRes2 = await inventory.CreatePurchaseOrderAsync(supplier.Id, day, day.AddDays(7), null, null, "confirmed",
                new[] { (item2Id, 50m, unitPrice, 14m) });
            Guard("١٤) أمر شراء 50 × " + unitPrice.ToString("N0", inv), poRes2.IsSuccess, poRes2.IsSuccess ? null : poRes2.Error.Message);
            var lineId2 = poRes2.Value.Lines.First().Id;
            var recRes2 = await inventory.ReceiveAgainstPoAsync(poRes2.Value.Id, warehouseId, day, 0m,
                new[] { new PoReceiptLineRequest(lineId2, 50m, 50m, 0m, unitPrice) });
            Guard("١٤) استلام 50 × " + unitPrice.ToString("N0", inv), recRes2.IsSuccess, recRes2.IsSuccess ? null : recRes2.Error.Message);
        }

        await ReceiveIntoAsync(warehouse.Id, 80m);
        await ReceiveIntoAsync(secondWarehouse.Id, 120m);

        var b1 = await db.StockBalances.AsNoTracking().FirstOrDefaultAsync(b => b.ItemId == item2Id && b.WarehouseId == warehouse.Id);
        var b2 = await db.StockBalances.AsNoTracking().FirstOrDefaultAsync(b => b.ItemId == item2Id && b.WarehouseId == secondWarehouse.Id);
        Check("١٤) متوسط المخزن أ (استلم بـ80)", 80m, b1?.AvgCost ?? -1m);
        Check("١٤) متوسط المخزن ب (استلم بـ120)", 120m, b2?.AvgCost ?? -1m);

        var item2 = await db.Items.AsNoTracking().FirstAsync(i => i.Id == item2Id);
        Check("١٤) متوسط الصنف (4000+6000 ÷ 100)", 100m, item2.AvgCost);
        Check("١٤) تقييم المخزون للصنف (50×80 + 50×120)", 10000m,
            (b1?.Qty ?? 0m) * (b1?.AvgCost ?? 0m) + (b2?.Qty ?? 0m) * (b2?.AvgCost ?? 0m));
    }
}
catch (StopCycle stop)
{
    Console.WriteLine();
    Console.WriteLine("توقف عند: " + stop.Step);
    Console.WriteLine("الرسالة: " + stop.Message);
}
catch (Exception ex)
{
    Console.WriteLine();
    Console.WriteLine("توقف باستثناء غير متوقع: " + ex.GetType().Name);
    Console.WriteLine("الرسالة: " + ex.Message);
    Console.WriteLine(ex.StackTrace);
}

Print();
return rows.Count(r => !r.Ok) == 0 ? 0 : 1;

sealed class StopCycle : Exception
{
    public StopCycle(string step, string message) : base(message) => Step = step;

    public string Step { get; }
}
