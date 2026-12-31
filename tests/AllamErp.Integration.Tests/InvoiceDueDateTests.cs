using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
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
/// تاريخ الاستحقاق الفعلي: فاتورة من غير تاريخ استحقاق لازم تتحسب بتاريخها + مهلة العميل،
/// ونتيجتها تبقى واحدة في كارت «متأخر السداد» وفي تقرير أعمار الديون.
/// </summary>
public sealed class InvoiceDueDateTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"duedate-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public InvoiceDueDateTests(ITestOutputHelper output)
    {
        _out = output;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        // البذور نفسها بتكتب إعدادات وصلاحيات، فالمستخدم لازم يكون مدير نظام بكل الصلاحيات
        // قبل SeedAsync — وإلا DbSeeder يرمي PermissionDenied.
        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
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

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private AccountingSectionService Accounting()
    {
        var posting = _scope.ServiceProvider.GetRequiredService<JournalPostingService>();
        var audit = _scope.ServiceProvider.GetRequiredService<IAuditWriter>();
        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();
        var accounting = new AccountingService(Db, posting, audit, user, clock);
        return new AccountingSectionService(Db, accounting, posting, audit, user, clock);
    }

    [Fact]
    public async Task Invoice_without_due_date_is_overdue_in_both_the_sales_card_and_the_aging_report()
    {
        await Db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var today = DateOnly.FromDateTime(DateTime.Today);
        var customer = new Customer { Code = "C-DUE", Name = "عميل بلا تاريخ استحقاق", PaymentTermsDays = 15 };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        // فاتورة قديمة: من ٤٠ يوم، ملهاش تاريخ استحقاق، ومتسددش منها حاجة.
        // بالبديل (تاريخ الفاتورة + ١٥ يوم) استحقاقها فات من ٢٥ يوم.
        Db.Invoices.Add(new Invoice
        {
            InvoiceNumber = "INV-NODUE-1",
            CustomerId = customer.Id,
            InvoiceDate = today.AddDays(-40),
            DueDate = null,
            Status = InvoiceStatus.Issued,
            Subtotal = 1000m,
            Total = 1000m,
            PaidAmount = 0m,
            CreatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        var sales = _scope.ServiceProvider.GetRequiredService<SalesService>();
        var page = await sales.SalesOverviewAsync(today.AddDays(-60), today, null, null, 1, 20);
        _out.WriteLine($"الكارت: متأخر = {page.Summary.Overdue} · عدد = {page.Summary.OverdueCount} · مستحق = {page.Summary.Outstanding}");

        page.Summary.OverdueCount.Should().Be(1, "فاتورة من غير تاريخ استحقاق مايصحّش تختفي من المتأخرات");
        page.Summary.Overdue.Should().Be(1000m);

        var aging = await Accounting().DebtAgingAsync("customer", today);
        var row = aging.Rows.Single(r => r.PartyId == customer.Id);
        _out.WriteLine($"أعمار الديون: حالي = {row.Current} · ١-٣٠ = {row.Days1To30} · ٣١-٦٠ = {row.Days31To60} · الإجمالي = {row.Total}");

        row.Total.Should().Be(1000m, "نفس الفاتورة لازم تظهر في التقرير بنفس الرقم");
        row.Days1To30.Should().Be(1000m, "متأخرة ٢٥ يوم = شريحة ١-٣٠ (التقسيم حسب تاريخ الاستحقاق الفعلي)");

        aging.OverdueCount.Should().Be(1);
    }
}
