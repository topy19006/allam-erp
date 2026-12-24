using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// قسم الحسابات من أوله لآخره على قاعدة SQLite حقيقية بنفس حاوية الإنتاج:
/// فاتورة بتطلع قيد، والقيد بيطلع ميزان مراجعة متوازن، ودفتر أستاذ، وإقرار ضريبة، وأعمار ديون،
/// وشجرة الحسابات وربط المفاتيح.
/// </summary>
public sealed class AccountingSectionTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-section-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public AccountingSectionTests()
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
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // الملف المؤقت بيتشال مع إعادة التشغيل لو اتمسك لحظة
        }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    private AccountingSectionService Section() => new(
        Db,
        Service<AccountingService>(),
        Service<JournalPostingService>(),
        Service<IAuditWriter>(),
        Service<ICurrentUser>(),
        Service<IClock>());

    private static AccountTreeNode Find(IEnumerable<AccountTreeNode> nodes, string code)
    {
        foreach (var node in nodes)
        {
            if (node.Code == code) return node;
            var child = FindOrNull(node.Children, code);
            if (child is not null) return child;
        }

        throw new InvalidOperationException($"الحساب {code} مش في الشجرة");
    }

    private static AccountTreeNode? FindOrNull(IEnumerable<AccountTreeNode> nodes, string code)
    {
        foreach (var node in nodes)
        {
            if (node.Code == code) return node;
            var child = FindOrNull(node.Children, code);
            if (child is not null) return child;
        }

        return null;
    }

    private async Task SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
    }

    private async Task<int> CustomerAsync()
    {
        var customer = new Customer { Code = "SEC-1", Name = "عميل قسم الحسابات", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();
        return customer.Id;
    }

    private async Task<int> ItemAsync()
    {
        var item = new Item { Sku = "SEC-ITEM", Name = "قميص مطبوع", AvgCost = 60m, SalePrice = 100m };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();

        var warehouseId = await Db.Warehouses.Select(w => w.Id).FirstAsync();
        Db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = warehouseId, Qty = 100m });
        await Db.SaveChangesAsync();
        return item.Id;
    }

    /// <summary>فاتورة ١٠ قطع × ١٠٠ = ١٠٠٠ + ضريبة ١٤٪ = ١١٤٠.</summary>
    private async Task<(int InvoiceId, decimal Total, decimal Vat)> InvoiceAsync(int customerId, int itemId)
    {
        var invoice = await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(
            customerId, Today, Today.AddDays(10),
            new[] { new SalesLineRequest(1, itemId, "قميص مطبوع", 10m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));

        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);
        return (invoice.Value.Id, invoice.Value.Total, invoice.Value.VatAmount);
    }

    // ===== ١ + ٢ + ٣ + ٤ + ٥: دورة كاملة من فاتورة لميزان مراجعة =====

    [Fact]
    public async Task An_invoice_posts_one_entry_and_the_whole_section_agrees_with_it()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var itemId = await ItemAsync();
        var (invoiceId, total, vat) = await InvoiceAsync(customerId, itemId);

        total.Should().Be(1140m);
        vat.Should().Be(140m);

        // ١) الفاتورة طلعت قيد مبيعات مرحّل مربوط بيها (ومعاه قيد تكلفة البضاعة المباعة)
        var entries = await Db.JournalEntries.Include(e => e.Lines)
            .Where(e => e.ReferenceType == nameof(Invoice) && e.ReferenceId == invoiceId)
            .ToListAsync();
        var entry = entries.Single(e => e.Description!.StartsWith("فاتورة مبيعات"));
        entry.IsPosted.Should().BeTrue();
        entry.Lines.Sum(l => l.Debit).Should().Be(total);
        entry.Lines.Sum(l => l.Credit).Should().Be(total);
        entries.Should().OnlyContain(e => e.IsPosted);

        // ٢) ميزان المراجعة متوازن والمدينون عليهم إجمالي الفاتورة
        var accounting = Service<AccountingService>();
        var monthStart = new DateOnly(Today.Year, Today.Month, 1);
        var trial = await accounting.TrialBalanceAsync(monthStart, Today);

        trial.Sum(r => r.Debit).Should().Be(trial.Sum(r => r.Credit));
        var receivable = trial.Single(r => r.Code == "1210");
        receivable.Debit.Should().Be(total);
        trial.Single(r => r.Code == "2120").Credit.Should().Be(vat);

        // ٣) لوحة القسم: متوازن، والمدينون والضريبة زي الدفاتر
        var section = Section();
        var hub = await section.HubAsync(Today);
        hub.IsBalanced.Should().BeTrue();
        hub.Receivable.Should().Be(total);
        hub.VatDue.Should().Be(vat);
        hub.AccountCount.Should().BeGreaterThan(30);
        hub.RecentEntries.Should().NotBeEmpty();

        // ٤) دفتر الأستاذ: رصيد افتتاحي صفر، حركة واحدة، والرصيد النهائي إجمالي الفاتورة
        var receivableAccount = await Db.Accounts.SingleAsync(a => a.Code == "1210");
        var ledger = await section.LedgerAsync(receivableAccount.Id, monthStart, Today);
        ledger.Should().NotBeNull();
        ledger!.Opening.Should().Be(0m);
        ledger.Lines.Should().HaveCount(1);
        ledger.Lines[0].EntryNumber.Should().Be(entry.EntryNumber);
        ledger.TotalDebit.Should().Be(total);
        ledger.Closing.Should().Be(total);

        // ٥) إقرار الضريبة: الشهر ده مخرجات ١٤٠ ومستند واحد على الأقل
        var vatReport = await section.VatYearAsync(Today.Year);
        var month = vatReport.Months[Today.Month - 1];
        month.OutputVat.Should().Be(vat);
        month.Payable.Should().Be(vat);
        month.InvoiceCount.Should().BeGreaterThanOrEqualTo(1);

        // ٦) أعمار الديون: العميل ظاهر برصيد الفاتورة في خانة «حالي»
        var aging = await section.DebtAgingAsync("customer", Today);
        var customerRow = aging.Rows.Single(r => r.Code == "SEC-1");
        customerRow.Total.Should().Be(total);
        customerRow.Current.Should().Be(total);
        customerRow.Over90.Should().Be(0m);
    }

    // ===== ١: شجرة الحسابات =====

    [Fact]
    public async Task Chart_tree_rolls_child_balances_into_the_parent()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var itemId = await ItemAsync();
        var (_, total, _) = await InvoiceAsync(customerId, itemId);

        var tree = await Section().ChartTreeAsync(includeInactive: false);

        tree.Should().NotBeEmpty();

        var assets = Find(tree, "1");
        assets.IsHeader.Should().BeTrue();
        assets.Children.Should().NotBeEmpty();

        var receivables = Find(tree, "12");
        var customers = Find(tree, "1210");
        customers.OwnBalance.Should().Be(total);
        customers.MappingKeys.Should().Contain(AccountKeys.AccountsReceivable);
        receivables.RollupBalance.Should().Be(total);

        // الرصيد المتراكم = رصيد الحساب + كل ما تحته، في كل مستوى
        foreach (var node in new[] { assets, receivables })
            node.RollupBalance.Should().Be(node.OwnBalance + node.Children.Sum(child => child.RollupBalance));
    }

    [Fact]
    public async Task A_new_leaf_account_is_accepted_and_duplicate_codes_are_refused()
    {
        await SeedAsync();
        var section = Section();

        var created = await section.SaveAccountAsync(new AccountEditRequest(
            null, "1130", "خزينة فرع بلبيس", AccountTaxonomy.Asset, "debit", null, false, true));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var tree = await section.ChartTreeAsync(includeInactive: false);
        var branch = Find(tree, "1130");
        branch.Name.Should().Be("خزينة فرع بلبيس");
        Find(tree, "11").Children.Should().Contain(node => node.Code == "1130");

        var duplicate = await section.SaveAccountAsync(new AccountEditRequest(
            null, "1130", "حساب تاني بنفس الكود", AccountTaxonomy.Asset, "debit", null, false, true));
        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error.Code.Should().Be("accounts.duplicate");

        // كود مش بيبدأ بكود الأب
        var wrongPrefix = await section.SaveAccountAsync(new AccountEditRequest(
            null, "2199", "حساب تحت ١١ بكود من ٢", AccountTaxonomy.Asset, "debit", 2, false, true));
        wrongPrefix.IsFailure.Should().BeTrue();

        // الأب لازم يكون حساب رئيسي — 1110 حساب فرعي
        var leafParent = await Db.Accounts.SingleAsync(a => a.Code == "1110");
        var underLeaf = await section.SaveAccountAsync(new AccountEditRequest(
            null, "1111", "تحت حساب فرعي", AccountTaxonomy.Asset, "debit", leafParent.Id, false, true));
        underLeaf.IsFailure.Should().BeTrue();
        underLeaf.Error.Code.Should().Be("accounts.parentLeaf");
    }

    [Fact]
    public async Task Mapping_a_key_to_the_right_account_works_and_a_wrong_nature_is_refused()
    {
        await SeedAsync();
        var section = Section();

        var before = await section.MappingsAsync();
        before.Should().HaveCount(AccountKeys.All.Length);
        before.Should().OnlyContain(m => !m.IsMissing);

        // مفتاح الخزينة على حساب أصل جديد
        var created = await section.SaveAccountAsync(new AccountEditRequest(
            null, "1130", "خزينة ثانية", AccountTaxonomy.Asset, "debit", null, false, true));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var moved = await section.SaveMappingAsync(AccountKeys.Cash, "1130");
        moved.IsSuccess.Should().BeTrue(moved.IsFailure ? moved.Error.Message : string.Empty);

        var after = await section.MappingsAsync();
        after.Single(m => m.MappingKey == AccountKeys.Cash).AccountCode.Should().Be("1130");

        // مفتاح إيراد على حساب أصل — طبيعة غلط
        var wrongNature = await section.SaveMappingAsync(AccountKeys.SalesRevenue, "1130");
        wrongNature.IsFailure.Should().BeTrue();
        wrongNature.Error.Code.Should().Be("mapping.nature");
    }

    [Fact]
    public async Task An_account_with_movement_cannot_be_deactivated_or_re_coded()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var itemId = await ItemAsync();
        await InvoiceAsync(customerId, itemId);

        var section = Section();
        var receivable = await Db.Accounts.SingleAsync(a => a.Code == "1210");

        var stop = await section.SetAccountActiveAsync(receivable.Id, false);
        stop.IsFailure.Should().BeTrue();
        stop.Error.Code.Should().Be("accounts.inUse");

        var recode = await section.SaveAccountAsync(new AccountEditRequest(
            receivable.Id, "1211", receivable.Name, receivable.AccountType, receivable.NormalSide,
            receivable.ParentId, receivable.IsHeader, receivable.IsActive));
        recode.IsFailure.Should().BeTrue();
        recode.Error.Code.Should().Be("accounts.codeLocked");

        // تغيير الاسم مسموح
        var rename = await section.SaveAccountAsync(new AccountEditRequest(
            receivable.Id, "1210", "عملاء (مدينون) — معدّل", receivable.AccountType, receivable.NormalSide,
            receivable.ParentId, receivable.IsHeader, receivable.IsActive));
        rename.IsSuccess.Should().BeTrue(rename.IsFailure ? rename.Error.Message : string.Empty);
    }
}
