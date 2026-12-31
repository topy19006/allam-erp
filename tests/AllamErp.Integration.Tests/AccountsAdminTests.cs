using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الحسابات والمستخدمون والصلاحيات والإعدادات والأدوات: كل خدمة بتتنفذ على قاعدة SQLite حقيقية
/// (نفس قاعدة التطبيق) والداتا بتتقرأ تاني من القاعدة بعد الحفظ.
/// </summary>
public sealed class AccountsAdminTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-admin-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-admin-files-{Guid.NewGuid():N}");

    public AccountsAdminTests()
    {
        Directory.CreateDirectory(_folder);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        SignIn(1, "admin", "مدير النظام", canViewCost: true);
    }

    private void SignIn(int userId, string userName, string roleName, bool canViewCost)
    {
        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = userId,
            UserName = userName,
            FullName = userName,
            RoleName = roleName,
            CanViewCost = canViewCost,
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
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // الملفات المؤقتة مش مشكلة
        }
    }

    private async Task<AppDbContext> SeedAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        return db;
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>
    /// أساس خصم الغياب: اللي بيتحفظ من شاشة الإعدادات لازم يكون بمفردات المحرك نفسه،
    /// عشان المسير يقرأه بدل ما يرجع لأيام الشهر بصمت.
    /// </summary>
    [Fact]
    public async Task Absence_basis_setting_speaks_the_payroll_engine_vocabulary()
    {
        await SeedAsync();
        var settings = Service<AdminSettingsService>();

        // الافتراضي مقروء بمفردات المحرك
        var before = await settings.OperationSettingsAsync();
        AllamErp.Domain.Calculators.PayrollPolicy.IsKnown(before.AbsenceDeductionBasis).Should().BeTrue();

        // كل أساس من الأربعة بينحفظ وبيرجع زي ما هو
        foreach (var basis in AllamErp.Domain.Calculators.PayrollPolicy.All)
        {
            var saved = await settings.SaveOperationSettingsAsync(before with { AbsenceDeductionBasis = basis });
            saved.IsSuccess.Should().BeTrue($"{basis} لازم يتحفظ");
            (await settings.OperationSettingsAsync()).AbsenceDeductionBasis.Should().Be(basis);
        }

        // قيمة قديمة (daily) بتتحول لمفردات المحرك بدل ما ترفض
        (await settings.SaveOperationSettingsAsync(before with { AbsenceDeductionBasis = "daily" })).IsSuccess
            .Should().BeTrue();
        (await settings.OperationSettingsAsync()).AbsenceDeductionBasis
            .Should().Be(AllamErp.Domain.Calculators.PayrollPolicy.CalendarDays);

        // وقيمة مش معروفة بتترفض برسالة بتقول المتاح
        var rejected = await settings.SaveOperationSettingsAsync(before with { AbsenceDeductionBasis = "باليوم" });
        rejected.IsFailure.Should().BeTrue();
        rejected.Error!.Message.Should().Contain("٢٦");
    }

    [Fact]
    public async Task Late_alert_minutes_round_trip_and_rejects_values_outside_zero_to_240()
    {
        await SeedAsync();
        var settings = Service<AdminSettingsService>();

        var initial = await settings.OperationSettingsAsync();
        initial.LateAlertMinutes.Should().Be(15);

        var immediate = await settings.SaveOperationSettingsAsync(initial with { LateAlertMinutes = 0 });
        immediate.IsSuccess.Should().BeTrue();
        (await settings.OperationSettingsAsync()).LateAlertMinutes.Should().Be(0);

        var maxValue = await settings.SaveOperationSettingsAsync(initial with { LateAlertMinutes = 240 });
        maxValue.IsSuccess.Should().BeTrue();
        (await settings.OperationSettingsAsync()).LateAlertMinutes.Should().Be(240);

        var saved = await settings.SaveOperationSettingsAsync(initial with { LateAlertMinutes = 42 });
        saved.IsSuccess.Should().BeTrue();
        (await settings.OperationSettingsAsync()).LateAlertMinutes.Should().Be(42);

        var tooSmall = await settings.SaveOperationSettingsAsync(initial with { LateAlertMinutes = -1 });
        tooSmall.IsFailure.Should().BeTrue();
        tooSmall.Error!.Message.Should().Be("دقائق تنبيه التأخير لازم تكون من ٠ إلى ٢٤٠، والصفر يعني التنبيه فور التأخير");

        var tooLarge = await settings.SaveOperationSettingsAsync(initial with { LateAlertMinutes = 241 });
        tooLarge.IsFailure.Should().BeTrue();
        tooLarge.Error!.Message.Should().Be("دقائق تنبيه التأخير لازم تكون من ٠ إلى ٢٤٠، والصفر يعني التنبيه فور التأخير");
        (await settings.OperationSettingsAsync()).LateAlertMinutes.Should().Be(42);
    }

    [Fact]
    public async Task Cash_box_transfer_moves_balance_and_posts_journal()
    {
        var db = await SeedAsync();
        var cashBoxes = Service<CashBoxService>();
        var clock = Service<IClock>();

        var main = await db.CashBoxes.FirstAsync();
        main.Balance = 1000m;
        db.CashBoxes.Add(new CashBox { Code = "BANK", Name = "بنك", BoxType = "bank", AccountCode = "1120", Balance = 0m });
        await db.SaveChangesAsync();

        var bank = await db.CashBoxes.FirstAsync(b => b.Code == "BANK");
        var transfer = await cashBoxes.TransferAsync(new CashBoxTransfer(main.Id, bank.Id, 400m, clock.Today, "إيداع"));

        transfer.IsSuccess.Should().BeTrue(transfer.IsFailure ? transfer.Error.Message : string.Empty);
        (await db.CashBoxes.AsNoTracking().FirstAsync(b => b.Id == main.Id)).Balance.Should().Be(600m);
        (await db.CashBoxes.AsNoTracking().FirstAsync(b => b.Id == bank.Id)).Balance.Should().Be(400m);

        var debits = await db.JournalLines.SumAsync(l => l.Debit);
        var credits = await db.JournalLines.SumAsync(l => l.Credit);
        debits.Should().Be(credits);

        var tooMuch = await cashBoxes.TransferAsync(new CashBoxTransfer(main.Id, bank.Id, 5000m, clock.Today, null));
        tooMuch.IsFailure.Should().BeTrue();

        var movements = await cashBoxes.MovementsAsync(main.Id, clock.Today, clock.Today);
        movements.Should().ContainSingle(m => m.Out == 400m && m.RunningBalance == 600m);

        (await cashBoxes.ListAsync()).Should().HaveCount(2);
    }

    [Fact]
    public async Task Cheque_collection_posts_and_return_reverses()
    {
        var db = await SeedAsync();
        var cheques = Service<ChequeService>();
        var clock = Service<IClock>();
        var box = await db.CashBoxes.FirstAsync();

        var cheque = await cheques.RegisterAsync("CHQ-1", "in", "البنك الأهلي", clock.Today.AddDays(3), 750m,
            "customer", null, box.Id, null);
        cheque.IsSuccess.Should().BeTrue(cheque.IsFailure ? cheque.Error.Message : string.Empty);

        var due = await cheques.DueSoonAsync(7);
        due.Should().ContainSingle(c => c.ChequeNumber == "CHQ-1" && !c.IsOverdue);

        var collected = await cheques.ChangeStatusAsync(cheque.Value.Id, ChequeStatus.Collected, clock.Today);
        collected.IsSuccess.Should().BeTrue(collected.IsFailure ? collected.Error.Message : string.Empty);

        (await db.CashBoxes.AsNoTracking().FirstAsync(b => b.Id == box.Id)).Balance.Should().Be(750m);
        (await db.Cheques.AsNoTracking().FirstAsync()).Status.Should().Be(ChequeStatus.Collected);

        var returned = await cheques.ChangeStatusAsync(cheque.Value.Id, ChequeStatus.Returned, clock.Today);
        returned.IsSuccess.Should().BeTrue(returned.IsFailure ? returned.Error.Message : string.Empty);
        (await db.CashBoxes.AsNoTracking().FirstAsync(b => b.Id == box.Id)).Balance.Should().Be(0m);

        var debits = await db.JournalLines.SumAsync(l => l.Debit);
        var credits = await db.JournalLines.SumAsync(l => l.Credit);
        debits.Should().Be(credits);
    }

    [Fact]
    public async Task Expense_posts_with_vat_and_recurring_posts_once_per_month()
    {
        var db = await SeedAsync();
        var expenses = Service<ExpenseService>();
        var clock = Service<IClock>();
        var box = await db.CashBoxes.FirstAsync();
        box.Balance = 5000m;
        await db.SaveChangesAsync();

        var created = await expenses.CreateAsync(new ExpenseRequest("كهرباء المصنع", "كهرباء", 1000m, "standard",
            null, box.Id, clock.Today, null, null));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var stored = await db.Expenses.AsNoTracking().FirstAsync();
        stored.VatAmount.Should().Be(140m);
        stored.Status.Should().Be("paid");
        (await db.CashBoxes.AsNoTracking().FirstAsync(b => b.Id == box.Id)).Balance.Should().Be(3860m);

        var recurring = await expenses.SaveRecurringAsync(new RecurringExpense
        {
            Title = "إيجار الورشة", Category = "إيجار", Amount = 2000m, VatTreatment = "none",
            DayOfMonth = 1, StartDate = new DateOnly(clock.Today.Year, 1, 1), IsActive = true
        });
        recurring.IsSuccess.Should().BeTrue();

        var firstRun = await expenses.PostDueRecurringAsync(clock.Today);
        firstRun.IsSuccess.Should().BeTrue(firstRun.IsFailure ? firstRun.Error.Message : string.Empty);
        firstRun.Value.Should().Be(1);

        var secondRun = await expenses.PostDueRecurringAsync(clock.Today);
        secondRun.Value.Should().Be(0, "الشهر اترحل خلاص ومينفعش يتكرر مرتين");

        var rows = await expenses.ListAsync(clock.Today.AddDays(-40), clock.Today, null, null);
        rows.Should().HaveCount(2);
        rows.Sum(r => r.Total).Should().Be(1140m + 2000m);
    }

    [Fact]
    public async Task Fixed_asset_depreciates_once_per_month_and_book_value_moves()
    {
        var db = await SeedAsync();
        var assets = Service<FixedAssetService>();
        var clock = Service<IClock>();

        var asset = await assets.CreateAsync("M-001", "ماكينة طباعة", "معدات", 12000m, 0m, 12,
            new DateOnly(clock.Today.Year, 1, 1), null);
        asset.IsSuccess.Should().BeTrue(asset.IsFailure ? asset.Error.Message : string.Empty);

        var month = clock.Today.ToString("yyyy-MM");
        var run = await assets.DepreciateMonthAsync(month);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
        run.Value.Should().Be(1000m);

        var again = await assets.DepreciateMonthAsync(month);
        again.Value.Should().Be(0m, "نفس الشهر ما بيتكررش");

        (await assets.BookValueAsync(asset.Value.Id, clock.Today)).Should().Be(11000m);

        var rows = await assets.ListAsync();
        rows.Should().ContainSingle(a => a.Code == "M-001" && a.Accumulated == 1000m && a.MonthlyAmount == 1000m);

        var debits = await db.JournalLines.SumAsync(l => l.Debit);
        var credits = await db.JournalLines.SumAsync(l => l.Credit);
        debits.Should().Be(credits);
    }

    [Fact]
    public async Task Bank_reconciliation_matches_by_amount_and_posts_the_difference()
    {
        var db = await SeedAsync();
        var reconciliation = Service<BankReconciliationService>();
        var expenses = Service<ExpenseService>();
        var clock = Service<IClock>();
        var box = await db.CashBoxes.FirstAsync();

        // حركة في الدفاتر على حساب البنك
        var bankAccount = await db.Accounts.FirstAsync(a => a.Code == "1120");
        var equity = await db.AccountMappings.FirstAsync(m => m.MappingKey == AccountKeys.OpeningBalanceEquity);
        var posting = Service<JournalPostingService>();
        var equityAccount = await db.Accounts.FirstAsync(a => a.Code == equity.AccountCode);
        var posted = await posting.PostAsync(new PostJournalRequest(clock.Today, new[]
        {
            new JournalLineRequest(bankAccount.Id, 500m, 0m, null, "إيداع"),
            new JournalLineRequest(equityAccount.Id, 0m, 500m, null, "إيداع")
        }, "manual", "إيداع بنكي"));
        posted.IsSuccess.Should().BeTrue();

        var created = await reconciliation.CreateAsync("1120", clock.Today, 480m);
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        created.Value.LedgerBalance.Should().Be(500m);
        created.Value.Difference.Should().Be(-20m);

        var imported = await reconciliation.ImportLinesAsync(created.Value.Id, new[]
        {
            new StatementLineInput(clock.Today, "REF-1", "إيداع", 500m)
        });
        imported.IsSuccess.Should().BeTrue();

        var matched = await reconciliation.AutoMatchAsync(created.Value.Id);
        matched.Value.Should().Be(1);
        (await reconciliation.LinesAsync(created.Value.Id)).Should().OnlyContain(l => l.IsCleared);

        var difference = await reconciliation.PostDifferenceAsync(created.Value.Id, clock.Today);
        difference.IsSuccess.Should().BeTrue(difference.IsFailure ? difference.Error.Message : string.Empty);

        var closed = await reconciliation.CloseAsync(created.Value.Id);
        closed.IsSuccess.Should().BeTrue(closed.IsFailure ? closed.Error.Message : string.Empty);
        _ = expenses;
        _ = box;
    }

    [Fact]
    public async Task Statements_balance_sheet_cash_flow_vat_and_cost_centers_load()
    {
        await SeedAsync();
        var statements = Service<FinancialStatementsService>();
        var expenses = Service<ExpenseService>();
        var clock = Service<IClock>();
        var center = await _scope.ServiceProvider.GetRequiredService<AppDbContext>().CostCenters.FirstAsync();

        await expenses.CreateAsync(new ExpenseRequest("صيانة", "صيانة", 500m, "standard", center.Id, null,
            clock.Today, null, null));

        var balance = await statements.BalanceSheetAsync(clock.Today);
        balance.Assets.Total.Should().BeGreaterThan(0);
        balance.IsBalanced.Should().BeTrue("الميزانية لازم تتوازن بعد أي قيد");

        var cashFlow = await statements.CashFlowAsync(clock.Today.Year);
        cashFlow.Should().HaveCount(12);
        cashFlow[clock.Today.Month - 1].Month.Should().Be($"{clock.Today.Year:D4}-{clock.Today.Month:D2}");

        var vat = await statements.VatReportAsync(new DateOnly(clock.Today.Year, 1, 1), clock.Today);
        vat.InputVat.Should().Be(70m);

        var centers = await statements.CostCenterReportAsync(new DateOnly(clock.Today.Year, 1, 1), clock.Today);
        centers.Should().Contain(c => c.Code == center.Code && c.Expenses == 500m);
    }

    [Fact]
    public async Task Users_permissions_pin_and_policy_work_end_to_end()
    {
        var db = await SeedAsync();
        var users = Service<UserAdminService>();
        var permissions = Service<PermissionAdminService>();
        var clock = Service<IClock>();

        var salesRole = await db.Roles.FirstAsync(r => r.Name == "Sales");
        var created = await users.CreateAsync("kashier", "كاشير الفرع", salesRole.Id, "Front-Desk@2026", true, null);
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        (await users.ListAsync()).Should().Contain(u => u.UserName == "kashier" && u.MustChangePassword);

        var weak = await users.ChangePasswordAsync(created.Value.Id, "Front-Desk@2026", "12345678");
        weak.IsFailure.Should().BeTrue();

        var changed = await users.ChangePasswordAsync(created.Value.Id, "Front-Desk@2026", "Front-Desk@2027");
        changed.IsSuccess.Should().BeTrue(changed.IsFailure ? changed.Error.Message : string.Empty);

        var reuse = await users.ChangePasswordAsync(created.Value.Id, "Front-Desk@2027", "Front-Desk@2026");
        reuse.IsFailure.Should().BeTrue("منع تكرار آخر كلمات السر");

        var pin = await users.SetPinAsync(created.Value.Id, "4321");
        pin.IsSuccess.Should().BeTrue();

        var pinLogin = await users.PinLoginAsync("kashier", "4321");
        pinLogin.IsSuccess.Should().BeTrue(pinLogin.IsFailure ? pinLogin.Error.Message : string.Empty);
        pinLogin.Value.CanViewCost.Should().BeFalse("دخول الورشة ممنوع يشوف التكلفة");
        pinLogin.Value.Permissions.Keys.Should().BeSubsetOf(new[]
        {
            Modules.Dashboard, Modules.Production, Modules.ProductionLog
        });

        var badPin = await users.PinLoginAsync("kashier", "9999");
        badPin.IsFailure.Should().BeTrue();

        var attempts = await users.AttemptsAsync(clock.Today.AddDays(-1), clock.Today, onlyFailed: false);
        attempts.Should().NotBeEmpty();

        var matrix = await permissions.MatrixAsync(salesRole.Id);
        matrix.Should().HaveCount(Modules.All.Length);
        var changed2 = matrix.Select(m => m.ModuleKey == Modules.Settings
            ? m with { CanView = true, CanEdit = true }
            : m).ToList();
        (await permissions.SaveMatrixAsync(salesRole.Id, changed2)).IsSuccess.Should().BeTrue();
        (await permissions.MatrixAsync(salesRole.Id)).First(m => m.ModuleKey == Modules.Settings).CanEdit.Should().BeTrue();

        (await permissions.SetCanViewCostAsync(salesRole.Id, false)).IsSuccess.Should().BeTrue();
        (await permissions.RolesAsync()).First(r => r.Id == salesRole.Id).CanViewCost.Should().BeFalse();

        (await users.SetActiveAsync(created.Value.Id, false)).IsSuccess.Should().BeTrue();
        (await users.ListAsync()).First(u => u.UserName == "kashier").IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Approvals_gate_sensitive_actions_for_non_managers()
    {
        var db = await SeedAsync();
        var approvals = Service<ApprovalService>();
        var expenses = Service<ExpenseService>();
        var clock = Service<IClock>();

        var expense = await expenses.CreateAsync(new ExpenseRequest("نقل", "نقل وشحن", 100m, "none", null, null,
            clock.Today, null, null));
        expense.IsSuccess.Should().BeTrue();

        // مستخدم بدور مبيعات (مش مدير) بيحاول يحذف
        var salesUser = await db.Users.FirstAsync();
        var salesRole = await db.Roles.FirstAsync(r => r.Name == "Sales");
        var cashier = new User
        {
            UserName = "cashier2", FullName = "كاشير", RoleId = salesRole.Id,
            PasswordHash = "x", CreatedAt = clock.UtcNow
        };
        db.Users.Add(cashier);
        await db.SaveChangesAsync();
        _ = salesUser;

        SignIn(cashier.Id, "cashier2", "مبيعات", canViewCost: false);

        var blocked = await expenses.DeleteAsync(expense.Value.Id, "خطأ إدخال");
        blocked.IsFailure.Should().BeTrue();
        blocked.Error.Code.Should().Be("approval.required");

        var pending = await approvals.ListAsync("pending");
        pending.Should().ContainSingle(p => p.ActionKey == SensitiveActions.ExpenseDelete);

        var selfApprove = await approvals.DecideAsync(pending[0].Id, true, null);
        selfApprove.IsFailure.Should().BeTrue("غير المدير ما يعتمدش");

        // المدير بيعتمد وبعدها الحذف بيمشي
        SignIn(1, "admin", "مدير النظام", canViewCost: true);
        var approved = await approvals.DecideAsync(pending[0].Id, true, "اتأكدت");
        approved.IsSuccess.Should().BeTrue();

        var deleted = await expenses.DeleteAsync(expense.Value.Id, "خطأ إدخال");
        deleted.IsSuccess.Should().BeTrue(deleted.IsFailure ? deleted.Error.Message : string.Empty);
        (await db.Expenses.AsNoTracking().IgnoreQueryFilters().FirstAsync()).IsDeleted.Should().BeTrue();

        var audit = await Service<AuditQueryService>().QueryAsync(null, "approval", null, null);
        audit.Should().NotBeEmpty("الاعتماد بيتسجل في السجل");
    }

    [Fact]
    public async Task Document_numbers_follow_the_configured_rule()
    {
        await SeedAsync();
        var settings = Service<AdminSettingsService>();
        var numbers = Service<IDocumentSequenceService>();
        var clock = Service<IClock>();

        var rules = await settings.NumberRulesAsync();
        rules.Should().NotBeEmpty();

        var invoiceRule = rules.First(r => r.DocType == DocumentNumber.Invoice);
        var saved = await settings.SaveNumberRuleAsync(invoiceRule with { Prefix = "ALLAM", StartNumber = 100, Padding = 5 });
        saved.IsSuccess.Should().BeTrue(saved.IsFailure ? saved.Error.Message : string.Empty);

        var first = await numbers.NextAsync(DocumentNumber.Invoice, clock.Today.Year);
        var second = await numbers.NextAsync(DocumentNumber.Invoice, clock.Today.Year);

        first.Should().Be($"ALLAM-{clock.Today.Year:D4}-00100");
        second.Should().Be($"ALLAM-{clock.Today.Year:D4}-00101");

        var bad = await settings.SaveNumberRuleAsync(invoiceRule with { Prefix = "" });
        bad.IsFailure.Should().BeTrue();

        var audit = await Service<AuditQueryService>().QueryAsync(null, "settings.numbering", null, null);
        audit.Should().ContainSingle(a => a.OldValue != null && a.NewValue != null);
    }

    [Fact]
    public async Task Settings_save_tax_payment_methods_templates_and_log_the_change()
    {
        var db = await SeedAsync();
        var settings = Service<AdminSettingsService>();

        var taxes = await settings.TaxRatesAsync();
        taxes.Should().Contain(t => t.IsDefault);
        var savedTax = await settings.SaveTaxRateAsync(new TaxRateRow(0, "ضريبة جدول", 5m, false, false, "all", true));
        savedTax.IsSuccess.Should().BeTrue();

        var methods = await settings.PaymentMethodsAsync();
        methods.Should().HaveCountGreaterThanOrEqualTo(4);
        var savedMethod = await settings.SavePaymentMethodAsync(new PaymentMethod
        {
            NameAr = "انستاباي", Kind = "wallet", SortOrder = 5, IsActive = true,
            DefaultCashBoxId = await db.CashBoxes.Select(b => b.Id).FirstAsync()
        });
        savedMethod.IsSuccess.Should().BeTrue();

        var templates = await settings.TemplatesAsync();
        templates.Should().HaveCount(4);
        var template = templates.First();
        template.Signature1 = "المحاسب المسؤول";
        (await settings.SaveTemplateAsync(template)).IsSuccess.Should().BeTrue();

        var operations = await settings.OperationSettingsAsync();
        var savedOps = await settings.SaveOperationSettingsAsync(operations with { MinPrintingOrderQty = 250m, AllowedReturnDays = 10 });
        savedOps.IsSuccess.Should().BeTrue();
        (await settings.OperationSettingsAsync()).MinPrintingOrderQty.Should().Be(250m);

        var policy = await Service<UserAdminService>().PasswordPolicyAsync();
        var savedPolicy = await Service<UserAdminService>()
            .SavePasswordPolicyAsync(policy with { MinLength = 10, RequireSymbol = true });
        savedPolicy.IsSuccess.Should().BeTrue();

        var schedule = await settings.BackupScheduleAsync();
        (await settings.SaveBackupScheduleAsync(schedule with { Enabled = true, Time = "23:30", Folder = _folder }))
            .IsSuccess.Should().BeTrue();

        var audit = await Service<AuditQueryService>().QueryAsync(null, "settings.", null, null);
        audit.Should().HaveCountGreaterThanOrEqualTo(4);
    }

    [Fact]
    public async Task Integrity_check_reports_a_broken_entry()
    {
        var db = await SeedAsync();
        var clock = Service<IClock>();
        var integrity = Service<DataIntegrityService>();

        (await integrity.CheckAsync()).Should().OnlyContain(i => i.Code == "ok");

        var account = await db.Accounts.FirstAsync(a => a.Code == "1110");
        var other = await db.Accounts.FirstAsync(a => a.Code == "4110");
        var year = await db.FiscalYears.FirstAsync();
        db.JournalEntries.Add(new JournalEntry
        {
            EntryNumber = "BAD-1", JournalType = "manual", FiscalYear = year.YearCode, EntryDate = clock.Today,
            IsPosted = true, CreatedAt = clock.UtcNow,
            Lines =
            {
                new JournalLine { AccountId = account.Id, Debit = 100m },
                new JournalLine { AccountId = other.Id, Credit = 90m }
            }
        });
        await db.SaveChangesAsync();

        var issues = await integrity.CheckAsync();
        issues.Should().Contain(i => i.Code == "journal.unbalanced");
    }

    [Fact]
    public async Task Excel_import_previews_validates_and_commits_opening_balances()
    {
        var db = await SeedAsync();
        var import = Service<ExcelImportService>();
        var clock = Service<IClock>();

        var template = await import.WriteTemplateAsync(ExcelImportService.KindCustomers, _folder);
        template.IsSuccess.Should().BeTrue(template.IsFailure ? template.Error.Message : string.Empty);

        var path = Path.Combine(_folder, "customers.xlsx");
        using (var workbook = new ClosedXML.Excel.XLWorkbook())
        {
            var sheet = workbook.Worksheets.Add("عملاء");
            var headers = new[] { "Code", "Name", "Phone", "Address", "OpeningBalance", "PaymentTermsDays", "TaxRegNo" };
            for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
            sheet.Cell(2, 1).Value = "C-100";
            sheet.Cell(2, 2).Value = "عميل مستورد";
            sheet.Cell(2, 5).Value = 1500;
            sheet.Cell(3, 1).Value = "C-100";
            sheet.Cell(3, 2).Value = "مكرر";
            workbook.SaveAs(path);
        }

        var preview = await import.PreviewAsync(ExcelImportService.KindCustomers, path);
        preview.IsSuccess.Should().BeTrue(preview.IsFailure ? preview.Error.Message : string.Empty);
        preview.Value.Errors.Should().Contain(e => e.Message.Contains("مكرر"));

        var rejected = await import.CommitAsync(ExcelImportService.KindCustomers, path);
        rejected.IsFailure.Should().BeTrue("ملف فيه أخطاء ما يتحفظش");

        using (var workbook = new ClosedXML.Excel.XLWorkbook())
        {
            var sheet = workbook.Worksheets.Add("عملاء");
            var headers = new[] { "Code", "Name", "Phone", "Address", "OpeningBalance", "PaymentTermsDays", "TaxRegNo" };
            for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
            sheet.Cell(2, 1).Value = "C-100";
            sheet.Cell(2, 2).Value = "عميل مستورد";
            sheet.Cell(2, 5).Value = 1500;
            workbook.SaveAs(path);
        }

        var committed = await import.CommitAsync(ExcelImportService.KindCustomers, path);
        committed.IsSuccess.Should().BeTrue(committed.IsFailure ? committed.Error.Message : string.Empty);
        committed.Value.Should().Be(1);

        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Code == "C-100");
        customer.Balance.Should().Be(1500m);

        // ترحيل الأرصدة الافتتاحية بقيد واحد
        var openingPath = Path.Combine(_folder, "opening.xlsx");
        using (var workbook = new ClosedXML.Excel.XLWorkbook())
        {
            var sheet = workbook.Worksheets.Add("أرصدة");
            var headers = new[] { "Type", "Code", "Name", "Amount" };
            for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
            sheet.Cell(2, 1).Value = "customer";
            sheet.Cell(2, 2).Value = "C-100";
            sheet.Cell(2, 4).Value = 1500;
            workbook.SaveAs(openingPath);
        }

        var opening = await import.CommitAsync(ExcelImportService.KindOpening, openingPath);
        opening.IsSuccess.Should().BeTrue(opening.IsFailure ? opening.Error.Message : string.Empty);
        (await db.JournalEntries.CountAsync(e => e.JournalType == "opening")).Should().Be(1);

        var debits = await db.JournalLines.SumAsync(l => l.Debit);
        var credits = await db.JournalLines.SumAsync(l => l.Credit);
        debits.Should().Be(credits);
        _ = clock;
    }

    [Fact]
    public async Task Full_export_writes_every_table_and_a_database_copy()
    {
        await SeedAsync();
        var export = Service<DataExportService>();

        var result = await export.ExportAllAsync(_folder);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        File.Exists(result.Value.ExcelPath).Should().BeTrue();
        result.Value.Sheets.Should().BeGreaterThan(20);
        result.Value.Rows.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Diagnostics_and_error_log_and_labels_produce_real_output()
    {
        await SeedAsync();
        var diagnostics = Service<DiagnosticsService>();
        var errors = Service<ErrorLogService>();
        var labels = Service<LabelService>();

        var database = await diagnostics.DatabaseAsync();
        database.Should().Contain(d => d.Name == "الاتصال" && d.Status == "ok");

        var clock = await diagnostics.ClockAsync();
        clock.Should().Contain(d => d.Name == "ساعة القاعدة (UTC)");

        await errors.LogAsync("Tools", "خطأ تجريبي", "تفاصيل");
        var recent = await errors.RecentAsync();
        recent.Should().ContainSingle(e => e.Message == "خطأ تجريبي");

        var exported = await errors.ExportAsync(_folder);
        exported.IsSuccess.Should().BeTrue(exported.IsFailure ? exported.Error.Message : string.Empty);
        File.Exists(exported.Value).Should().BeTrue();

        // الخط العربي في الـPDF بييجي من خطوط ويندوز؛ على لينكس بيترجع خطأ واضح بدل ملف ناقص.
        try
        {
            var label = await labels.GenerateAsync(new LabelPrintModel("شبلونة", "SCR-12", "٣ ألوان", null, 1),
                "screen", _folder);
            label.IsSuccess.Should().BeTrue(label.IsFailure ? label.Error.Message : string.Empty);
            new FileInfo(label.Value).Length.Should().BeGreaterThan(500);
        }
        catch (QuestPDF.Drawing.Exceptions.DocumentDrawingException ex)
        {
            ex.Message.Should().Contain("font");
        }
        AdminPdfDocuments.BarcodeModules("SCR-12").Should().StartWith("100101101101").And.Contain("101101011001");
    }

    [Fact]
    public async Task Scheduled_backup_runs_when_due_and_restore_requires_manager()
    {
        var db = await SeedAsync();
        var settings = Service<AdminSettingsService>();
        var scheduled = Service<ScheduledBackupService>();
        var restore = Service<RestoreService>();

        (await settings.SaveBackupScheduleAsync(new BackupScheduleSettings(true, "00:01", _folder, 3)))
            .IsSuccess.Should().BeTrue();

        var run = await scheduled.RunDueAsync();
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
        run.Value.Should().NotBeNull();
        File.Exists(run.Value!).Should().BeTrue();

        var second = await scheduled.RunDueAsync();
        second.Value.Should().BeNull("نسخة واحدة في اليوم");

        (await restore.CanRestoreAsync()).Should().BeTrue();

        var salesRole = await db.Roles.FirstAsync(r => r.Name == "Sales");
        var cashier = new User
        {
            UserName = "cashier3", FullName = "كاشير", RoleId = salesRole.Id,
            PasswordHash = "x", CreatedAt = DateTime.UtcNow
        };
        db.Users.Add(cashier);
        await db.SaveChangesAsync();
        SignIn(cashier.Id, "cashier3", "مبيعات", canViewCost: false);
        (await restore.CanRestoreAsync()).Should().BeFalse();
        (await restore.RestoreAsync(run.Value!, _folder)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Audit_search_finds_a_row_by_entity_number_and_by_reason()
    {
        var db = await SeedAsync();
        var audit = Service<AuditQueryService>();

        db.AuditLogs.Add(new AuditLog
        {
            Action = "invoice.update", EntityName = "Invoice", EntityId = "INV-ZZ-9241",
            Reason = "تصحيح سعر البند", At = DateTime.UtcNow
        });
        db.AuditLogs.Add(new AuditLog
        {
            Action = "party.update", EntityName = "Party", EntityId = "ZZ-9241-PARTY",
            Reason = "تعديل عنوان", At = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var byNumber = await audit.QueryAsync(null, null, null, null, search: "ZZ-9241");
        byNumber.Should().HaveCount(2, "البحث بيطابق رقم الطرف في السجلين");

        var byReason = await audit.QueryAsync(null, null, null, null, search: "تعديل عنوان");
        byReason.Should().Contain(a => a.EntityName == "Party");

        var none = await audit.QueryAsync(null, null, null, null, search: "ZZ-كلمة-مش-موجودة");
        none.Should().BeEmpty("البحث اللي مش بيطابق حاجة بيرجع فاضي");
    }
}
