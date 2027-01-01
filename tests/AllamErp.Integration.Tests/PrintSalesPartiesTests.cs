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
/// السلك سكرين والمبيعات والعملاء على SQLite: الخلطة والسقوط، صرف وإرجاع الخامات، الجودة،
/// التسوية والإغلاق، التعديل بموافقة، الربحية، عروض الأسعار، المرتجعات، الكشوف، التحصيل، وحد الائتمان.
/// </summary>
public sealed class PrintSalesPartiesTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-psp-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public PrintSalesPartiesTests()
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
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private SilkScreenService Silk => _scope.ServiceProvider.GetRequiredService<SilkScreenService>();
    private SalesService Sales => _scope.ServiceProvider.GetRequiredService<SalesService>();
    private PartiesQueryService Parties => _scope.ServiceProvider.GetRequiredService<PartiesQueryService>();

    private async Task<(int CustomerId, int ItemId, int WarehouseId, int JobId)> SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        await FiscalYearTestSeed.EnsurePreviousAndCurrentYearAsync(Db, _scope.ServiceProvider.GetRequiredService<IClock>());

        var customer = new Customer { Code = "C-100", Name = "مصنع النور", CreditLimit = 0m };
        Db.Customers.Add(customer);

        var item = new Item { Sku = "INK-1", Name = "حبر بلاستيزول", AvgCost = 350m, BaseUnit = "كجم" };
        Db.Items.Add(item);

        var warehouse = new Warehouse { Code = "WH-1", NameAr = "مخزن الخامات", Kind = "raw" };
        Db.Warehouses.Add(warehouse);
        await Db.SaveChangesAsync();

        Db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = warehouse.Id, Qty = 20m });
        await Db.SaveChangesAsync();

        var job = await Silk.CreateAsync(new SilkJobRequest(null, customer.Id, "شعار أمامي", 500, 2, 2, "بلاستيزول",
            "صدر", "77", "160", null, true, true, null, 22m, new SilkScreenCostingParams(
                InkCostPerKg: 350m, InkGramsPerPrint: 8m, FilmCostPerColor: 50m,
                EmulsionCostPerScreen: 70m, LaborCostPerPiece: 3.5m,
                ElectricityCostPerPiece: 0.5m, CleaningSolventsCostTotal: 150m)));
        job.IsSuccess.Should().BeTrue(job.Error?.Message);

        return (customer.Id, item.Id, warehouse.Id, job.Value.Id);
    }

    [Fact]
    public async Task Tech_sheet_saves_the_mix_sizes_and_fabric_matrix()
    {
        var (_, _, _, jobId) = await SeedAsync();

        var saved = await Silk.SaveTechSheetAsync(jobId,
            new[] { new SilkMixLine(1, "أحمر", "بلاستيزول", "S-1", 1), new SilkMixLine(2, "أزرق", "مائي", "S-2", 2) },
            new[] { new SilkSizeDrop("L", 250, 7m, 12m, 20m), new SilkSizeDrop("XL", 250, 8m, 13m, 22m) },
            new[] { new SilkFabricRow("أبيض", 1, null, new[] { "أحمر", "أزرق" }) });

        saved.IsSuccess.Should().BeTrue(saved.Error?.Message);

        var sheet = await Silk.GetTechSheetAsync(jobId);
        sheet!.Mix.Should().HaveCount(2);
        sheet.Mix.Single(m => m.ColorNo == 2).PrintOrder.Should().Be(2);
        sheet.Sizes.Single(s => s.SizeName == "XL").DropWidthCm.Should().Be(22m);
        sheet.FabricColors.Single().ColorsPrinted.Should().BeEquivalentTo("أحمر", "أزرق");
    }

    [Fact]
    public async Task Issuing_materials_moves_stock_posts_a_journal_and_updates_the_job_cost()
    {
        var (_, itemId, warehouseId, jobId) = await SeedAsync();

        var issue = await Silk.IssueMaterialsAsync(jobId, warehouseId, DateOnly.FromDateTime(DateTime.Today),
            new[] { (itemId, 2m) });
        issue.IsSuccess.Should().BeTrue(issue.Error?.Message);
        issue.Value.TotalCost.Should().Be(700m);

        var balance = await Db.StockBalances.SingleAsync(b => b.ItemId == itemId && b.WarehouseId == warehouseId);
        balance.Qty.Should().Be(18m);

        var job = await Db.PrintingJobs.SingleAsync(j => j.Id == jobId);
        job.MaterialActualCost.Should().Be(700m);

        var returned = await Silk.ReturnMaterialsAsync(jobId, warehouseId, DateOnly.FromDateTime(DateTime.Today),
            new[] { (itemId, 1m) });
        returned.IsSuccess.Should().BeTrue(returned.Error?.Message);

        (await Db.StockBalances.SingleAsync(b => b.ItemId == itemId && b.WarehouseId == warehouseId)).Qty
            .Should().Be(19m);
        (await Db.PrintingJobs.SingleAsync(j => j.Id == jobId)).MaterialActualCost.Should().Be(350m);

        var tooMuch = await Silk.ReturnMaterialsAsync(jobId, warehouseId, DateOnly.FromDateTime(DateTime.Today),
            new[] { (itemId, 5m) });
        tooMuch.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Quality_report_counts_the_most_repeated_problem()
    {
        var (_, _, _, jobId) = await SeedAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        (await Silk.RecordQualityIssueAsync(jobId, today, "تسريب", 20, 20, 100m, 80m, null, null)).IsSuccess.Should().BeTrue();
        (await Silk.RecordQualityIssueAsync(jobId, today, "تسريب", 10, 10, 50m, 40m, null, null)).IsSuccess.Should().BeTrue();
        (await Silk.RecordQualityIssueAsync(jobId, today, "مقاس غلط", 5, 0, 20m, 0m, null, null)).IsSuccess.Should().BeTrue();

        var report = await Silk.QualityReportAsync(today, today);
        report.First().IssueType.Should().Be("تسريب");
        report.First().Times.Should().Be(2);
        report.First().ReprintQty.Should().Be(30);
        report.First().Cost.Should().Be(270m);
    }

    [Fact]
    public async Task Settlement_closes_the_job_only_when_the_money_matches_and_records_the_approval()
    {
        var (_, _, _, jobId) = await SeedAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        var mismatch = await Silk.SettleAndCloseAsync(jobId, 5000m, 0m, 0m, today, "cash", null, null, null);
        mismatch.IsFailure.Should().BeTrue();

        var noApproval = await Silk.SettleAndCloseAsync(jobId, 10600m, 400m, 0m, today, "cash", null, null, "خصم عميل");
        noApproval.IsFailure.Should().BeTrue();

        var closed = await Silk.SettleAndCloseAsync(jobId, 10600m, 400m, 0m, today, "cash", null, "أ. علام", "خصم عميل");
        closed.IsSuccess.Should().BeTrue(closed.Error?.Message);
        closed.Value.IsClosed.Should().BeTrue();

        var job = await Db.PrintingJobs.SingleAsync(j => j.Id == jobId);
        job.ClosedAt.Should().NotBeNull();
        job.ClosedByName.Should().Be("محمد علام");
        (await Db.ApprovalRecords.CountAsync(a => a.Kind == "settlement")).Should().Be(1);
    }

    [Fact]
    public async Task Editing_after_save_needs_an_approval_and_writes_field_by_field_change_log()
    {
        var (customerId, _, _, jobId) = await SeedAsync();

        var request = new SilkJobRequest(null, customerId, "شعار ظهر", 600, 2, 2, "بلاستيزول", "ظهر", "77", "160",
            null, true, true, null, 25m, new SilkScreenCostingParams(
                InkCostPerKg: 350m, InkGramsPerPrint: 8m, FilmCostPerColor: 50m,
                EmulsionCostPerScreen: 70m, LaborCostPerPiece: 3.5m,
                ElectricityCostPerPiece: 0.5m, CleaningSolventsCostTotal: 150m));

        (await Silk.UpdateWithApprovalAsync(jobId, request, "", "أ. علام")).IsFailure.Should().BeTrue();

        var updated = await Silk.UpdateWithApprovalAsync(jobId, request, "العميل غيّر الرسمة", "أ. علام");
        updated.IsSuccess.Should().BeTrue(updated.Error?.Message);

        var log = await Silk.GetChangeLogAsync(nameof(PrintingJob), jobId);
        log.Should().Contain(l => l.FieldName == "الكمية المطلوبة" && l.OldValue == "500" && l.NewValue == "600");
        log.Should().Contain(l => l.FieldName == "سعر بيع القطعة" && l.NewValue == "25.00");
    }

    [Fact]
    public async Task Profitability_ranks_jobs_and_counts_materials_labour_and_waste()
    {
        var (_, _, _, jobId) = await SeedAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        (await Silk.LogProductionAsync(jobId, 500, 20)).IsSuccess.Should().BeTrue();
        (await Silk.SettleAsync(jobId, 11000m, today, "cash", null)).IsSuccess.Should().BeTrue();
        (await Silk.RecordQualityIssueAsync(jobId, today, "عدم ثبات", 20, 20, 100m, 90m, null, null)).IsSuccess.Should().BeTrue();

        var report = await Silk.ProfitabilityReportAsync(today.AddDays(-5), today.AddDays(1));
        report.Should().HaveCount(1);
        report[0].Revenue.Should().Be(11000m);
        report[0].Waste.Should().Be(190m);
        report[0].Profit.Should().Be(11000m - report[0].Materials - report[0].Labor - 190m);
    }

    [Fact]
    public async Task A_quote_converts_to_an_invoice_at_the_same_price()
    {
        var (customerId, itemId, _, _) = await SeedAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        var quote = await Sales.CreateQuoteAsync(new QuoteRequest(customerId, today, today.AddDays(14),
            new[] { new SalesLineRequest(1, itemId, "طباعة ٥٠٠ تيشيرت", 500m, 22m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        quote.IsSuccess.Should().BeTrue(quote.Error?.Message);

        var invoice = await Sales.ConvertQuoteAsync(quote.Value.Id);
        invoice.IsSuccess.Should().BeTrue(invoice.Error?.Message);
        invoice.Value.Total.Should().Be(quote.Value.Total);

        var again = await Sales.ConvertQuoteAsync(quote.Value.Id);
        again.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Credit_note_returns_stock_and_lowers_the_customer_balance()
    {
        var (customerId, itemId, warehouseId, _) = await SeedAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        var invoice = await Sales.CreateInvoiceAsync(new InvoiceRequest(customerId, today, today.AddDays(30),
            new[] { new SalesLineRequest(1, itemId, "تيشيرت مطبوع", 10m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        invoice.IsSuccess.Should().BeTrue(invoice.Error?.Message);

        var before = (await Db.StockBalances.SingleAsync(b => b.ItemId == itemId && b.WarehouseId == warehouseId)).Qty;

        var note = await Sales.CreateCreditNoteWithStockAsync(invoice.Value.Id, today, "مرتجع ٢ قطعة",
            new[] { new CreditNoteLineRequest(itemId, "مرتجع", 2m, 228m) }, warehouseId);
        note.IsSuccess.Should().BeTrue(note.Error?.Message);
        note.Value.StockReturned.Should().BeTrue();

        (await Db.StockBalances.SingleAsync(b => b.ItemId == itemId && b.WarehouseId == warehouseId)).Qty
            .Should().Be(before + 2m);
        (await Db.Customers.SingleAsync(c => c.Id == customerId)).Balance.Should().Be(1140m - 228m);
    }

    [Fact]
    public async Task Collection_allocates_oldest_first_and_aging_buckets_the_rest()
    {
        var (customerId, itemId, _, _) = await SeedAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        // أيام سماح طويلة: الاختبار بيبني فواتير قديمة عمدًا، والوقف على المتأخر ليه اختبار مستقل.
        var seeded = await Db.Customers.SingleAsync(c => c.Id == customerId);
        seeded.GraceDays = 120;
        await Db.SaveChangesAsync();

        var first = await Sales.CreateInvoiceAsync(new InvoiceRequest(customerId, today.AddDays(-70),
            today.AddDays(-40), new[] { new SalesLineRequest(1, itemId, "أول", 1m, 1000m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null));
        var second = await Sales.CreateInvoiceAsync(new InvoiceRequest(customerId, today.AddDays(-10),
            today.AddDays(20), new[] { new SalesLineRequest(1, itemId, "تاني", 1m, 500m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null));
        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        second.IsSuccess.Should().BeTrue(second.Error?.Message);

        var collected = await Sales.CollectAsync(customerId, 1200m, today, "bank", null, "TRX-1", null);
        collected.IsSuccess.Should().BeTrue(collected.Error?.Message);
        collected.Value.Allocations.First().InvoiceId.Should().Be(first.Value.Id);
        collected.Value.Allocations.First().Amount.Should().Be(1000m);

        var aging = await Sales.AgingAsync("customer", today);
        var row = aging.Rows.Single(r => r.PartyId == customerId);
        row.Buckets.Days31To60.Should().Be(0m);
        row.Buckets.Current.Should().Be(300m);
    }

    [Fact]
    public async Task An_invoice_above_the_credit_limit_is_refused_without_an_approval()
    {
        var (customerId, itemId, _, _) = await SeedAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        var customer = await Db.Customers.SingleAsync(c => c.Id == customerId);
        customer.CreditLimit = 10000m;
        await Db.SaveChangesAsync();

        var request = new InvoiceRequest(customerId, today, today.AddDays(30),
            new[] { new SalesLineRequest(1, itemId, "كمية كبيرة", 200m, 100m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null);

        var refused = await Sales.CreateInvoiceAsync(request);
        refused.IsFailure.Should().BeTrue();

        var approval = await Sales.ApproveAsync("sales", "credit_limit", nameof(Invoice), 0, 20000m, null,
            "أ. علام", "عميل كبير");
        approval.IsSuccess.Should().BeTrue(approval.Error?.Message);

        var allowed = await Sales.CreateInvoiceAsync(request with { CreditLimitApprovalId = approval.Value.Id });
        allowed.IsSuccess.Should().BeTrue(allowed.Error?.Message);
        allowed.Value.CreditLimitApprovalId.Should().Be(approval.Value.Id);
    }

    [Fact]
    public async Task Statement_and_sales_analysis_read_the_real_documents()
    {
        var (customerId, itemId, _, _) = await SeedAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        (await Sales.CreateInvoiceAsync(new InvoiceRequest(customerId, today, today.AddDays(30),
            new[] { new SalesLineRequest(1, itemId, "تيشيرت", 10m, 100m, 0m, 0m) }, DiscountKind.None, 0m, 0m, null)))
            .IsSuccess.Should().BeTrue();

        var statement = await Sales.StatementAsync("customer", customerId, today.AddDays(-1), today.AddDays(1));
        statement!.TotalDebit.Should().Be(1000m);
        statement.ClosingBalance.Should().Be(1000m);

        var byItem = await Sales.SalesByItemAsync(today.AddDays(-1), today.AddDays(1));
        byItem.Should().ContainSingle();
        byItem[0].Revenue.Should().Be(1000m);

        var byCustomer = await Sales.SalesByCustomerAsync(today.AddDays(-1), today.AddDays(1), 20);
        byCustomer.Single().CustomerId.Should().Be(customerId);
    }

    [Fact]
    public async Task Party_profile_contacts_follow_ups_and_merge_work()
    {
        var (customerId, _, _, _) = await SeedAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);

        (await Parties.SaveCustomerSettingsAsync(customerId, "brand", 5000m, 80m, "٥٠٪ مقدم", "طنطا - البحر",
            "أ. سامي", "01000000000", "عميل براند")).IsSuccess.Should().BeTrue();

        (await Parties.SaveContactAsync("customer", customerId, null, "سامي", "المشتريات", "01111111111",
            null, true)).IsSuccess.Should().BeTrue();

        (await Parties.AddFollowUpAsync("customer", customerId, today, today.AddDays(3), "call", "مهتم",
            "يبعت المقاسات")).IsSuccess.Should().BeTrue();

        var due = await Parties.DueFollowUpsAsync(today, 7);
        due.Should().Contain(d => d.PartyId == customerId);

        var profile = await Parties.ProfileAsync("customer", customerId);
        profile!.CategoryLabel.Should().Be("براند");
        profile.CreditStatus.Should().Be("داخل الحد");
        profile.Contacts.Should().ContainSingle();
        profile.DeliveryContactName.Should().Be("أ. سامي");

        var duplicate = new Customer { Code = "C-101", Name = "مصنع النور (مكرر)", Balance = 250m };
        Db.Customers.Add(duplicate);
        await Db.SaveChangesAsync();

        (await Parties.MergePartiesAsync("customer", customerId, duplicate.Id, "نفس العميل")).IsSuccess.Should().BeTrue();

        var primary = await Db.Customers.SingleAsync(c => c.Id == customerId);
        var merged = await Db.Customers.IgnoreQueryFilters().SingleAsync(c => c.Id == duplicate.Id);
        merged.IsDeleted.Should().BeTrue();
        primary.Balance.Should().Be(250m);
    }
}
