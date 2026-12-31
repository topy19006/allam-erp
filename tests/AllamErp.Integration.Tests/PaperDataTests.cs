using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الورق المطبوع على بيانات حقيقية: كل مستند بيتبني من القاعدة ومفاتيح الإعدادات،
/// وكل اختبار بيولّد الـPDF فعلاً عشان نتأكد إن القالب بيستقبل البيانات مش بس النموذج التجريبي.
/// </summary>
public sealed class PaperDataTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-paper-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public PaperDataTests()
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

        // ترخيص QuestPDF لازم يتظبط قبل أي توليد PDF (زي ما التطبيق بيعمل عند البدء).
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

        // القاعدة بتبدأ فاضية — الجداول بتتعمل هنا مرة واحدة قبل أي بيانات.
        _scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
    }

    private IAppDbContext Db => _scope.ServiceProvider.GetRequiredService<IAppDbContext>();

    private PaperDataService Paper() => new(Db, new PaperSettings(new SettingsService(Db)),
        _scope.ServiceProvider.GetRequiredService<IClock>());

    private PaperDataService PaperAt(DateOnly today) => new(Db, new PaperSettings(new SettingsService(Db)),
        new FixedClock(today));

    private sealed class FixedClock : IClock
    {
        public FixedClock(DateOnly today) => Today = today;
        public DateTime UtcNow => Today.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
        public DateOnly Today { get; }
    }

    private static void AssertPdf(IDocument document)
    {
        var bytes = document.GeneratePdf();
        bytes.Length.Should().BeGreaterThan(1000);
        bytes[0].Should().Be(0x25);
        bytes[1].Should().Be(0x50);
        bytes[2].Should().Be(0x44);
        bytes[3].Should().Be(0x46);
    }

    private async Task<Customer> SeedCustomerAsync(string name = "ورشة النور للملابس")
    {
        var customer = new Customer { Code = "C-1", Name = name, Phone = "01098765432", Address = "شارع الجيش — طنطا", TaxRegNo = "512345678900011" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();
        return customer;
    }

    private async Task<Invoice> SeedInvoiceAsync(int customerId, decimal subtotal = 4385.96m, DateOnly? date = null,
        string number = "INV-2026-0142")
    {
        // القاعدة فيها قيد: الإجمالي = قبل الضريبة + الإضافات + الضريبة، فالضريبة بتتحسب من الأساس.
        var vat = Math.Round(subtotal * 0.14m, 2);
        var invoice = new Invoice
        {
            InvoiceNumber = number,
            CustomerId = customerId,
            InvoiceDate = date ?? new DateOnly(2026, 12, 24),
            DueDate = (date ?? new DateOnly(2026, 12, 24)).AddDays(30),
            Subtotal = subtotal,
            VatRatePct = 14m,
            VatAmount = vat,
            Total = subtotal + vat,
            PaidAmount = 0m,
            Status = "posted"
        };
        Db.Invoices.Add(invoice);
        await Db.SaveChangesAsync();

        Db.InvoiceLines.Add(new InvoiceLine
        {
            InvoiceId = invoice.Id, LineNo = 1, Description = "تيشيرت قطن — أبيض — مقاس L",
            Qty = 40, UnitPrice = 100m, Net = 4000m, VatRatePct = 14m, Vat = 560m, Total = 4560m
        });
        Db.InvoicePayments.Add(new InvoicePayment
        {
            InvoiceId = invoice.Id, PaymentDate = invoice.InvoiceDate, Amount = 1000m, Method = "cash"
        });
        await Db.SaveChangesAsync();
        return invoice;
    }

    [Fact]
    public async Task Invoice_paper_is_built_from_the_database_row()
    {
        var customer = await SeedCustomerAsync();
        var invoice = await SeedInvoiceAsync(customer.Id);
        Db.AppSettings.Add(new AppSetting { Key = SettingKeys.CompanyName, Value = "علام تكستيل" });
        Db.AppSettings.Add(new AppSetting { Key = SettingKeys.CompanyTaxNo, Value = "512345678900003" });
        await Db.SaveChangesAsync();

        var model = await Paper().InvoiceAsync(invoice.Id);

        model.Should().NotBeNull();
        model!.Number.Should().Be("INV-2026-0142");
        model.CustomerName.Should().Be("ورشة النور للملابس");
        model.CustomerTaxId.Should().Be("512345678900011");
        model.Lines.Should().ContainSingle();
        model.Lines[0].Total.Should().Be(4560m);
        model.Paid.Should().Be(1000m, "المدفوع بيتجمع من سجل الدفعات");
        model.AmountInWords.Should().StartWith("فقط").And.EndWith("لا غير");
        model.Company.Name.Should().Be("علام تكستيل");

        AssertPdf(PaperDocuments.Invoice(model));
    }

    [Fact]
    public async Task Invoice_paper_takes_terms_and_signatures_from_settings()
    {
        var customer = await SeedCustomerAsync();
        var invoice = await SeedInvoiceAsync(customer.Id);
        Db.AppSettings.Add(new AppSetting
        {
            Key = "doc.invoice.sign_blocks", Value = "المحاسب, المدير*, المستلم"
        });
        Db.AppSettings.Add(new AppSetting
        {
            Key = "doc.invoice.texts.terms", Value = "البضاعة المباعة لا ترد بعد ١٤ يومًا."
        });
        await Db.SaveChangesAsync();

        var model = await Paper().InvoiceAsync(invoice.Id);

        model!.Signatures.Should().HaveCount(3);
        model.Signatures[1].Title.Should().Be("المدير");
        model.Signatures[1].WithStamp.Should().BeTrue();
        model.Terms.Should().Contain("لا ترد");
    }

    [Fact]
    public async Task Work_order_paper_lists_the_real_operation_flow()
    {
        var customer = await SeedCustomerAsync();
        var order = new ProductionOrder
        {
            OrderNumber = "WO-1460", CustomerId = customer.Id, Department = "sewing",
            OrderDate = new DateOnly(2026, 12, 24), DueDate = new DateOnly(2027, 1, 10),
            Qty = 100, SalePrice = 145m, ProductName = "تيشيرت قطن"
        };
        var cutting = new ProductionStage { Name = "قص", SortOrder = 1 };
        var sewing = new ProductionStage { Name = "خياطة", SortOrder = 2 };
        Db.ProductionOrders.Add(order);
        Db.ProductionStages.AddRange(cutting, sewing);
        await Db.SaveChangesAsync();

        Db.OrderStageProgress.AddRange(
            new OrderStageProgress { ProductionOrderId = order.Id, StageId = cutting.Id, QtyCompleted = 100, Status = "done" },
            new OrderStageProgress { ProductionOrderId = order.Id, StageId = sewing.Id, QtyCompleted = 40, Status = "in_progress" });
        await Db.SaveChangesAsync();

        var model = await Paper().WorkOrderAsync(order.Id);

        model.Should().NotBeNull();
        model!.Number.Should().Be("WO-1460");
        model.Operations.Rows.Should().HaveCount(2);
        model.Operations.Rows[0][1].Should().Be("قص");
        model.Strip.Items.Should().Contain(i => i.Label == "المرحلة" && i.Value == "خياطة");

        AssertPdf(PaperCards.WorkOrder(model));
    }

    [Fact]
    public async Task Silk_card_carries_the_design_metadata_and_colors()
    {
        var customer = await SeedCustomerAsync();
        var design = new Design
        {
            Code = "D-12", Name = "شعار صدر", Version = 2, WidthCm = 9m, HeightCm = 6m,
            ColorCount = 3, Placement = "صدر أمامي", FilePath = "/tmp/does-not-exist.png",
            OriginalFileName = "logo.png", ContentType = "image/png", FileSizeBytes = 1200
        };
        Db.Designs.Add(design);
        await Db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "SS-2026-0071", CustomerId = customer.Id, QtyRequired = 100,
            ColorsCount = 3, ScreensCount = 3, DesignId = design.Id, InkType = "بلاسيتول",
            PrintLocation = "صدر أمامي", MeshCount = 90, Status = "prep",
            CreatedAt = new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc)
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();

        Db.PrintingJobColors.AddRange(
            new PrintingJobColor { JobId = job.Id, ColorNo = 1, ColorName = "أسود", PrintOrder = 1, ScreenNo = "S1" },
            new PrintingJobColor { JobId = job.Id, ColorNo = 2, ColorName = "أحمر", PrintOrder = 2, ScreenNo = "S2" });
        await Db.SaveChangesAsync();

        var model = await Paper().SilkCardAsync(job.Id);

        model.Should().NotBeNull();
        model!.Number.Should().Be("SS-2026-0071");
        model.Design.Should().NotBeNull();
        model.Design!.Name.Should().Be("شعار صدر");
        model.Design.LineArtOnly.Should().BeTrue("الكارت بيطبع خطوط بس لحد ما الإعداد يطلب الصورة");
        model.Blocks[0].Rows.Should().HaveCount(2);
        // الأسود آخر لون في البرس، فالسطر الأول هو الأحمر.
        model.Blocks[0].Rows[0][0].Should().Be("أحمر");
        model.Blocks[0].Rows[1][0].Should().Be("أسود");

        AssertPdf(PaperCards.DepartmentCard(model));
    }

    [Fact]
    public async Task Silk_card_puts_black_last_in_the_press_order()
    {
        var customer = await SeedCustomerAsync();
        var job = new PrintingJob
        {
            JobNumber = "SS-2026-0088", CustomerId = customer.Id, QtyRequired = 100,
            ColorsCount = 3, ScreensCount = 3, Status = "prep",
            CreatedAt = new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc)
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();

        // الألوان متسجلة بالغلط: الأسود الأول — الكارت لازم يعرضه آخر واحد.
        Db.PrintingJobColors.AddRange(
            new PrintingJobColor { JobId = job.Id, ColorNo = 1, ColorName = "أسود", PrintOrder = 1 },
            new PrintingJobColor { JobId = job.Id, ColorNo = 2, ColorName = "أخضر داكن", PrintOrder = 2 },
            new PrintingJobColor { JobId = job.Id, ColorNo = 3, ColorName = "ذهبي", PrintOrder = 3 });
        await Db.SaveChangesAsync();

        var model = await Paper().SilkCardAsync(job.Id);

        var colors = model!.Blocks[0].Rows.Select(row => row[0]).ToList();
        colors.Should().Equal("أخضر داكن", "ذهبي", "أسود");
        model.Blocks[0].Rows.Select(row => row[1]).Should().Equal("1", "2", "3");
    }

    [Fact]
    public async Task Black_last_rule_can_be_switched_off_from_the_settings()
    {
        var customer = await SeedCustomerAsync();
        var job = new PrintingJob
        {
            JobNumber = "SS-2026-0089", CustomerId = customer.Id, QtyRequired = 100,
            ColorsCount = 2, ScreensCount = 2, Status = "prep",
            CreatedAt = new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc)
        };
        Db.PrintingJobs.Add(job);
        Db.AppSettings.Add(new AppSetting { Key = SettingKeys.SilkBlackLast, Value = "false" });
        await Db.SaveChangesAsync();

        Db.PrintingJobColors.AddRange(
            new PrintingJobColor { JobId = job.Id, ColorNo = 1, ColorName = "أسود", PrintOrder = 1 },
            new PrintingJobColor { JobId = job.Id, ColorNo = 2, ColorName = "أحمر", PrintOrder = 2 });
        await Db.SaveChangesAsync();

        var model = await Paper().SilkCardAsync(job.Id);

        model!.Blocks[0].Rows.Select(row => row[0]).Should().Equal("أسود", "أحمر");
    }

    [Fact]
    public async Task Warehouse_issue_adds_the_configured_blank_rows_and_the_balance_after()
    {
        var customer = await SeedCustomerAsync();
        var item = new Item { Sku = "FAB-1", Name = "قطن 180", BaseUnit = "متر", MinQty = 50m };
        var warehouse = new Warehouse { Code = "W1", NameAr = "مخزن الخامات" };
        var order = new ProductionOrder
        {
            OrderNumber = "WO-1460", CustomerId = customer.Id, OrderDate = new DateOnly(2026, 12, 24),
            DueDate = new DateOnly(2027, 1, 10), Qty = 100
        };
        Db.Items.Add(item);
        Db.Warehouses.Add(warehouse);
        Db.ProductionOrders.Add(order);
        await Db.SaveChangesAsync();

        Db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = warehouse.Id, Qty = 30m });
        var issue = new MaterialIssue
        {
            IssueNumber = "MI-2026-0031", ProductionOrderId = order.Id, IssueDate = new DateOnly(2026, 12, 24),
            WarehouseId = warehouse.Id, Status = "posted"
        };
        Db.MaterialIssues.Add(issue);
        await Db.SaveChangesAsync();

        Db.MaterialIssueLines.Add(new MaterialIssueLine
        {
            IssueId = issue.Id, ItemId = item.Id, Qty = 120m, UnitCost = 55m, TotalCost = 6600m
        });
        Db.AppSettings.Add(new AppSetting { Key = "doc.store.blank_rows", Value = "2" });
        await Db.SaveChangesAsync();

        var model = await Paper().WarehouseIssueAsync(issue.Id);

        model.Should().NotBeNull();
        model!.Lines.Rows.Should().HaveCount(3, "سطر الصنف + صفين فاضيين للكتابة بالإيد");
        model.Lines.Rows[0][0].Should().Be("قطن 180");
        model.Lines.Rows[0][5].Should().Contain("تحت الحد", "الرصيد نزل تحت حد الطلب");
        model.Lines.Rows[2][0].Should().Be("(2)");
        model.Strip.Items.Should().Contain(i => i.Label == "القيمة" && i.Value.Contains("6,600"));

        AssertPdf(PaperSheets.WarehouseIssue(model));
    }

    [Fact]
    public async Task Voucher_paper_uses_the_voucher_type_and_the_amount_in_words()
    {
        var customer = await SeedCustomerAsync();
        var box = new CashBox { Code = "CX-1", Name = "خزنة المصنع", AccountCode = "1101" };
        Db.CashBoxes.Add(box);
        await Db.SaveChangesAsync();

        var voucher = new Voucher
        {
            VoucherNumber = "VCH-2026-0009", VoucherType = "receipt", CashBoxId = box.Id,
            PartyType = "customer", PartyId = customer.Id, Amount = 1235.75m,
            VoucherDate = new DateOnly(2026, 12, 24), PaymentMethod = "cash", Status = "posted"
        };
        Db.Vouchers.Add(voucher);
        await Db.SaveChangesAsync();

        var model = await Paper().VoucherAsync(voucher.Id);

        model.Should().NotBeNull();
        model!.Title.Should().Be("قسيمة قبض");
        model.PartyName.Should().Be("ورشة النور للملابس");
        model.CashBox.Should().Be("خزنة المصنع");
        model.AmountInWords.Should().Contain("ألف").And.Contain("قرش");
        model.PaymentMethod.Should().Be("نقدي");

        AssertPdf(PaperCards.Voucher(model));
    }

    [Fact]
    public async Task Delivery_paper_computes_cartons_from_the_settings()
    {
        var customer = await SeedCustomerAsync();
        var order = new ProductionOrder
        {
            OrderNumber = "WO-1460", CustomerId = customer.Id, OrderDate = new DateOnly(2026, 12, 24),
            DueDate = new DateOnly(2027, 1, 10), Qty = 100, ProductName = "تيشيرت قطن"
        };
        Db.ProductionOrders.Add(order);
        await Db.SaveChangesAsync();

        var note = new DeliveryNote
        {
            DeliveryNumber = "DN-2026-0022", ProductionOrderId = order.Id,
            DeliveryDate = new DateOnly(2026, 12, 24), Qty = 100
        };
        Db.DeliveryNotes.Add(note);
        Db.AppSettings.Add(new AppSetting { Key = "doc.delivery.pieces_per_carton", Value = "12" });
        await Db.SaveChangesAsync();

        var model = await Paper().DeliveryAsync(note.Id);

        model.Should().NotBeNull();
        model!.Strip.Items.Should().Contain(i => i.Label == "الكراتين" && i.Value == "9");
        model.Lines.Rows[0][2].Should().Be("9", "١٠٠ قطعة على ١٢ في الكرتونة = ٩ كراتين");
        model.CustomerName.Should().Be("ورشة النور للملابس");

        AssertPdf(PaperSheets.Delivery(model));
    }

    /// <summary>
    /// الخانات («جاري» مقابل «متأخر») بتتحسب على الساعة المحقونة، مش على ساعة الجهاز.
    /// قبل كده كانت بتقرا DateTime.Today، ففاتورة بتاريخ ثابت بتتنقل من خانة لخانة لوحدها
    /// لما الوقت يعدّي — وأي تيست بيعدّي النهاردة يفشل بكرة من غير ما حد يلمس حاجة.
    /// </summary>
    [Fact]
    public async Task Aging_buckets_follow_the_injected_clock_not_the_machine_clock()
    {
        var customer = await SeedCustomerAsync();
        // فاتورة ١٠/١٢/٢٠٢٦، استحقاق ٣٠ يوم = ٠٩/٠١/٢٠٢٧.
        await SeedInvoiceAsync(customer.Id, 5000m, new DateOnly(2026, 12, 10), "INV-CLOCK");

        var before = await PaperAt(new DateOnly(2026, 12, 31))
            .ReportAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        before.DueCurrent.Should().Be(4700m, "قبل الاستحقاق: الفاتورة في «جاري» (٥٧٠٠ − دفعة ١٠٠٠)");
        before.DueOverdue.Should().Be(0m);

        var after = await PaperAt(new DateOnly(2027, 2, 1))
            .ReportAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        after.DueCurrent.Should().Be(0m);
        after.DueOverdue.Should().Be(4700m, "بعد الاستحقاق: نفس الفاتورة بقت «متأخر» بنفس الرقم");

        after.DueTotal.Should().Be(before.DueTotal, "الانتقال بين الخانات مايغيّرش الإجمالي");
    }

    [Fact]
    public async Task Report_paper_aggregates_only_the_requested_period()
    {
        var customer = await SeedCustomerAsync();
        await SeedInvoiceAsync(customer.Id, 5000m, new DateOnly(2026, 12, 10), "INV-2026-0150");
        await SeedInvoiceAsync(customer.Id, 9000m, new DateOnly(2026, 11, 10), "INV-2026-0140");

        var model = await Paper().ReportAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));

        // الإيراد صافي من الضريبة: الضريبة بتتحصّل للمصلحة ومش إيراد.
        model.Revenue.Should().Be(5000m, "فاتورة نوفمبر بره الفترة، والإيراد صافي من الضريبة");
        model.Number.Should().Be("RPT-2026-12");
        model.PeriodLabel.Should().Be("01–31/12/2026");
        model.Months.Should().HaveCount(12, "الرسمة ١٢ شهرًا");
        model.Months[^1].Revenue.Should().Be(5000m, "ديسمبر آخر شهر في الرسمة — صافي من الضريبة");
        model.Months[^2].Revenue.Should().Be(9000m, "نوفمبر داخل الرسمة بس مش داخل أرقام الفترة — صافي من الضريبة");
        model.OrderRows.Should().BeEmpty("مفيش أوامر إنتاج في الفترة");
        model.Customers.Should().ContainSingle();
        model.Customers[0].Revenue.Should().Be("5,000.00");
        // المستحق بالضريبة ناقص الدفعات المسجّلة: (٥٧٠٠ + ١٠٢٦٠) − ١٠٠٠ − ١٠٠٠ = ١٣٩٦٠.
        // الفاتورتين متسجل عليهم دفعة كاش ١٠٠٠ في SeedInvoiceAsync، والمستحق بقى بيتقرأ من
        // دفتر الدفعات مش من Invoice.PaidAmount — فالدفعة بتتخصم فعلًا.
        model.DueTotal.Should().Be(13960m,
            "المستحق = إجمالي الفواتير المفتوحة بالضريبة − الدفعات المسجّلة، مش الفترة");

        AssertPdf(PaperReports.Sales(model));
    }

    [Fact]
    public async Task Report_takes_the_three_signature_boxes_from_the_approved_defaults()
    {
        var model = await Paper().ReportAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));

        model.Signatures.Select(s => s.Title).Should().Equal("الحسابات", "المبيعات", "المدير العام");
        model.ChartHint.Should().Contain("12 شهرًا");

        AssertPdf(PaperReports.Sales(model));
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }
}
