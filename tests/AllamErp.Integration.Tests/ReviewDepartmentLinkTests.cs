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
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الربط بين الأقسام: كل قسم مركز ربح مستقل، وأي شغل قسم لقسم لازم يتسجل مرة واحدة بطرفين متقابلين
/// على حساب «تشغيل بين الأقسام» — مدين للقسم الطالب ودائن للقسم المنفّذ — والحساب يقفل على صفر
/// على مستوى الشركة، فمفيش ربح متضاعف ولا مفقود.
/// </summary>
public sealed class ReviewDepartmentLinkTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-dept-link-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReviewDepartmentLinkTests(ITestOutputHelper output)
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
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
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

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    /// <summary>مخزنين أقسام + صنف برصيد في مخزن السلك عشان التحويل يعدي.</summary>
    private async Task<(int SilkWarehouse, int SewingWarehouse, int ItemId)> SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var central = await Db.Warehouses.FirstAsync(w => w.Kind == WarehouseKinds.Central);
        var silk = new Warehouse { Code = "W-SILK", NameAr = "مخزن السلك سكرين", Kind = WarehouseKinds.Printing, ParentWarehouseId = central.Id };
        var sewing = new Warehouse { Code = "W-SEW", NameAr = "مخزن الخياطة", Kind = WarehouseKinds.Garment, ParentWarehouseId = central.Id };
        Db.Warehouses.AddRange(silk, sewing);

        var item = new Item
        {
            Sku = "FAB-1", Name = "قماش مطبوع", BaseUnit = "متر", SalePrice = 30m, AvgCost = 10m,
            MinQty = 0m, IsActive = true, CreatedAt = DateTime.UtcNow
        };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();

        Db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = silk.Id, Qty = 100m, UpdatedAt = DateTime.UtcNow });
        await Db.SaveChangesAsync();

        return (silk.Id, sewing.Id, item.Id);
    }

    [Fact]
    public async Task L1_التحويل_بين_قسمين_بيسجل_قيد_طرفين_متقابلين_وبيقفل_على_صفر()
    {
        var seed = await SeedAsync();

        var result = await Service<DepartmentTransferService>().CreateAsync(new DepartmentTransferRequest(
            seed.SilkWarehouse, seed.SewingWarehouse, Today,
            new[] { new DepartmentTransferLine(seed.ItemId, 50m) }, "قماش مطبوع للخياطة"));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        result.Value.Value.Should().Be(500m, "٥٠ متر × ١٠ تكلفة");

        var account = await Db.Accounts.FirstAsync(a => a.Code == "1620");
        var lines = await Db.JournalLines.Where(l => l.AccountId == account.Id)
            .Select(l => new { l.Debit, l.Credit, l.CostCenterId, l.JournalEntryId }).ToListAsync();

        _output.WriteLine($"L1 سطور حساب ١٦٢٠: {lines.Count}");
        foreach (var line in lines) _output.WriteLine($"   مدين {line.Debit} · دائن {line.Credit} · مركز {line.CostCenterId}");

        lines.Should().HaveCount(2, "طرفين متقابلين: مدين للطالب ودائن للمنفّذ");
        lines.Sum(l => l.Debit).Should().Be(500m);
        lines.Sum(l => l.Credit).Should().Be(500m);
        (lines.Sum(l => l.Debit) - lines.Sum(l => l.Credit)).Should().Be(0m, "الحساب يقفل على صفر على مستوى الشركة");

        var entry = await Db.JournalEntries.Include(e => e.Lines).FirstAsync(e => e.Id == lines[0].JournalEntryId);
        entry.Lines.Sum(l => l.Debit).Should().Be(entry.Lines.Sum(l => l.Credit), "القيد متوازن");

        var sewingCenter = await Db.CostCenters.Where(c => c.Code == "SEWING").Select(c => c.Id).FirstAsync();
        var printingCenter = await Db.CostCenters.Where(c => c.Code == "PRINTING").Select(c => c.Id).FirstAsync();
        lines.Should().Contain(l => l.Debit == 500m && l.CostCenterId == sewingCenter, "القسم اللي طلب الشغل عليه التكلفة");
        lines.Should().Contain(l => l.Credit == 500m && l.CostCenterId == printingCenter, "القسم اللي نفّذ الشغل ليه الإيراد");
    }

    [Fact]
    public async Task L2_أرباح_الأقسام_مش_بتتضاعف_والتحويل_بيظهر_بطرفين()
    {
        var seed = await SeedAsync();

        await Service<DepartmentTransferService>().CreateAsync(new DepartmentTransferRequest(
            seed.SilkWarehouse, seed.SewingWarehouse, Today,
            new[] { new DepartmentTransferLine(seed.ItemId, 50m) }, "قماش مطبوع للخياطة"));

        var report = await Service<DepartmentProfitService>().BuildAsync(Today, Today);
        var silk = report.Rows.Single(r => r.Department == Departments.Silk);
        var sewing = report.Rows.Single(r => r.Department == Departments.Sewing);

        _output.WriteLine($"L2 السلك: داخل {silk.TransferIn} · خارج {silk.TransferOut} · ربح {silk.DirectProfit}");
        _output.WriteLine($"L2 الخياطة: داخل {sewing.TransferIn} · خارج {sewing.TransferOut} · ربح {sewing.DirectProfit}");

        silk.TransferIn.Should().Be(500m);
        sewing.TransferOut.Should().Be(500m);
        (report.Rows.Sum(r => r.TransferIn) - report.Rows.Sum(r => r.TransferOut)).Should().Be(0m,
            "التحويلات مجموعها صفر — مفيش ربح متضاعف");
    }

    [Fact]
    public async Task L3_مجموع_أرباح_الأقسام_مقابل_ربح_الشركة_من_الدفاتر()
    {
        var seed = await SeedAsync();

        await Service<DepartmentTransferService>().CreateAsync(new DepartmentTransferRequest(
            seed.SilkWarehouse, seed.SewingWarehouse, Today,
            new[] { new DepartmentTransferLine(seed.ItemId, 50m) }, "قماش مطبوع للخياطة"));

        // شغل حقيقي: أمر طباعة للسلك + فاتورة عليه — الإيراد بيتسجل في الدفاتر على مركز تكلفة الطباعة،
        // ونفس الأمر بيغذّي تقرير أرباح الأقسام.
        var customer = new Customer { Code = "C-L3", Name = "عميل ربط الأقسام", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-L3", CustomerId = customer.Id, Department = Departments.Silk,
            Mode = OperationMode.PrintForOthers, QtyRequired = 100, QtyPrinted = 100,
            SalePricePerPiece = 10m, Status = PrintingJobStatus.Printing, CreatedAt = DateTime.UtcNow
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();

        var invoice = await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[] { new SalesLineRequest(1, null, "طباعة ١٠٠ تيشيرت", 100m, 10m, 0m, 0m, job.Id) },
            DiscountKind.None, 0m, 0m, null));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);
        _output.WriteLine($"L3 فاتورة {invoice.Value.InvoiceNumber} بإجمالي {invoice.Value.Total}");

        var report = await Service<DepartmentProfitService>().BuildAsync(Today, Today);
        var departmentTotal = report.Rows.Sum(r => r.ProfitAfterDistribution);

        // ربح الشركة من الدفاتر: قائمة الدخل لنفس الفترة من نفس القيود.
        var income = await Service<FinancialReportsService>().IncomeStatementAsync(Today, Today);
        var companyProfit = income.NetProfit;

        _output.WriteLine($"L3 مجموع أرباح الأقسام = {departmentTotal:N2}");
        _output.WriteLine($"L3 ربح الشركة من الدفاتر = {companyProfit:N2}");
        _output.WriteLine($"L3 الفرق = {departmentTotal - companyProfit:N2}");

        (departmentTotal - companyProfit).Should().Be(0m,
            "مجموع أرباح الأقسام لازم يساوي ربح الشركة من نفس الفترة");
    }

    [Fact]
    public async Task L4_قاعدة_موجودة_قديمة_بتاخد_حساب_الربط_من_غير_إعادة_تهيئة()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        // قاعدة قديمة: الحساب والربط مش موجودين (زي أي تنصيب قبل التحديث).
        var account = await Db.Accounts.FirstOrDefaultAsync(a => a.Code == "1620");
        var mapping = await Db.AccountMappings.FirstOrDefaultAsync(m => m.MappingKey == AccountKeys.InterDepartment);
        if (account is not null) Db.Accounts.Remove(account);
        if (mapping is not null) Db.AccountMappings.Remove(mapping);
        await Db.SaveChangesAsync();

        await Service<DbSeeder>().SeedAsync();

        (await Db.Accounts.AnyAsync(a => a.Code == "1620")).Should().BeTrue("التحديث بيضيف الحساب لقاعدة موجودة");
        var restored = await Db.AccountMappings.FirstOrDefaultAsync(m => m.MappingKey == AccountKeys.InterDepartment);
        restored.Should().NotBeNull();
        restored!.AccountCode.Should().Be("1620");
    }

    [Fact]
    public async Task L5_الشاشة_بتعرض_ربح_الشركة_والفرق_والفرق_بيقفل_على_صفر()
    {
        var seed = await SeedAsync();

        await Service<DepartmentTransferService>().CreateAsync(new DepartmentTransferRequest(
            seed.SilkWarehouse, seed.SewingWarehouse, Today,
            new[] { new DepartmentTransferLine(seed.ItemId, 50m) }, "قماش مطبوع للخياطة"));

        var customer = new Customer { Code = "C-L5", Name = "عميل تسوية", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-L5", CustomerId = customer.Id, Department = Departments.Silk,
            Mode = OperationMode.PrintForOthers, QtyRequired = 100, QtyPrinted = 100,
            SalePricePerPiece = 10m, Status = PrintingJobStatus.Printing, CreatedAt = DateTime.UtcNow
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();

        var invoice = await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[] { new SalesLineRequest(1, null, "طباعة", 100m, 10m, 0m, 0m, job.Id) },
            DiscountKind.None, 0m, 0m, null));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);

        var report = await Service<DepartmentProfitService>().BuildAsync(Today, Today);
        _output.WriteLine($"L5 إجمالي الأقسام {report.Total.ProfitAfterDistribution} · ربح الشركة {report.CompanyProfit} · الفرق {report.Difference}");

        report.CompanyProfit.Should().Be(1000m, "ربح الشركة من الدفاتر = إيراد ١٠٠٠ ومفيش مصروفات");
        report.Difference.Should().Be(0m, "الفرق لازم يقفل على صفر بعد توحيد المصدر");
        report.HasDifference.Should().BeFalse();
        report.DifferenceNote.Should().BeNull();
    }

    [Fact]
    public async Task L6_مصروف_مش_مربوط_بقسم_بيظهر_كفرق_وتنبيه()
    {
        var seed = await SeedAsync();

        var customer = new Customer { Code = "C-L6", Name = "عميل فرق", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-L6", CustomerId = customer.Id, Department = Departments.Silk,
            Mode = OperationMode.PrintForOthers, QtyRequired = 100, QtyPrinted = 100,
            SalePricePerPiece = 10m, Status = PrintingJobStatus.Printing, CreatedAt = DateTime.UtcNow
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();

        await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[] { new SalesLineRequest(1, null, "طباعة", 100m, 10m, 0m, 0m, job.Id) },
            DiscountKind.None, 0m, 0m, null));

        // مصروف إداري بدون مركز تكلفة قسم: بيقلّل ربح الشركة ومش بيظهر على أي قسم.
        var expenseAccount = await Db.Accounts.FirstAsync(a => a.Code == "5210");
        var cash = await Db.Accounts.FirstAsync(a => a.Code == "1110");
        var posted = await Service<JournalPostingService>().PostAsync(new PostJournalRequest(Today,
            new[]
            {
                new JournalLineRequest(expenseAccount.Id, 200m, 0m, null, "كهرباء إدارة"),
                new JournalLineRequest(cash.Id, 0m, 200m, null, "كهرباء إدارة")
            },
            "manual", "مصروف إداري"));
        posted.IsSuccess.Should().BeTrue(posted.IsFailure ? posted.Error.Message : string.Empty);

        var report = await Service<DepartmentProfitService>().BuildAsync(Today, Today);
        _output.WriteLine($"L6 إجمالي الأقسام {report.Total.ProfitAfterDistribution} · ربح الشركة {report.CompanyProfit} · الفرق {report.Difference}");
        _output.WriteLine($"L6 التنبيه: {report.DifferenceNote}");

        report.CompanyProfit.Should().Be(800m, "١٠٠٠ إيراد − ٢٠٠ مصروف");
        report.Difference.Should().Be(200m, "الفرق هو المصروف اللي مش مربوط بقسم");
        report.HasDifference.Should().BeTrue("الفرق لازم يبان تنبيه على الشاشة");
        report.DifferenceNote.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task L7_صرف_الخامات_وتكلفة_الفاتورة_بيتسجلوا_على_مركز_تكلفة_القسم()
    {
        var seed = await SeedAsync();

        var customer = new Customer { Code = "C-L7", Name = "عميل صرف", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-L7", CustomerId = customer.Id, Department = Departments.Silk,
            Mode = OperationMode.PrintForOthers, QtyRequired = 10, QtyPrinted = 10,
            SalePricePerPiece = 100m, Status = PrintingJobStatus.Printing, CreatedAt = DateTime.UtcNow
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();

        var issue = await Service<InventoryService>().IssueAsync(seed.SilkWarehouse, Today,
            new[] { (seed.ItemId, 20m) }, printingJobId: job.Id);
        issue.IsSuccess.Should().BeTrue(issue.IsFailure ? issue.Error.Message : string.Empty);

        var printingCenter = await Db.CostCenters.Where(c => c.Department == Departments.Silk)
            .Select(c => c.Id).FirstAsync();
        var cogsId = await Db.Accounts.Where(a => a.Code == "5110").Select(a => a.Id).FirstAsync();

        var cogsLines = await Db.JournalLines.Where(l => l.AccountId == cogsId)
            .Select(l => new { l.Debit, l.CostCenterId }).ToListAsync();
        _output.WriteLine($"L7 سطور تكلفة المبيعات: {cogsLines.Count} · مركز الطباعة {printingCenter}");
        foreach (var line in cogsLines) _output.WriteLine($"   مدين {line.Debit} · مركز {line.CostCenterId}");

        cogsLines.Should().NotBeEmpty();
        cogsLines.Should().OnlyContain(l => l.CostCenterId == printingCenter,
            "كل قيد تكلفة لازم يتسجل على مركز تكلفة قسمه");

        var item = await Db.Items.FirstAsync(i => i.Id == seed.ItemId);
        var invoice = await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[] { new SalesLineRequest(1, item.Id, "قماش مطبوع", 5m, 30m, 0m, 0m, job.Id) },
            DiscountKind.None, 0m, 0m, null));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);

        var invoiceCogs = await Db.JournalLines
            .Where(l => l.AccountId == cogsId && l.Description != null && l.Description.Contains("تكلفة فاتورة"))
            .Select(l => new { l.Debit, l.CostCenterId }).ToListAsync();
        invoiceCogs.Should().NotBeEmpty("الفاتورة فيها صنف فلازم قيد تكلفة");
        invoiceCogs.Should().OnlyContain(l => l.CostCenterId == printingCenter,
            "تكلفة الفاتورة على مركز تكلفة قسمها");
    }

    [Fact]
    public async Task L8_السيناريو_الكامل_الفرق_بيقفل_على_صفر_مع_صرف_خامات_وفاتورة_وتحويل()
    {
        var seed = await SeedAsync();

        var customer = new Customer { Code = "C-L8", Name = "عميل كامل", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-L8", CustomerId = customer.Id, Department = Departments.Silk,
            Mode = OperationMode.PrintForOthers, QtyRequired = 10, QtyPrinted = 10,
            SalePricePerPiece = 100m, Status = PrintingJobStatus.Printing, CreatedAt = DateTime.UtcNow
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();

        await Service<DepartmentTransferService>().CreateAsync(new DepartmentTransferRequest(
            seed.SilkWarehouse, seed.SewingWarehouse, Today,
            new[] { new DepartmentTransferLine(seed.ItemId, 10m) }, "تحويل للخياطة"));

        var issue = await Service<InventoryService>().IssueAsync(seed.SilkWarehouse, Today,
            new[] { (seed.ItemId, 20m) }, printingJobId: job.Id);
        issue.IsSuccess.Should().BeTrue(issue.IsFailure ? issue.Error.Message : string.Empty);

        var item = await Db.Items.FirstAsync(i => i.Id == seed.ItemId);
        var invoice = await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[] { new SalesLineRequest(1, item.Id, "طباعة", 10m, 100m, 0m, 0m, job.Id) },
            DiscountKind.None, 0m, 0m, null));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);

        var report = await Service<DepartmentProfitService>().BuildAsync(Today, Today);
        foreach (var row in report.Rows)
            _output.WriteLine($"L8 {row.Title}: إيراد {row.Revenue} · مواد {row.Materials} · داخل {row.TransferIn} · خارج {row.TransferOut} · ربح {row.ProfitAfterDistribution}");
        _output.WriteLine($"L8 إجمالي الأقسام {report.Total.ProfitAfterDistribution} · ربح الشركة {report.CompanyProfit} · الفرق {report.Difference}");
        if (report.DifferenceNote is not null) _output.WriteLine($"L8 التنبيه: {report.DifferenceNote}");

        var pl = await (from line in Db.JournalLines
                        join acc in Db.Accounts on line.AccountId equals acc.Id
                        where acc.AccountType == "revenue" || acc.AccountType == "expense"
                        select new { acc.Code, acc.Name, line.Debit, line.Credit, line.CostCenterId }).ToListAsync();
        foreach (var row in pl)
            _output.WriteLine($"   PL {row.Code} {row.Name}: مدين {row.Debit} · دائن {row.Credit} · مركز {row.CostCenterId}");

        report.Difference.Should().Be(0m, "بعد تاجينج التكلفة والإيراد الفرق لازم يقفل على صفر");
    }

    [Fact]
    public async Task L9_الأداة_اليدوية_بتصلح_القيود_القديمة_وتوري_الفرق_قبل_وبعد()
    {
        var seed = await SeedAsync();

        var customer = new Customer { Code = "C-L9", Name = "عميل قديم", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-L9", CustomerId = customer.Id, Department = Departments.Silk,
            Mode = OperationMode.PrintForOthers, QtyRequired = 10, QtyPrinted = 10,
            SalePricePerPiece = 100m, Status = PrintingJobStatus.Printing, CreatedAt = DateTime.UtcNow
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();

        var item = await Db.Items.FirstAsync(i => i.Id == seed.ItemId);
        var invoice = await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customer.Id, Today, null,
            new[] { new SalesLineRequest(1, item.Id, "طباعة", 10m, 100m, 0m, 0m, job.Id) },
            DiscountKind.None, 0m, 0m, null));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);

        // نحاكي بيانات قديمة: قيود الإيراد والتكلفة اتسجلت من غير مركز تكلفة.
        var plLines = await (from line in Db.JournalLines
                             join acc in Db.Accounts on line.AccountId equals acc.Id
                             where acc.AccountType == "revenue" || acc.Code == "5110"
                             select line).ToListAsync();
        plLines.Should().NotBeEmpty();
        foreach (var line in plLines) line.CostCenterId = null;
        await Db.SaveChangesAsync();

        var backfill = Service<DepartmentCostCenterBackfillService>();
        var preview = await backfill.PreviewAsync(Today, Today);
        _output.WriteLine($"L9 معاينة: {preview.Summary}");
        foreach (var line in preview.ByDepartment) _output.WriteLine($"   {line}");

        preview.LinesCount.Should().Be(plLines.Count, "كل سطر من غير مركز تكلفة ومستنده معروف قسمه");
        preview.TotalAmount.Should().Be(1100m, "١٠٠٠ إيراد + ١٠٠ تكلفة");
        preview.DifferenceBefore.Should().NotBe(0m, "قبل التصحيح فيه فرق ظاهر");

        var result = await backfill.ApplyAsync(Today, Today);
        _output.WriteLine($"L9 بعد التنفيذ: اتعدل {result.UpdatedLines} سطر بإجمالي {result.TotalAmount} · الفرق {result.DifferenceBefore} → {result.DifferenceAfter}");

        result.UpdatedLines.Should().Be(plLines.Count);
        result.DifferenceAfter.Should().Be(0m, "الفرق يقفل على صفر بعد التصحيح");

        var again = await backfill.PreviewAsync(Today, Today);
        again.LinesCount.Should().Be(0, "الأداة مأمونة — تشغيل تاني مش بيلاقي حاجة");

        var audit = await Db.AuditLogs.CountAsync(a => a.Action == "department.costCenterBackfill");
        audit.Should().Be(1, "التصحيح بيتسجل في التدقيق");
    }
}
