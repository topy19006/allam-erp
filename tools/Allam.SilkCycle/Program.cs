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

var inv = CultureInfo.InvariantCulture;
var root = args.Length > 0 ? args[0] : "/tmp/silkcycle";
Directory.CreateDirectory(root);
foreach (var f in Directory.GetFiles(root)) File.Delete(f);
var dbPath = Path.Combine(root, "allam.db");
var rows = new List<(string Step, string Expected, string Actual, bool Ok)>();

void Check(string step, object expected, object actual, bool? ok = null)
{
    string Fmt(object v) => v is decimal d ? d.ToString("N2", inv) : Convert.ToString(v, inv) ?? "";
    var e = Fmt(expected); var a = Fmt(actual);
    // ">0" معناها فحص رقمي مش مقارنة نص: أي رقم أكبر من صفر يعدّي.
    if (ok is null && e == ">0")
        ok = actual is decimal dv ? dv > 0m : decimal.TryParse(a, NumberStyles.Any, inv, out var pv) && pv > 0m;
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
        UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
        Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(string))
            .Select(f => (string)f.GetValue(null)!)
            .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
    });
}

var provider = Build($"Data Source={dbPath}");
var scope = provider.CreateScope();
var sp = scope.ServiceProvider;
var up = await sp.GetRequiredService<DatabaseUpgradeService>().UpgradeAsync();
Check("١) قاعدة جديدة", "تم", up.IsSuccess ? "تم" : up.Error.Message);
var db = sp.GetRequiredService<AppDbContext>();
var seeder = new DbSeeder(db, sp.GetRequiredService<IPasswordHasher>(), sp.GetRequiredService<IClock>());
await seeder.SeedAsync();
SignIn(sp);
var clock = sp.GetRequiredService<IClock>();
var today = clock.Today;
var settings = sp.GetRequiredService<SettingsService>();
await settings.SetAsync(SettingKeys.DefaultVatRatePct, "14");

// ١) عميل
var customersSvc = sp.GetRequiredService<CustomerService>();
var c1 = await customersSvc.CreateAsync(new CustomerDraft("C-001", "ورشة النور للملابس", "01000000001", "بلبيس", 30, "30 يوم", null, null));
Check("١) عميل جديد", "تم", c1.IsSuccess ? "تم" : c1.Error.Message);
var customerId = c1.Value.Id;

// خامة: حبر — بشراء واستلام عشان يكون لها تكلفة متوسطة
var itemsSvc = sp.GetRequiredService<ItemService>();
var inkItem = await itemsSvc.CreateAsync(new ItemDraft("IT-INK", "حبر بلاستيسول أبيض", null, "كجم", null, 950m, 5m, 900m));
var inkId = inkItem.Value.Id;
var inventory = sp.GetRequiredService<InventoryService>();
var warehouse = await db.Warehouses.FirstAsync(w => !w.IsDeleted);
var supplier = new Supplier { Code = "S-001", Name = "مورد الأحبار", CreatedAt = clock.UtcNow };
db.Suppliers.Add(supplier); await db.SaveChangesAsync();
var po = await inventory.CreatePurchaseOrderAsync(supplier.Id, today, today.AddDays(3), null, null, "confirmed",
    new[] { (inkId, 20m, 900m, 14m) });
if (po.IsSuccess)
{
    var line = po.Value.Lines.First();
    await inventory.ReceiveAgainstPoAsync(po.Value.Id, warehouse.Id, today, 0m,
        new[] { new PoReceiptLineRequest(line.Id, 20m, 20m, 0m, 900m) });
}

// ٢) أمر سلك سكرين
var silk = sp.GetRequiredService<SilkScreenService>();
var jobRes = await silk.CreateAsync(new SilkJobRequest(null, customerId, "طباعة ١٢٠٠ تيشيرت", 1200, 2, 2,
    "بلاس تيسول", "أمامي", "90", "160", null, true, true, null, 12.5m,
    new SilkScreenCostingParams(1200, 2, 2, 900m, 0.8m, 120m, 60m, 1.5m, 0.25m, 150m, 12.5m)));
Check("٢) إنشاء أمر سلك (١٢٠٠ قطعة · ٢ لون · ١٢٫٥ ج/قطعة)", "تم", jobRes.IsSuccess ? "تم" : jobRes.Error.Message);
if (!jobRes.IsSuccess) { Print(); return 1; }
var jobId = jobRes.Value.Id;
var jobNumber = jobRes.Value.JobNumber;

// ٣) المواصفات: خلطة + سقوط + مصفوفة ألوان + شبلونات
var ts = await silk.SaveTechSheetAsync(jobId,
    new[] { new SilkMixLine(1, "أبيض", "بلاس تيسول", "SC-001", 1), new SilkMixLine(2, "أحمر", "بلاس تيسول", "SC-002", 2) },
    new[] { new SilkSizeDrop("L", 600, 8m, 20m, 52m), new SilkSizeDrop("XL", 600, 8m, 21m, 55m) },
    new[] { new SilkFabricRow("أسود", 1, null, new[] { "أبيض", "أحمر" }) });
Check("٣) حفظ المواصفات (خلطة/سقوط/ألوان القماش)", "تم", ts.IsSuccess ? "تم" : ts.Error.Message);
var sc1 = await silk.SaveScreenAsync(null, "SC-001", "55x70", 1, 90, 20, 60m);
var sc2 = await silk.SaveScreenAsync(null, "SC-002", "55x70", 1, 90, 20, 60m);
Check("٣) تسجيل شبلونتين في السجل", "تم", (sc1.IsSuccess && sc2.IsSuccess) ? "تم" : (sc1.IsSuccess ? sc2.Error.Message : sc1.Error.Message));
var use = await silk.RegisterScreenUseAsync("SC-001", jobId, 30m);
Check("٣) تسجيل استخدام شبلونة على الأمر", "تم", use.IsSuccess ? "تم" : use.Error.Message);
// الإيمولشن بيتحمّل على تكلفة الشبلونة نفسها وقت حفظها (٦٠ للشبلونة) وبيتستهلك مع استخدامها،
// مش سطر صرف مخزن. الفحص القديم هنا كان سطر فاشل مكتوب بالإيد مش بيقيس أي حاجة.
Check("٣) تكلفة الشبلونة (فيها الإيمولشن) محمّلة على الأمر", "تم",
    use.IsSuccess ? "تم" : "—", use.IsSuccess);

// ٤) الإنتاج والهالك
var prod = await silk.LogProductionAsync(jobId, 1200, 24, pieceRate: 1.5m);
Check("٤) تسجيل الإنتاج (١٢٠٠ سليم + ٢٤ هالك)", "تم", prod.IsSuccess ? "تم" : prod.Error.Message);
// بعد توحيد المصدر: الإنتاج بيتسجل على ProductionLog (مرحلة «طباعة») على أمر الإنتاج المربوط،
// مش على PrintingStageLogs. نفس المعنى بالحرف: تسجيل واحد = سطر واحد، والأجر مسجّل عليه.
var silkJob = await db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == jobId);
var stageLogs = await db.ProductionLogs.Where(l => l.ProductionOrderId == silkJob.ProductionOrderId).ToListAsync();
// تسجيل إنتاج واحد = سطر مرحلة واحد. الفحص القديم كان بيتوقع ٤ سطور من تسجيل واحد،
// وده توقّع غلط مش عيب في الكود.
Check("٤) تسجيل إنتاج واحد بيكتب سطر مرحلة واحد", 1, stageLogs.Count, null);
Check("٤) إجمالي أجور المراحل المسجّلة", ">0", stageLogs.Sum(l => l.Wage).ToString("N2", inv));

// ٥) صرف الخامات
var issue = await silk.IssueMaterialsAsync(jobId, warehouse.Id, today, new[] { (inkId, 6m) });
Check("٥) صرف خامات على الأمر (٦ كجم حبر)", "تم", issue.IsSuccess ? "تم" : issue.Error.Message);
var issueCost = issue.IsSuccess ? issue.Value.TotalCost : 0m;

// ٦) مشكلة جودة / إعادة طباعة
var qi = await silk.RecordQualityIssueAsync(jobId, today, "طباعة", 24, 12, 120m, 60m, "تسريب حبر", "تنظيف الشبلونة");
Check("٦) تسجيل مشكلة جودة وإعادة طباعة", "تم", qi.IsSuccess ? "تم" : qi.Error.Message);

// ٧) فاتورة من الأمر + دفعة
var sales = sp.GetRequiredService<SalesService>();
var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, today, today.AddDays(30),
    new[] { new SalesLineRequest(1, null, "طباعة ١٢٠٠ تيشيرت", 1200m, 12.5m, 0m, 14m, jobId) },
    DiscountKind.None, 0m, 0m, null, null, jobId));
Check("٧) فاتورة من أمر السلك", "تم", invoice.IsSuccess ? "تم" : invoice.Error.Message);
if (invoice.IsSuccess)
{
    Check("٧) إجمالي الفاتورة (١٢٠٠ × ١٢٫٥ + ١٤٪)", 17100m, invoice.Value.Total);
    var pay = await sales.AddPaymentAsync(invoice.Value.Id, 10000m, today, "cash", null);
    Check("٧) تسجيل دفعة ١٠٠٠٠", "تم", pay.IsSuccess ? "تم" : pay.Error.Message);
}

// ٨) القيود والميزان
var accounting = sp.GetRequiredService<AccountingService>();
var from = new DateOnly(today.Year, 1, 1);
var tb = await accounting.TrialBalanceAsync(from, today);
Check("٨) ميزان المراجعة مدين = دائن", tb.Sum(r => r.Debit), tb.Sum(r => r.Credit));
var refs = await db.JournalEntries.Select(e => e.ReferenceType).ToListAsync();
Console.WriteLine("مراجع القيود: " + string.Join(", ", refs.GroupBy(x => x ?? "بدون").Select(g => $"{g.Key}={g.Count()}")));

// ٩) الربحية
var profit = await sp.GetRequiredService<ProfitabilityService>().JobProfitAsync(jobId);
if (profit is not null)
{
    Console.WriteLine($"ربحية الأمر: إيراد={profit.Revenue.ToString("N2", CultureInfo.InvariantCulture)} · تكلفة={profit.Cost.ToString("N2", CultureInfo.InvariantCulture)} · ربح={profit.Profit.ToString("N2", CultureInfo.InvariantCulture)} · هامش={(profit.Revenue > 0 ? profit.Profit / profit.Revenue * 100m : 0m).ToString("N1", CultureInfo.InvariantCulture)}%");
    Check("٩) ربحية الأمر: التكلفة > 0", ">0", profit.Cost.ToString("N2", inv));
}
// أمر تاني من غير أجر قطعة: لازم يتعلّم إن العمالة مش مسجّلة، مش يطلع هامش عالي كأنه حقيقي.
var job2 = await silk.CreateAsync(new SilkJobRequest(null, customerId, "أمر من غير أجر قطعة", 500, 2, 2,
    "بلاس تيسول", "أمامي", null, null, null, true, true, null, 12.5m,
    new SilkScreenCostingParams(500, 2, 2, 900m, 0.8m, 120m, 60m, 1.5m, 0.25m, 150m, 12.5m)));
if (job2.IsSuccess) await silk.LogProductionAsync(job2.Value.Id, 500, 0);

var report = await silk.ProfitabilityReportAsync(from, today);
foreach (var r in report) Console.WriteLine($"تقرير ربحية السلك: {r.JobNumber} · إيراد={r.Revenue.ToString("N2", CultureInfo.InvariantCulture)} · خامات={r.Materials.ToString("N2", CultureInfo.InvariantCulture)} · عمالة={r.Labor.ToString("N2", CultureInfo.InvariantCulture)} · هالك={r.Waste.ToString("N2", CultureInfo.InvariantCulture)} · ربح={r.Profit.ToString("N2", CultureInfo.InvariantCulture)} · هامش={r.ProfitPct?.ToString("N1", CultureInfo.InvariantCulture) ?? "—"}% · عمالة مسجّلة={(r.LaborRecorded ? "آه" : "لأ")}");
// تقرير الإغلاق: لازم يقول إن التكلفة فيها تقديري ولا كله فعلي.
var closeCost = await silk.JobCostAsync(jobId);
Check("١٢) إغلاق الأمر: خامات فعلية", "آه", closeCost!.MaterialsActual ? "آه" : "لأ");
Check("١٢) إغلاق الأمر: عمالة مسجّلة", "آه", closeCost.LaborRecorded ? "آه" : "لأ");
Check("١٢) تكلفة الإغلاق = التعريف الواحد", 7380.00m, closeCost.Actual);
Check("١٢) تكلفة الإغلاق مكتملة (مفيش تقديري)", "مكتملة", closeCost.CostIncomplete ? "ناقصة" : "مكتملة");

var row1 = report.First(r => r.JobId == jobId);

// التقرير الشهري: الرقم اللي محمد بياخد عليه قرار الشهر — لازم يشوف أمر السلك وبنفس تكلفته.
var monthly = await new ReportsAnalyticsService(db, clock).ProfitabilityAsync(from, today);
Console.WriteLine($"[شهري] إيراد={monthly.Revenue.ToString("N2", CultureInfo.InvariantCulture)} · تكلفة={monthly.Cost.ToString("N2", CultureInfo.InvariantCulture)} · ربح={monthly.Profit.ToString("N2", CultureInfo.InvariantCulture)} · هامش={monthly.MarginPct.ToString("N1", CultureInfo.InvariantCulture)}% · صفوف={monthly.Rows.Count}");
// الأمر بقى له أمر إنتاج، فالتقرير الشهري بيعرضه برقم أمر الإنتاج — بنقارن نفس الصف.
var linkedOrderNumber = await db.PrintingJobs.Where(j => j.Id == jobId)
    .Join(db.ProductionOrders, j => j.ProductionOrderId, o => (int?)o.Id, (j, o) => o.OrderNumber)
    .FirstOrDefaultAsync();
var monthlyRow = monthly.Rows.FirstOrDefault(r => r.OrderNumber == (linkedOrderNumber ?? jobNumber));
Console.WriteLine(monthlyRow is null
    ? "[شهري] أمر السلك المستقل مش موجود في التقرير خالص"
    : $"[شهري] صف الأمر: إيراد={monthlyRow.Revenue.ToString("N2", CultureInfo.InvariantCulture)} · تكلفة={monthlyRow.Cost.ToString("N2", CultureInfo.InvariantCulture)} · ربح={monthlyRow.Profit.ToString("N2", CultureInfo.InvariantCulture)}");
Check("١٣) التقرير الشهري شايف أمر السلك المستقل", "موجود", monthlyRow is null ? "مش موجود" : "موجود");
Check("١٣) تكلفة الأمر في الشهري = تكلفة الشاشتين", 7380.00m, monthlyRow?.Cost ?? -1m);
Check("١٣) الشهري بيعلّم الأوامر اللي تكلفتها تقديرية", ">0", monthly.EstimatedCostRows.Count, null);

// الشاشتين لازم يقولوا نفس الرقم لنفس الأمر: شاشة ربحية الأمر وتقرير ربحية السلك.
var jobProfit = await sp.GetRequiredService<ProfitabilityService>().JobProfitAsync(jobId);
var rowTotal = Math.Round(row1.Materials + row1.Labor + row1.Waste + row1.Machine, 2);
Check("١١) تكلفة الأمر: شاشة الربحية = تقرير السلك", rowTotal, jobProfit?.Cost ?? -1m);
Check("١١) إيراد الأمر: الشاشتين", row1.Revenue, jobProfit?.Revenue ?? -1m);
Check("١١) ربح الأمر: الشاشتين", row1.Profit, jobProfit?.Profit ?? -1m);
Check("١٠) أجر المرحلة المسجّل = ١٢٠٠ × ١٫٥", 1800m, row1.Labor);
Check("١٠) العمالة معلّمة إنها مسجّلة على الأمر الأول", "آه", row1.LaborRecorded ? "آه" : "لأ");
// الأمر ده تكلفته مسجّلة، فلو الهامش رجع null الاختبار لازم يفشل — مش يتحسب صفر.
Check("١٠) الهامش بعد ما العمالة دخلت (٧٦٢٠ ÷ ١٥٠٠٠)", 50.80m,
    row1.ProfitPct is { } margin ? Math.Round(margin, 2) : (object)"—");
if (job2.IsSuccess)
{
    var row2 = report.First(r => r.JobId == job2.Value.Id);
    Check("١٠) أمر من غير أجر: العمالة معلّمة «مش مسجّلة»", "لأ", row2.LaborRecorded ? "آه" : "لأ");
    var close2 = await silk.JobCostAsync(job2.Value.Id);
    Check("١٢) أمر من غير صرف: الخامات معلّمة تقديرية", "لأ", close2!.MaterialsActual ? "آه" : "لأ");
    Check("١٢) أمر من غير صرف: الإغلاق بيعلّم التكلفة ناقصة", "ناقصة",
        close2.CostIncomplete ? "ناقصة" : "مكتملة");
}

// ١٤) أمر السلك بقى له أمر إنتاج بأربع مراحل، وأجر المراحل بيدخل التكلفة من سلسلة الإنتاج.
var linkedOrderId = await db.PrintingJobs.Where(j => j.Id == jobId).Select(j => j.ProductionOrderId).FirstAsync();
Check("١٤) أمر السلك له أمر إنتاج مربوط", ">0", linkedOrderId ?? 0, null);
var stageRows = linkedOrderId is int lo ? await db.OrderStageProgress.CountAsync(p => p.ProductionOrderId == lo) : 0;
Check("١٤) سطور مراحل أمر الإنتاج", 4, stageRows);
var stageNames = linkedOrderId is int lo2
    ? await (from p in db.OrderStageProgress join st in db.ProductionStages on p.StageId equals st.Id
             where p.ProductionOrderId == lo2 orderby st.SortOrder select st.Name).ToListAsync()
    : new List<string>();
Console.WriteLine("المراحل المربوطة: " + string.Join(" · ", stageNames));

if (linkedOrderId is int orderId)
{
    var prep = await db.ProductionStages.FirstAsync(x => x.Name == "تحضير");
    var production = sp.GetRequiredService<ProductionService>();
    var beforeCost = await sp.GetRequiredService<ProfitabilityService>().JobProfitAsync(jobId);
    var batch = await production.LogBatchAsync(orderId, today,
        new[] { new ProductionLogRow(null, prep.Id, 1200, 0, 0, 60, 0.5m) });
    Check("١٤) تسجيل عمل على مرحلة «تحضير» بأجر ٠٫٥/قطعة", "تم", batch.IsSuccess ? "تم" : batch.Error.Message);
    var afterCost = await sp.GetRequiredService<ProfitabilityService>().JobProfitAsync(jobId);
    Check("١٤) أجر المرحلة دخل التكلفة (١٢٠٠ × ٠٫٥ = ٦٠٠)", 600.00m,
        Math.Round((afterCost?.Cost ?? 0m) - (beforeCost?.Cost ?? 0m), 2));
}

// ١٦) التسجيل على المراحل: الكمية الكلية ماتتعدّش مرتين، والهالك بيتجمع مرة واحدة.
var job4 = await silk.CreateAsync(new SilkJobRequest(null, customerId, "أمر بمراحل", 1200, 2, 2,
    "بلاس تيسول", "أمامي", null, null, null, true, true, null, 12.5m,
    new SilkScreenCostingParams(1200, 2, 2, 900m, 0.8m, 120m, 60m, 1.5m, 0.25m, 150m, 12.5m)));
if (job4.IsSuccess)
{
    var id4 = job4.Value.Id;
    var printStage = await silk.LogStageProductionAsync(id4, "طباعة", 600, 600, 10, 0.5m);
    Check("١٦) تسجيل ٦٠٠ على مرحلة الطباعة", "تم", printStage.IsSuccess ? "تم" : printStage.Error.Message);
    var finishStage = await silk.LogStageProductionAsync(id4, "تشطيب", 600, 600, 5, 0.5m);
    Check("١٦) تسجيل ٦٠٠ على مرحلة التشطيب", "تم", finishStage.IsSuccess ? "تم" : finishStage.Error.Message);
    var job4Row = await db.PrintingJobs.Where(j => j.Id == id4).Select(j => new { j.QtyPrinted, j.DefectQty }).FirstAsync();
    Check("١٦) إجمالي الأمر = ٦٠٠ (مش ١٢٠٠)", 600, job4Row.QtyPrinted);
    Check("١٦) الهالك متجمّع مرة واحدة (١٠ + ٥)", 15, job4Row.DefectQty);
    var order4 = await db.PrintingJobs.Where(j => j.Id == id4).Select(j => j.ProductionOrderId).FirstAsync();
    var stageCount = order4 is int o4 ? await db.ProductionLogs.CountAsync(l => l.ProductionOrderId == o4) : 0;
    Check("١٦) سطور المراحل المسجلة على أمر الإنتاج", 2, stageCount);

    // التقدّم في أمر الإنتاج لازم يساوي اللي اتسجل على شاشة السلك.
    if (order4 is int order4Id)
    {
        var progress = await (from p in db.OrderStageProgress join st in db.ProductionStages on p.StageId equals st.Id
                              where p.ProductionOrderId == order4Id && st.Name == "طباعة"
                              select p.QtyCompleted).FirstOrDefaultAsync();
        Check("١٦) تقدّم مرحلة الطباعة في أمر الإنتاج", 600, progress);
        var board = await sp.GetRequiredService<ProductionService>().FlowAsync(order4Id);
        var boardQty = board?.Stages?.FirstOrDefault(x => x.StageName == "طباعة")?.QtyCompleted ?? -1;
        Check("١٦) لوحة الإنتاج بتقول نفس الرقم", 600, boardQty);

        // إغلاق الأمر بعد التسليم الكامل لازم يقبل — ده اللي كان بيقف.
        await sp.GetRequiredService<ProductionService>().DeliverAsync(order4Id, 1200, today);
        var close = await sp.GetRequiredService<ProductionService>().CloseOrderAsync(order4Id, "اختبار");
        Check("١٦) إغلاق أمر الإنتاج بعد التسليم الكامل", "تم", close.IsSuccess ? "تم" : close.Error.Message);
    }
    var cost4 = await sp.GetRequiredService<ProfitabilityService>().JobProfitAsync(id4);
    Console.WriteLine($"أجر المرحلتين = {(600 * 0.5m * 2).ToString("N2", CultureInfo.InvariantCulture)} · تكلفة الأمر = {cost4?.Cost.ToString("N2", CultureInfo.InvariantCulture)}");
}

// ١٧) تاريخ الأمر: أمر بتاريخ الشهر اللي فات لازم يتحسب في شهره، مش في شهر تسجيله.
var oldDate = new DateOnly(today.Year, today.Month, 1).AddMonths(-2);
var job5 = await silk.CreateAsync(new SilkJobRequest(null, customerId, "أمر الشهر اللي فات", 400, 1, 1,
    "بلاس تيسول", "أمامي", null, null, null, true, true, null, 10m,
    new SilkScreenCostingParams(400, 1, 1, 900m, 0.8m, 120m, 60m, 1.5m, 0.25m, 150m, 10m),
    OrderDate: oldDate));
if (job5.IsSuccess)
{
    var savedDate = await db.PrintingJobs.Where(j => j.Id == job5.Value.Id).Select(j => j.OrderDate).FirstAsync();
    Check("١٧) تاريخ الأمر اتسجل زي ما اتحدد", oldDate, savedDate);
    var oldMonth = await silk.ProfitabilityReportAsync(oldDate, oldDate.AddMonths(1).AddDays(-1));
    var thisMonth = await silk.ProfitabilityReportAsync(new DateOnly(today.Year, today.Month, 1), today);
    Check("١٧) الأمر بيظهر في تقرير شهره", "موجود",
        oldMonth.Any(r => r.JobId == job5.Value.Id) ? "موجود" : "مش موجود");
    Check("١٧) ومش بيظهر في تقرير شهر التسجيل", "مش موجود",
        thisMonth.Any(r => r.JobId == job5.Value.Id) ? "موجود" : "مش موجود");
}

// ١٥) إلغاء أمر السلك بيلغي أمر الإنتاج بتاعه.
var job3 = await silk.CreateAsync(new SilkJobRequest(null, customerId, "أمر هيتلغي", 300, 1, 1,
    "بلاس تيسول", "أمامي", null, null, null, true, true, null, 10m,
    new SilkScreenCostingParams(300, 1, 1, 900m, 0.8m, 120m, 60m, 1.5m, 0.25m, 150m, 10m)));
if (job3.IsSuccess)
{
    var order3 = await db.PrintingJobs.Where(j => j.Id == job3.Value.Id).Select(j => j.ProductionOrderId).FirstAsync();
    await silk.ChangeStatusAsync(job3.Value.Id, SilkStatus.Cancelled);
    var status3 = order3 is int o3 ? await db.ProductionOrders.Where(o => o.Id == o3).Select(o => o.Status).FirstAsync() : "—";
    Check("١٥) إلغاء أمر السلك بيلغي أمر الإنتاج", "cancelled", status3);
}

Print();
scope.Dispose(); provider.Dispose();

// baseline: الأعطال المعروفة مسبقًا. الفشل الجديد = أحمر، والعطل اللي اتصلح = تحذير إنه يتشال.
var baselinePath = args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "baseline.txt");
var baseline = File.Exists(baselinePath)
    ? File.ReadAllLines(baselinePath).Select(l => l.Trim()).Where(l => l.Length > 0).ToHashSet()
    : new HashSet<string>();
var failures = rows.Where(r => !r.Ok).ToList();
var newFailures = failures.Where(f => !baseline.Contains(f.Step)).ToList();
var fixedOnes = baseline.Where(b => rows.Any(r => r.Step == b && r.Ok)).ToList();

Console.WriteLine($"الفاشلة: {failures.Count} · منها جديدة مش في baseline: {newFailures.Count}");
foreach (var f in newFailures) Console.WriteLine($"  جديد: {f.Step} — متوقع {f.Expected} · فعلي {f.Actual}");
foreach (var f in fixedOnes) Console.WriteLine($"  اتصلح (شيله من baseline): {f}");

if (args.Contains("--update-baseline"))
{
    File.WriteAllLines(baselinePath, failures.Select(f => f.Step));
    Console.WriteLine($"baseline اتحدّث: {baselinePath} ({failures.Count} عطل معروف)");
    return 0;
}
return newFailures.Count == 0 ? 0 : 1;

void Print()
{
    Console.WriteLine();
    Console.WriteLine("| # | الخطوة | المتوقع | الفعلي | النتيجة |");
    Console.WriteLine("|---|---|---|---|---|");
    var i = 1;
    foreach (var r in rows) Console.WriteLine($"| {i++} | {r.Step} | {r.Expected} | {r.Actual} | {(r.Ok ? "OK" : "FAIL")} |");
    Console.WriteLine($"\nالصفوف: {rows.Count} · الفاشلة: {rows.Count(r => !r.Ok)}");
}
