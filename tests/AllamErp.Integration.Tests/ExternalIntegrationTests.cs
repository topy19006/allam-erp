using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Integrations;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// بند ١٨٥ إلى ١٩٤: التكامل الخارجي — رسائل صادرة، فاتورة إلكترونية، كشف بنك، باركود،
/// ملف المحاسب، تحصيل إلكتروني، طلبات متجر، تنبيهات، وواجهة API محلية.
/// كل اختبار بيتأكد إن اللي محتاج مفتاح بيرجع «محتاج إعداد» مسجّل، واللي شغال بيشتغل فعلاً.
/// </summary>
public sealed class ExternalIntegrationTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-integ-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly IClock _clock;
    private readonly DateOnly _today;

    public ExternalIntegrationTests()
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
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });

        _clock = _scope.ServiceProvider.GetRequiredService<IClock>();
        _today = _clock.Today;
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
            // temp file
        }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private async Task<AppDbContext> SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        return db;
    }

    private async Task<(Customer Customer, Invoice Invoice)> SeedInvoiceAsync(AppDbContext db, string number = "INV-E1")
    {
        var customer = new Customer { Code = "EC-1", Name = "عميل التكامل", Phone = "01012345678", TaxRegNo = "123456789" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var invoice = new Invoice
        {
            InvoiceNumber = number, CustomerId = customer.Id, InvoiceDate = _today, Status = "issued",
            Subtotal = 1000m, VatAmount = 140m, Total = 1140m
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        db.InvoiceLines.Add(new InvoiceLine
        {
            InvoiceId = invoice.Id, LineNo = 1, Description = "تيشيرت مطبوع", Qty = 10, UnitPrice = 100, Net = 1000,
            VatRatePct = 14, Vat = 140, Total = 1140
        });
        await db.SaveChangesAsync();
        return (customer, invoice);
    }

    [Fact]
    public async Task A_channel_without_keys_returns_needs_config_and_is_logged()
    {
        await SeedAsync();
        var messaging = Service<OutboundMessagingService>();

        var result = await messaging.SendAsync(new OutboundRequest("whatsapp", "invoice", "01012345678", "فاتورة"));

        result.Sent.Should().BeFalse();
        result.Status.Should().Be("needs-config");
        result.Message.Should().Contain("واتساب");

        var logged = await Db().OutboundMessages.SingleAsync();
        logged.Status.Should().Be("needs-config");
        logged.Channel.Should().Be("whatsapp");
        logged.Attempts.Should().Be(1);
    }

    [Fact]
    public async Task Channel_status_explains_what_is_missing_for_each_channel()
    {
        await SeedAsync();
        var status = await Service<OutboundMessagingService>().ChannelStatusAsync();

        status.Should().HaveCount(3);
        status.Should().OnlyContain(s => !s.Ready);
        status.Should().Contain(s => s.Channel == "whatsapp" && s.Detail.Contains("مفعّل"));
    }

    [Fact]
    public async Task Eta_export_writes_json_and_xml_with_a_stable_uuid_and_submit_needs_the_certificate()
    {
        var db = await SeedAsync();
        var (_, invoice) = await SeedInvoiceAsync(db);
        var eta = Service<EtaInvoiceService>();

        var first = await eta.ExportAsync(invoice.Id, "json");
        var second = await eta.ExportAsync(invoice.Id, "xml");

        first.Ok.Should().BeTrue();
        second.Ok.Should().BeTrue();
        first.Uuid.Should().Be(second.Uuid, "الـUUID الداخلي بيفضل ثابت للفاتورة");
        File.Exists(first.Path!).Should().BeTrue();
        File.ReadAllText(first.Path!).Should().Contain(invoice.InvoiceNumber);
        File.ReadAllText(second.Path!).Should().Contain("<Invoice>");

        var submit = await eta.SubmitAsync(invoice.Id);
        submit.Ok.Should().BeFalse();
        submit.Status.Should().Be("needs-certificate");
        (await Db().EtaSubmissions.SingleAsync()).Status.Should().Be("needs-certificate");

        File.Delete(first.Path!);
        File.Delete(second.Path!);
    }

    [Fact]
    public async Task Bank_statement_csv_is_imported_once_and_matched_to_the_bank_entry()
    {
        var db = await SeedAsync();
        var bankCode = await db.Accounts.Select(a => a.Code).FirstAsync();
        var reconciliation = new BankReconciliation
        {
            BankAccountCode = bankCode, StatementDate = _today, StatementClosing = 0m, LedgerBalance = 0m
        };
        db.BankReconciliations.Add(reconciliation);
        await db.SaveChangesAsync();

        var file = Path.Combine(Path.GetTempPath(), $"statement-{Guid.NewGuid():N}.csv");
        await File.WriteAllLinesAsync(file, new[]
        {
            "التاريخ,البيان,المرجع,مدين,دائن",
            $"{_today:yyyy-MM-dd},تحويل عميل,TRX-1,0,1500.00",
            $"{_today:yyyy-MM-dd},سحب نقدي,,200.00,0"
        });

        var service = Service<BankStatementImportService>();
        var preview = await service.PreviewAsync(reconciliation.Id, file);
        preview.Total.Should().Be(2);
        preview.Errors.Should().BeEmpty();

        var import = await service.ImportAsync(reconciliation.Id, file);
        import.Imported.Should().Be(2);

        var again = await service.ImportAsync(reconciliation.Id, file);
        again.Imported.Should().Be(0);
        again.Skipped.Should().Be(2, "نفس السطور مش بتتسجل مرتين");

        var lines = await Db().BankStatementLines.Where(l => l.ReconciliationId == reconciliation.Id).ToListAsync();
        lines.Should().HaveCount(2);
        lines.Should().Contain(l => l.Amount == 1500m && l.Reference == "TRX-1");
        lines.Should().Contain(l => l.Amount == -200m);

        File.Delete(file);
    }

    [Fact]
    public async Task Barcode_resolves_items_orders_and_invoices()
    {
        var db = await SeedAsync();
        var (_, invoice) = await SeedInvoiceAsync(db, "INV-BAR");
        var item = new Item { Sku = "SKU-9001", Name = "تيشيرت", SalePrice = 250m, BaseUnit = "قطعة" };
        db.Items.Add(item);
        await db.SaveChangesAsync();
        var warehouseId = await db.Warehouses.Select(w => w.Id).FirstAsync();
        db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = warehouseId, Qty = 12m });
        await db.SaveChangesAsync();

        var barcode = Service<BarcodeLookupService>();

        var hit = await barcode.ResolveAsync("SKU-9001");
        hit!.Kind.Should().Be("item");
        hit.OnHand.Should().Be(12m);

        (await barcode.ResolveAsync("INV-BAR"))!.Kind.Should().Be("invoice");
        (await barcode.ResolveAsync("لا يوجد")).Should().BeNull();
    }

    [Fact]
    public async Task Accountant_pack_writes_a_workbook_with_the_expected_sheets()
    {
        var db = await SeedAsync();
        await SeedInvoiceAsync(db);
        var service = Service<AccountantExportService>();

        var result = await service.ExportAsync(_today.Year, _today.Month, "full");

        File.Exists(result.Path).Should().BeTrue();
        using var workbook = new ClosedXML.Excel.XLWorkbook(result.Path);
        workbook.Worksheets.Select(s => s.Name).Should().Contain(new[]
            { "شجرة الحسابات", "القيود", "الأرصدة", "الفواتير", "المشتريات", "الضريبة", "الرواتب" });
        result.Invoices.Should().Be(1);
        result.SalesTotal.Should().Be(1140m);

        var journalOnly = await service.ExportAsync(_today.Year, _today.Month, "journal");
        using var journalWorkbook = new ClosedXML.Excel.XLWorkbook(journalOnly.Path);
        journalWorkbook.Worksheets.Select(s => s.Name).Should().BeEquivalentTo(new[]
            { "شجرة الحسابات", "القيود", "الأرصدة" });

        File.Delete(result.Path);
        File.Delete(journalOnly.Path);
    }

    [Fact]
    public async Task Electronic_collection_rejects_a_duplicate_reference_and_reports_the_commission()
    {
        var db = await SeedAsync();
        var (_, invoice) = await SeedInvoiceAsync(db, "INV-PAY");
        var service = Service<PaymentCollectionService>();
        await service.ChannelsAsync();

        var first = await service.RecordAsync(new CollectionRequest(invoice.Id, 400m, _today, "visa", "VISA-001"));
        first.Ok.Should().BeTrue();
        first.Commission.Should().Be(7m, "عمولة الفيزا ١.٧٥٪");

        var duplicate = await service.RecordAsync(new CollectionRequest(invoice.Id, 100m, _today, "visa", "VISA-001"));
        duplicate.Ok.Should().BeFalse();
        duplicate.Message.Should().Contain("مرجع");

        var missingReference = await service.RecordAsync(new CollectionRequest(invoice.Id, 100m, _today, "instapay", " "));
        missingReference.Ok.Should().BeFalse();

        var report = await service.CommissionsAsync(_today, _today);
        report.Rows.Should().Contain(r => r.Method == "visa" && r.Collected == 400m && r.Commission == 7m);
    }

    [Fact]
    public async Task Collection_matches_the_bank_line_with_the_same_amount_and_date()
    {
        var db = await SeedAsync();
        var (_, invoice) = await SeedInvoiceAsync(db, "INV-MATCH");
        var reconciliation = new BankReconciliation
        {
            BankAccountCode = await db.Accounts.Select(a => a.Code).FirstAsync(), StatementDate = _today,
            StatementClosing = 0m, LedgerBalance = 0m
        };
        db.BankReconciliations.Add(reconciliation);
        await db.SaveChangesAsync();
        db.BankStatementLines.Add(new BankStatementLine
        {
            ReconciliationId = reconciliation.Id, TxDate = _today, Amount = 300m, Description = "إنستاباي"
        });
        await db.SaveChangesAsync();

        var result = await Service<PaymentCollectionService>()
            .RecordAsync(new CollectionRequest(invoice.Id, 300m, _today, "instapay", "IP-77"));

        result.Ok.Should().BeTrue();
        result.BankMatched.Should().BeTrue();
        (await db.BankStatementLines.SingleAsync()).IsCleared.Should().BeTrue();
    }

    [Fact]
    public async Task Store_order_file_becomes_a_quote_and_reports_unmatched_skus()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "ST-1", Name = "عميل المتجر", Phone = "01099998888" };
        var item = new Item { Sku = "ST-SKU", Name = "تيشيرت متجر", SalePrice = 150m };
        db.Customers.Add(customer);
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var file = Path.Combine(Path.GetTempPath(), $"store-{Guid.NewGuid():N}.csv");
        await File.WriteAllLinesAsync(file, new[]
        {
            "الطلب,التاريخ,العميل,الهاتف,SKU,الكمية,السعر",
            $"WEB-1,{_today:yyyy-MM-dd},عميل المتجر,01099998888,ST-SKU,4,150",
            $"WEB-1,{_today:yyyy-MM-dd},عميل المتجر,01099998888,NO-SKU,1,100"
        });

        var result = await Service<StoreOrderImportService>().ImportAsync(file, sendConfirmation: false);

        result.QuotesCreated.Should().Be(1);
        result.LinesMatched.Should().Be(1);
        result.LinesUnmatched.Should().Be(1);
        result.Issues.Should().Contain(i => i.Message.Contains("NO-SKU"));

        var quote = await db.Quotes.Include(q => q.Lines).SingleAsync();
        quote.CustomerId.Should().Be(customer.Id);
        quote.Lines.Should().ContainSingle();
        quote.Total.Should().Be(684m, "٤ × ١٥٠ + ١٤٪ ض.ق.م");

        File.Delete(file);
    }

    [Fact]
    public async Task Notifications_are_skipped_until_the_user_turns_them_on()
    {
        await SeedAsync();
        var service = Service<NotificationService>();

        var settings = await service.LoadSettingsAsync();
        settings.Should().HaveCount(3);
        settings.Should().OnlyContain(s => !s.Enabled);

        var run = await service.RunAsync();
        run.Sent.Should().Be(0);
        run.Skipped.Should().Be(3);

        await service.SaveSettingAsync("order-late", true, "email", "owner@example.com");
        var reloaded = await service.LoadSettingsAsync();
        reloaded.Should().Contain(s => s.Kind == "order-late" && s.Enabled && s.Recipient == "owner@example.com");
    }

    [Fact]
    public async Task Api_keys_are_stored_hashed_and_can_be_revoked()
    {
        await SeedAsync();
        var keys = Service<ApiKeyService>();

        var created = await keys.CreateAsync("تابلت الورشة", "read");
        created.PlainKey.Should().StartWith("ak_");

        var stored = await Db().ApiKeys.SingleAsync();
        stored.KeyHash.Should().NotBe(created.PlainKey);
        stored.KeyHash.Should().Be(LocalApiHostedService.Hash(created.PlainKey));
        stored.Prefix.Should().Be(created.PlainKey[..10]);

        await keys.RevokeAsync(created.Id);
        (await Db().ApiKeys.SingleAsync()).IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Favorite_reports_are_per_user_and_toggle()
    {
        await SeedAsync();
        var favorites = new ReportFavoritesService(Db(), _scope.ServiceProvider.GetRequiredService<ICurrentUser>());

        (await favorites.ToggleAsync("owner")).Should().BeTrue();
        var list = await favorites.ListAsync();
        list.Should().ContainSingle(f => f.ReportKey == "owner" && f.Title == "لوحة المالك");

        (await favorites.ToggleAsync("owner")).Should().BeFalse();
        (await favorites.ListAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task A_scheduled_delivery_to_a_folder_runs_and_records_its_status()
    {
        await SeedAsync();
        var deliveries = Service<ReportDeliveryService>();

        var row = await deliveries.SaveAsync(null, "owner", "لوحة المالك", "monthly", "folder",
            @"C:\exports", "pdf", true);
        (await Db().ReportDeliveries.SingleAsync()).Frequency.Should().Be("monthly");

        // نستعجل الموعد بدل ما نستنى الشهر
        var entity = await Db().ReportDeliveries.SingleAsync();
        entity.NextRunAt = DateTime.UtcNow.AddMinutes(-1);
        await Db().SaveChangesAsync();

        var file = Path.Combine(Path.GetTempPath(), $"report-{Guid.NewGuid():N}.pdf");
        await File.WriteAllTextAsync(file, "pdf");

        var results = await deliveries.RunDueAsync(_ => Task.FromResult<string?>(file));

        results.Should().ContainSingle(r => r.Status == "ok");
        (await Db().ReportDeliveries.SingleAsync()).LastStatus.Should().Be("ok");
        File.Delete(file);
    }

    [Fact]
    public async Task The_monthly_management_report_is_one_pdf_with_the_numbers()
    {
        var db = await SeedAsync();
        await SeedInvoiceAsync(db, "INV-MGMT");
        var service = new ManagementReportService(Db(), new ReportsInsightsService(Db(), _clock), _clock);

        var result = await service.BuildAsync(_today.Year, _today.Month,
            new ExportHeader("مطبعة علام", "بلبيس", null, null));

        File.Exists(result.PdfPath).Should().BeTrue();
        result.Sales.Should().Be(1140m);
        result.Title.Should().Contain("التقرير الإداري");
        File.Delete(result.PdfPath);
    }
}
