using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

var inv = CultureInfo.InvariantCulture;
var withVouchers = args.Contains("--with-vouchers");
var root = args.Length > 0 && !args[0].StartsWith("--") ? args[0]
    : withVouchers ? "/tmp/agingprobe-after" : "/tmp/agingprobe-before";
Directory.CreateDirectory(root);
foreach (var f in Directory.GetFiles(root)) File.Delete(f);
var path = Path.Combine(root, "allam.db");

var services = new ServiceCollection();
services.AddLogging();
services.AddAllamErpInfrastructure($"Data Source={path}");
using var provider = services.BuildServiceProvider();
using var scope = provider.CreateScope();
var sp = scope.ServiceProvider;
var db = sp.GetRequiredService<AppDbContext>();
await db.Database.EnsureCreatedAsync();
await sp.GetRequiredService<DbSeeder>().SeedAsync();

var clock = sp.GetRequiredService<IClock>();
var customer = new Customer { Code = "C-0002", Name = "براند ستريت وير", PaymentTermsDays = 0, CreatedAt = clock.UtcNow };
db.Customers.Add(customer);
await db.SaveChangesAsync();

// نفس شكل بيانات الفحص: أربع فواتير في ديسمبر، والأخيرة عليها PaidAmount = ٣٢٬٢٤٠ من غير أي صف دفعة بتاريخ.
var specs = new (string Number, DateOnly Date, DateOnly Due, decimal Total, decimal Paid)[]
{
    ("SO-2080", new(2026, 12, 24), new(2027, 1, 23), 12_240.00m, 0m),
    ("SO-2081", new(2026, 12, 25), new(2027, 1, 24), 39_360.00m, 0m),
    ("INV-2026-0002", new(2026, 12, 28), new(2027, 1, 27), 8_019.90m, 0m),
    ("SO-2086", new(2026, 12, 30), new(2027, 1, 29), 32_400.00m, 32_240.00m)
};
foreach (var spec in specs)
{
    db.Invoices.Add(new Invoice
    {
        InvoiceNumber = spec.Number, CustomerId = customer.Id, InvoiceDate = spec.Date, DueDate = spec.Due,
        Kind = InvoiceKinds.Tax, Status = spec.Paid > 0 ? InvoiceStatus.PartiallyPaid : InvoiceStatus.Issued,
        CurrencyCode = CurrencyCodes.Base, FxRate = 1m, Subtotal = spec.Total, VatAmount = 0m,
        Total = spec.Total, BaseTotal = spec.Total, PaidAmount = spec.Paid, CreatedAt = clock.UtcNow
    });
}
await db.SaveChangesAsync();

if (withVouchers)
{
    var cashBox = await db.CashBoxes.OrderBy(b => b.Id).FirstAsync();
    foreach (var invoice in await db.Invoices.Where(i => i.CustomerId == customer.Id && i.PaidAmount > 0m).ToListAsync())
    {
        var receipt = new Voucher
        {
            VoucherNumber = $"RV-{invoice.InvoiceNumber}", VoucherType = "receipt", CashBoxId = cashBox.Id,
            PartyType = "customer", PartyId = customer.Id, Amount = invoice.PaidAmount,
            CurrencyCode = CurrencyCodes.Base, FxRate = 1m, BaseAmount = invoice.PaidAmount, PaymentMethod = "cash",
            VoucherDate = invoice.InvoiceDate, Status = "posted", CreatedAt = clock.UtcNow
        };
        db.Vouchers.Add(receipt);
        await db.SaveChangesAsync();
        db.VoucherAllocations.Add(new VoucherAllocation
        {
            VoucherId = receipt.Id, TargetType = "invoice", TargetId = invoice.Id, Amount = invoice.PaidAmount
        });
        await db.SaveChangesAsync();
    }
}

var from = new DateOnly(2026, 12, 1);
var to = new DateOnly(2026, 12, 31);
var analytics = new ReportsAnalyticsService(db, clock);

Console.WriteLine(withVouchers ? "== بعد إصلاح الزرع (سندات قبض حقيقية) ==" : "== قبل إصلاح الزرع (PaidAmount من غير مستند) ==");
Console.WriteLine("| فاتورة | التاريخ | الاستحقاق | الإجمالي | PaidAmount | سندات قبض | InvoicePayment |");
Console.WriteLine("|---|---|---|---|---|---|---|");
foreach (var invoice in await db.Invoices.Where(i => i.CustomerId == customer.Id).OrderBy(i => i.InvoiceDate).ToListAsync())
{
    var voucherPaid = await (from a in db.VoucherAllocations
                             join v in db.Vouchers on a.VoucherId equals v.Id
                             where a.TargetType == "invoice" && a.TargetId == invoice.Id
                             select (decimal?)a.Amount).SumAsync() ?? 0m;
    var paymentPaid = await db.InvoicePayments.Where(p => p.InvoiceId == invoice.Id)
        .Select(p => (decimal?)p.Amount).SumAsync() ?? 0m;
    Console.WriteLine($"| {invoice.InvoiceNumber} | {invoice.InvoiceDate:dd/MM/yyyy} | {invoice.DueDate:dd/MM/yyyy} | " +
                      $"{invoice.Total.ToString("N2", inv)} | {invoice.PaidAmount.ToString("N2", inv)} | " +
                      $"{voucherPaid.ToString("N2", inv)} | {paymentPaid.ToString("N2", inv)} |");
}

var statement = await analytics.StatementAsync(customer.Id, from, to);
var aging = await analytics.CustomerAgingAsync(customer.Id, to);
Console.WriteLine();
Console.WriteLine($"رصيد الكشف حتى {to:dd/MM/yyyy}: {statement!.Balance.ToString("N2", inv)}");
Console.WriteLine($"أعمار الديون: حالي {aging.Current.ToString("N2", inv)} · ١-٣٠ {aging.Days1To30.ToString("N2", inv)} · " +
                  $"٣١-٦٠ {aging.Days31To60.ToString("N2", inv)} · ٦١-٩٠ {aging.Days61To90.ToString("N2", inv)} · " +
                  $"أكثر من ٩٠ {aging.Over90.ToString("N2", inv)} · المجموع {aging.Total.ToString("N2", inv)}");
Console.WriteLine($"الفرق بين الرصيد والأعمار: {(statement.Balance - aging.Total).ToString("N2", inv)}");
Console.WriteLine();
foreach (var line in aging.Lines)
    Console.WriteLine($"  {line.Document} · إجمالي {line.Total.ToString("N2", inv)} · مدفوع بتاريخ {line.Paid.ToString("N2", inv)} · " +
                      $"إشعارات {line.Credited.ToString("N2", inv)} · متبقي {line.Remaining.ToString("N2", inv)} · {line.Bucket}");
