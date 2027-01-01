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
var root = args.Length > 0 ? args[0] : "/tmp/dtfcycle";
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

static decimal Num(object? o, params string[] names)
{
    if (o is null) return 0m;
    var t = o.GetType();
    foreach (var n in names)
    {
        var p = t.GetProperty(n);
        if (p is not null && p.PropertyType == typeof(decimal)) return (decimal)(p.GetValue(o) ?? 0m);
    }
    return 0m;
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
await new DbSeeder(db, sp.GetRequiredService<IPasswordHasher>(), sp.GetRequiredService<IClock>()).SeedAsync();
SignIn(sp);
var clock = sp.GetRequiredService<IClock>();
var today = clock.Today;
await sp.GetRequiredService<SettingsService>().SetAsync(SettingKeys.DefaultVatRatePct, "14");

var c = await sp.GetRequiredService<CustomerService>()
    .CreateAsync(new CustomerDraft("C-001", "ورشة النور للملابس", "01000000001", "بلبيس", 30, "30 يوم", null, null));
var customerId = c.Value.Id;
var printer = await db.DtfPrinters.FirstAsync();
var film = await db.DtfConsumables.FirstAsync(x => x.Kind == DtfConsumableKind.Film);
var dtf = sp.GetRequiredService<DtfService>();

int orderId = 0;
string createErr = "";
try
{
    orderId = await dtf.CreateAsync(new DtfOrderRequest(customerId, "طباعة DTF ١٠٠ تيشيرت", null,
        OperationMode.PrintForOthers, false, 3m, printer.Id, null, DtfQualityMode.Normal, false, null, true,
        100, 2500m, today.AddDays(3), null,
        new[] { new DtfDesignRequest("لوجو أمامي", 25m, 30m, 100, true, true) }));
}
catch (Exception ex) { createErr = ex.Message; }
Check("٢) إنشاء أمر DTF (١٠٠ قطعة · ٢٥٠٠ ج)", "تم", orderId > 0 ? "تم" : createErr);

if (orderId > 0)
{
    try { await dtf.ApproveDesignAsync(orderId); Check("٣) اعتماد التصميم", "تم", "تم"); }
    catch (Exception ex) { Check("٣) اعتماد التصميم", "تم", ex.Message); }

    var stages = new[] { "film", "powder", "pressed" };
    var moved = 0; var moveErr = "";
    foreach (var s in stages)
    {
        try { await dtf.AdvanceStageAsync(orderId, s == "pressed" ? 100 : null, s == "pressed" ? 2 : null); moved++; }
        catch (Exception ex) { moveErr = ex.Message; break; }
    }
    Check("٤) تحريك الأمر على المراحل (فيلم → بودرة → كبس)", 3, moved, null);
    if (moveErr.Length > 0) Console.WriteLine("خطأ تحريك المرحلة: " + moveErr);

    var detail = await dtf.GetAsync(orderId);
    var order = detail!.Order;
    Console.WriteLine($"الأمر: {order.OrderNumber} · المرحلة={order.Stage} · الحالة={order.Status} · منتج={order.QtyProduced} · تالف={order.DefectQty}");
    Check("٥) سطور تكلفة الأمر مسجّلة", ">0", detail.CostLines.Count, null);
    var cost = detail.CostLines.Sum(l => Num(l, "Amount", "Total", "TotalCost", "Cost"));
    var price = Num(order, "SellingPriceTotal", "SellingPrice");
    Console.WriteLine($"تكلفة الأمر من سطور التكلفة = {cost.ToString("N2", CultureInfo.InvariantCulture)} · سعر البيع = {price.ToString("N2", CultureInfo.InvariantCulture)} · " +
        $"الربح = {(price - cost).ToString("N2", CultureInfo.InvariantCulture)} · الهامش = {(price > 0 ? (price - cost) / price * 100m : 0m).ToString("N1", CultureInfo.InvariantCulture)}%");
    Check("٥) تكلفة الأمر > 0", ">0", cost.ToString("N2", inv));

    // خامات حقيقية على الأمر: أصناف مخزن DTF + شراء واستلام + صرف
    await dtf.EnsureMasterDataAsync();
    var cons = await db.DtfConsumables.Where(x => !x.IsDeleted && x.ItemId != null).ToListAsync();
    var dtfWh = await db.Warehouses.FirstAsync(w => !w.IsDeleted && w.Kind == WarehouseKinds.Dtf);
    var inventory = sp.GetRequiredService<InventoryService>();
    var supplier = new Supplier { Code = "S-DTF", Name = "مورد خامات DTF", CreatedAt = clock.UtcNow };
    db.Suppliers.Add(supplier); await db.SaveChangesAsync();
    var buyLines = cons.Take(4).Select(x => (x.ItemId!.Value, 5m, x.UnitCost, 14m)).ToArray();
    var po = await inventory.CreatePurchaseOrderAsync(supplier.Id, today, today.AddDays(3), null, null, "confirmed", buyLines);
    if (po.IsSuccess)
        await inventory.ReceiveAgainstPoAsync(po.Value.Id, dtfWh.Id, today, 0m,
            po.Value.Lines.Select(l => new PoReceiptLineRequest(l.Id, 5m, 5m, 0m, l.UnitPrice)).ToArray());
    else Console.WriteLine("شراء خامات DTF فشل: " + po.Error.Message);

    var before = await db.JournalEntries.CountAsync();
    var issueLines = cons.Take(4).Select(x => (x.ItemId!.Value, 1m)).ToArray();
    var issued = await dtf.IssueMaterialsAsync(orderId, issueLines, today);
    Check("٦) صرف خامات DTF على الأمر", "تم", issued.IsSuccess ? "تم" : issued.Error.Message);
    if (issued.IsSuccess) Console.WriteLine($"تكلفة سند الصرف = {issued.Value.ToString("N2", CultureInfo.InvariantCulture)}");
    var after = await db.JournalEntries.CountAsync();
    Check("٦) قيد محاسبي من صرف خامات DTF", ">0", after - before, null);
    var allRefs = await db.JournalEntries.Select(e => e.ReferenceType).ToListAsync();
    Console.WriteLine("كل مراجع القيود في القاعدة: " +
        string.Join(", ", allRefs.GroupBy(x => x ?? "بدون").Select(g => $"{g.Key}={g.Count()}")));
    var afterIssue = await dtf.GetAsync(orderId);
    var cost2 = afterIssue!.CostLines.Sum(l => Num(l, "Amount", "Total", "TotalCost", "Cost"));
    var price2 = Num(afterIssue.Order, "SellingPriceTotal", "SellingPrice");
    Console.WriteLine($"بعد صرف الخامات: تكلفة الأمر = {cost2.ToString("N2", CultureInfo.InvariantCulture)} · بيع = {price2.ToString("N2", CultureInfo.InvariantCulture)} · " +
        $"ربح = {(price2 - cost2).ToString("N2", CultureInfo.InvariantCulture)} · هامش = {(price2 > 0 ? (price2 - cost2) / price2 * 100m : 0m).ToString("N1", CultureInfo.InvariantCulture)}%");
    // التكلفة بعد الصرف = التقديري ناقص تقدير الخامات اللي الصرف الفعلي بدله + سند الصرف.
    // قبل كده كان الفحص بيتوقع 7,730.90 (تقدير + فعلي مع بعض) — يعني الأداة كانت بتثبّت العيب.
    Check("٦) تكلفة الأمر بعد الصرف = التقديري ناقص تقدير الخامات + الصرف الفعلي", 6479.55m, cost2, null);
    var leftoverEstimate = afterIssue!.CostLines
        .Where(l => l.Category is DtfCostCategory.Film or DtfCostCategory.InkCmyk or DtfCostCategory.InkWhite
            or DtfCostCategory.Powder or DtfCostCategory.Blank)
        .Sum(l => Num(l, "Amount", "Total", "TotalCost", "Cost"));
    Check("٦) بنود الخامات التقديرية اتصفّرت بعد الصرف الفعلي", 0.00m, leftoverEstimate, null);
    var deliver = await dtf.MarkDeliveredAsync(orderId);
    Check("٧) أمر DTF بيوصل لحالة «تم التسليم»", "تم", deliver.IsSuccess ? "تم" : deliver.Error.Message);
    var deliveredStatus = await db.DtfOrders.Where(o => o.Id == orderId).Select(o => o.Status).FirstAsync();
    Check("٧) حالة الأمر بعد التسليم", DtfStatus.Delivered, deliveredStatus);
    // القيد بيترحّل على مستند الفاتورة/سند الصرف، والربط بالأمر بيبقى على المستند نفسه
    // (Invoice.DtfOrderId / MaterialIssue.DtfOrderId) — نفس نمط السلك والطباعة.

    var sales = sp.GetRequiredService<SalesService>();
    var beforeInv = await db.JournalEntries.CountAsync();
    var dtfInvoice = await sales.CreateInvoiceFromDtfAsync(orderId);
    Check("٨) فاتورة من أمر DTF", "تم", dtfInvoice.IsSuccess ? "تم" : dtfInvoice.Error.Message);
    if (dtfInvoice.IsSuccess)
    {
        var dtfInv = dtfInvoice.Value;
        Check("٨) إجمالي الفاتورة = سعر الأمر + ١٤٪", 2850.00m, dtfInv.Total);
        Check("٨) الفاتورة مربوطة بأمر DTF", orderId, dtfInv.DtfOrderId ?? 0);
        var entryId = await db.JournalEntries
            .Where(e => e.ReferenceType == "Invoice" && e.ReferenceId == dtfInv.Id)
            .Select(e => e.Id).FirstOrDefaultAsync();
        var jlines = await db.JournalLines.Where(l => l.JournalEntryId == entryId).ToListAsync();
        Check("٨) قيد الفاتورة مدين = دائن", jlines.Sum(l => l.Debit), jlines.Sum(l => l.Credit));
        Check("٨) إيراد ٢٥٠٠ وضريبة ٣٥٠ في القيد", "آه",
            jlines.Any(l => l.Credit == 2500m) && jlines.Any(l => l.Credit == 350m) ? "آه" : "لأ");
        var dup = await sales.CreateInvoiceFromDtfAsync(orderId);
        Check("٨) منع تفويت الأمر مرتين", "مرفوض", dup.IsSuccess ? "اتعملت تاني" : "مرفوض");
    }

    // ٩) تقرير الربحية: أمر DTF في جدول مستقل، فلو مالوش صف هنا يبقى رقم الفترة ناقص قسم كامل.
    var analytics = new ReportsAnalyticsService(db, clock);
    var prof = await analytics.ProfitabilityAsync(today, today);
    var dtfNumber = (await dtf.GetAsync(orderId))!.Order.OrderNumber;
    var dtfRows = prof.Rows.Where(r => r.OrderNumber == dtfNumber).ToList();
    Check("٩) أمر DTF له صف واحد في تقرير الربحية", 1, dtfRows.Count, null);
    if (dtfRows.Count == 1)
    {
        var row = dtfRows[0];
        Console.WriteLine($"صف الربحية: {row.OrderNumber} · إيراد={row.Revenue.ToString("N2", inv)} · تكلفة={row.Cost.ToString("N2", inv)} · ربح={row.Profit.ToString("N2", inv)} · أساس={row.CostBasis}");
        Check("٩) إيراد صف DTF = سعر الأمر", 2500.00m, row.Revenue, null);
        var linesCost = (await dtf.GetAsync(orderId))!.CostLines.Sum(l => Num(l, "Amount", "Total", "TotalCost", "Cost"));
        Check("٩) تكلفة صف DTF = تكلفة بنود الأمر", linesCost, row.Cost, null);
    }

    // ١٠) أي قسم مش داخل التقرير لازم يتكتب بالاسم — السكوت على قسم ناقص أسوأ من الرقم الناقص.
    var dtfTitle = Departments.TitleAr(Departments.Dtf);
    var subTitle = Departments.TitleAr(Departments.Sub);
    Console.WriteLine("أقسام مش داخلة التقرير: " + (prof.Missing.Count == 0 ? "(مفيش)" : string.Join(" · ", prof.Missing)));
    Check("١٠) قسم DTF مش في «أقسام مش داخلة التقرير»", "مش ناقص", prof.Missing.Contains(dtfTitle) ? "ناقص" : "مش ناقص", null);
    // السبليميشن مالوش أوامر في الدورة دي، فالسطر لازم يقوله بالاسم. دخول صفوفه للتقرير
    // متغطي بتست Sublimation_order_shows_up_in_the_profitability_report.
    Check("١٠) السبليميشن (مالوش أوامر هنا) مكتوب بالاسم", "آه", prof.Missing.Contains(subTitle) ? "آه" : "لأ", null);
    // الخياطة والسلك مفيش لهم أوامر في الدورة دي — لازم يتكتبوا بالاسم بدل ما التقرير يسكت عنهم.
    Check("١٠) الأقسام اللي مالهاش أوامر مكتوبة بالاسم", "آه",
        prof.Missing.Contains(Departments.TitleAr(Departments.Sewing))
        && prof.Missing.Contains(Departments.TitleAr(Departments.Silk)) ? "آه" : "لأ", null);

    // ١١) أرباح الأقسام: قسم DTF بيقدّم أرقامه من جداوله — لازم يطابق اللي على أمر DTF.
    var dtfLedger = (await new DtfDepartmentLedgerSource(db).ReadAsync(today, today))
        .FirstOrDefault(l => l.Department == Departments.Dtf);
    Check("١١) قسم DTF له أرقام في مصدر أرباح الأقسام", "موجود", dtfLedger is null ? "غايب" : "موجود", null);
    if (dtfLedger is not null)
    {
        Console.WriteLine($"أرباح الأقسام — DTF: إيراد={dtfLedger.Revenue.ToString("N2", inv)} · مواد={dtfLedger.Materials.ToString("N2", inv)} · عمالة={dtfLedger.Labour.ToString("N2", inv)} · مصاريف={dtfLedger.DirectExpenses.ToString("N2", inv)}");
        Check("١١) إيراد قسم DTF = سعر الأمر", 2500.00m, dtfLedger.Revenue, null);
        Check("١١) مواد قسم DTF = سند الصرف الفعلي", 6300.00m, dtfLedger.Materials, null);
    }

    // ١٢) كل قيود القاعدة مدين = دائن (الفاتورة والصرف داخلين فيها).
    var allLines = await db.JournalLines.Select(l => new { l.Debit, l.Credit }).ToListAsync();
    Check("١٢) كل القيود مدين = دائن", allLines.Sum(l => l.Debit), allLines.Sum(l => l.Credit), null);
}

Console.WriteLine();
Console.WriteLine("| # | الخطوة | المتوقع | الفعلي | النتيجة |");
Console.WriteLine("|---|---|---|---|---|");
var i = 1;
foreach (var r in rows) Console.WriteLine($"| {i++} | {r.Step} | {r.Expected} | {r.Actual} | {(r.Ok ? "OK" : "FAIL")} |");
Console.WriteLine($"\nالصفوف: {rows.Count} · الفاشلة: {rows.Count(r => !r.Ok)}");
scope.Dispose(); provider.Dispose();

var baselinePath = args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "baseline.txt");
var baseline = File.Exists(baselinePath)
    ? File.ReadAllLines(baselinePath).Select(l => l.Trim()).Where(l => l.Length > 0).ToHashSet()
    : new HashSet<string>();
var failures = rows.Where(r => !r.Ok).ToList();
var newFailures = failures.Where(f => !baseline.Contains(f.Step)).ToList();
var fixedOnes = baseline.Where(b => rows.Any(r => r.Step == b && r.Ok)).ToList();
Console.WriteLine($"الفاشلة: {failures.Count} · جديدة مش في baseline: {newFailures.Count}");
foreach (var f in newFailures) Console.WriteLine($"  جديد: {f.Step} — متوقع {f.Expected} · فعلي {f.Actual}");
foreach (var f in fixedOnes) Console.WriteLine($"  اتصلح (شيله من baseline): {f}");
if (args.Contains("--update-baseline"))
{
    File.WriteAllLines(baselinePath, failures.Select(f => f.Step));
    Console.WriteLine($"baseline اتحدّث: {baselinePath} ({failures.Count} عطل معروف)");
    return 0;
}
return newFailures.Count == 0 ? 0 : 1;
