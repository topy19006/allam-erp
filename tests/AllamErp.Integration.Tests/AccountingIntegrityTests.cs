using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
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
/// القسم ٢ — دقة المحاسبة وسلامة القيود. كل اختبار بيبني قاعدة SQLite حقيقية بنفس حاوية الإنتاج،
/// بيزرع البيانات الأساسية، وبيتحقق من القيد والأرصدة الناتجة.
/// </summary>
public sealed class AccountingIntegrityTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-acct-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public AccountingIntegrityTests()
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

    private async Task SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
    }

    private async Task<int> CustomerAsync(string code = "C-1")
    {
        var customer = new Customer { Code = code, Name = "عميل اختبار", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();
        return customer.Id;
    }

    private async Task<int> SupplierAsync(decimal whtRate = 0m)
    {
        var supplier = new Supplier
        {
            Code = $"S-{Guid.NewGuid():N}"[..10], Name = "مورد اختبار", WhtRatePct = whtRate,
            WhtApplicable = whtRate > 0m, CreatedAt = DateTime.UtcNow
        };
        Db.Suppliers.Add(supplier);
        await Db.SaveChangesAsync();
        return supplier.Id;
    }

    private async Task<int> ItemAsync(decimal avgCost, decimal qty)
    {
        var item = new Item { Sku = $"IT-{Guid.NewGuid():N}"[..10], Name = "صنف اختبار", AvgCost = avgCost, SalePrice = 100m };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();

        var warehouseId = await Db.Warehouses.Select(w => w.Id).FirstAsync();
        Db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = warehouseId, Qty = qty });
        await Db.SaveChangesAsync();
        return item.Id;
    }

    private async Task<int> CashBoxAsync()
    {
        var box = new CashBox { Code = $"B-{Guid.NewGuid():N}"[..8], Name = "خزينة اختبار", AccountCode = "1110" };
        Db.CashBoxes.Add(box);
        await Db.SaveChangesAsync();
        return box.Id;
    }

    private async Task<int> PeriodIdAsync()
    {
        var today = Today;
        return await Db.FiscalPeriods
            .Where(p => p.StartDate <= today && p.EndDate >= today)
            .Select(p => p.Id).FirstAsync();
    }

    // ===== ٢٥: مطابقة ضريبة القيمة المضافة =====

    [Fact]
    public async Task Vat_reconciliation_matches_invoice_with_its_journal_entry()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();

        var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);

        var tax = Service<TaxReconciliationService>();
        var report = await tax.ReconcileAsync(Today, Today);

        report.InvoiceVat.Should().Be(140m);
        report.LedgerOutputVat.Should().Be(140m);
        report.OutputDifference.Should().Be(0m);
        report.Differences.Should().BeEmpty();
        report.IsClean.Should().BeTrue();
    }

    [Fact]
    public async Task Vat_reconciliation_flags_a_document_whose_entry_does_not_carry_its_tax()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();
        var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));

        // تعديل ضريبة الفاتورة بعد الترحيل — المطابقة لازم تكشف الفرق
        var stored = await Db.Invoices.FirstAsync(i => i.Id == invoice.Value.Id);
        stored.VatAmount = 150m;
        stored.Total = 1150m; // القيد لسه فيه ١٤٠ — المطابقة لازم تكشف الفرق
        await Db.SaveChangesAsync();

        var report = await Service<TaxReconciliationService>().ReconcileAsync(Today, Today);
        report.IsClean.Should().BeFalse();
        report.Differences.Should().ContainSingle(d => d.Difference == 10m);
    }

    [Fact]
    public async Task Annual_tax_review_is_clean_for_a_year_of_reconciled_invoices()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();
        await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 500m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));

        var review = await Service<TaxReconciliationService>().AnnualReviewAsync(Today.Year);
        review.Months.Should().HaveCount(12);
        review.Months[Today.Month - 1].Difference.Should().Be(0m);
        review.InvoiceOutputVat.Should().Be(70m);
    }

    // ===== ٢٦: ضريبة الخصم والإضافة =====

    [Fact]
    public async Task Supplier_payment_withholds_tax_and_issues_a_certificate()
    {
        await SeedAsync();
        var supplierId = await SupplierAsync(whtRate: 5m);
        var boxId = await CashBoxAsync();
        var vouchers = Service<VoucherService>();

        var payment = await vouchers.CreatePaymentAsync(supplierId, boxId, 1000m, Today, "سداد");
        payment.IsSuccess.Should().BeTrue(payment.IsFailure ? payment.Error.Message : string.Empty);
        payment.Value.WhtAmount.Should().Be(50m);
        payment.Value.WhtCertNo.Should().NotBeNullOrWhiteSpace();

        var supplier = await Db.Suppliers.FirstAsync(s => s.Id == supplierId);
        supplier.Balance.Should().Be(-1000m);

        var box = await Db.CashBoxes.FirstAsync(b => b.Id == boxId);
        box.Balance.Should().Be(-950m, "المدفوع نقدًا = الإجمالي ناقص الخصم");

        var certificate = await Service<WhtService>().CertificateAsync(
            (await Db.WhtCertificates.FirstAsync(c => c.VoucherId == payment.Value.Id)).Id);
        certificate!.WhtAmount.Should().Be(50m);
        certificate.GrossAmount.Should().Be(1000m);
        certificate.RatePct.Should().Be(5m);

        var whtAccountId = await Service<JournalPostingService>()
            .ResolveAccountIdAsync(AccountKeys.WithholdingTax);
        var credit = await Db.JournalLines.Where(l => l.JournalEntryId == payment.Value.JournalEntryId
                                                     && l.AccountId == whtAccountId).SumAsync(l => l.Credit);
        credit.Should().Be(50m);
    }

    // ===== ٢٧: تعدد العملات =====

    [Fact]
    public async Task Foreign_currency_invoice_posts_the_base_amount_and_books_the_fx_difference_on_collection()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var boxId = await CashBoxAsync();
        var currencies = Service<CurrencyService>();

        var rate = await currencies.SaveRateAsync("USD", "دولار", 50m, Today.AddDays(-1));
        rate.IsSuccess.Should().BeTrue(rate.IsFailure ? rate.Error.Message : string.Empty);

        var sales = Service<SalesService>();
        var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "قماش مستورد", 1m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null, CurrencyCode: "USD"));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);

        invoice.Value.CurrencyCode.Should().Be("USD");
        invoice.Value.FxRate.Should().Be(50m);
        invoice.Value.Total.Should().Be(114m);
        invoice.Value.BaseTotal.Should().Be(5700m);

        var customer = await Db.Customers.FirstAsync(c => c.Id == customerId);
        customer.Balance.Should().Be(5700m, "الرصيد بالعملة الأساسية");

        var payment = await sales.AddPaymentAsync(invoice.Value.Id, 114m, Today, "cash", boxId,
            fxRate: 52m);
        payment.IsSuccess.Should().BeTrue(payment.IsFailure ? payment.Error.Message : string.Empty);
        payment.Value.BaseAmount.Should().Be(5928m);
        payment.Value.FxDifference.Should().Be(228m);

        var after = await Db.Customers.FirstAsync(c => c.Id == customerId);
        after.Balance.Should().Be(0m, "الفاتورة اتقفلت بسعرها والفرق راح لحساب فروق العملة");

        var fxAccountId = await Service<JournalPostingService>().ResolveAccountIdAsync(AccountKeys.FxDifference);
        var credit = await Db.JournalLines.Where(l => l.JournalEntryId == payment.Value.JournalEntryId
                                                     && l.AccountId == fxAccountId).SumAsync(l => l.Credit);
        credit.Should().Be(228m);
    }

    // ===== ٢٨: تكلفة البضاعة المباعة =====

    [Fact]
    public async Task Invoice_posts_cost_of_goods_sold_from_weighted_average_and_takes_stock_out()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var itemId = await ItemAsync(avgCost: 50m, qty: 100m);
        var sales = Service<SalesService>();

        var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, itemId, "تيشيرت", 10m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);

        var stored = await Db.Invoices.FirstAsync(i => i.Id == invoice.Value.Id);
        stored.CogsPosted.Should().BeTrue();
        stored.CogsAmount.Should().Be(500m);
        stored.CogsJournalEntryId.Should().NotBeNull();

        var balance = await Db.StockBalances.FirstAsync(b => b.ItemId == itemId);
        balance.Qty.Should().Be(90m);

        var profit = await Service<InvoiceCostingService>().GrossProfitAsync(Today, Today);
        var row = profit.Should().ContainSingle(p => p.InvoiceId == invoice.Value.Id).Subject;
        row.NetSales.Should().Be(1000m);
        row.Cogs.Should().Be(500m);
        row.GrossProfit.Should().Be(500m);
        row.MarginPct.Should().Be(50m);
    }

    // ===== ٣٢: أرصدة افتتاحية =====

    [Fact]
    public async Task Opening_balances_are_refused_when_unbalanced_and_posted_as_one_entry_when_balanced()
    {
        await SeedAsync();
        var close = Service<PeriodCloseService>();

        var unbalanced = await close.PostOpeningAsync(Today, new[]
        {
            new OpeningBalanceLine("customer", "عميل أ", 5000m, 0m, null),
            new OpeningBalanceLine("supplier", "مورد أ", 0m, 3000m, null)
        });
        unbalanced.IsFailure.Should().BeTrue();
        unbalanced.Error.Code.Should().Be("opening.unbalanced");

        var openingItemId = await ItemAsync(avgCost: 1000m, qty: 0m);
        var openingWarehouseId = await Db.Warehouses.Select(w => w.Id).FirstAsync();

        var balanced = await close.PostOpeningAsync(Today, new[]
        {
            new OpeningBalanceLine("customer", "عميل أ", 5000m, 0m, null),
            new OpeningBalanceLine("supplier", "مورد أ", 0m, 3000m, null),
            // سطر المخزون بقى لازم يحدد الصنف والمخزن والكمية — وإلا القيد يتعمل والمخزن يفضل فاضي.
            new OpeningBalanceLine("stock", "مخزون افتتاحي", 0m, 2000m, null,
                ItemId: openingItemId, WarehouseId: openingWarehouseId, Qty: 2m)
        });
        balanced.IsSuccess.Should().BeTrue(balanced.IsFailure ? balanced.Error.Message : string.Empty);
        balanced.Value.JournalType.Should().Be("opening");

        var lines = await Db.JournalLines.Where(l => l.JournalEntryId == balanced.Value.Id).ToListAsync();
        lines.Sum(l => l.Debit).Should().Be(lines.Sum(l => l.Credit));
    }

    // ===== ٣٣: القيود اليدوية =====

    [Fact]
    public async Task Manual_journal_stays_a_draft_until_approved()
    {
        await SeedAsync();
        var posting = Service<JournalPostingService>();
        var expenseId = await posting.ResolveAccountIdAsync(AccountKeys.OperatingExpenses);
        var cashId = await posting.ResolveAccountIdAsync(AccountKeys.Cash);

        var manual = Service<ManualJournalService>();
        var draft = await manual.CreateDraftAsync(Today, new[]
        {
            new JournalLineRequest(expenseId!.Value, 250m, 0m, null, "مصروف يدوي"),
            new JournalLineRequest(cashId!.Value, 0m, 250m, null, "دفع نقدي")
        }, "تسوية يدوية بسيطة");

        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);
        draft.Value.IsPosted.Should().BeFalse();
        draft.Value.EntryNumber.Should().StartWith("DR-");

        var cashAccount = await Db.Accounts.FirstAsync(a => a.Id == cashId);
        cashAccount.Balance.Should().Be(0m, "المسودة ما بتأثرش على الأرصدة");

        var approved = await manual.ApproveAsync(draft.Value.Id);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);
        approved.Value.IsPosted.Should().BeTrue();
        approved.Value.EntryNumber.Should().StartWith(DocumentNumber.JournalEntry);
        approved.Value.ApprovedByUserId.Should().Be(1);

        var cashAfter = await Db.Accounts.FirstAsync(a => a.Id == cashId);
        cashAfter.Balance.Should().Be(-250m);
    }

    [Fact]
    public async Task Manual_journal_requires_a_reason()
    {
        await SeedAsync();
        var posting = Service<JournalPostingService>();
        var expenseId = await posting.ResolveAccountIdAsync(AccountKeys.OperatingExpenses);
        var cashId = await posting.ResolveAccountIdAsync(AccountKeys.Cash);

        var draft = await Service<ManualJournalService>().CreateDraftAsync(Today, new[]
        {
            new JournalLineRequest(expenseId!.Value, 100m, 0m, null, "بند"),
            new JournalLineRequest(cashId!.Value, 0m, 100m, null, "دفع")
        }, " ");

        draft.IsFailure.Should().BeTrue();
        draft.Error.Code.Should().Be("manual.reason");
    }

    // ===== ٣٤: جرد الكاش =====

    [Fact]
    public async Task Cash_count_posts_the_variance_and_sets_the_box_to_the_counted_amount()
    {
        await SeedAsync();
        var boxId = await CashBoxAsync();
        var box = await Db.CashBoxes.FirstAsync(b => b.Id == boxId);
        box.Balance = 500m;
        await Db.SaveChangesAsync();

        var count = await Service<CashCountService>().CountAsync(boxId, Today, 480m, "عجز ٢٠ جنيه");
        count.IsSuccess.Should().BeTrue(count.IsFailure ? count.Error.Message : string.Empty);
        count.Value.Difference.Should().Be(-20m);
        count.Value.JournalEntryId.Should().NotBeNull();

        var after = await Db.CashBoxes.FirstAsync(b => b.Id == boxId);
        after.Balance.Should().Be(480m);

        var varianceId = await Service<JournalPostingService>().ResolveAccountIdAsync(AccountKeys.CashVariance);
        var debit = await Db.JournalLines
            .Where(l => l.JournalEntryId == count.Value.JournalEntryId && l.AccountId == varianceId)
            .SumAsync(l => l.Debit);
        debit.Should().Be(20m);
    }

    // ===== ٣٥: مطابقة المخزون مع الدفاتر =====

    [Fact]
    public async Task Inventory_reconciliation_reports_the_difference_with_the_ledger()
    {
        await SeedAsync();
        await ItemAsync(avgCost: 50m, qty: 100m);

        var recon = Service<AccountingReconciliationService>();
        var before = await recon.InventoryAsync(Today);
        before.StockValue.Should().Be(5000m);
        before.LedgerValue.Should().Be(0m);
        before.IsMatched.Should().BeFalse();

        var posting = Service<JournalPostingService>();
        var inventoryId = await posting.ResolveAccountIdAsync(AccountKeys.Inventory);
        var equityId = await posting.ResolveAccountIdAsync(AccountKeys.OpeningBalanceEquity);
        await posting.PostAsync(new PostJournalRequest(Today, new[]
        {
            new JournalLineRequest(inventoryId!.Value, 5000m, 0m, null, "رصيد مخزون افتتاحي"),
            new JournalLineRequest(equityId!.Value, 0m, 5000m, null, "رصيد افتتاحي")
        }, "opening", "رصيد مخزون افتتاحي"));

        var after = await recon.InventoryAsync(Today);
        after.IsMatched.Should().BeTrue();
        after.Difference.Should().Be(0m);
    }

    // ===== مطابقة الخزائن مع حساب النقدية =====

    [Fact]
    public async Task Cash_reconciliation_names_the_gap_between_boxes_and_the_ledger()
    {
        await SeedAsync();
        var db = Service<AppDbContext>();
        var recon = Service<AccountingReconciliationService>();

        // خزنة برصيد مخزّن ٤٠٠ من غير أي حركة في الأستاذ: الفرق لازم يبان ٤٠٠.
        db.CashBoxes.Add(new CashBox { Code = "CX-T", Name = "خزنة اختبار", Balance = 400m });
        await db.SaveChangesAsync();

        var before = await recon.CashAsync();
        before.BoxesTotal.Should().Be(400m);
        before.LedgerValue.Should().Be(0m);
        before.IsMatched.Should().BeFalse("رصيد الخزنة مش في الدفاتر");
        before.Difference.Should().Be(400m);

        // حركة نقدية في الأستاذ من غير خزنة: نفس الفرق لازم يقلّ بالقيمة دي.
        var posting = Service<JournalPostingService>();
        var cashId = await posting.ResolveAccountIdAsync(AccountKeys.Cash);
        var revenueId = await posting.ResolveAccountIdAsync(AccountKeys.SalesRevenue);
        await posting.PostAsync(new PostJournalRequest(Today, new[]
        {
            new JournalLineRequest(cashId!.Value, 400m, 0m, null, "تحصيل نقدي"),
            new JournalLineRequest(revenueId!.Value, 0m, 400m, null, "إيراد نقدي")
        }, "manual", "تحصيل نقدي", null, null, "حركة بلا خزنة"));

        var after = await recon.CashAsync();
        after.LedgerValue.Should().Be(400m);
        after.IsMatched.Should().BeTrue("الخزنة والدفاتر اتفقوا");
    }

    [Fact]
    public async Task Two_boxes_on_the_same_account_are_compared_as_a_total_not_one_by_one()
    {
        await SeedAsync();
        var db = Service<AppDbContext>();
        var recon = Service<AccountingReconciliationService>();
        var posting = Service<JournalPostingService>();

        var cashId = await posting.ResolveAccountIdAsync(AccountKeys.Cash);
        cashId.Should().NotBeNull("حساب النقدية مربوط في الدليل");
        var cashCode = await db.Accounts.Where(a => a.Id == cashId!.Value).Select(a => a.Code).FirstAsync();

        // خزنتين على نفس الحساب: كل واحدة لوحدها مش هتساوي رصيد الحساب، ومجموعهم هو اللي بيساويه.
        db.CashBoxes.Add(new CashBox { Code = "CX-A", Name = "خزنة أ", Balance = 100m, AccountCode = cashCode });
        db.CashBoxes.Add(new CashBox { Code = "CX-B", Name = "خزنة ب", Balance = 200m, AccountCode = cashCode });
        await db.SaveChangesAsync();

        var revenueId = await posting.ResolveAccountIdAsync(AccountKeys.SalesRevenue);
        await posting.PostAsync(new PostJournalRequest(Today, new[]
        {
            new JournalLineRequest(cashId!.Value, 300m, 0m, null, "تحصيل نقدي"),
            new JournalLineRequest(revenueId!.Value, 0m, 300m, null, "إيراد نقدي")
        }, "manual", "تحصيل نقدي", null, null, "حركة على حساب النقدية"));

        var result = await recon.CashAsync();
        var cash = result.Accounts.Single(a => a.AccountCode == cashCode);

        cash.Boxes.Select(b => b.Name).Should().Contain(new[] { "خزنة أ", "خزنة ب" });
        cash.BoxesTotal.Should().Be(300m);
        cash.LedgerValue.Should().Be(300m);
        cash.IsMatched.Should().BeTrue("المقارنة بإجمالي خزائن الحساب — كل خزنة لوحدها كانت هتطلع فرق وهمي");
    }

    [Fact]
    public async Task A_bank_box_is_reconciled_against_its_own_account_not_the_cash_account()
    {
        await SeedAsync();
        var db = Service<AppDbContext>();
        var recon = Service<AccountingReconciliationService>();
        var posting = Service<JournalPostingService>();

        var cashId = await posting.ResolveAccountIdAsync(AccountKeys.Cash);
        var bankId = await posting.ResolveAccountIdAsync(AccountKeys.Bank);
        cashId.Should().NotBeNull("حساب النقدية مربوط في الدليل");
        bankId.Should().NotBeNull("حساب البنك مربوط في الدليل");

        var cashCode = await db.Accounts.Where(a => a.Id == cashId!.Value).Select(a => a.Code).FirstAsync();
        var bankCode = await db.Accounts.Where(a => a.Id == bankId!.Value).Select(a => a.Code).FirstAsync();
        bankCode.Should().NotBe(cashCode, "البنك والنقدية حسابين مختلفين");

        db.CashBoxes.Add(new CashBox { Code = "CX-C", Name = "خزنة نقدية", Balance = 50m, AccountCode = cashCode });
        db.CashBoxes.Add(new CashBox { Code = "BN-1", Name = "حساب بنكي", Balance = 900m, AccountCode = bankCode });
        await db.SaveChangesAsync();

        var result = await recon.CashAsync();
        var cash = result.Accounts.Single(a => a.AccountCode == cashCode);
        var bank = result.Accounts.Single(a => a.AccountCode == bankCode);

        cash.BoxesTotal.Should().Be(50m, "رصيد الخزنة البنكية مش داخل في مطابقة النقدية");
        bank.BoxesTotal.Should().Be(900m);
        result.BoxesTotal.Should().Be(950m);
    }

    // ===== ٤٢: مطابقة أرصدة الأطراف =====

    [Fact]
    public async Task Party_balances_can_be_recomputed_from_documents_and_fixed()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();
        await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));

        var recon = Service<AccountingReconciliationService>();
        var rows = await recon.PartyBalancesAsync();
        var row = rows.Should().ContainSingle(r => r.Kind == "customer" && r.Id == customerId).Subject;
        row.ComputedBalance.Should().Be(1140m);

        var fixedCount = await recon.RebalancePartiesAsync(apply: true);
        fixedCount.IsSuccess.Should().BeTrue();

        var customer = await Db.Customers.FirstAsync(c => c.Id == customerId);
        customer.Balance.Should().Be(1140m);
    }

    // ===== ٤١: فروق التقريب =====

    [Fact]
    public async Task Receipt_with_extra_decimals_books_the_rounding_difference()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var boxId = await CashBoxAsync();

        var receipt = await Service<VoucherService>().CreateReceiptAsync(customerId, boxId, 100.005m, Today,
            Array.Empty<VoucherAllocationRequest>());
        receipt.IsSuccess.Should().BeTrue(receipt.IsFailure ? receipt.Error.Message : string.Empty);

        var box = await Db.CashBoxes.FirstAsync(b => b.Id == boxId);
        box.Balance.Should().Be(100.01m, "التحصيل النقدي بيتقرّب لأصغر وحدة عملة");

        var rounding = await Db.RoundingEntries.FirstAsync(r => r.SourceId == receipt.Value.Id);
        rounding.Amount.Should().Be(-0.005m);
        rounding.Posted.Should().BeTrue();

        var total = await Service<RoundingService>().TotalAsync(Today, Today);
        total.Should().Be(-0.005m);
    }

    [Fact]
    public async Task Pending_rounding_entries_are_posted_once_per_month()
    {
        await SeedAsync();
        var rounding = Service<RoundingService>();
        await rounding.RecordAsync(Today, "test", null, 1.25m);
        await rounding.RecordAsync(Today, "test", null, -0.25m);

        var posted = await rounding.PostPendingAsync(Today.ToString("yyyy-MM"));
        posted.IsSuccess.Should().BeTrue(posted.IsFailure ? posted.Error.Message : string.Empty);
        posted.Value.Should().NotBeNull();

        var again = await rounding.PostPendingAsync(Today.ToString("yyyy-MM"));
        again.Value.Should().BeNull("مفيش فروق جديدة تترحّل تاني");
    }

    // ===== ٤٦: سجل تغيير الأسعار =====

    [Fact]
    public async Task Changing_an_item_price_is_logged_with_old_and_new_values()
    {
        await SeedAsync();
        var itemId = await ItemAsync(avgCost: 50m, qty: 10m);

        var result = await Service<PriceChangeService>().UpdatePricesAsync(itemId, salePrice: 120m, avgCost: 55m,
            reason: "زيادة أسعار الخامات");
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var changes = await Service<PriceChangeService>().ChangedAsync(Today, Today);
        changes.Should().HaveCount(2);
        changes.Should().Contain(c => c.Kind == "sale" && c.OldValue == 100m && c.NewValue == 120m);
        changes.Should().Contain(c => c.Kind == "cost" && c.OldValue == 50m && c.NewValue == 55m);
        changes.Should().OnlyContain(c => c.ChangedByName == "محمد علام");
    }

    // ===== ٥٠: فجوات الترقيم =====

    [Fact]
    public async Task Number_gap_report_shows_the_missing_number_and_its_reason()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();

        for (var i = 0; i < 3; i++)
        {
            await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
                new[] { new SalesLineRequest(1, null, $"خدمة {i}", 1m, 100m, 0m, 14m) },
                DiscountKind.None, 0m, 0m, null));
        }

        var second = await Db.Invoices.OrderBy(i => i.Id).Skip(1).FirstAsync();
        var secondLines = await Db.InvoiceLines.Where(l => l.InvoiceId == second.Id).ToListAsync();
        Db.InvoiceLines.RemoveRange(secondLines);
        Db.Invoices.Remove(second);
        await Db.SaveChangesAsync();

        var gaps = Service<NumberGapService>();
        var report = await gaps.ReportAsync(DocumentNumber.Invoice, Today.Year);
        report.Gaps.Should().ContainSingle();
        report.Gaps[0].MissingNumber.Should().Be(2);

        await gaps.RecordAsync(DocumentNumber.Invoice, Today.Year, 2, "اتشالت بالخطأ بعد الطباعة");
        var withReason = await gaps.ReportAsync(DocumentNumber.Invoice, Today.Year);
        withReason.Gaps[0].Reason.Should().Be("اتشالت بالخطأ بعد الطباعة");
    }

    // ===== ٤٨ + ٣١: قفل المستند والإلغاء بقيد عكسي =====

    [Fact]
    public async Task Invoice_with_a_payment_cannot_be_cancelled()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var boxId = await CashBoxAsync();
        var sales = Service<SalesService>();

        var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        await sales.AddPaymentAsync(invoice.Value.Id, 114m, Today, "cash", boxId);

        var guard = Service<DocumentGuardService>();
        var block = await guard.InvoiceAsync(invoice.Value.Id);
        block.CanEdit.Should().BeFalse();
        block.Reason.Should().Contain("تحصيل");

        var cancel = await guard.CancelInvoiceAsync(invoice.Value.Id, "طلب العميل", Today);
        cancel.IsFailure.Should().BeTrue();
        cancel.Error.Code.Should().Be("invoice.paid");
    }

    [Fact]
    public async Task Cancelling_an_invoice_posts_a_linked_reversal_and_returns_the_stock()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var itemId = await ItemAsync(avgCost: 50m, qty: 100m);
        var sales = Service<SalesService>();

        var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, itemId, "تيشيرت", 10m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));

        var guard = Service<DocumentGuardService>();
        var cancel = await guard.CancelInvoiceAsync(invoice.Value.Id, "فاتورة مكررة", Today);
        cancel.IsSuccess.Should().BeTrue(cancel.IsFailure ? cancel.Error.Message : string.Empty);
        cancel.Value.Status.Should().Be(InvoiceStatus.Cancelled);

        var reversal = await Db.JournalEntries
            .FirstOrDefaultAsync(e => e.ReversedEntryId == invoice.Value.JournalEntryId);
        reversal.Should().NotBeNull();
        reversal!.ReversalReason.Should().Contain("فاتورة مكررة");

        var balance = await Db.StockBalances.FirstAsync(b => b.ItemId == itemId);
        balance.Qty.Should().Be(100m, "البضاعة رجعت للمخزن");

        var customer = await Db.Customers.FirstAsync(c => c.Id == customerId);
        customer.Balance.Should().Be(0m);
    }

    // ===== ٤٩ + ٣٠: قائمة التحقق وإقفال السنة =====

    [Fact]
    public async Task Pre_close_checklist_blocks_a_period_with_an_unapproved_draft()
    {
        await SeedAsync();
        var periodId = await PeriodIdAsync();
        var posting = Service<JournalPostingService>();
        var expenseId = await posting.ResolveAccountIdAsync(AccountKeys.OperatingExpenses);
        var cashId = await posting.ResolveAccountIdAsync(AccountKeys.Cash);

        await Service<ManualJournalService>().CreateDraftAsync(Today, new[]
        {
            new JournalLineRequest(expenseId!.Value, 10m, 0m, null, "بند"),
            new JournalLineRequest(cashId!.Value, 0m, 10m, null, "دفع")
        }, "مسودة مفتوحة");

        var checklist = await Service<PeriodCloseService>().ChecklistAsync(periodId);
        checklist.CanClose.Should().BeFalse();
        checklist.Failures.Should().Contain(f => f.Code == "journal.drafts");

        var close = await Service<PeriodCloseService>().CloseGuardedAsync(periodId, runDepreciation: false);
        close.IsFailure.Should().BeTrue();
        close.Error.Code.Should().Be("period.checklist");
    }

    [Fact]
    public async Task Closing_the_year_moves_profit_to_retained_earnings_and_opens_the_next_year()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        var sales = Service<SalesService>();
        await sales.CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));

        var year = await Db.FiscalYears.FirstAsync(y => y.YearCode == Today.Year);
        var retainedBefore = await Db.Accounts.AsNoTracking().FirstAsync(a => a.Code == "3120");

        // إقفال السنة محتاج تأكيد كلمة مرور ونسخة احتياطية حديثة زي إقفال الفترة.
        Db.BackupLogs.Add(new BackupLog
        {
            FilePath = "test-backup.db", TriggerType = "manual", IntegrityOk = true,
            At = Service<IClock>().UtcNow
        });
        await Db.SaveChangesAsync();
        Service<ConfirmationTicketStore>().Issue(
            SensitiveActionService.YearClose, 1, Service<IClock>().UtcNow);

        var closed = await Service<PeriodCloseService>().CloseYearAsync(year.Id, year.EndDate);
        closed.IsSuccess.Should().BeTrue(closed.IsFailure ? closed.Error.Message : string.Empty);

        var retainedAfter = await Db.Accounts.AsNoTracking().FirstAsync(a => a.Code == "3120");
        (retainedBefore.Balance - retainedAfter.Balance).Should().Be(1000m, "صافي الربح اتقفل دائن على الأرباح المحتجزة");

        var revenue = await Db.Accounts.AsNoTracking().FirstAsync(a => a.Code == "4110");
        revenue.Balance.Should().Be(0m, "الإيراد اتصفّر بقيد الإقفال");

        (await Db.FiscalYears.AnyAsync(y => y.YearCode == Today.Year + 1)).Should().BeTrue();
        var periods = await Db.FiscalPeriods.Where(p => p.FiscalYearId == year.Id).ToListAsync();
        periods.Should().OnlyContain(p => p.Status == FiscalStatus.Closed);
    }

    // ===== ٣٦: تحقق المبالغ =====

    [Fact]
    public async Task Invoice_above_the_configured_document_limit_is_refused()
    {
        await SeedAsync();
        var customerId = await CustomerAsync();
        await Service<SettingsService>().SetAsync(AdminSettingKeys.MaxDocumentAmount, "1000");

        var result = await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customerId, Today, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 2000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("sales.amount");
    }

    // ===== ٣٧ + ٣٨: ضريبة كسب العمل والتأمينات في المسير =====

    [Fact]
    public async Task Payroll_deducts_income_tax_and_social_insurance_and_posts_them_as_liabilities()
    {
        await SeedAsync();
        var month = Today.ToString("yyyy-MM");
        Db.Employees.Add(new Employee
        {
            Code = "E-1", FullName = "عامل اختبار", Department = "خياطة", JobTitle = "خياط",
            PayType = "monthly", BaseSalaryOrRate = 6000m, HireDate = Today.AddYears(-2),
            Status = "active", CreatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        var run = await Service<PayrollService>().ComputeAsync(month);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);

        var line = run.Value.Run.Lines.Single();
        line.GrossAmount.Should().Be(6000m);
        // وعاء الضريبة = الإجمالي − تأمينات العامل (قاعدة مصلحة الضرائب: التأمينات بتتخصم قبل الضريبة).
        // ٦٠٠٠ − ٦٦٠ = ٥٣٤٠ شهري × ١٢ = ٦٤٠٨٠ سنوي − ٢٠٠٠٠ إعفاء = ٤٤٠٨٠، منها ٤٠٨٠ × ١٠٪ = ٤٠٨ ÷ ١٢ = ٣٤.
        line.IncomeTaxAmount.Should().Be(34m, "الوعاء بعد التأمينات: ٤٤٠٨٠ سنوي، منها ٤٠٨٠ × ١٠٪ ÷ ١٢");
        line.SocialInsuranceEmployee.Should().Be(660m, "١١٪ من الأجر");
        line.SocialInsuranceEmployer.Should().Be(1125m, "١٨٫٧٥٪ من الأجر");
        line.NetPay.Should().Be(5306m, "٦٠٠٠ − ٦٦٠ تأمينات − ٣٤ ضريبة");

        var taxId = await Service<JournalPostingService>().ResolveAccountIdAsync(AccountKeys.IncomeTaxPayable);
        var taxCredit = await Db.JournalLines
            .Where(l => l.JournalEntryId == run.Value.Run.JournalEntryId && l.AccountId == taxId)
            .SumAsync(l => l.Credit);
        taxCredit.Should().Be(34m);

        var insuranceId = await Service<JournalPostingService>()
            .ResolveAccountIdAsync(AccountKeys.SocialInsurancePayable);
        var insuranceCredit = await Db.JournalLines
            .Where(l => l.JournalEntryId == run.Value.Run.JournalEntryId && l.AccountId == insuranceId)
            .SumAsync(l => l.Credit);
        insuranceCredit.Should().Be(1785m, "حصة العامل + حصة الشركة");
    }

    // ===== ٣٩: مكافأة نهاية الخدمة =====

    [Fact]
    public async Task End_of_service_settlement_uses_the_provision_then_the_expense()
    {
        await SeedAsync();
        var employee = new Employee
        {
            Code = "E-EOS", FullName = "عامل قديم", Department = "خياطة", JobTitle = "خياط",
            PayType = "monthly", BaseSalaryOrRate = 6000m, HireDate = new DateOnly(2016, 1, 1),
            Status = "active", CreatedAt = DateTime.UtcNow
        };
        Db.Employees.Add(employee);
        await Db.SaveChangesAsync();

        var result = await Service<PayrollService>().SettleEndOfServiceAsync(employee.Id, new DateOnly(2026, 1, 1));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        result.Value.Amount.Should().Be(75000m, "١٠ سنوات: ٥ × شهر + ٥ × شهر ونصف = ١٢٫٥ شهر");

        var stored = await Db.Employees.FirstAsync(e => e.Id == employee.Id);
        stored.Status.Should().Be("terminated");
    }
}
