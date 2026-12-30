using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// قيد إجمالي الفاتورة: كان بيقارن بالمساواة بعد CAST لـREAL، وكان بيرفض ~٢٣٪ من الفواتير
/// السليمة. الاختبارات دي بتثبت إن الكسور العشرية بتتحفظ، وإن الفرق الحقيقي بيترفض،
/// وإن القاعدة القديمة بتتصلح بالترقية من غير ما الصفوف تتغير.
/// </summary>
public sealed class InvoiceTotalConstraintTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-invtotal-{Guid.NewGuid():N}");
    private readonly List<ServiceProvider> _providers = new();

    public InvoiceTotalConstraintTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        foreach (var provider in _providers) provider.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private (IServiceScope Scope, AppDbContext Db) BuildApp(string name)
    {
        var path = Path.Combine(_folder, name + ".db");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={path}");
        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
        scope.ServiceProvider.GetRequiredService<FirstRunSetupService>()
            .CompleteAsync("admin", AdminPassword, AdminPassword).GetAwaiter().GetResult();
        var login = scope.ServiceProvider.GetRequiredService<AuthService>()
            .LoginAsync("admin", AdminPassword).GetAwaiter().GetResult();
        login.IsSuccess.Should().BeTrue(login.IsFailure ? login.Error.Message : string.Empty);
        scope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(login.Value);
        return (scope, db);
    }

    private static Customer EnsureCustomer(AppDbContext db)
    {
        var customer = db.Customers.FirstOrDefault();
        if (customer is not null) return customer;
        customer = new Customer { Code = "C-TEST", Name = "عميل اختبار", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        db.SaveChanges();
        return customer;
    }

    private static Invoice NewInvoice(int customerId, string number, decimal subtotal, decimal addition, decimal vat) => new()
    {
        InvoiceNumber = number,
        CustomerId = customerId,
        InvoiceDate = new DateOnly(2026, 12, 1),
        DueDate = new DateOnly(2026, 12, 31),
        Status = InvoiceStatus.Issued,
        Subtotal = subtotal,
        AdditionAmount = addition,
        VatAmount = vat,
        Total = subtotal + addition + vat,
        BaseTotal = subtotal + addition + vat,
        CreatedAt = DateTime.UtcNow
    };

    [Fact]
    public void Thousand_invoices_with_fractional_amounts_are_all_accepted()
    {
        var (_, db) = BuildApp("fractional");
        var customer = EnsureCustomer(db);
        var random = new Random(2026);

        for (var index = 1; index <= 1000; index++)
        {
            var subtotal = Math.Round((decimal)(random.NextDouble() * 9000 + 0.01), 2);
            var vat = Math.Round(subtotal * 0.14m, 2);
            var addition = random.Next(0, 4) switch
            {
                0 => 0m,
                1 => Math.Round((decimal)(random.NextDouble() * 50), 2),
                2 => Math.Round((decimal)(random.NextDouble() * 5), 3),
                _ => 12.345m
            };
            db.Invoices.Add(NewInvoice(customer.Id, $"T-{index:0000}", subtotal, addition, vat));
        }

        var act = () => db.SaveChanges();
        act.Should().NotThrow();
        db.Invoices.Count(i => i.InvoiceNumber.StartsWith("T-")).Should().Be(1000);
    }

    [Fact]
    public void An_invoice_whose_total_differs_by_half_a_pound_is_rejected_by_the_database()
    {
        var (_, db) = BuildApp("mismatch");
        var customer = EnsureCustomer(db);
        var invoice = NewInvoice(customer.Id, "BAD-1", 100m, 0m, 14m);
        invoice.Total = invoice.Total + 0.5m;
        db.Invoices.Add(invoice);

        var act = () => db.SaveChanges();
        act.Should().Throw<DbUpdateException>();
    }

    [Fact]
    public void Upgrade_rebuilds_an_old_database_that_has_the_strict_constraint()
    {
        var (scope, db) = BuildApp("upgrade");
        var customer = EnsureCustomer(db);
        db.Invoices.Add(NewInvoice(customer.Id, "KEEP-1", 250.55m, 0m, 35.08m));
        db.SaveChanges();

        // نرجّع القاعدة لشكلها القديم: نفس الجدول بالقيد الصارم (مساواة REAL).
        var script = db.Database.GenerateCreateScript();
        var start = script.IndexOf("CREATE TABLE \"Invoices\"", StringComparison.Ordinal);
        var end = script.IndexOf(");", start, StringComparison.Ordinal);
        var ddl = System.Text.RegularExpressions.Regex.Replace(
            script[start..(end + 2)],
            "ABS\\(.*?<=\\s*100",
            "CAST(\"Total\" AS REAL) = CAST(\"Subtotal\" AS REAL) + CAST(\"AdditionAmount\" AS REAL) + CAST(\"VatAmount\" AS REAL)",
            System.Text.RegularExpressions.RegexOptions.Singleline);
        ddl.Should().Contain("CAST(\"Total\" AS REAL) =");

        var connectionString = db.Database.GetDbConnection().ConnectionString;
        using (var connection = new SqliteConnection(connectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"""
                PRAGMA foreign_keys=OFF;
                ALTER TABLE "Invoices" RENAME TO "Invoices_old";
                {ddl};
                INSERT INTO "Invoices" SELECT * FROM "Invoices_old";
                DROP TABLE "Invoices_old";
                """;
            command.ExecuteNonQuery();
        }

        db.ChangeTracker.Clear();
        var upgrade = scope.ServiceProvider.GetRequiredService<DatabaseUpgradeService>()
            .UpgradeAsync().GetAwaiter().GetResult();
        upgrade.IsSuccess.Should().BeTrue(upgrade.IsFailure ? upgrade.Error.Message : string.Empty);

        var after = db.Database.SqlQueryRaw<string>(
            "SELECT sql AS Value FROM sqlite_master WHERE type='table' AND name='Invoices'").ToList();
        after.Single().Should().Contain("<= 100"); // ١٠٠ وحدة تخزين = ٠٫٠١ جنيه بعد التحويل لعدد صحيح ×١٠^٤
        db.ChangeTracker.Clear();
        db.Invoices.Count(i => i.InvoiceNumber == "KEEP-1").Should().Be(1);

        // الفاتورة اللي كانت بتترفض بالمساواة الصارمة بقت تتقبل.
        var tricky = NewInvoice(customer.Id, "AFTER-1", 0.1m, 0.2m, 0m);
        db.Invoices.Add(tricky);
        var act = () => db.SaveChanges();
        act.Should().NotThrow();
    }
}
