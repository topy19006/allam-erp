using System.Globalization;
using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

var inv = CultureInfo.InvariantCulture;
var root = args.Length > 0 ? args[0] : "/tmp/sewingcycle";
Directory.CreateDirectory(root);
foreach (var f in Directory.GetFiles(root)) File.Delete(f);
var dbPath = Path.Combine(root, "allam.db");
var rows = new List<(string Step, string Expected, string Actual, bool Ok)>();

void Check(string step, object expected, object actual, bool? ok = null)
{
    string Fmt(object v) => v is decimal d ? d.ToString("N2", inv) : Convert.ToString(v, inv) ?? "";
    var e = Fmt(expected); var a = Fmt(actual);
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

var sewing = sp.GetRequiredService<SewingService>();
var defaults = await sewing.StageDefaultsAsync();
Check("٢) مراحل الخياطة الافتراضية موجودة", ">0", defaults.Count, null);
Console.WriteLine("المراحل: " + string.Join(" · ", defaults.Select(d => $"{d.StageName} (أجر {d.WagePerPiece.ToString("N2", CultureInfo.InvariantCulture)}/قطعة)")));

var stageEntries = defaults.Take(3)
    .Select(d => new SewingStageEntry(d.StageId, 500, d.WagePerPiece, d.WagePerPiece, d.MinutesPerPiece)).ToArray();
var before = await db.JournalEntries.CountAsync();
var save = await sewing.SaveAsync(null, new SewingOrderRequest(customerId, "تيشيرت مطبوع", OperationMode.PrintForOthers,
    false, 2m, 500, 90m, 25m, 40m, 60m, 0m, 500m, today, today.AddDays(7), "٣٠ يوم", stageEntries));
Check("٣) حفظ أمر خياطة (٥٠٠ قطعة · ٩٠ ج/قطعة)", "تم", save.IsSuccess ? "تم" : save.Error.Message);
var orderId = save.IsSuccess ? save.Value : 0;

if (orderId > 0)
{
    var d = await sewing.GetAsync(orderId);
    Console.WriteLine($"الأمر: {d!.OrderNumber} · {d.Qty} قطعة · {d.Status} · نمط {d.ModeLabel}");
    var lineTotal = d.Lines.Sum(l => Num(l, "Amount", "Total", "TotalCost", "Cost"));
    Console.WriteLine("بنود التكلفة: " + string.Join(" · ", d.Lines.Select(l => $"{l.GetType().GetProperty("Category")?.GetValue(l)}={Num(l, "Amount", "Total", "TotalCost", "Cost"):N2}")));
    var costingCost = Num(d.Costing, "TotalCost", "Cost", "Total", "CostPerPiece");
    Console.WriteLine($"إجمالي التكلفة (بنود) = {lineTotal.ToString("N2", CultureInfo.InvariantCulture)} · (من الـCosting) = {costingCost.ToString("N2", CultureInfo.InvariantCulture)} · بيع = {(d.SalePricePerPiece * d.Qty).ToString("N2", CultureInfo.InvariantCulture)}");
    Check("٤) التكلفة > 0", ">0", lineTotal, null);
    Check("٤) سطور المراحل على الأمر", stageEntries.Length, d.Stages.Count, null);

    // حفظ أمر خياطة مش حدث مالي — مفيش قيد متوقع هنا. القيد بييجي من الفاتورة (تحت).

    Check("٥) العمالة معلّمة «مش مسجّلة» لما الأجر صفر", "لأ", d.LaborRecorded ? "آه" : "لأ");
    var sales = sp.GetRequiredService<SalesService>();
    var sewInv = await sales.CreateInvoiceFromProductionOrderAsync(orderId);
    Check("٦) فاتورة من أمر الخياطة", "تم", sewInv.IsSuccess ? "تم" : sewInv.Error.Message);
    if (sewInv.IsSuccess)
    {
        Check("٦) إجمالي الفاتورة = ٥٠٠ × ٩٠ + ١٤٪", 51300.00m, sewInv.Value.Total);
        Check("٦) الفاتورة مربوطة بأمر الإنتاج", orderId, sewInv.Value.ProductionOrderId ?? 0);
        var entryId = await db.JournalEntries
            .Where(e => e.ReferenceType == "Invoice" && e.ReferenceId == sewInv.Value.Id)
            .Select(e => e.Id).FirstOrDefaultAsync();
        var jlines = await db.JournalLines.Where(l => l.JournalEntryId == entryId).ToListAsync();
        Check("٦) القيد مدين = دائن", jlines.Sum(l => l.Debit), jlines.Sum(l => l.Credit));
        Check("٦) إيراد ٤٥٠٠٠ وضريبة ٦٣٠٠ في القيد", "آه",
            jlines.Any(l => l.Credit == 45000m) && jlines.Any(l => l.Credit == 6300m) ? "آه" : "لأ");
        var dup = await sales.CreateInvoiceFromProductionOrderAsync(orderId);
        Check("٦) منع تفويت الأمر مرتين", "مرفوض", dup.IsSuccess ? "اتعملت تاني" : "مرفوض");
    }
}
else Console.WriteLine("فشل حفظ الأمر: " + save.Error.Message);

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
