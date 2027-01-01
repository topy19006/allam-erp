using System.Globalization;
using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

var inv = CultureInfo.InvariantCulture;
var root = args.Length > 0 ? args[0] : "/tmp/papercycle";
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

QuestPDF.Settings.License = LicenseType.Community;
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
var settings = sp.GetRequiredService<SettingsService>();
await settings.SetAsync(SettingKeys.CompanyName, "ورشة علام تكستايل");
await settings.SetAsync(SettingKeys.DefaultVatRatePct, "14");

var c = await sp.GetRequiredService<CustomerService>()
    .CreateAsync(new CustomerDraft("C-001", "ورشة النور للملابس", "01000000001", "بلبيس", 30, "30 يوم", null, null));
var items = sp.GetRequiredService<ItemService>();
var it = await items.CreateAsync(new ItemDraft("IT-001", "تيشيرت قطن", null, "قطعة", null, 150m, 10m, 80m));
var sales = sp.GetRequiredService<SalesService>();
var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(c.Value.Id, today, today.AddDays(30),
    new[] { new SalesLineRequest(1, it.Value.Id, "تيشيرت قطن — أبيض — L", 100m, 150m, 500m, 14m) },
    DiscountKind.None, 0m, 0m, null));
Check("٢) فاتورة بيع (١٠٠ × ١٥٠ − خصم ٥٠٠ + ١٤٪)", "تم", invoice.IsSuccess ? "تم" : invoice.Error.Message);
var invoiceId = invoice.IsSuccess ? invoice.Value.Id : 0;
var ledgerTotal = invoice.IsSuccess ? invoice.Value.Total : 0m;
Console.WriteLine($"إجمالي الفاتورة في الدفاتر = {ledgerTotal.ToString("N2", CultureInfo.InvariantCulture)}");

var paper = new PaperDataService(db, new PaperSettings(settings));
var model = await paper.InvoiceAsync(invoiceId);
Check("٣) نموذج ورق الفاتورة اتبنى من القاعدة", "موجود", model is null ? "مفيش" : "موجود");
if (model is not null)
{
    var pdfPath = Path.Combine(root, "invoice.pdf");
    PaperDocuments.Invoice(model).GeneratePdf(pdfPath);
    var bytes = new FileInfo(pdfPath).Length;
    Check("٤) PDF اتولد", ">0", (decimal)bytes, null);
    Console.WriteLine($"الملف: {pdfPath} ({bytes} بايت)");

    var text = "";
    try
    {
        var psi = new System.Diagnostics.ProcessStartInfo("pdftotext", $"-layout \"{pdfPath}\" -")
        { RedirectStandardOutput = true, UseShellExecute = false };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        text = await proc.StandardOutput.ReadToEndAsync();
        await proc.WaitForExitAsync();
    }
    catch (Exception ex) { Console.WriteLine("pdftotext فشل: " + ex.Message); }

    var flat = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    var totalTxt = ledgerTotal.ToString("N2", inv);
    Check("٥) إجمالي الفاتورة مطبوع على الورق = إجمالي الدفاتر", totalTxt, flat.Contains(totalTxt) ? totalTxt : "مش موجود على الورق");
    var sub = invoice.Value.Subtotal.ToString("N2", inv);
    Check("٦) الإجمالي قبل الضريبة مطبوع", sub, flat.Contains(sub) ? sub : "مش موجود");
    Console.WriteLine("أول ٤٠٠ حرف من الورق: " + (flat.Length > 400 ? flat[..400] : flat));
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
