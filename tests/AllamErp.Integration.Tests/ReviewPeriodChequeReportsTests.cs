using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Eta;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// مراجعة ٢٧ ديسمبر — الدفعة الرابعة: إقفال الفترة، القيود اليدوية، الشيكات، تقارير التحليلات، وإرسال الفاتورة الإلكترونية.
/// </summary>
public sealed class ReviewPeriodChequeReportsTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-pr-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReviewPeriodChequeReportsTests(ITestOutputHelper output)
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
        }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private T Svc<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private async Task SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();
    }

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public async Task R22_قيد_يدوي_غير_متوازن_بيترفض_والمتوازن_بيتعمل_مسودة()
    {
        await SeedAsync();
        var db = Db();
        var accounts = await db.Accounts.Where(a => !a.IsHeader).OrderBy(a => a.Code).Take(2).ToListAsync();
        accounts.Should().HaveCountGreaterThan(1);
        var manual = Svc<ManualJournalService>();

        var unbalanced = await manual.CreateDraftAsync(Today,
            new[] { new JournalLineRequest(accounts[0].Id, 100m, 0m), new JournalLineRequest(accounts[1].Id, 0m, 90m) },
            "قيد غير متوازن");
        var balanced = await manual.CreateDraftAsync(Today,
            new[] { new JournalLineRequest(accounts[0].Id, 100m, 0m), new JournalLineRequest(accounts[1].Id, 0m, 100m) },
            "قيد متوازن");

        _output.WriteLine($"R22 غير متوازن → {(unbalanced.IsFailure ? unbalanced.Error.Code + ": " + unbalanced.Error.Message : "نجح (مش المفروض)")}");
        _output.WriteLine($"R22 متوازن → {(balanced.IsFailure ? balanced.Error.Code + ": " + balanced.Error.Message : "نجح " + balanced.Value.EntryNumber)}");
        unbalanced.IsFailure.Should().BeTrue("قيد مدين ١٠٠ ودائن ٩٠ مش قيد");
        balanced.IsSuccess.Should().BeTrue(balanced.IsFailure ? balanced.Error.Message : "");
    }

    [Fact]
    public async Task R23_الترحيل_في_فترة_مقفولة_بيترفض()
    {
        await SeedAsync();
        var db = Db();
        var period = await db.FiscalPeriods.FirstOrDefaultAsync(p => p.StartDate <= Today && p.EndDate >= Today);
        if (period is null)
        {
            var year = await db.FiscalYears.FirstOrDefaultAsync();
            year.Should().NotBeNull("لازم تكون فيه سنة مالية من البيانات الأساسية");
            period = new FiscalPeriod
            {
                FiscalYearId = year!.Id,
                PeriodNo = 1,
                NameAr = "فترة اختبار",
                StartDate = Today.AddDays(-1),
                EndDate = Today.AddDays(1),
                Status = FiscalStatus.Open
            };
            db.FiscalPeriods.Add(period);
            await db.SaveChangesAsync();
        }

        period.Status = FiscalStatus.Closed;
        await db.SaveChangesAsync();

        var accounts = await db.Accounts.Where(a => !a.IsHeader).OrderBy(a => a.Code).Take(2).ToListAsync();
        var posting = Svc<JournalPostingService>();
        var result = await posting.PostAsync(new PostJournalRequest(Today,
            new[] { new JournalLineRequest(accounts[0].Id, 10m, 0m), new JournalLineRequest(accounts[1].Id, 0m, 10m) },
            "manual", "قيد في فترة مقفولة"));

        _output.WriteLine($"R23 → {(result.IsFailure ? result.Error.Code + ": " + result.Error.Message : "نجح (خطر: ترحيل في فترة مقفولة)")}");
        result.IsFailure.Should().BeTrue("الفترة المقفولة ممنوع الترحيل فيها");
        result.Error.Code.Should().Be("journal.periodClosed");

        period.Status = FiscalStatus.Open;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task R24_شيك_بقيمة_صفر_أو_اتجاه_غلط_بيترفض()
    {
        await SeedAsync();
        var cheques = Svc<ChequeService>();

        var zero = await cheques.RegisterAsync("CH-1", "in", "بنك مصر", Today.AddDays(30), 0m, null, null, null, null);
        var negative = await cheques.RegisterAsync("CH-2", "in", "بنك مصر", Today.AddDays(30), -500m, null, null, null, null);
        var badDirection = await cheques.RegisterAsync("CH-3", "sideways", "بنك مصر", Today.AddDays(30), 500m, null, null, null, null);
        var good = await cheques.RegisterAsync("CH-4", "in", "بنك مصر", Today.AddDays(30), 500m, null, null, null, null);

        _output.WriteLine($"R24 صفر → {zero.Error?.Code}: {zero.Error?.Message}");
        _output.WriteLine($"R24 سالب → {negative.Error?.Code}: {negative.Error?.Message}");
        _output.WriteLine($"R24 اتجاه → {badDirection.Error?.Code}: {badDirection.Error?.Message}");
        _output.WriteLine($"R24 سليم → {(good.IsFailure ? good.Error.Code + ": " + good.Error.Message : "نجح " + good.Value.ChequeNumber)}");

        zero.IsFailure.Should().BeTrue();
        negative.IsFailure.Should().BeTrue();
        badDirection.IsFailure.Should().BeTrue();
        good.IsSuccess.Should().BeTrue(good.IsFailure ? good.Error.Message : "");
    }

    [Fact]
    public async Task R25_تقارير_التحليلات_على_قاعدة_فاضية_من_غير_كراش()
    {
        await SeedAsync();
        // الشاشات بتبنيها بنفسها كده (مش مسجلة في الـDI)
        var analytics = new ReportsAnalyticsService(Db(), Svc<IClock>());
        var catalog = new ReportCatalogService(Db(), Svc<IClock>(), Svc<ICurrentUser>());
        var failures = new List<string>();

        async Task Probe(string name, Func<Task> action)
        {
            try
            {
                await action();
                _output.WriteLine($"R25 {name} → ok");
            }
            catch (Exception ex)
            {
                failures.Add($"{name}: {ex.GetType().Name}: {ex.Message}");
                _output.WriteLine($"R25 {name} → {ex.GetType().Name}: {ex.Message}");
            }
        }

        var from = Today.AddMonths(-1);
        await Probe("الربحية", () => analytics.ProfitabilityAsync(from, Today));
        await Probe("الإنتاجية", () => analytics.ProductivityAsync(from, Today));
        await Probe("الهالك", () => analytics.WasteAsync(from, Today));
        await Probe("اتجاه الهالك", () => analytics.WasteTrendAsync(6));
        await Probe("المخزون الراكد", () => analytics.IdleStockAsync());
        await Probe("مقارنة فترتين", () => analytics.CompareAsync(from, Today, Today.AddMonths(-2), from, "department"));
        await Probe("الجودة", () => analytics.QualityAsync(from, Today));
        await Probe("فهرس التقارير", () => catalog.LoadIndexAsync());
        await Probe("تشغيلات التقارير", () => catalog.RecentRunsAsync());

        failures.Should().BeEmpty();
    }

    [Fact]
    public async Task R26_إرسال_فاتورة_إلكترونية_من_غير_إعداد_بيرجع_رسالة_مش_كراش()
    {
        await SeedAsync();
        var customer = new Customer
        {
            Code = "C-SUB-1",
            Name = "عميل إرسال",
            PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        Db().Customers.Add(customer);
        await Db().SaveChangesAsync();

        var invoice = await Svc<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[] { new SalesLineRequest(1, null, "طباعة", 1m, 100m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null, Kind: InvoiceKinds.Tax));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : "");

        var eta = new EtaInvoicingService(Db(), Svc<IClock>(), Svc<ICurrentUser>());
        EtaOperationResult? result = null;
        Exception? crash = null;
        try
        {
            result = await eta.SubmitAsync(invoice.Value.Id);
        }
        catch (Exception ex)
        {
            crash = ex;
        }

        _output.WriteLine(crash is null
            ? $"R26 ok {result!.Ok} status {result.Status}: {result.Message}"
            : $"R26 كراش {crash.GetType().Name}: {crash.Message}");
        crash.Should().BeNull("الإرسال من غير إعداد لازم يرجّع رسالة");
        result!.Ok.Should().BeFalse();
    }

    [Fact]
    public async Task R27_الميزانية_في_الشاشتين_بتطلع_نفس_الأرقام_وإقرار_الضريبة_مطابق()
    {
        await SeedAsync();
        var db = Db();
        var customer = new Customer
        {
            Code = "C-XS-1",
            Name = "عميل مقارنة",
            PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var sale = await Svc<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[] { new SalesLineRequest(1, null, "طباعة", 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null, Kind: InvoiceKinds.Tax));
        sale.IsSuccess.Should().BeTrue(sale.IsFailure ? sale.Error.Message : "");

        // مصروف مدفوع من الخزنة، عشان قائمة الدخل يبقى فيها إيراد ومصروف.
        var cash = await db.Accounts.FirstAsync(a => a.Code == "1110");
        var expense = await db.Accounts.FirstAsync(a => a.Code == "5210");
        var posted = await Svc<JournalPostingService>().PostAsync(new PostJournalRequest(Today,
            new[] { new JournalLineRequest(expense.Id, 300m, 0m), new JournalLineRequest(cash.Id, 0m, 300m) },
            "manual", "مصروف اختبار"));
        posted.IsSuccess.Should().BeTrue(posted.IsFailure ? posted.Error.Message : "");

        var reports = Svc<FinancialReportsService>();
        var statements = Svc<FinancialStatementsService>();

        var income = await reports.IncomeStatementAsync(Today.AddMonths(-1), Today);
        var sheetA = await reports.BalanceSheetAsync(Today);
        var sheetB = await statements.BalanceSheetAsync(Today);
        var vatA = await Svc<TaxReconciliationService>().ReconcileAsync(Today, Today);
        var vatB = await statements.VatReportAsync(Today, Today);

        _output.WriteLine($"R27 دخل: إيراد {income.RevenueTotal} تكلفة {income.CostOfSalesTotal} مصروف {income.ExpensesTotal} صافي {income.NetProfit}");
        _output.WriteLine($"R27 ميزانية (تقارير الحسابات): أصول {sheetA.TotalAssets} خصوم+ملكية {sheetA.TotalLiabilitiesAndEquity} متوازن {sheetA.IsBalanced}");
        _output.WriteLine($"R27 ميزانية (القوائم): أصول {sheetB.TotalAssets} خصوم+ملكية {sheetB.TotalLiabilitiesAndEquity} متوازن {sheetB.IsBalanced}");
        _output.WriteLine($"R27 ضريبة: إقرار {vatA.InvoiceVat}/{vatA.LedgerOutputVat} | تقرير {vatB.OutputVat}/{vatB.InputVat}");

        income.NetProfit.Should().Be(700m, "إيراد ١٠٠٠ − مصروف ٣٠٠");
        sheetA.IsBalanced.Should().BeTrue("ميزانية لازم تتوازن");
        sheetB.IsBalanced.Should().BeTrue("ميزانية الشاشة التانية لازم تتوازن كمان");
        sheetB.TotalAssets.Should().Be(sheetA.TotalAssets, "نفس الدفاتر لازم تطلع نفس الأصول");
        sheetB.NetProfit.Should().Be(sheetA.NetProfit, "ونفس صافي الربح");
        vatB.OutputVat.Should().Be(vatA.InvoiceVat, "تقرير الضريبة لازم يطابق إقرار الضريبة");
    }

    [Fact]
    public async Task R28_تصدير_PDF_وExcel_بينتج_ملفات_فيها_عربي()
    {
        await SeedAsync();
        var dir = Path.Combine(Path.GetTempPath(), "allam-export-review");
        Directory.CreateDirectory(dir);
        var pdf = Path.Combine(dir, "trial-balance.pdf");
        var xlsx = Path.Combine(dir, "trial-balance.xlsx");
        var empty = Path.Combine(dir, "empty-report.pdf");
        foreach (var f in new[] { pdf, xlsx, empty }) if (File.Exists(f)) File.Delete(f);

        var section = new ExportSection("ميزان المراجعة",
            new[] { new ExportColumn("الكود", 1f), new ExportColumn("الحساب", 3f), new ExportColumn("مدين", 1.5f, true), new ExportColumn("دائن", 1.5f, true) },
            new[]
            {
                new[] { "1110", "الخزنة", "1,140.00", "0.00" },
                new[] { "2120", "ضريبة مخرجات", "0.00", "140.00" }
            },
            new[] { "الإجمالي", "", "1,140.00", "140.00" });

        AllamErp.Infrastructure.Reporting.ReportExporter.Pdf("ميزان المراجعة", "ديسمبر ٢٠٢٦", new List<ExportSection> { section }, AllamErp.Infrastructure.Reporting.ExportHeader.Default, pdf);
        AllamErp.Infrastructure.Reporting.ReportExporter.Excel("ميزان المراجعة", "ديسمبر ٢٠٢٦", new List<ExportSection> { section }, AllamErp.Infrastructure.Reporting.ExportHeader.Default, xlsx);
        AllamErp.Infrastructure.Reporting.ReportExporter.Pdf("تقرير فاضي", "ديسمبر ٢٠٢٦", new[] { AllamErp.Infrastructure.Reporting.ExportSection.Empty("ميزان المراجعة") }, AllamErp.Infrastructure.Reporting.ExportHeader.Default, empty);

        foreach (var f in new[] { pdf, xlsx, empty })
        {
            var size = new FileInfo(f).Length;
            _output.WriteLine($"R28 {Path.GetFileName(f)} → {size} بايت");
            size.Should().BeGreaterThan(2000, $"{Path.GetFileName(f)} لازم يطلع ملف حقيقي");
        }

        using (var zip = System.IO.Compression.ZipFile.OpenRead(xlsx))
            zip.Entries.Count.Should().BeGreaterThan(0, "xlsx ملف مضغوط سليم");

        _output.WriteLine($"R28 PDF={pdf}");
        _output.WriteLine($"R28 XLSX={xlsx}");
        await Task.CompletedTask;
    }

    [Fact]
    public async Task R29_إشعار_دائن_إلكتروني_قبل_رفع_الفاتورة_بيترفض_برسالة()
    {
        await SeedAsync();
        var customer = new Customer
        {
            Code = "C-ETA-CN",
            Name = "عميل إشعار",
            PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        Db().Customers.Add(customer);
        await Db().SaveChangesAsync();

        var invoice = await Svc<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[] { new SalesLineRequest(1, null, "طباعة", 1m, 1000m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null, Kind: InvoiceKinds.Tax));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : "");

        var note = await Svc<SalesService>().CreateCreditNoteAsync(invoice.Value.Id, 200m, Today, "مرتجع جزئي");
        note.IsSuccess.Should().BeTrue(note.IsFailure ? note.Error.Message : "");

        var eta = new EtaInvoicingService(Db(), Svc<IClock>(), Svc<ICurrentUser>());
        Exception? crash = null;
        EtaOperationResult? prepared = null;
        try
        {
            prepared = await eta.PrepareCreditNoteAsync(note.Value.Id);
        }
        catch (Exception ex)
        {
            crash = ex;
        }

        _output.WriteLine(crash is null
            ? $"R29 ok {prepared!.Ok} status {prepared.Status}: {prepared.Message}"
            : $"R29 كراش {crash.GetType().Name}: {crash.Message}");
        foreach (var problem in prepared?.Problems.Take(5) ?? Array.Empty<string>()) _output.WriteLine($"R29 problem: {problem}");
        crash.Should().BeNull("الإشعار الدائن من غير فاتورة مرفوعة لازم يرجّع رسالة");
    }
}
