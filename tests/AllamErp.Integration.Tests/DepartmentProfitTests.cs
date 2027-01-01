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
/// أرباح الأقسام على قاعدة SQLite حقيقية: إيراد ومواد وعمالة ومصروفات مباشرة،
/// توزيع التكلفة المشتركة (نسبة الإيراد وساعات التشغيل)، والتحويلات الداخلية اللي مجموعها صفر،
/// ومصدر العمالة (مسير الرواتب) ومصدر المحاسبة اللي بيستبدل أرقام الأوامر.
/// </summary>
public sealed class DepartmentProfitTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-dept-profit-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly IClock _clock;

    public DepartmentProfitTests()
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
            // pooled handle may outlive the context briefly
        }
    }

    private sealed record Seed(AppDbContext Db, int SewingOrderId, int JobId, DateOnly Day);

    private async Task<Seed> SeedAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var day = _clock.Today;

        var customer = new Customer { Code = "C1", Name = "عميل تجريبي" };
        db.Customers.Add(customer);
        // سطور صرف الخامات بتكتب ItemId = 1 والمخزن — لازم الصفوف تبقى موجودة.
        db.Items.Add(new Item { Sku = "IT-1", Name = "صنف اختبار" });
        db.Items.Add(new Item { Sku = "IT-2", Name = "صنف اختبار ٢" });
        db.Warehouses.Add(new Warehouse { Code = "W-1", NameAr = "مخزن اختبار" });
        await db.SaveChangesAsync();

        var sewing = new ProductionOrder
        {
            OrderNumber = "PO-1",
            CustomerId = customer.Id,
            Department = Departments.Sewing,
            Mode = OperationMode.CmtForOthers,
            MachineOwned = true,
            MachineDepreciationPerUnit = 0.5m,
            WastePercent = 3m,
            Status = "new",
            OrderDate = day,
            DueDate = day.AddDays(7),
            Qty = 100,
            SalePrice = 65m,
            CreatedAt = _clock.UtcNow
        };
        db.ProductionOrders.Add(sewing);

        var job = new PrintingJob
        {
            JobNumber = "PJ-1",
            CustomerId = customer.Id,
            Department = Departments.Silk,
            Mode = OperationMode.PrintForOthers,
            QtyRequired = 200,
            QtyPrinted = 200,
            SalePricePerPiece = 20m,
            Status = PrintingJobStatus.Printing,
            CreatedAt = _clock.UtcNow
        };
        db.PrintingJobs.Add(job);
        await db.SaveChangesAsync();

        // مواد مصروفة مرحّلة على أمر الخياطة وأمر الطباعة
        var sewingIssue = new MaterialIssue
        {
            IssueNumber = "MI-1",
            ProductionOrderId = sewing.Id,
            IssueDate = day,
            Status = "posted",
            CreatedAt = _clock.UtcNow
        };
        sewingIssue.Lines.Add(new MaterialIssueLine { ItemId = 1, Qty = 10, UnitCost = 100m, TotalCost = 1000m });
        db.MaterialIssues.Add(sewingIssue);

        var jobIssue = new MaterialIssue
        {
            IssueNumber = "MI-2",
            PrintingJobId = job.Id,
            IssueDate = day,
            Status = "posted",
            CreatedAt = _clock.UtcNow
        };
        jobIssue.Lines.Add(new MaterialIssueLine { ItemId = 2, Qty = 4, UnitCost = 100m, TotalCost = 400m });
        db.MaterialIssues.Add(jobIssue);

        db.ProductionLogs.Add(new ProductionLog
        {
            ProductionOrderId = sewing.Id,
            WorkDate = day,
            QtyGood = 100,
            Wage = 500m,
            MinutesWorked = 120,
            CreatedAt = _clock.UtcNow
        });

        db.PrintingStageLogs.Add(new PrintingStageLog
        {
            JobId = job.Id,
            Stage = "print",
            WorkDate = day,
            QtyIn = 200,
            QtyOut = 200,
            Wage = 200m,
            MinutesWorked = 60,
            CreatedAt = _clock.UtcNow
        });

        db.WasteLogs.Add(new WasteLog
        {
            ProductionOrderId = sewing.Id,
            WorkDate = day,
            Qty = 2,
            CostValue = 50m,
            ReasonCode = "misprint"
        });

        // مصروف مشترك (إيجار) + مصروف مباشر على السلك سكرين بمركز تكلفة كوده = كود القسم
        var silkCenter = new CostCenter { Code = Departments.Silk, NameAr = "السلك سكرين" };
        db.CostCenters.Add(silkCenter);
        await db.SaveChangesAsync();

        db.Expenses.Add(new Expense
        {
            Title = "إيجار", Category = "rent", ExpenseDate = day, Amount = 3000m, Status = "posted",
            CreatedAt = _clock.UtcNow
        });
        db.Expenses.Add(new Expense
        {
            Title = "كهرباء السلك", Category = "electricity", ExpenseDate = day, Amount = 700m, Status = "posted",
            CostCenterId = silkCenter.Id, CreatedAt = _clock.UtcNow
        });

        await db.SaveChangesAsync();
        return new Seed(db, sewing.Id, job.Id, day);
    }

    private DepartmentProfitService Service(IEnumerable<IDepartmentLedgerSource>? sources = null,
        IDepartmentLabourProvider? labour = null) =>
        new(_scope.ServiceProvider.GetRequiredService<IAppDbContext>(),
            _scope.ServiceProvider.GetRequiredService<SettingsService>(),
            _clock,
            _scope.ServiceProvider.GetRequiredService<ICurrentUser>(),
            _scope.ServiceProvider.GetRequiredService<IAuditWriter>(),
            sources,
            labour);

    [Fact]
    public async Task Department_profit_reads_revenue_materials_labour_and_direct_expenses()
    {
        var seed = await SeedAsync();
        var service = Service();

        var report = await service.BuildAsync(seed.Day, seed.Day);
        var sewing = report.Rows.Single(r => r.Department == Departments.Sewing);
        var silk = report.Rows.Single(r => r.Department == Departments.Silk);

        sewing.Revenue.Should().Be(6500m, "١٠٠ قطعة × ٦٥");
        sewing.Materials.Should().Be(1000m);
        sewing.Labour.Should().Be(500m);
        sewing.Waste.Should().Be(50m);
        sewing.DirectProfit.Should().Be(4950m, "٦٥٠٠ − ١٠٠٠ − ٥٠٠ − ٥٠");

        var jobRevenue = PrintingCostingService.AmountDue(20m, 200, 200);
        silk.Revenue.Should().Be(jobRevenue);
        silk.Materials.Should().Be(400m);
        silk.Labour.Should().Be(200m);
        silk.DirectExpenses.Should().Be(700m, "المصروف المربوط بمركز تكلفة السلك سكرين");
    }

    [Fact]
    public async Task Shared_cost_is_fully_distributed_and_shown_with_its_rule()
    {
        var seed = await SeedAsync();
        var report = await Service().BuildAsync(seed.Day, seed.Day);

        report.SharedCostTotal.Should().Be(3000m, "الإيجار بس — الكهرباء مباشرة على السلك سكرين");
        report.SharedCosts.Should().ContainSingle().Which.Category.Should().Be("rent");
        report.Rows.Sum(r => r.SharedShare).Should().Be(report.SharedCostTotal, "الأنصبة تسدّد المبلغ بالقرش");
        report.Basis.Should().Be(CostAllocationBasis.Revenue);
        report.BasisShares.Sum(s => s.SharePct).Should().BeApproximately(100m, 0.05m);
        report.BasisTitle.Should().NotBeNullOrWhiteSpace("القاعدة لازم تبان على الشاشة");
        report.BasisShares.Should().NotBeEmpty("نصيب كل قسم وسببه ظاهر");
    }

    [Fact]
    public async Task Operating_hours_basis_uses_logged_minutes()
    {
        var seed = await SeedAsync();
        var report = await Service().BuildAsync(seed.Day, seed.Day, CostAllocationBasis.OperatingHours);

        report.Basis.Should().Be(CostAllocationBasis.OperatingHours);
        var sewingShare = report.BasisShares.Single(s => s.Department == Departments.Sewing);
        var silkShare = report.BasisShares.Single(s => s.Department == Departments.Silk);

        sewingShare.BasisValue.Should().Be(120m, "دقائق سجل الإنتاج");
        silkShare.BasisValue.Should().Be(60m, "دقائق سجل مرحلة الطباعة");
        report.Rows.Sum(r => r.SharedShare).Should().Be(3000m);
    }

    [Fact]
    public async Task Internal_transfers_give_revenue_to_the_sender_and_cost_to_the_receiver()
    {
        var seed = await SeedAsync();
        var service = Service();

        var transfer = await service.AddTransferAsync(Departments.Silk, Departments.Sewing, seed.Day, 500m,
            "طباعة أولية");
        transfer.IsSuccess.Should().BeTrue(transfer.IsFailure ? transfer.Error.Message : string.Empty);

        var report = await service.BuildAsync(seed.Day, seed.Day);
        var sewing = report.Rows.Single(r => r.Department == Departments.Sewing);
        var silk = report.Rows.Single(r => r.Department == Departments.Silk);

        silk.TransferIn.Should().Be(500m);
        sewing.TransferOut.Should().Be(500m);
        sewing.DirectProfit.Should().Be(4450m, "٦٥٠٠ − ١٠٠٠ − ٥٠٠ − ٥٠ − ٥٠٠ تحويل");
        report.TransfersTotal.Should().Be(500m);
        (report.Rows.Sum(r => r.TransferIn) - report.Rows.Sum(r => r.TransferOut)).Should().Be(0m,
            "التحويلات مجموعها صفر — مفيش تضاعف");
    }

    [Fact]
    public async Task Labour_comes_from_the_payroll_provider_when_one_is_registered()
    {
        var seed = await SeedAsync();
        var provider = new FakeLabourProvider(new[]
        {
            new DepartmentLabourLine(Departments.Sewing, "الخياطة", 2000m, 0m, 0m, 2000m, 40m, 50m, 5),
            new DepartmentLabourLine(Departments.Silk, "السلك سكرين", 900m, 0m, 0m, 900m, 20m, 45m, 2)
        });

        var report = await Service(labour: provider).BuildAsync(seed.Day, seed.Day);

        report.Rows.Single(r => r.Department == Departments.Sewing).Labour.Should().Be(2000m,
            "من مسير الرواتب مش من سجلات الإنتاج");
        report.Rows.Single(r => r.Department == Departments.Silk).Labour.Should().Be(900m);
    }

    [Fact]
    public async Task Accounting_ledger_source_replaces_order_derived_revenue_and_materials()
    {
        var seed = await SeedAsync();
        var accounting = new FakeLedgerSource(DepartmentLedgerSourceKind.Accounting, new[]
        {
            new DepartmentLedger(Departments.Sewing, 8000m, 1500m, 0m, 0m, 0m, 0m)
        });

        var report = await Service(new[] { accounting }).BuildAsync(seed.Day, seed.Day);
        var sewing = report.Rows.Single(r => r.Department == Departments.Sewing);

        sewing.Revenue.Should().Be(8000m, "أرقام المحاسبة بتستبدل أرقام الأوامر مش تتضاف عليها");
        sewing.Materials.Should().Be(1500m);
        sewing.Labour.Should().Be(500m, "العمالة لسه من سجلات الإنتاج لما مفيش مصدر عمالة");
    }

    [Fact]
    public async Task The_contract_method_returns_one_line_per_department_with_margin_and_share()
    {
        var seed = await SeedAsync();
        var result = await Service().GetProfitAsync(seed.Day, seed.Day);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeEmpty();
        result.Value.Should().OnlyHaveUniqueItems(l => l.Department);
        result.Value.Should().Contain(l => l.Department == Departments.Sewing);
        result.Value.All(l => l.TitleAr.Length > 0).Should().BeTrue();
        result.Value.Single(l => l.Department == Departments.Sewing).DirectProfit.Should().Be(4950m);
    }

    [Fact]
    public async Task The_service_resolves_from_di_with_the_payroll_provider_registered()
    {
        var seed = await SeedAsync();
        var service = _scope.ServiceProvider.GetRequiredService<IDepartmentProfitService>();

        var result = await service.GetProfitAsync(seed.Day, seed.Day);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        result.Value.Should().Contain(l => l.Department == Departments.Sewing);
    }

    private sealed class FakeLabourProvider : IDepartmentLabourProvider
    {
        private readonly IReadOnlyList<DepartmentLabourLine> _lines;
        public FakeLabourProvider(IReadOnlyList<DepartmentLabourLine> lines) => _lines = lines;

        public Task<Result<IReadOnlyList<DepartmentLabourLine>>> GetLabourAsync(DateOnly fromDate, DateOnly toDate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(_lines));
    }

    private sealed class FakeLedgerSource : IDepartmentLedgerSource
    {
        private readonly IReadOnlyList<DepartmentLedger> _rows;
        public FakeLedgerSource(DepartmentLedgerSourceKind kind, IReadOnlyList<DepartmentLedger> rows)
        {
            Kind = kind;
            _rows = rows;
        }

        public DepartmentLedgerSourceKind Kind { get; }

        public Task<IReadOnlyList<DepartmentLedger>> ReadAsync(DateOnly fromDate, DateOnly toDate,
            CancellationToken cancellationToken = default) => Task.FromResult(_rows);
    }
}
