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
var root = args.Length > 0 ? args[0] : "/tmp/subcycle";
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

// أمر سبليميشن حقيقي في القاعدة: ١٠ متر بإيراد ١٠٠٠
var order = new SublimationOrder
{
    OrderNumber = "SUB-2026-0001", CustomerId = c.Value.Id, Status = "completed",
    OrderDate = today, DueDate = today.AddDays(7), CreatedAt = clock.UtcNow,
    DesignName = "وردة", FabricMetres = 10m, Revenue = 1000m
};
db.SublimationOrders.Add(order);
await db.SaveChangesAsync();
Check("٢) أمر سبليميشن (١٠ متر · إيراد ١٠٠٠)", "تم", order.Id > 0 ? "تم" : "فشل");

var sales = sp.GetRequiredService<SalesService>();
var invoice = await sales.CreateInvoiceFromSublimationAsync(order.Id);
Check("٣) فاتورة من أمر السبليميشن", "تم", invoice.IsSuccess ? "تم" : invoice.Error.Message);
if (invoice.IsSuccess)
{
    Check("٣) إجمالي الفاتورة = ١٠٠٠ + ١٤٪", 1140.00m, invoice.Value.Total);
    var entryId = await db.JournalEntries
        .Where(e => e.ReferenceType == "Invoice" && e.ReferenceId == invoice.Value.Id)
        .Select(e => e.Id).FirstOrDefaultAsync();
    var lines = await db.JournalLines.Where(l => l.JournalEntryId == entryId).ToListAsync();
    Check("٣) القيد مدين = دائن", lines.Sum(l => l.Debit), lines.Sum(l => l.Credit));
    Check("٣) إيراد ١٠٠٠ وضريبة ١٤٠ في القيد", "آه",
        lines.Any(l => l.Credit == 1000m) && lines.Any(l => l.Credit == 140m) ? "آه" : "لأ");
}

Console.WriteLine();
Console.WriteLine("| # | الخطوة | المتوقع | الفعلي | النتيجة |");
Console.WriteLine("|---|---|---|---|---|");
var i = 1;
foreach (var r in rows) Console.WriteLine($"| {i++} | {r.Step} | {r.Expected} | {r.Actual} | {(r.Ok ? "OK" : "FAIL")} |");
Console.WriteLine($"\nالصفوف: {rows.Count} · الفاشلة: {rows.Count(r => !r.Ok)}");
scope.Dispose(); provider.Dispose();
return rows.Count(r => !r.Ok) == 0 ? 0 : 1;
