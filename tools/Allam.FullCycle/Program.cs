using System.Globalization;
using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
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

    // ── ١٥) سلسلة السِلك: نفس العميل ونفس الصنف ونفس المخزن — أرقام متتبَّعة من أول المسار ──
    // خام كفاية للأمر: استلام ٢٠٠ × ٨٠ في نفس المخزن (المتوسط يفضل ٨٠).
    var poSilk = await inventory.CreatePurchaseOrderAsync(supplier.Id, day, day.AddDays(7), null, null, "confirmed",
        new[] { (itemId, 200m, 80m, 14m) });
    Guard("١٥) أمر شراء خام السِلك 200 × 80", poSilk.IsSuccess, poSilk.IsSuccess ? null : poSilk.Error.Message);
    var recSilk = await inventory.ReceiveAgainstPoAsync(poSilk.Value.Id, warehouse.Id, day, 0m,
        new[] { new PoReceiptLineRequest(poSilk.Value.Lines.First().Id, 200m, 200m, 0m, 80m) });
    Guard("١٥) استلام 200 للخام", recSilk.IsSuccess, recSilk.IsSuccess ? null : recSilk.Error.Message);

    var silk = sp.GetRequiredService<SilkScreenService>();
    var pieceWorker = new Employee
    {
        Code = "E-SILK", FullName = "عامل سلك", Department = "سلك سكرين", JobTitle = "عامل طباعة",
        PayType = "piece", BaseSalaryOrRate = 0m, HireDate = day.AddYears(-1), Status = "active",
        CreatedAt = clock.UtcNow
    };
    db.Employees.Add(pieceWorker);
    await db.SaveChangesAsync();

    var jobRes = await silk.CreateAsync(new SilkJobRequest(
        ProductionOrderId: null, CustomerId: customerId, JobTitle: "شعار أمامي — لونين",
        QtyRequired: 200, ColorsCount: 2, ScreensCount: 2, InkType: "بلاستيزول", PrintLocation: "صدر",
        MeshCount: "77T", DryerTemp: "160°C", DesignImage: null, FilmReady: true, ScreensReady: true,
        Notes: null, SellingPricePerPiece: 120m,
        Costing: new SilkScreenCostingParams(InkCostPerKg: 350m, InkGramsPerPrint: 8m, FilmCostPerColor: 50m,
            EmulsionCostPerScreen: 70m, LaborCostPerPiece: 3.5m, ElectricityCostPerPiece: 0.5m,
            CleaningSolventsCostTotal: 150m), OrderDate: day));
    Guard("١٥) إنشاء أمر سِلك 200 × 120", jobRes.IsSuccess, jobRes.IsSuccess ? null : jobRes.Error.Message);
    var silkJobId = jobRes.Value.Id;
    var silkOrderId = await db.PrintingJobs.AsNoTracking().Where(j => j.Id == silkJobId)
        .Select(j => j.ProductionOrderId).FirstAsync();
    Check("١٥) أمر إنتاج للسِلك", "موجود", silkOrderId is null ? "مش موجود" : "موجود");

    // ١٦) صرف وإرجاع خامات: 200 × 80 = 16,000 صرف، وإرجاع 10 × 80 = 800.
    var issue = await silk.IssueMaterialsAsync(silkJobId, warehouse.Id, day, new[] { (itemId, 200m) });
    Guard("١٦) صرف 200 خام", issue.IsSuccess, issue.IsSuccess ? null : issue.Error.Message);
    Check("١٦) تكلفة سند الصرف (200 × 80)", 16000m, issue.Value.TotalCost);
    var ret = await silk.ReturnMaterialsAsync(silkJobId, warehouse.Id, day, new[] { (itemId, 10m) });
    Guard("١٦) إرجاع 10 خام", ret.IsSuccess, ret.IsSuccess ? null : ret.Error.Message);
    Check("١٦) تكلفة سند الإرجاع (10 × 80)", 800m, ret.Value.TotalCost);

    // ١٧) أجر الطباعة: 200 × ١٫٥٠ = ٣٠٠ على العامل.
    var logged = await silk.LogStageProductionAsync(silkJobId, "طباعة", 200, 200, 0,
        pieceRate: 1.5m, employeeId: pieceWorker.Id, minutesWorked: 240);
    Guard("١٧) تسجيل إنتاج الطباعة 200 × 1.50", logged.IsSuccess, logged.IsSuccess ? null : logged.Error.Message);
    var wage = await db.ProductionLogs.AsNoTracking()
        .Where(l => l.ProductionOrderId == silkOrderId).SumAsync(l => (decimal?)l.Wage) ?? 0m;
    Check("١٧) أجر مرحلة الطباعة", 300m, wage);

    // ١٨) هالك جودة: 100 + 50 = 150.
    var q = await silk.RecordQualityIssueAsync(silkJobId, day, "bleeding", 6, 3, 100m, 50m, "نزيف حبر", "تنظيف");
    Guard("١٨) مشكلة جودة (100 + 50)", q.IsSuccess, q.IsSuccess ? null : q.Error.Message);

    // ١٩) تكلفة الإغلاق: خامات 15,200 + عمالة 300 + هالك 150 = 15,650.
    var jc = await silk.JobCostAsync(silkJobId);
    if (jc is null) throw new StopCycle("١٩) تكلفة الإغلاق", "JobCostAsync رجع null");
    Check("١٩) خامات الأمر الفعلية (16,000 − 800)", 15200m, jc!.Materials);
    Check("١٩) عمالة الأمر", 300m, jc.Labour);
    Check("١٩) هالك الأمر", 150m, jc.Quality);
    Check("١٩) التكلفة الفعلية (15,200 + 300 + 150)", 15650m, jc.Actual);
    Check("١٩) سطور الإغلاق تجمع على الإجمالي", jc.Actual, jc.Materials + jc.Labour + jc.Quality + jc.Machine);
    Console.WriteLine("سطر المقدر: " + jc.Estimated.ToString("N2", inv) + " · الفرق: " + jc.Variance.ToString("N2", inv));

    // ٢٠) الإغلاق بالتكلفة الفعلية + رفض الإغلاق التاني.
    var closed = await silk.CloseWithActualCostAsync(silkJobId, "إغلاق المسار الكامل");
    Guard("٢٠) إغلاق الأمر بالتكلفة الفعلية", closed.IsSuccess, closed.IsSuccess ? null : closed.Error.Message);
    Check("٢٠) التكلفة الفعلية المحفوظة", 15650m, closed.Value.ActualCost);
    var again = await silk.CloseWithActualCostAsync(silkJobId, "محاولة تانية");
    Check("٢٠) الإغلاق التاني مرفوض", "مرفوض", again.IsFailure ? "مرفوض" : "اتقبل");

    // ٢١) فاتورة من أمر الإنتاج: 200 × 120 = 24,000 + 14% = 27,360.
    var entriesBefore = await db.JournalEntries.CountAsync();
    var silkInvoice = await sales.CreateInvoiceFromProductionOrderAsync(silkOrderId!.Value, day);
    Guard("٢١) فاتورة من أمر الإنتاج", silkInvoice.IsSuccess, silkInvoice.IsSuccess ? null : silkInvoice.Error.Message);
    Check("٢١) إجمالي فاتورة السِلك (24,000 + 14%)", 27360m, silkInvoice.Value.Total);
    Check("٢١) الفاتورة مربوطة بأمر الإنتاج", silkOrderId, silkInvoice.Value.ProductionOrderId);
    var entriesAfter = await db.JournalEntries.CountAsync();
    Check("٢١) القيد المحاسبي اتسجل", "أكبر من قبلها", entriesAfter > entriesBefore ? "أكبر من قبلها" : "زيها");
    var dup = await sales.CreateInvoiceFromProductionOrderAsync(silkOrderId.Value, day);
    Check("٢١) فاتورة تانية لنفس الأمر", "مرفوضة", dup.IsFailure ? "مرفوضة" : "اتقبلت");

    // ٢٢) التحصيل: الفاتورة تتقفل بالكامل.
    var paySilk = await sales.AddPaymentAsync(silkInvoice.Value.Id, 27360m, day, "cash", null);
    Guard("٢٢) تحصيل 27,360", paySilk.IsSuccess, paySilk.IsSuccess ? null : paySilk.Error.Message);
    var paidSilk = await db.Invoices.AsNoTracking().Where(i => i.Id == silkInvoice.Value.Id)
        .Select(i => i.PaidAmount).FirstAsync();
    Check("٢٢) المدفوع على فاتورة السِلك", 27360m, paidSilk);

    // ٢٣) المسير: أجر السِلك يوصل للعامل في مسير الشهر.
    // الأجر بيتسجل بتاريخ الأمر (بعد ما اتصلح LogStageProductionAsync) — فالمسير بيتحسب على شهر
    // الأمر نفسه، مش على شهر النهاردة.
    var wageMonth = day.ToString("yyyy-MM", inv);
    var wageLog = await db.ProductionLogs.AsNoTracking()
        .Where(l => l.ProductionOrderId == silkOrderId)
        .Select(l => new { l.EmployeeId, l.Wage, l.WorkDate }).FirstOrDefaultAsync();
    Check("٢٣) الأجر مسجّل على العامل", pieceWorker.Id, wageLog?.EmployeeId ?? -1);
    Console.WriteLine("تشخيص مسير: شهر المسير=" + wageMonth + " · تاريخ سجل الأجر=" + (wageLog?.WorkDate.ToString("yyyy-MM-dd", inv) ?? "—")
        + " · أجر=" + (wageLog?.Wage ?? 0m).ToString("N2", inv));
    var payroll = sp.GetRequiredService<PayrollService>();
    var run = await payroll.ComputeAsync(wageMonth);
    Guard("٢٣) احتساب مسير الشهر", run.IsSuccess, run.IsSuccess ? null : run.Error.Message);
    var payLine = await db.PayrollLines.AsNoTracking()
        .FirstOrDefaultAsync(l => l.PayrollRunId == run.Value.Run.Id && l.EmployeeId == pieceWorker.Id);
    Check("٢٣) سطر العامل في المسير", "موجود", payLine is null ? "مش موجود" : "موجود");
    Check("٢٣) أجر القطعة في المسير", 300m, payLine?.PieceworkAmount ?? -1m);
    Console.WriteLine("المسير: موظفين=" + run.Value.Employees + " · سجلات إنتاج مربوطة=" + run.Value.ProductionLogsLinked
        + " · صافي=" + run.Value.TotalNet.ToString("N2", inv));

    // ٢٤) التقارير: الإيراد = 2,400 (فاتورة أولى) + 24,000 (سِلك) = 26,400.
    var inc2 = await reports.IncomeStatementAsync(yearStart, day);
    Check("٢٤) الإيراد في قائمة الدخل (2,400 + 24,000)", 26400m, inc2.RevenueTotal);
    var tb2 = await accounting.TrialBalanceAsync(yearStart, day);
    Check("٢٤) ميزان المراجعة مدين = دائن", tb2.Sum(r => r.Debit), tb2.Sum(r => r.Credit));

    // ── ٢٥) سلسلة DTF: أمر → استهلاك خامات → تكلفة → مراحل → تسليم → فاتورة → تحصيل → قيد ──
    var dtf = sp.GetRequiredService<DtfService>();
    await dtf.EnsureMasterDataAsync();
    var dtfPrinters = await dtf.ListPrintersAsync();
    var dtfPresses = await dtf.ListPressProfilesAsync();
    var dtfOrderId = await dtf.CreateAsync(new DtfOrderRequest(
        CustomerId: customerId, JobName: "تيشيرتات DTF", ProductionOrderId: null,
        Mode: OperationModes.DefaultFor(Departments.Dtf), MachineOwned: true, WastePercent: 5m,
        PrinterId: dtfPrinters.FirstOrDefault()?.Id, PressProfileId: dtfPresses.FirstOrDefault()?.Id,
        QualityMode: "standard", WhiteInkMode: false, WhiteCoveragePct: null, IncludePressing: true,
        QtyRequired: 100, SellingPriceTotal: 2500m, DueDate: day.AddDays(7), Notes: null,
        Designs: new[] { new DtfDesignRequest("شعار صدر", 10m, 10m, 100, false, true) },
        ApproveImmediately: true, OrderDate: day));
    Check("٢٥) إنشاء أمر DTF (100 قطعة · 2,500)", ">0", (decimal)dtfOrderId);

    // الصرف بيروح على مخزن قسم DTF — فلازم رصيد فيه، مش في مخزن الطباعة.
    var dtfWarehouse = await db.Warehouses.FirstOrDefaultAsync(w => !w.IsDeleted && w.Kind == WarehouseKinds.Dtf);
    if (dtfWarehouse is null) throw new StopCycle("٢٥) مخزن DTF", "مخزن قسم DTF مش موجود");
    var poDtf = await inventory.CreatePurchaseOrderAsync(supplier.Id, day, day.AddDays(7), null, null, "confirmed",
        new[] { (itemId, 20m, 80m, 14m) });
    Guard("٢٥) أمر شراء خام DTF 20 × 80", poDtf.IsSuccess, poDtf.IsSuccess ? null : poDtf.Error.Message);
    var recDtf = await inventory.ReceiveAgainstPoAsync(poDtf.Value.Id, dtfWarehouse.Id, day, 0m,
        new[] { new PoReceiptLineRequest(poDtf.Value.Lines.First().Id, 20m, 20m, 0m, 80m) });
    Guard("٢٥) استلام 20 في مخزن DTF", recDtf.IsSuccess, recDtf.IsSuccess ? null : recDtf.Error.Message);

    var dtfIssue = await dtf.IssueMaterialsAsync(dtfOrderId, new[] { (itemId, 5m) }, day);
    Guard("٢٥) صرف خامات DTF (5 × 80)", dtfIssue.IsSuccess, dtfIssue.IsSuccess ? null : dtfIssue.Error.Message);
    Check("٢٥) تكلفة سند صرف DTF (5 × 80)", 400m, dtfIssue.Value);

    foreach (var stage in new[] { DtfStage.FilmPrinted, DtfStage.PowderCured, DtfStage.Pressed })
    {
        var moved = await dtf.AdvanceStageAsync(dtfOrderId, 100, 0, employeeId: pieceWorker.Id,
            pieceRate: 0.5m, minutesWorked: 60);
        Check("٢٥) مرحلة DTF: " + DtfStage.Label(stage), stage, moved);
    }

    var dtfOrder = await db.DtfOrders.AsNoTracking().FirstAsync(o => o.Id == dtfOrderId);
    Check("٢٥) إجمالي بيع أمر DTF", 2500m, dtfOrder.SellingPriceTotal);
    Check("٢٥) DTF رابح (البيع أكبر من التكلفة التقديرية)", ">0",
        RoundingPolicy.Money(dtfOrder.SellingPriceTotal - dtfOrder.EstimatedCostTotal));
    Console.WriteLine("DTF: تكلفة تقديرية=" + dtfOrder.EstimatedCostTotal.ToString("N2", inv)
        + " · تكلفة القطعة=" + dtfOrder.CostPerPiece.ToString("N2", inv)
        + " · فيلم=" + dtfOrder.FilmLengthM.ToString("N2", inv) + "م · رص=" + dtfOrder.SheetsCount);

    var dtfDelivered = await dtf.MarkDeliveredAsync(dtfOrderId);
    Guard("٢٥) تسليم أمر DTF", dtfDelivered.IsSuccess, dtfDelivered.IsSuccess ? null : dtfDelivered.Error.Message);

    var dtfEntriesBefore = await db.JournalEntries.CountAsync();
    var dtfInvoice = await sales.CreateInvoiceFromDtfAsync(dtfOrderId, day);
    Guard("٢٦) فاتورة DTF", dtfInvoice.IsSuccess, dtfInvoice.IsSuccess ? null : dtfInvoice.Error.Message);
    Check("٢٦) إجمالي فاتورة DTF (2,500 + 14%)", 2850m, dtfInvoice.Value.Total);
    Check("٢٦) الفاتورة مربوطة بأمر DTF", dtfOrderId, dtfInvoice.Value.DtfOrderId ?? -1);
    Check("٢٦) قيد فاتورة DTF اتسجل", "أكبر من قبلها",
        (await db.JournalEntries.CountAsync()) > dtfEntriesBefore ? "أكبر من قبلها" : "زيها");
    var dtfDup = await sales.CreateInvoiceFromDtfAsync(dtfOrderId, day);
    Check("٢٦) فاتورة DTF تانية", "مرفوضة", dtfDup.IsFailure ? "مرفوضة" : "اتقبلت");
    var dtfPay = await sales.AddPaymentAsync(dtfInvoice.Value.Id, 2850m, day, "cash", null);
    Guard("٢٦) تحصيل 2,850", dtfPay.IsSuccess, dtfPay.IsSuccess ? null : dtfPay.Error.Message);
    Check("٢٦) المدفوع على فاتورة DTF", 2850m,
        await db.Invoices.AsNoTracking().Where(i => i.Id == dtfInvoice.Value.Id).Select(i => i.PaidAmount).FirstAsync());

    // ── ٢٧) سلسلة السبليميشن: أمر → تكلفة → مراحل → فاتورة → تحصيل → قيد ──
    var sub = sp.GetRequiredService<SublimationService>();
    var subRes = await sub.CreateAsync(new SublimationOrderRequest(
        CustomerId: customerId, FabricMetres: 100m, RollWidthCm: 150m, SalePricePerMetre: 100m,
        OrderDate: day, DueDate: day.AddDays(7), DesignName: "تصميم سبليميشن"));
    Guard("٢٧) إنشاء أمر سبليميشن (100 متر × 100)", subRes.IsSuccess, subRes.IsSuccess ? null : subRes.Error.Message);
    var subOrderId = subRes.Value.Id;

    var subCost = await sub.SaveCostAsync(subOrderId, new SublimationCostRequest(
        PaperPricePerSqm: 25m, PaperWidthCm: 160m, InkMlPerSqm: 12m, InkPricePerLitre: 900m,
        ProtectivePaperPricePerSqm: 4m, ElectricityCostPerMetre: 3m, LabourCostPerMetre: 6m,
        CuttingPrepCostPerMetre: 1m, MaintenanceCostPerMetre: 0.5m, RentCostPerMetre: 1m,
        DepreciationCostPerMetre: 0.5m, OutsourceCostPerMetre: 0m));
    Guard("٢٧) تكلفة السبليميشن", subCost.IsSuccess, subCost.IsSuccess ? null : subCost.Error.Message);

    var subOrder = await db.SublimationOrders.AsNoTracking().FirstAsync(o => o.Id == subOrderId);
    Check("٢٧) إيراد أمر السبليميشن (100 × 100)", 10000m, subOrder.Revenue);
    Check("٢٧) السبليميشن رابح (الإيراد أكبر من التكلفة)", ">0", RoundingPolicy.Money(subOrder.Revenue - subOrder.TotalCost));
    Console.WriteLine("سبليميشن: تكلفة كلية=" + subOrder.TotalCost.ToString("N2", inv)
        + " · تكلفة المتر=" + subOrder.CostPerMetre.ToString("N2", inv));

    foreach (var stage in new[] { SublimationStatus.Printing, SublimationStatus.Pressing, SublimationStatus.Finishing, SublimationStatus.Completed })
    {
        var moved = await sub.MoveStageAsync(subOrderId, stage, 100m, 0m, pieceWorker.Id, 60m, 0m);
        Guard("٢٧) مرحلة سبليميشن: " + stage, moved.IsSuccess, moved.IsSuccess ? null : moved.Error.Message);
    }

    var subEntriesBefore = await db.JournalEntries.CountAsync();
    var subInvoice = await sales.CreateInvoiceFromSublimationAsync(subOrderId, day);
    Guard("٢٨) فاتورة السبليميشن", subInvoice.IsSuccess, subInvoice.IsSuccess ? null : subInvoice.Error.Message);
    Check("٢٨) إجمالي فاتورة السبليميشن (10,000 + 14%)", 11400m, subInvoice.Value.Total);
    Check("٢٨) الفاتورة مربوطة بأمر السبليميشن", subOrderId, subInvoice.Value.SublimationOrderId ?? -1);
    Check("٢٨) قيد فاتورة السبليميشن اتسجل", "أكبر من قبلها",
        (await db.JournalEntries.CountAsync()) > subEntriesBefore ? "أكبر من قبلها" : "زيها");
    var subDup = await sales.CreateInvoiceFromSublimationAsync(subOrderId, day);
    Check("٢٨) فاتورة سبليميشن تانية", "مرفوضة", subDup.IsFailure ? "مرفوضة" : "اتقبلت");
    var subPay = await sales.AddPaymentAsync(subInvoice.Value.Id, 11400m, day, "cash", null);
    Guard("٢٨) تحصيل 11,400", subPay.IsSuccess, subPay.IsSuccess ? null : subPay.Error.Message);

    // ── ٣٠) سيناريو خاسر: نفس مسار السبليميشن بس البيع ٤٠/متر والتكلفة ٧٤٫٢٠ ──
    // الأمر الخاسر مش عيب — ده شغل حقيقي في مطبعة. اللي مطلوب إن الأرقام تقول الحقيقة،
    // والهامش يطلع سالب ومتعرض كسالب، مش صفر ولا null ولا شرطة.
    var lossRes = await sub.CreateAsync(new SublimationOrderRequest(
        CustomerId: customerId, FabricMetres: 100m, RollWidthCm: 150m, SalePricePerMetre: 40m,
        OrderDate: day, DueDate: day.AddDays(7), DesignName: "أمر خاسر"));
    Guard("٣٠) إنشاء أمر سبليميشن خاسر (100 متر × 40)", lossRes.IsSuccess,
        lossRes.IsSuccess ? null : lossRes.Error.Message);
    var lossId = lossRes.Value.Id;

    var lossCost = await sub.SaveCostAsync(lossId, new SublimationCostRequest(
        PaperPricePerSqm: 25m, PaperWidthCm: 160m, InkMlPerSqm: 12m, InkPricePerLitre: 900m,
        ProtectivePaperPricePerSqm: 4m, ElectricityCostPerMetre: 3m, LabourCostPerMetre: 6m,
        CuttingPrepCostPerMetre: 1m, MaintenanceCostPerMetre: 0.5m, RentCostPerMetre: 1m,
        DepreciationCostPerMetre: 0.5m, OutsourceCostPerMetre: 0m));
    Guard("٣٠) تكلفة الأمر الخاسر", lossCost.IsSuccess, lossCost.IsSuccess ? null : lossCost.Error.Message);

    var lossOrder = await db.SublimationOrders.AsNoTracking().FirstAsync(o => o.Id == lossId);
    Check("٣٠) إيراد الأمر الخاسر (100 × 40)", 4000m, lossOrder.Revenue);
    Check("٣٠) تكلفة الأمر الخاسر", 7420m, lossOrder.TotalCost);
    Check("٣٠) خسارة الأمر (4,000 − 7,420)", -3420m, lossOrder.Profit);
    Check("٣٠) الهامش المخزّن سالب (مش صفر)", "-85.50", lossOrder.MarginPct.ToString("N2", inv));

    var lossDetail = await sub.LoadAsync(lossId);
    if (lossDetail is null) throw new StopCycle("٣٠) تفاصيل الأمر الخاسر", "LoadAsync رجع null");
    Check("٣٠) الهامش في شاشة الأمر سالب", "-85.50", lossDetail.MarginPct is null
        ? "null" : lossDetail.MarginPct.Value.ToString("N2", inv));

    var lossInvoice = await sales.CreateInvoiceFromSublimationAsync(lossId, day);
    Guard("٣٠) فاتورة الأمر الخاسر", lossInvoice.IsSuccess, lossInvoice.IsSuccess ? null : lossInvoice.Error.Message);
    Check("٣٠) إجمالي فاتورة الأمر الخاسر (4,000 + 14%)", 4560m, lossInvoice.Value.Total);
    var lossPay = await sales.AddPaymentAsync(lossInvoice.Value.Id, 4560m, day, "cash", null);
    Guard("٣٠) تحصيل 4,560 للأمر الخاسر", lossPay.IsSuccess, lossPay.IsSuccess ? null : lossPay.Error.Message);
    Console.WriteLine("الخاسر: إيراد=" + lossOrder.Revenue.ToString("N2", inv)
        + " · تكلفة=" + lossOrder.TotalCost.ToString("N2", inv)
        + " · خسارة=" + lossOrder.Profit.ToString("N2", inv)
        + " · هامش=" + lossOrder.MarginPct.ToString("N2", inv) + "%");

    // ٣١) التقارير بعد كل السلاسل: الإيراد = 2,400 + 24,000 + 2,500 + 10,000 + 4,000 = 42,900.
    var inc3 = await reports.IncomeStatementAsync(yearStart, day);
    Check("٣١) الإيراد بعد كل السلاسل", 42900m, inc3.RevenueTotal);
    var tb3 = await accounting.TrialBalanceAsync(yearStart, day);
    Check("٣١) ميزان المراجعة مدين = دائن", tb3.Sum(r => r.Debit), tb3.Sum(r => r.Credit));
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
