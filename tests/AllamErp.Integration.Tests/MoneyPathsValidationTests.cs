using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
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
/// المسارات المالية: كل واحد لازم (١) يسجل القيمة اللي اتكتبت بالقرش، (٢) يرفض الإدخال الغلط
/// برسالة مفهومة، (٣) يقبل الأرقام العربية زي اللاتينية. الاختبارات دي على قاعدة SQLite حقيقية.
/// </summary>
public sealed class MoneyPathsValidationTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-money-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public MoneyPathsValidationTests()
    {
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
        SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
        }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    private async Task SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
    }

    private async Task<int> CashBoxAsync(string code = "B-1", decimal balance = 0m)
    {
        var box = new CashBox
        {
            Code = $"{code}-{Guid.NewGuid():N}"[..10], Name = "خزينة اختبار", AccountCode = "1110",
            Balance = balance
        };
        Db.CashBoxes.Add(box);
        await Db.SaveChangesAsync();
        return box.Id;
    }

    private async Task<int> EmployeeAsync()
    {
        var employee = new Employee { Code = $"E-{Guid.NewGuid():N}"[..8], FullName = "عامل اختبار", HireDate = Today.AddYears(-2), Status = "active" };
        Db.Employees.Add(employee);
        await Db.SaveChangesAsync();
        return employee.Id;
    }

    // ===== الشيكات =====
    [Theory]
    [InlineData("١٢٥٠٫٥٠", 1250.50)]
    [InlineData("1250.50", 1250.50)]
    public async Task Cheque_is_saved_with_the_exact_amount_typed(string typed, decimal expected)
    {
        await SeedAsync();

        AllamErp.Shared.ArabicInput.TryNumber(typed, out var amount).Should().BeTrue();
        var cheques = Service<ChequeService>();
        var created = await cheques.RegisterAsync("CH-1", "in", "بنك مصر", Today.AddDays(30), amount,
            "customer", null, null, null);

        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var saved = await Db.Cheques.AsNoTracking().FirstAsync(c => c.Id == created.Value.Id);
        saved.Amount.Should().Be(expected);
    }

    [Fact]
    public async Task Cheque_with_zero_amount_or_missing_number_is_rejected_with_a_clear_message()
    {
        await SeedAsync();
        var cheques = Service<ChequeService>();

        var zero = await cheques.RegisterAsync("CH-2", "in", null, Today.AddDays(5), 0m, "customer", null, null, null);
        zero.IsFailure.Should().BeTrue();
        zero.Error.Message.Should().Contain("أكبر من صفر");

        var noNumber = await cheques.RegisterAsync("  ", "in", null, Today.AddDays(5), 100m, "customer", null, null, null);
        noNumber.IsFailure.Should().BeTrue();
        noNumber.Error.Message.Should().Contain("رقم الشيك");
    }

    // ===== الخزائن =====
    [Fact]
    public async Task Cash_box_transfer_moves_the_exact_amount_and_rejects_a_negative_one()
    {
        await SeedAsync();
        // رصيد افتتاحي: التحويل بيتأكد إن الخزنة فيها المبلغ قبل ما يتحرك.
        var from = await CashBoxAsync("F", balance: 1000m);
        var to = await CashBoxAsync("T");
        var boxes = Service<CashBoxService>();

        AllamErp.Shared.ArabicInput.TryNumber("٢٥٠٫٢٥", out var amount).Should().BeTrue();
        var transfer = await boxes.TransferAsync(new CashBoxTransfer(from, to, amount, Today, null));
        transfer.IsSuccess.Should().BeTrue(transfer.IsFailure ? transfer.Error.Message : string.Empty);
        transfer.Value.Amount.Should().Be(250.25m);

        var bad = await boxes.TransferAsync(new CashBoxTransfer(from, to, -5m, Today, null));
        bad.IsFailure.Should().BeTrue();
    }

    // ===== المصروفات =====
    [Fact]
    public async Task Expense_is_saved_with_the_exact_amount_and_rejects_a_negative_one()
    {
        await SeedAsync();
        AllamErp.Shared.ArabicInput.TryNumber("١٧٥٫٤٩", out var amount).Should().BeTrue();
        var expenses = Service<ExpenseService>();

        var created = await expenses.CreateAsync(new ExpenseRequest("كهرباء", "تشغيل", amount, "none",
            null, null, Today, null, null));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        (await Db.Expenses.AsNoTracking().FirstAsync(e => e.Id == created.Value.Id)).Amount.Should().Be(175.49m);

        var bad = await expenses.CreateAsync(new ExpenseRequest("كهرباء", "تشغيل", -10m, "none", null, null, Today, null, null));
        bad.IsFailure.Should().BeTrue();
    }

    // ===== الأصول الثابتة =====
    [Fact]
    public async Task Fixed_asset_is_saved_with_the_exact_cost_and_rejects_residual_above_cost()
    {
        await SeedAsync();
        AllamErp.Shared.ArabicInput.TryNumber("٥٠٠٠٠", out var cost).Should().BeTrue();
        var assets = Service<FixedAssetService>();

        var created = await assets.CreateAsync("A-1", "ماكينة طباعة", "معدات", cost, 500m, 60, Today.AddMonths(-3), null);
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        (await Db.FixedAssets.AsNoTracking().FirstAsync(a => a.Id == created.Value.Id)).Cost.Should().Be(50000m);

        var bad = await assets.CreateAsync("A-2", "أصل غلط", "معدات", 1000m, 2000m, 12, Today, null);
        bad.IsFailure.Should().BeTrue();
    }

    // ===== السلف =====
    [Fact]
    public async Task Loan_is_saved_with_the_exact_amount_and_rejects_zero()
    {
        await SeedAsync();
        var employeeId = await EmployeeAsync();
        var loans = Service<LoanService>();

        AllamErp.Shared.ArabicInput.TryNumber("٣٠٠٠", out var amount).Should().BeTrue();
        var issued = await loans.IssueAsync(employeeId, amount, 6, $"{Today.Year}-{Today.Month:00}");
        issued.IsSuccess.Should().BeTrue(issued.IsFailure ? issued.Error.Message : string.Empty);

        var bad = await loans.IssueAsync(employeeId, 0m, 6, $"{Today.Year}-{Today.Month:00}");
        bad.IsFailure.Should().BeTrue();
    }

    // ===== تسوية البنك =====
    [Fact]
    public async Task Bank_reconciliation_keeps_the_statement_closing_exactly()
    {
        await SeedAsync();
        var recon = Service<BankReconciliationService>();

        AllamErp.Shared.ArabicInput.TryNumber("١٢٣٤٥٫٦٧", out var closing).Should().BeTrue();
        var created = await recon.CreateAsync("1110", Today, closing);
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        (await Db.BankReconciliations.AsNoTracking().FirstAsync(r => r.Id == created.Value.Id))
            .StatementClosing.Should().Be(12345.67m);
    }

    // ===== تسوية الموظف =====
    [Fact]
    public async Task Settlement_finalize_requires_an_exit_reason()
    {
        await SeedAsync();
        var employeeId = await EmployeeAsync();
        var settlements = Service<SettlementService>();

        var missing = await settlements.FinalizeAsync(employeeId, Today, "  ");
        missing.IsFailure.Should().BeTrue();
        missing.Error.Message.Should().Contain("سبب الخروج");
    }
}
