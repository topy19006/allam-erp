using System.Reflection;
using AllamErp.Application.Abstractions;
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
/// اختبارات القسم ٧ (المبيعات والعملاء) والقسم ٨ (الموظفون والرواتب) على قاعدة SQLite حقيقية
/// بنفس حاوية الإنتاج — يعني بتشتغل على أي جهاز مش بس على SQL Server.
/// </summary>
public sealed class SalesHrPlusTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-plus-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public SalesHrPlusTests()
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
            // مؤقت ومش مؤثر
        }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private async Task<AppDbContext> SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        return db;
    }

    private static async Task<Customer> CustomerAsync(AppDbContext db, decimal creditLimit = 0m, int graceDays = 0)
    {
        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..12],
            Name = "عميل اختبار",
            Phone = "01000000000",
            PaymentTermsDays = 0,
            CreditLimit = creditLimit,
            GraceDays = graceDays
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    private static InvoiceRequest InvoiceRequestFor(Customer customer, DateOnly date, decimal total,
        int? creditHoldApprovalId = null, int? approvalRequestId = null, string? minValueReason = null,
        int? salesRepId = null) =>
        new(customer.Id, date, date, new[] { new SalesLineRequest(1, null, "طباعة تيشيرت", 10, total / 10m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null, CreditHoldApprovalId: creditHoldApprovalId,
            ApprovalRequestId: approvalRequestId, MinValueExceptionReason: minValueReason, SalesRepId: salesRepId);

    // ===== ١٢٥: حد الائتمان وأيام السماح ووقف البيع =====

    [Fact]
    public async Task Overdue_customer_is_blocked_and_an_approval_lets_the_invoice_through()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var clock = Service<IClock>();
        var today = clock.Today;

        var customer = await CustomerAsync(db, graceDays: 3);

        var first = await sales.CreateInvoiceAsync(InvoiceRequestFor(customer, today.AddDays(-30), 1000m));
        first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);

        var standing = await sales.CreditStandingAsync(customer.Id);
        standing!.Blocked.Should().BeTrue("الفاتورة متأخرة ٣٠ يوم بعد أيام السماح");
        standing.Overdue.Should().Be(1000m);

        var blocked = await sales.CreateInvoiceAsync(InvoiceRequestFor(customer, today, 500m));
        blocked.IsFailure.Should().BeTrue();
        blocked.Error.Code.Should().Be("sales.creditHold");

        var approval = await sales.ApproveCreditHoldAsync(customer.Id, "محمد علام", "وعد بالسداد الأسبوع الجاي");
        approval.IsSuccess.Should().BeTrue(approval.IsFailure ? approval.Error.Message : string.Empty);

        var allowed = await sales.CreateInvoiceAsync(
            InvoiceRequestFor(customer, today, 500m, creditHoldApprovalId: approval.Value.Id));
        allowed.IsSuccess.Should().BeTrue(allowed.IsFailure ? allowed.Error.Message : string.Empty);
    }

    [Fact]
    public async Task Customer_inside_the_grace_days_can_still_buy()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var today = Service<IClock>().Today;
        var customer = await CustomerAsync(db, graceDays: 10);

        await sales.CreateInvoiceAsync(InvoiceRequestFor(customer, today.AddDays(-5), 300m));

        var standing = await sales.CreditStandingAsync(customer.Id);
        standing!.Blocked.Should().BeFalse("٥ أيام أقل من أيام السماح العشرة");
        (await sales.CreateInvoiceAsync(InvoiceRequestFor(customer, today, 200m))).IsSuccess.Should().BeTrue();
    }

    // ===== ١٢٦: توزيع الدفعة على الفواتير =====

    [Fact]
    public async Task Manual_allocation_settles_named_invoices_and_keeps_the_rest_as_credit()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var today = Service<IClock>().Today;
        var customer = await CustomerAsync(db, graceDays: 60);
        var cashBox = await db.CashBoxes.FirstAsync();

        var a = await sales.CreateInvoiceAsync(InvoiceRequestFor(customer, today.AddDays(-20), 400m));
        var b = await sales.CreateInvoiceAsync(InvoiceRequestFor(customer, today.AddDays(-10), 300m));

        var result = await sales.CollectAllocatedAsync(customer.Id, 800m, today, "cash", cashBox.Id, "REF-1", null,
            new[] { new AllocationRequest(a.Value.Id, 400m), new AllocationRequest(b.Value.Id, 300m) });

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        result.Value.Allocated.Should().Be(700m);
        result.Value.ToCreditBalance.Should().Be(100m);

        var reloaded = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == customer.Id);
        reloaded.CreditBalance.Should().Be(100m);
        reloaded.Balance.Should().Be(0m);

        var invoices = await db.Invoices.AsNoTracking().Where(i => i.CustomerId == customer.Id).ToListAsync();
        invoices.Should().OnlyContain(i => i.Status == InvoiceStatus.Paid);
    }

    [Fact]
    public async Task Allocation_above_the_invoice_balance_is_refused()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var today = Service<IClock>().Today;
        var customer = await CustomerAsync(db);
        var cashBox = await db.CashBoxes.FirstAsync();

        var invoice = await sales.CreateInvoiceAsync(InvoiceRequestFor(customer, today, 200m));

        var result = await sales.CollectAllocatedAsync(customer.Id, 500m, today, "cash", cashBox.Id, null, null,
            new[] { new AllocationRequest(invoice.Value.Id, 500m) });

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("sales.allocation.exceeds");
    }

    // ===== ١٢٧ و١٣٦: اعتماد الفاتورة والحد الأدنى =====

    [Fact]
    public async Task Invoice_above_the_approval_threshold_waits_for_the_manager()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var settings = Service<SettingsService>();
        var approvals = Service<ApprovalService>();
        var today = Service<IClock>().Today;

        await settings.SetAsync(SettingKeys.InvoiceApprovalThreshold, "5000");
        var customer = await CustomerAsync(db);

        var pending = await sales.CreateInvoiceAsync(InvoiceRequestFor(customer, today, 6000m));
        pending.IsFailure.Should().BeTrue();
        pending.Error.Code.Should().Be("sales.approval");

        var request = await db.ApprovalRequests.AsNoTracking().FirstAsync();
        (await approvals.DecideAsync(request.Id, true, "معتمد")).IsSuccess.Should().BeTrue();

        var issued = await sales.CreateInvoiceAsync(
            InvoiceRequestFor(customer, today, 6000m, approvalRequestId: request.Id));
        issued.IsSuccess.Should().BeTrue(issued.IsFailure ? issued.Error.Message : string.Empty);
        issued.Value.ApprovalRequestId.Should().Be(request.Id);
    }

    [Fact]
    public async Task Invoice_below_the_minimum_needs_a_recorded_reason()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var settings = Service<SettingsService>();
        var today = Service<IClock>().Today;

        await settings.SetAsync(SettingKeys.MinInvoiceTotal, "500");
        var customer = await CustomerAsync(db);

        var refused = await sales.CreateInvoiceAsync(InvoiceRequestFor(customer, today, 200m));
        refused.IsFailure.Should().BeTrue();
        refused.Error.Code.Should().Be("sales.minTotal");

        var allowed = await sales.CreateInvoiceAsync(
            InvoiceRequestFor(customer, today, 200m, minValueReason: "طلب صغير لعميل قديم"));
        allowed.IsSuccess.Should().BeTrue(allowed.IsFailure ? allowed.Error.Message : string.Empty);
        allowed.Value.MinValueExceptionReason.Should().Be("طلب صغير لعميل قديم");
    }

    // ===== ١٢٨: التقسيط =====

    [Fact]
    public async Task Installment_schedule_sums_to_the_invoice_and_payments_settle_it()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var today = Service<IClock>().Today;
        var customer = await CustomerAsync(db);

        var invoice = await sales.CreateInvoiceAsync(InvoiceRequestFor(customer, today, 1000m));
        var schedule = await sales.CreateInstallmentScheduleAsync(invoice.Value.Id, 3, today.AddDays(30));

        schedule.IsSuccess.Should().BeTrue(schedule.IsFailure ? schedule.Error.Message : string.Empty);
        schedule.Value.Sum(i => i.Amount).Should().Be(1000m);
        schedule.Value.Select(i => i.DueDate).Should().BeInAscendingOrder();

        await sales.AddPaymentAsync(invoice.Value.Id, 400m, today);

        var after = await sales.InstallmentScheduleAsync(invoice.Value.Id);
        after.Count(i => i.Status == "paid").Should().Be(1, "٤٠٠ سدّدت القسط الأول بالكامل");
        after.First(i => i.Seq == 2).PaidAmount.Should().Be(66.67m);
    }

    // ===== ١٣٠: المرتجع بقرار الجودة =====

    [Fact]
    public async Task Return_with_scrap_does_not_restock_and_books_the_loss()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var today = Service<IClock>().Today;
        var customer = await CustomerAsync(db);
        var warehouse = await db.Warehouses.FirstAsync();
        var item = new Item { Sku = $"IT-{Guid.NewGuid():N}"[..10], Name = "قماش", AvgCost = 40m };
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(customer.Id, today, today,
            new[] { new SalesLineRequest(1, item.Id, "قماش", 10m, 100m, 0m, 0m) }, DiscountKind.None, 0m, 0m, null));

        var scrap = await sales.CreateReturnWithQualityAsync(invoice.Value.Id, today, "عيوب طباعة",
            new[] { new ReturnLineRequest(item.Id, "قماش", 4m, 400m, ReturnAction.Scrap) }, warehouse.Id);

        scrap.IsSuccess.Should().BeTrue(scrap.IsFailure ? scrap.Error.Message : string.Empty);
        scrap.Value.ScrapCost.Should().Be(160m, "٤ متر × تكلفة ٤٠");
        scrap.Value.RestockedCost.Should().Be(0m);

        var balance = await db.StockBalances.AsNoTracking()
            .FirstOrDefaultAsync(b => b.ItemId == item.Id && b.WarehouseId == warehouse.Id);
        balance.Should().BeNull("التالف مايرجعش مخزون");

        var restock = await sales.CreateReturnWithQualityAsync(invoice.Value.Id, today, "مقاس غلط",
            new[] { new ReturnLineRequest(item.Id, "قماش", 2m, 200m, ReturnAction.Restock) }, warehouse.Id);
        restock.IsSuccess.Should().BeTrue(restock.IsFailure ? restock.Error.Message : string.Empty);

        var after = await db.StockBalances.AsNoTracking()
            .FirstAsync(b => b.ItemId == item.Id && b.WarehouseId == warehouse.Id);
        after.Qty.Should().Be(2m);
    }

    // ===== ١٣١: عمولات المندوبين =====

    [Fact]
    public async Task Commission_is_accrued_posted_and_paid_once()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var today = Service<IClock>().Today;
        var customer = await CustomerAsync(db);
        var cashBox = await db.CashBoxes.FirstAsync();

        var rep = await sales.SaveRepAsync(null, "R-1", "مندوب أول", "0100", 5m);
        rep.IsSuccess.Should().BeTrue(rep.IsFailure ? rep.Error.Message : string.Empty);

        var invoice = await sales.CreateInvoiceAsync(
            InvoiceRequestFor(customer, today, 1000m, salesRepId: rep.Value.Id));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);
        invoice.Value.CommissionAmount.Should().Be(50m);

        var report = await sales.CommissionReportAsync(today.Year, today.Month);
        report.Single().Commission.Should().Be(50m);

        (await sales.PostCommissionsAsync(today.Year, today.Month, today)).Value.Should().Be(50m);
        (await sales.PayCommissionsAsync(today.Year, today.Month, today, cashBox.Id)).Value.Should().Be(50m);

        var again = await sales.PayCommissionsAsync(today.Year, today.Month, today, cashBox.Id);
        again.IsFailure.Should().BeTrue("العمولة اتصرفت خلاص");
    }

    // ===== ١٣٢ و١٣٣: متابعة العروض والتحويل =====

    [Fact]
    public async Task Quote_converts_to_a_work_order_only_once()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var today = Service<IClock>().Today;
        var customer = await CustomerAsync(db);

        var quote = await sales.CreateQuoteAsync(new QuoteRequest(customer.Id, today, today.AddDays(14),
            new[] { new SalesLineRequest(1, null, "تيشيرت مطبوع", 100m, 50m, 0m, 0m) }, DiscountKind.None, 0m, 0m, null));

        (await sales.UpdateQuoteFollowUpAsync(quote.Value.Id, "sent", today.AddDays(3), null)).IsSuccess.Should().BeTrue();
        (await sales.QuotesToFollowUpAsync(today.AddDays(5))).Should().Contain(r => r.Id == quote.Value.Id);

        var order = await sales.ConvertQuoteToOrderAsync(quote.Value.Id, today.AddDays(10));
        order.IsSuccess.Should().BeTrue(order.IsFailure ? order.Error.Message : string.Empty);
        order.Value.Qty.Should().Be(100);
        order.Value.SalePrice.Should().Be(50m);

        (await sales.ConvertQuoteToOrderAsync(quote.Value.Id, today.AddDays(10))).IsFailure.Should().BeTrue();
        (await sales.ConvertQuoteAsync(quote.Value.Id)).IsFailure.Should().BeTrue(
            "العرض اتحول لأمر تشغيل، مينفعش يتحول لفاتورة كمان");
    }

    [Fact]
    public async Task Rejected_quote_feeds_the_lost_sales_analysis()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var today = Service<IClock>().Today;
        var customer = await CustomerAsync(db);

        var quote = await sales.CreateQuoteAsync(new QuoteRequest(customer.Id, today, today.AddDays(7),
            new[] { new SalesLineRequest(1, null, "يونيفورم", 50m, 100m, 0m, 0m) }, DiscountKind.None, 0m, 0m, null));

        (await sales.UpdateQuoteFollowUpAsync(quote.Value.Id, "rejected", null, "السعر أعلى من المنافس"))
            .IsSuccess.Should().BeTrue();

        var lost = await sales.LostSalesAnalysisAsync(today.AddDays(-1), today.AddDays(1));
        lost.RejectedValue.Should().Be(5000m);
        lost.Reasons.Should().Contain(r => r.Contains("السعر أعلى من المنافس"));
        lost.LostItems.Should().Contain(i => i.Description == "يونيفورم");
    }

    // ===== ١٣٩: التحصيل الميداني =====

    [Fact]
    public async Task Field_collection_is_deposited_and_reconciled_at_the_end_of_the_day()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var today = Service<IClock>().Today;
        var customer = await CustomerAsync(db);
        var cashBox = await db.CashBoxes.FirstAsync();

        var rep = await sales.SaveRepAsync(null, "R-2", "مندوب ميداني", "0101", 0m);
        var invoice = await sales.CreateInvoiceAsync(InvoiceRequestFor(customer, today, 600m));

        var collection = await sales.RecordFieldCollectionAsync(rep.Value.Id, customer.Id, today, 600m, "cash",
            null, invoice.Value.Id, null);
        collection.IsSuccess.Should().BeTrue(collection.IsFailure ? collection.Error.Message : string.Empty);

        var before = await sales.FieldDayReconciliationAsync(rep.Value.Id, today);
        before!.Collected.Should().Be(600m);
        before.Outstanding.Should().Be(600m, "لسه في عهدة المندوب");

        (await sales.DepositFieldCollectionsAsync(rep.Value.Id, today, cashBox.Id)).IsSuccess.Should().BeTrue();

        var after = await sales.FieldDayReconciliationAsync(rep.Value.Id, today);
        after!.Outstanding.Should().Be(0m);

        var reloaded = await db.Invoices.AsNoTracking().FirstAsync(i => i.Id == invoice.Value.Id);
        reloaded.Status.Should().Be(InvoiceStatus.Paid);
    }

    // ===== ١٣٥ و١٣٧: ربحية العميل وكشف المكرر =====

    [Fact]
    public async Task Duplicate_customers_are_detected_by_phone()
    {
        var db = await SeedAsync();
        var parties = Service<PartiesQueryService>();
        var today = Service<IClock>().Today;

        db.Customers.AddRange(
            new Customer { Code = "D-1", Name = "شركة النور", Phone = "0100 123 4567" },
            new Customer { Code = "D-2", Name = "النور للطباعة", Phone = "01001234567" });
        await db.SaveChangesAsync();

        var groups = await parties.FindDuplicateCustomersAsync();
        groups.Should().Contain(g => g.MatchOn == "رقم التليفون" && g.Parties.Count == 2);

        var preview = await parties.MergePreviewAsync("customer", groups.First(g => g.Parties.Count == 2).Parties[0].Id,
            groups.First(g => g.Parties.Count == 2).Parties[1].Id);
        preview.Should().NotBeNull();
        preview!.Summary.Should().Contain("هتنتقل");
    }

    // ===== ١٤١ و١٤٢: الحضور بالكارت =====

    [Fact]
    public async Task Badge_clock_requires_an_authorized_device_and_blocks_a_duplicate()
    {
        var db = await SeedAsync();
        var attendance = Service<AttendanceService>();
        var today = Service<IClock>().Today;

        var employee = new Employee
        {
            Code = "E-1", FullName = "عامل بصمة", Department = "خياطة", PayType = "monthly",
            BaseSalaryOrRate = 6000m, HireDate = today.AddYears(-1), Status = "active", BadgeCode = "BADGE-1"
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        (await attendance.RegisterDeviceAsync("DEV-1", "بصمة الورشة", "الورشة")).IsSuccess.Should().BeTrue();
        (await attendance.RegisterDeviceAsync("DEV-2", "جهاز مجهول", null, isAuthorized: false)).IsSuccess.Should().BeTrue();

        (await attendance.ClockAsync("BADGE-1", null)).Error.Code.Should().Be("attendance.device.required");
        (await attendance.ClockAsync("BADGE-1", "DEV-2")).Error.Code.Should().Be("attendance.device.unauthorized");

        var checkIn = await attendance.ClockAsync("BADGE-1", "DEV-1", today, new TimeOnly(8, 40));
        checkIn.IsSuccess.Should().BeTrue(checkIn.IsFailure ? checkIn.Error.Message : string.Empty);
        checkIn.Value.Kind.Should().Be("in");
        checkIn.Value.LateMinutes.Should().Be(40, "الوردية ٨:٠٠ وسماح ١٥ دقيقة");

        var checkOut = await attendance.ClockAsync("BADGE-1", "DEV-1", today, new TimeOnly(18, 0));
        checkOut.Value.Kind.Should().Be("out");
        checkOut.Value.OvertimeHours.Should().Be(2m);

        (await attendance.ClockAsync("BADGE-1", "DEV-1", today, new TimeOnly(18, 5))).IsFailure.Should().BeTrue();
    }

    // ===== ١٤٣ و١٤٤: الإجازات وأقساط السلف =====

    [Fact]
    public async Task Leave_approval_deducts_the_balance_and_carry_forward_is_capped()
    {
        var db = await SeedAsync();
        var leaves = Service<LeaveService>();
        var settings = Service<SettingsService>();
        var today = Service<IClock>().Today;

        await settings.SetAsync(SettingKeys.AnnualLeaveDays, "21");
        await settings.SetAsync(SettingKeys.MaxCarryForwardDays, "5");

        var employee = new Employee
        {
            Code = "E-2", FullName = "عامل إجازات", Department = "تشطيب", PayType = "monthly",
            BaseSalaryOrRate = 5000m, HireDate = today.AddYears(-2), Status = "active"
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var leaveStart = today.DayOfYear <= 5 ? today : today.AddDays(-2);
        var request = await leaves.RequestAsync(employee.Id, "annual", leaveStart, leaveStart.AddDays(2));
        request.IsSuccess.Should().BeTrue(request.IsFailure ? request.Error.Message : string.Empty);
        (await leaves.ApproveAsync(request.Value.Id)).IsSuccess.Should().BeTrue();

        var balance = await db.LeaveBalances.AsNoTracking()
            .FirstAsync(b => b.EmployeeId == employee.Id && b.Year == request.Value.FromDate.Year);
        balance.UsedDays.Should().Be(3m);

        var tooMuch = await leaves.RequestAsync(employee.Id, "annual", today.AddDays(10), today.AddDays(40));
        (await leaves.ApproveAsync(tooMuch.Value.Id)).Error.Code.Should().Be("leave.balance");

        (await leaves.CarryForwardAsync(request.Value.FromDate.Year)).IsSuccess.Should().BeTrue();
        var next = await db.LeaveBalances.AsNoTracking()
            .FirstAsync(b => b.EmployeeId == employee.Id && b.Year == request.Value.FromDate.Year + 1);
        next.CarriedDays.Should().Be(5m, "المرحّل بحد أقصى ٥ أيام من الإعدادات");
    }

    [Fact]
    public async Task Loan_installments_are_deducted_by_the_payroll_and_the_loan_closes()
    {
        var db = await SeedAsync();
        // التست ده عن السلف والإجازات: بنقفل الضريبة والتأمينات عشان الأرقام تبقى مقصورة على اللي بنقيسه.
        var payrollSettings = Service<SettingsService>();
        await payrollSettings.SetAsync(SettingKeys.IncomeTaxEnabled, "false");
        await payrollSettings.SetAsync(SettingKeys.SocialInsuranceEnabled, "false");

        var payroll = Service<PayrollService>();
        var today = Service<IClock>().Today;
        var month = $"{today.Year}-{today.Month:00}";
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        var employee = new Employee
        {
            Code = "E-3", FullName = "عامل سلفة", Department = "خياطة", PayType = "monthly",
            BaseSalaryOrRate = 6000m, HireDate = today.AddYears(-1), Status = "active"
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var loan = new Loan
        {
            EmployeeId = employee.Id, Amount = 1000m, InstallmentCount = 2, InstallmentAmount = 500m,
            Remaining = 1000m, StartMonth = month, Status = "active"
        };
        db.Loans.Add(loan);
        await db.SaveChangesAsync();

        (await payroll.CreateLoanScheduleAsync(loan.Id, monthStart)).IsSuccess.Should().BeTrue();

        var run = await payroll.ComputeAsync(month);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);

        var line = await db.PayrollLines.AsNoTracking().FirstAsync(l => l.EmployeeId == employee.Id);
        line.LoanDeduction.Should().Be(500m);
        line.NetPay.Should().Be(5500m);

        var afterFirst = await db.Loans.AsNoTracking().FirstAsync(l => l.Id == loan.Id);
        afterFirst.Remaining.Should().Be(500m);

        var schedule = await payroll.LoanScheduleAsync(loan.Id);
        schedule.First(i => i.Seq == 1).Status.Should().Be("paid");
        schedule.First(i => i.Seq == 2).Status.Should().Be("due");
    }

    // ===== ضريبة كسب العمل والتأمينات =====

    [Fact]
    public async Task Payroll_tax_and_insurance_come_from_the_settings_and_balance_the_entry()
    {
        var db = await SeedAsync();
        var payroll = Service<PayrollService>();
        var settings = Service<SettingsService>();
        var today = Service<IClock>().Today;
        var month = $"{today.Year}-{today.Month:00}";

        await settings.SetAsync(SettingKeys.IncomeTaxEnabled, "true");
        await settings.SetAsync(SettingKeys.PersonalExemptionAnnual, "20000");
        await settings.SetAsync(SettingKeys.SocialInsuranceEnabled, "true");
        // مفتاح واحد لنسب التأمينات بعد توحيد المفتاحين في مراجعة HR.
        await settings.SetAsync(AdminSettingKeys.SocialInsuranceEmployeePct, "10");
        await settings.SetAsync(AdminSettingKeys.SocialInsuranceEmployerPct, "20");

        var employee = new Employee
        {
            Code = "E-4", FullName = "عامل ضريبة", Department = "طباعة", PayType = "monthly",
            BaseSalaryOrRate = 12000m, HireDate = today.AddYears(-1), Status = "active"
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var preview = await payroll.PreviewStatutoryAsync(12000m);
        preview.EmployeeInsurance.Should().Be(1200m);
        preview.EmployerInsurance.Should().Be(2400m);
        preview.Tax.Should().BeGreaterThan(0m);

        var run = await payroll.ComputeAsync(month);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);

        var line = await db.PayrollLines.AsNoTracking().FirstAsync(l => l.EmployeeId == employee.Id);
        line.GrossAmount.Should().Be(12000m);
        line.EmployeeInsuranceAmount.Should().Be(1200m);
        line.EmployerInsuranceAmount.Should().Be(2400m);
        line.IncomeTaxAmount.Should().Be(preview.Tax);
        line.NetPay.Should().Be(RoundingPolicy.Money(12000m - 1200m - preview.Tax));

        var entry = await db.JournalEntries.AsNoTracking().Include(e => e.Lines)
            .FirstAsync(e => e.ReferenceType == nameof(PayrollRun) && e.ReferenceId == run.Value.Run.Id);
        entry.Lines.Sum(l => l.Debit).Should().Be(entry.Lines.Sum(l => l.Credit));
        entry.Lines.Sum(l => l.Debit).Should().Be(12000m + 2400m);
    }

    // ===== ١٤٥: قواعد الجزاء =====

    [Fact]
    public async Task Late_rule_generates_a_pending_penalty_before_the_payroll()
    {
        var db = await SeedAsync();
        var hr = Service<HrAdjustmentService>();
        var today = Service<IClock>().Today;
        var month = $"{today.Year}-{today.Month:00}";

        var employee = new Employee
        {
            Code = "E-5", FullName = "عامل متأخر", Department = "خياطة", PayType = "monthly",
            BaseSalaryOrRate = 6000m, HireDate = today.AddYears(-1), Status = "active"
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        for (var day = 1; day <= 3; day++)
        {
            db.Attendance.Add(new Attendance
            {
                EmployeeId = employee.Id, WorkDate = new DateOnly(today.Year, today.Month, day),
                Status = "present", LateMinutes = 20
            });
        }
        await db.SaveChangesAsync();

        var rule = await hr.SaveRuleAsync(null, "تأخير ٣ مرات", "penalty", "late_count", 3m, 100m);
        rule.IsSuccess.Should().BeTrue(rule.IsFailure ? rule.Error.Message : string.Empty);

        var proposals = await hr.ApplyRulesAsync(month);
        proposals.IsSuccess.Should().BeTrue(proposals.IsFailure ? proposals.Error.Message : string.Empty);
        proposals.Value.Should().Contain(p => p.EmployeeId == employee.Id && p.Amount == 100m);

        (await hr.CommitProposalsAsync(proposals.Value)).Value.Should().BeGreaterThan(0);
        var stored = await db.EmployeeAdjustments.AsNoTracking().FirstAsync(a => a.EmployeeId == employee.Id);
        stored.Status.Should().Be("pending", "الجزاء بيتعتمد قبل المسير");
    }

    // ===== ١٤٨ و١٤٩ و١٥٠: العقود والتقييم والتنبيه اليومي =====

    [Fact]
    public async Task Contracts_expiring_soon_are_listed_and_renewed()
    {
        var db = await SeedAsync();
        var contracts = Service<ContractService>();
        var today = Service<IClock>().Today;

        var employee = new Employee
        {
            Code = "E-6", FullName = "عامل عقد", Department = "تشطيب", PayType = "monthly",
            BaseSalaryOrRate = 5000m, HireDate = today.AddYears(-1), Status = "active"
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var contract = await contracts.SaveAsync(null, employee.Id, "fixed_term", today.AddYears(-1),
            today.AddDays(10), 5000m, null, null);
        contract.IsSuccess.Should().BeTrue(contract.IsFailure ? contract.Error.Message : string.Empty);

        var expiring = await contracts.ExpiringAsync();
        expiring.Should().Contain(c => c.EmployeeId == employee.Id);

        var renewal = await contracts.RenewAsync(contract.Value.Id, today.AddDays(11), today.AddYears(1), 5500m, "تجديد");
        renewal.IsSuccess.Should().BeTrue(renewal.IsFailure ? renewal.Error.Message : string.Empty);
        renewal.Value.RenewedFromContractId.Should().Be(contract.Value.Id);
        (await contracts.RenewAsync(contract.Value.Id, today, today.AddYears(1), null, null)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Daily_alert_lists_absent_late_and_missing_checkout()
    {
        var db = await SeedAsync();
        var alerts = Service<HrAlertsService>();
        var today = Service<IClock>().Today;

        var absent = new Employee
        {
            Code = "E-7", FullName = "غايب النهاردة", Department = "خياطة", PayType = "monthly",
            BaseSalaryOrRate = 5000m, HireDate = today.AddYears(-1), Status = "active"
        };
        var late = new Employee
        {
            Code = "E-8", FullName = "متأخر النهاردة", Department = "خياطة", PayType = "monthly",
            BaseSalaryOrRate = 5000m, HireDate = today.AddYears(-1), Status = "active"
        };
        db.Employees.AddRange(absent, late);
        await db.SaveChangesAsync();

        db.Attendance.Add(new Attendance
        {
            EmployeeId = late.Id, WorkDate = today, Status = "present", CheckIn = new TimeOnly(9, 0),
            LateMinutes = 45
        });
        await db.SaveChangesAsync();

        var alert = await alerts.DailyAsync(today);
        alert.Absent.Should().Contain("غايب النهاردة");
        alert.Late.Should().Contain(l => l.Contains("متأخر النهاردة"));
        alert.MissingCheckout.Should().Contain("متأخر النهاردة");
    }

    // ===== ١٥١ و١٥٢ و١٥٣ و١٥٤ =====

    [Fact]
    public async Task Settlement_and_timeline_and_turnover_read_the_same_file()
    {
        var db = await SeedAsync();
        var settlementService = Service<SettlementService>();
        var employees = Service<EmployeesQueryService>();
        var settings = Service<SettingsService>();
        var today = Service<IClock>().Today;

        // مكافأة نهاية الخدمة بتقرا نفس مفاتيح المسير: شهر عن كل سنة من أول ٥ سنين و١٫٥ بعدها بحد ٢٤ شهر.
        await settings.SetAsync(AdminSettingKeys.EndOfServiceFirstFiveYearsMonths, "1");
        await settings.SetAsync(AdminSettingKeys.EndOfServiceAfterFiveYearsMonths, "1.5");
        await settings.SetAsync(AdminSettingKeys.EndOfServiceMaxMonths, "24");

        var employee = new Employee
        {
            Code = "E-9", FullName = "عامل مخالصة", Department = "خياطة", PayType = "monthly",
            BaseSalaryOrRate = 6000m, HireDate = today.AddYears(-6), Status = "active"
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        db.LeaveBalances.Add(new LeaveBalance
        {
            EmployeeId = employee.Id, Year = today.Year, EntitlementDays = 21m, UsedDays = 11m
        });
        await db.SaveChangesAsync();

        var settlement = await settlementService.CalculateAsync(employee.Id, today);
        settlement.Should().NotBeNull();
        settlement!.YearsOfService.Should().BeGreaterThan(5m);
        // بدل الإجازة بقى بنفس أساس اليوم اللي الغياب بيتخصم بيه (٢٦ يوم افتراضي)، مش ٣٠ ثابتة:
        // ٦٠٠٠ ÷ ٢٦ = ٢٣٠٫٧٦٩ × ١٠ أيام. قبل التوحيد كان ٦٠٠٠ ÷ ٣٠ = ٢٠٠ × ١٠ = ٢٠٠٠.
        settlement.LeaveValue.Should().BeApproximately(2307.69m, 0.01m, "١٠ أيام × (٦٠٠٠ ÷ ٢٦)");
        Math.Abs(settlement.EndOfServiceAward - 39000m).Should().BeLessThan(200m,
            "٥ سنين × شهر + سنة × ١٫٥ شهر = ٦٫٥ شهر × ٦٠٠٠ = ٣٩٬٠٠٠");

        (await employees.ChangeSalaryAsync(employee.Id, 7000m, today, "زيادة سنوية")).IsSuccess.Should().BeTrue();
        var timeline = await employees.TimelineAsync(employee.Id);
        timeline.Should().Contain(e => e.Kind == "salary");

        (await settlementService.FinalizeAsync(employee.Id, today, "استقالة")).IsSuccess.Should().BeTrue();
        var terminated = await db.Employees.AsNoTracking().FirstAsync(e => e.Id == employee.Id);
        terminated.Status.Should().Be("terminated");

        var turnover = await employees.TurnoverAsync(today.Year);
        turnover.Months.Should().HaveCount(12);
        turnover.Months.Sum(m => m.Exited).Should().BeGreaterThan(0);
    }

    // ===== ١٣٤ و١٤٦ و١٤٧ و١٥١: المستندات والتصدير وتغذية محرك التكلفة =====

    [Fact]
    public async Task English_quote_uses_the_english_item_names()
    {
        var db = await SeedAsync();
        var sales = Service<SalesService>();
        var today = Service<IClock>().Today;
        var customer = await CustomerAsync(db);

        var item = new Item { Sku = "EN-1", Name = "تيشيرت قطن", NameEn = "Cotton T-Shirt", AvgCost = 20m };
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var quote = await sales.CreateQuoteAsync(new QuoteRequest(customer.Id, today, today.AddDays(14),
            new[] { new SalesLineRequest(1, item.Id, "تيشيرت قطن", 10m, 100m, 0m, 0m) }, DiscountKind.None, 0m, 0m, null));

        var data = await sales.QuoteEnDataAsync(quote.Value.Id);
        data.Should().NotBeNull();
        data!.Lines.Single().Description.Should().Be("Cotton T-Shirt");
        data.Total.Should().Be(1000m);
    }

    [Fact]
    public async Task Payslip_detail_carries_leave_and_loan_and_the_bank_file_has_a_row_per_employee()
    {
        var db = await SeedAsync();
        // التست ده عن السلف والإجازات: بنقفل الضريبة والتأمينات عشان الأرقام تبقى مقصورة على اللي بنقيسه.
        var payrollSettings = Service<SettingsService>();
        await payrollSettings.SetAsync(SettingKeys.IncomeTaxEnabled, "false");
        await payrollSettings.SetAsync(SettingKeys.SocialInsuranceEnabled, "false");

        var payroll = Service<PayrollService>();
        var payslips = Service<PayslipService>();
        var bank = Service<AllamErp.Infrastructure.Services.PayrollBankExportService>();
        var today = Service<IClock>().Today;
        var month = $"{today.Year}-{today.Month:00}";

        var employee = new Employee
        {
            Code = "E-10", FullName = "عامل تحويل بنكي", Department = "خياطة", PayType = "monthly",
            BaseSalaryOrRate = 8000m, HireDate = today.AddYears(-1), Status = "active",
            BankName = "بنك مصر", BankAccount = "1234567890", Iban = "EG380019000500000000263180002"
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        db.LeaveBalances.Add(new LeaveBalance { EmployeeId = employee.Id, Year = today.Year, EntitlementDays = 21m });
        await db.SaveChangesAsync();

        var run = await payroll.ComputeAsync(month);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);

        var payslip = await payslips.PayslipAsync(run.Value.Run.Id, employee.Id);
        payslip.Should().NotBeNull();
        payslip!.LeaveAvailable.Should().Be(21m);
        payslip.Gross.Should().Be(8000m);
        payslip.Net.Should().Be(8000m);

        var rows = await payslips.BankTransferFileAsync(run.Value.Run.Id);
        rows.Should().ContainSingle(r => r.EmployeeId == employee.Id && r.Amount == 8000m);
        rows.Single().Reference.Should().Contain(month);

        var path = Path.Combine(Path.GetTempPath(), $"bank-{Guid.NewGuid():N}.xlsx");
        bank.Write(path, rows, "مطبعة علام").Should().Be(rows.Count);
        File.Exists(path).Should().BeTrue();
        File.Delete(path);
    }

    [Fact]
    public async Task Labour_cost_per_piece_comes_from_the_department_not_a_constant()
    {
        var db = await SeedAsync();
        var labour = Service<LabourCostService>();
        var payroll = Service<PayrollService>();
        var today = Service<IClock>().Today;
        var month = $"{today.Year}-{today.Month:00}";
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        var employee = new Employee
        {
            Code = "E-11", FullName = "عامل تكلفة", Department = "طباعة", PayType = "monthly",
            BaseSalaryOrRate = 6000m, HireDate = today.AddYears(-1), Status = "active"
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        // سجل الإنتاج لازم يكون على أمر إنتاج موجود — التطبيق نفسه مابيكتبش سجل بلا أمر.
        var hrCustomer = new Customer { Code = "C-HR", Name = "عميل أجور", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(hrCustomer);
        await db.SaveChangesAsync();
        var hrOrder = new ProductionOrder
        {
            OrderNumber = "PO-HR-1", CustomerId = hrCustomer.Id, OrderDate = monthStart,
            Qty = 100, ProductName = "تيشيرت", Status = "in_production", CreatedAt = DateTime.UtcNow
        };
        db.ProductionOrders.Add(hrOrder);
        await db.SaveChangesAsync();

        db.ProductionLogs.Add(new ProductionLog
        {
            ProductionOrderId = hrOrder.Id, EmployeeId = employee.Id, WorkDate = monthStart,
            QtyGood = 100, MinutesWorked = 600, Wage = 300m
        });
        await db.SaveChangesAsync();

        var run = await payroll.ComputeAsync(month);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);

        var department = (await labour.MonthlyAsync(month)).First(r => r.Department == "طباعة");
        department.CostPerHour.Should().BeGreaterThan(0m);

        var perPiece = await labour.PieceLabourAsync("طباعة", month);
        perPiece.Should().BeGreaterThan(0m, "١٠ ساعات إنتاج و١٠٠ قطعة");

        var suggestion = await labour.SuggestPieceLabourAsync(3.5m);
        suggestion.CostPerPiece.Should().BeGreaterThan(0m);
        suggestion.Source.Should().Contain("طباعة");
    }
}
