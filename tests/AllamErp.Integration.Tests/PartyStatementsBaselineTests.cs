using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// معيار قياس لكشف حساب العميل وكشف حساب المورد وأعمار الديون: مستندات مكتوبة بالإيد
/// (رصيد افتتاحي + فواتير + مرتجع + سداد) والأرقام كلها محسوبة على الورق في التست.
/// </summary>
public sealed class PartyStatementsBaselineTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-statements-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    // ===== العميل: المحسوب على الورق =====
    private const decimal Invoice1 = 10_000m;
    private const decimal Invoice2 = 6_000m;
    private const decimal Collected = 4_000m;
    private const decimal CreditNoteTotal = 1_000m;
    private const decimal CustomerOpening = 500m;

    // كشف العميل: ٥٠٠ افتتاحي + ١٠,٠٠٠ − ٤,٠٠٠ + ٦,٠٠٠ − ١,٠٠٠ = ١١,٥٠٠
    private const decimal CustomerClosing = CustomerOpening + Invoice1 - Collected + Invoice2 - CreditNoteTotal;
    private const decimal CustomerTotalDebit = Invoice1 + Invoice2;
    private const decimal CustomerTotalCredit = Collected + CreditNoteTotal;

    // ===== المورد: المحسوب على الورق =====
    private const decimal Bill1 = 8_000m;
    private const decimal Bill2 = 2_000m;
    private const decimal Paid = 3_000m;
    private const decimal SupplierClosing = Bill1 + Bill2 - Paid; // 7,000

    public PartyStatementsBaselineTests(ITestOutputHelper output)
    {
        _output = output;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "محمد علام",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // ملف مؤقت
        }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    [Fact]
    public async Task Customer_statement_and_aging_match_the_hand_written_documents()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var today = Today;
        var customer = new Customer
        {
            Code = "C-STMT", Name = "عميل كشف", Phone = "01000000001", Address = "طنطا",
            PaymentTermsDays = 30, OpeningBalance = CustomerOpening, CreatedAt = DateTime.UtcNow
        };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        // الفاتورة الأولى: تاريخ اليوم − ٢٠٠ يوم، استحقاق بعد ٣٠ يوم → متأخرة ١٧٠ يوم
        var invoice1Date = today.AddDays(-200);
        var invoice1Due = invoice1Date.AddDays(30);
        // الفاتورة الثانية: اليوم − ٩٠ يوم، استحقاق بعد ٣٠ يوم → متأخرة ٦٠ يوم
        var invoice2Date = today.AddDays(-90);
        var invoice2Due = invoice2Date.AddDays(30);
        var collectedDate = today.AddDays(-150);
        var creditNoteDate = today.AddDays(-80);

        var first = AddInvoice(customer.Id, "INV-B1", invoice1Date, invoice1Due, Invoice1, paid: Collected);
        var second = AddInvoice(customer.Id, "INV-B2", invoice2Date, invoice2Due, Invoice2, paid: 0m);
        await Db.SaveChangesAsync();

        Db.CreditNotes.Add(new CreditNote
        {
            NoteNumber = "CN-B1", InvoiceId = second.Id, CustomerId = customer.Id, IssueDate = creditNoteDate,
            Reason = "مرتجع", Subtotal = CreditNoteTotal, VatAmount = 0m, Total = CreditNoteTotal,
            Status = "issued", CreatedAt = DateTime.UtcNow
        });
        Db.Vouchers.Add(new Voucher
        {
            VoucherNumber = "RCP-B1", VoucherType = "receipt", CashBoxId = 1, PartyType = "customer",
            PartyId = customer.Id, Amount = Collected, BaseAmount = Collected, VoucherDate = collectedDate,
            PaymentMethod = "cash"
        });
        await Db.SaveChangesAsync();

        // ===== كشف حساب العميل =====
        var statement = await new ReportsAnalyticsService(
                (AllamErp.Application.Abstractions.IInsightsDbContext)Db, Service<IClock>())
            .StatementAsync(customer.Id, today.AddDays(-365), today);
        statement.Should().NotBeNull();

        statement!.Rows.Select(r => r.Kind).Should().ContainInOrder("افتتاحي", "فاتورة", "تحصيل", "فاتورة", "مرتجع");
        statement.Rows[0].Balance.Should().Be(CustomerOpening, "الرصيد الافتتاحي");
        statement.Rows[1].Balance.Should().Be(CustomerOpening + Invoice1);
        statement.Rows[2].Balance.Should().Be(CustomerOpening + Invoice1 - Collected);
        statement.Rows[3].Balance.Should().Be(CustomerOpening + Invoice1 - Collected + Invoice2);
        statement.Rows[4].Balance.Should().Be(CustomerClosing, "الرصيد بعد المرتجع");
        statement.TotalDebit.Should().Be(CustomerTotalDebit);
        statement.TotalCredit.Should().Be(CustomerTotalCredit);
        statement.Balance.Should().Be(CustomerClosing);
        _output.WriteLine($"كشف العميل: افتتاحي {CustomerOpening} · مدين {statement.TotalDebit} · " +
                          $"دائن {statement.TotalCredit} · ختامي {statement.Balance} · سطور {statement.Rows.Count}");

        // ===== أعمار ديون العميل =====
        var aging = await Service<SalesService>().AgingAsync("customer", today);
        var row = aging.Rows.Single(r => r.PartyId == customer.Id);
        // الفاتورة الأولى: ١٠,٠٠٠ − ٤,٠٠٠ سداد = ٦,٠٠٠ متأخرة ١٧٠ يوم → فوق ٩٠
        // الفاتورة الثانية: ٦,٠٠٠ − ١,٠٠٠ مرتجع = ٥,٠٠٠ متأخرة ٦٠ يوم → ٣١–٦٠
        row.Buckets.Over90.Should().Be(6_000m);
        row.Buckets.Days31To60.Should().Be(5_000m);
        row.Buckets.Days61To90.Should().Be(0m);
        row.Buckets.Days1To30.Should().Be(0m);
        row.Buckets.Current.Should().Be(0m);
        row.Buckets.Total.Should().Be(CustomerClosing - CustomerOpening,
            "إجمالي الأعمار = فواتير − سداد − مرتجعات (من غير الرصيد الافتتاحي)");
        row.WorstBucket.Should().NotBeNullOrWhiteSpace();
        _output.WriteLine($"أعمار العميل: حالي {row.Buckets.Current} · ١–٣٠ {row.Buckets.Days1To30} · " +
                          $"٣١–٦٠ {row.Buckets.Days31To60} · ٦١–٩٠ {row.Buckets.Days61To90} · " +
                          $"فوق ٩٠ {row.Buckets.Over90} · الإجمالي {row.Buckets.Total} · أقدم {row.OldestDays} يوم");
    }

    [Fact]
    public async Task Supplier_statement_matches_the_hand_written_documents()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var today = Today;
        var supplier = new Supplier
        {
            Code = "S-STMT", Name = "مورد كشف", Phone = "01000000002",
            PaymentTermsDays = 30, CreatedAt = DateTime.UtcNow
        };
        Db.Suppliers.Add(supplier);
        await Db.SaveChangesAsync();

        Db.SupplierBills.AddRange(
            new SupplierBill
            {
                BillNumber = "BILL-B1", SupplierId = supplier.Id, BillDate = today.AddDays(-130),
                DueDate = today.AddDays(-100), Total = Bill1, PaidAmount = Paid, Status = "partial"
            },
            new SupplierBill
            {
                BillNumber = "BILL-B2", SupplierId = supplier.Id, BillDate = today.AddDays(-40),
                DueDate = today.AddDays(-10), Total = Bill2, PaidAmount = 0m, Status = "open"
            });
        Db.Vouchers.Add(new Voucher
        {
            VoucherNumber = "PAY-B1", VoucherType = "payment", CashBoxId = 1, PartyType = "supplier",
            PartyId = supplier.Id, Amount = Paid, BaseAmount = Paid, VoucherDate = today.AddDays(-95),
            PaymentMethod = "cash"
        });
        await Db.SaveChangesAsync();

        var statement = await Service<PurchasesQueryService>().SupplierStatementAsync(supplier.Id);

        statement.Rows.Select(r => r.Type).Should().ContainInOrder("فاتورة مورد", "سداد", "فاتورة مورد");
        statement.Rows[0].Balance.Should().Be(Bill1);
        statement.Rows[1].Balance.Should().Be(Bill1 - Paid);
        statement.Rows[2].Balance.Should().Be(SupplierClosing, "الرصيد الختامي للمورد");
        statement.Rows[1].Debit.Should().Be(Paid, "السداد مدين على المورد");
        statement.Rows[2].Credit.Should().Be(Bill2, "الفاتورة دائنة على المورد");

        // أعمار المورد بتتحسب من تاريخ الاستحقاق لحد النهاردة: فاتورة ١ متأخرة ١٠٠ يوم، فاتورة ٢ متأخرة ١٠
        statement.Aging.Days90Plus.Should().Be(Bill1 - Paid, "فاتورة متأخرة أكتر من ٩٠ يوم");
        statement.Aging.Days30.Should().Be(Bill2, "فاتورة متأخرة ١٠ أيام");
        statement.Aging.Current.Should().Be(0m);
        statement.Aging.Days60.Should().Be(0m);
        statement.Aging.Total.Should().Be(SupplierClosing);
        _output.WriteLine($"كشف المورد: ختامي {statement.Rows[^1].Balance} · " +
                          $"أعمار: حالي {statement.Aging.Current} · ٣٠ {statement.Aging.Days30} · " +
                          $"٦٠ {statement.Aging.Days60} · +٩٠ {statement.Aging.Days90Plus} · " +
                          $"الإجمالي {statement.Aging.Total}");
    }

    private Invoice AddInvoice(int customerId, string number, DateOnly date, DateOnly due, decimal total,
        decimal paid)
    {
        var invoice = new Invoice
        {
            InvoiceNumber = number, CustomerId = customerId, InvoiceDate = date, DueDate = due,
            Status = "posted", Subtotal = total, DiscountKind = "none", DiscountValue = 0m, DiscountAmount = 0m,
            AdditionAmount = 0m, VatAmount = 0m, VatRatePct = 0m, Total = total, PaidAmount = paid,
            CreatedAt = DateTime.UtcNow
        };
        Db.Invoices.Add(invoice);
        return invoice;
    }
}
