using AllamErp.Application.Services;
using AllamErp.Domain;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// الترحيل التلقائي من الأحداث: كل حالة (فاتورة بيع، فاتورة شراء، سند قبض، سند صرف،
/// صرف مخزون لأمر تشغيل، استحقاق رواتب) بتتحول لقيد واحد متوازن مربوط بمصدرها،
/// والحدث لو اتكرر مايعملش قيد تاني. وضريبة القيمة المضافة ١٤٪ على الأساس.
/// </summary>
public sealed class AutoPostingTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"allam-auto-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly AutoPostingService _service;

    private readonly Dictionary<string, int> _accounts = new();
    private int _customerId;
    private int _supplierId;
    private int _cashBoxId;

    public AutoPostingTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();
        SeedChartAndYear();
        SeedReferencedRows();

        var journal = new JournalPostingService(_db, new DocumentSequenceService(_db), new FixedClock());
        _service = new AutoPostingService(_db, journal, new FixedClock());
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_databasePath); } catch (IOException) { /* مقفول: التنظيف مش جزء من الاختبار */ }
    }

    // ───────────────────────── فاتورة بيع ─────────────────────────

    [Fact]
    public async Task Sales_invoice_posts_receivable_revenue_and_vat_on_the_base()
    {
        var invoice = AddInvoice(subtotal: 1000m, vat: 140m, total: 1140m);

        var result = await _service.PostSalesInvoiceAsync(invoice.Id);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : "");
        result.Value.AlreadyPosted.Should().BeFalse();

        var entry = result.Value.Entry;
        entry.IsPosted.Should().BeTrue();
        entry.ReferenceType.Should().Be(nameof(Invoice));
        entry.ReferenceId.Should().Be(invoice.Id);
        entry.Lines.Sum(l => l.Debit).Should().Be(entry.Lines.Sum(l => l.Credit));

        Debit(entry, AccountKeys.AccountsReceivable).Should().Be(1140m);
        Credit(entry, AccountKeys.SalesRevenue).Should().Be(1000m);
        Credit(entry, AccountKeys.OutputVat).Should().Be(140m);
        (Credit(entry, AccountKeys.SalesRevenue) + Credit(entry, AccountKeys.OutputVat)).Should().Be(1140m);

        var reloaded = await _db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoice.Id);
        reloaded.JournalEntryId.Should().Be(entry.Id);

        var receivable = await BalanceAsync(AccountKeys.AccountsReceivable);
        receivable.Should().Be(1140m);
        (await BalanceAsync(AccountKeys.OutputVat)).Should().Be(-140m);
    }

    [Fact]
    public async Task Sales_invoice_posts_once_even_if_the_event_fires_twice()
    {
        var invoice = AddInvoice(subtotal: 1000m, vat: 140m, total: 1140m);

        var first = await _service.PostSalesInvoiceAsync(invoice.Id);
        var second = await _service.PostSalesInvoiceAsync(invoice.Id);

        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue();
        second.Value.AlreadyPosted.Should().BeTrue();
        second.Value.Entry.Id.Should().Be(first.Value.Entry.Id);

        (await _db.JournalEntries.CountAsync(e => e.ReferenceType == nameof(Invoice))).Should().Be(1);
        (await BalanceAsync(AccountKeys.AccountsReceivable)).Should().Be(1140m, "القيد التاني ماكانش يتكرر");
    }

    [Fact]
    public async Task Sales_invoice_with_vat_on_the_total_is_refused()
    {
        // ١٤٪ على الإجمالي بدل الأساس: 1140 × 14% = 159.60 بدل 140.00
        var invoice = AddInvoice(subtotal: 1000m, vat: 159.60m, total: 1159.60m);

        var result = await _service.PostSalesInvoiceAsync(invoice.Id);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("posting.vat");
        (await _db.JournalEntries.CountAsync()).Should().Be(0, "مفيش قيد اتولد من فاتورة ضريبتها غلط");
    }

    [Fact]
    public async Task Cancelled_invoice_is_not_posted()
    {
        var invoice = AddInvoice(subtotal: 1000m, vat: 140m, total: 1140m, status: InvoiceStatus.Cancelled);

        var result = await _service.PostSalesInvoiceAsync(invoice.Id);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("posting.cancelled");
    }

    // ───────────────────────── فاتورة شراء ─────────────────────────

    [Fact]
    public async Task Purchase_invoice_posts_inventory_input_vat_and_payable()
    {
        var bill = AddBill(subtotal: 500m, vat: 70m, total: 570m);

        var result = await _service.PostPurchaseInvoiceAsync(bill.Id);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : "");
        var entry = result.Value.Entry;
        Debit(entry, AccountKeys.Inventory).Should().Be(500m);
        Debit(entry, AccountKeys.InputVat).Should().Be(70m);
        Credit(entry, AccountKeys.AccountsPayable).Should().Be(570m);

        var reloaded = await _db.SupplierBills.AsNoTracking().SingleAsync(b => b.Id == bill.Id);
        reloaded.JournalEntryId.Should().Be(entry.Id);
    }

    [Fact]
    public async Task Purchase_invoice_posts_once()
    {
        var bill = AddBill(subtotal: 500m, vat: 70m, total: 570m);

        await _service.PostPurchaseInvoiceAsync(bill.Id);
        var second = await _service.PostPurchaseInvoiceAsync(bill.Id);

        second.Value.AlreadyPosted.Should().BeTrue();
        (await _db.JournalEntries.CountAsync(e => e.ReferenceType == nameof(SupplierBill))).Should().Be(1);
    }

    // ───────────────────────── سند قبض وسند صرف ─────────────────────────

    [Fact]
    public async Task Receipt_voucher_debits_cash_and_credits_the_customer()
    {
        var voucher = AddVoucher("receipt", amount: 1140m, allocated: 1140m);

        var result = await _service.PostReceiptVoucherAsync(voucher.Id);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : "");
        var entry = result.Value.Entry;
        Debit(entry, AccountKeys.Cash).Should().Be(1140m);
        Credit(entry, AccountKeys.AccountsReceivable).Should().Be(1140m);
        (await BalanceAsync(AccountKeys.Cash)).Should().Be(1140m);
    }

    [Fact]
    public async Task Receipt_above_the_invoice_goes_to_customer_advances()
    {
        var voucher = AddVoucher("receipt", amount: 1500m, allocated: 1140m);

        var result = await _service.PostReceiptVoucherAsync(voucher.Id);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : "");
        var entry = result.Value.Entry;
        Debit(entry, AccountKeys.Cash).Should().Be(1500m);
        Credit(entry, AccountKeys.AccountsReceivable).Should().Be(1140m);
        Credit(entry, AccountKeys.CustomerAdvances).Should().Be(360m);
    }

    [Fact]
    public async Task Payment_voucher_debits_the_supplier_and_credits_cash_with_withholding()
    {
        var voucher = AddVoucher("payment", amount: 1000m, allocated: 1000m, wht: 30m);

        var result = await _service.PostPaymentVoucherAsync(voucher.Id);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : "");
        var entry = result.Value.Entry;
        Debit(entry, AccountKeys.AccountsPayable).Should().Be(1000m);
        Credit(entry, AccountKeys.Cash).Should().Be(970m);
        Credit(entry, AccountKeys.WithholdingTax).Should().Be(30m);
        entry.Lines.Sum(l => l.Debit).Should().Be(entry.Lines.Sum(l => l.Credit));
    }

    [Fact]
    public async Task A_receipt_cannot_be_posted_through_the_payment_event()
    {
        var voucher = AddVoucher("receipt", amount: 100m, allocated: 100m);

        var result = await _service.PostPaymentVoucherAsync(voucher.Id);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("posting.voucherType");
    }

    // ─────────────────── صرف مخزون لأمر تشغيل ───────────────────

    [Fact]
    public async Task Material_issue_to_a_production_order_charges_cost_against_inventory()
    {
        var issue = new MaterialIssue
        {
            IssueNumber = "MI-0001",
            ProductionOrderId = 1,
            IssueDate = new DateOnly(2026, 3, 18),
            Status = "posted",
            WarehouseId = 1,
            CreatedAt = new DateTime(2026, 3, 18, 8, 0, 0, DateTimeKind.Utc)
        };
        issue.Lines.Add(new MaterialIssueLine { ItemId = 1, Qty = 10m, UnitCost = 10m, TotalCost = 100m });
        issue.Lines.Add(new MaterialIssueLine { ItemId = 2, Qty = 5m, UnitCost = 50m, TotalCost = 250m });
        _db.MaterialIssues.Add(issue);
        await _db.SaveChangesAsync();

        var result = await _service.PostMaterialIssueAsync(issue.Id);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : "");
        var entry = result.Value.Entry;
        Debit(entry, AccountKeys.CostOfGoodsSold).Should().Be(350m);
        Credit(entry, AccountKeys.Inventory).Should().Be(350m);
        (await _db.MaterialIssues.AsNoTracking().SingleAsync(i => i.Id == issue.Id)).JournalEntryId
            .Should().Be(entry.Id);
    }

    // ───────────────────────── استحقاق رواتب ─────────────────────────

    [Fact]
    public async Task Payroll_accrual_posts_the_salary_cost_against_payables()
    {
        var run = AddPayrollRun(gross: 10000m, tax: 500m, employeeInsurance: 400m, employerInsurance: 600m,
            loans: 100m, eos: 100m, net: 9000m);

        var result = await _service.PostPayrollAccrualAsync(run.Id);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : "");
        var entry = result.Value.Entry;
        Debit(entry, AccountKeys.SalariesExpense).Should().Be(10000m);
        Debit(entry, AccountKeys.SocialInsuranceExpense).Should().Be(600m);
        Debit(entry, AccountKeys.EndOfServiceExpense).Should().Be(100m);
        Credit(entry, AccountKeys.SalariesPayable).Should().Be(9000m);
        Credit(entry, AccountKeys.IncomeTaxPayable).Should().Be(500m);
        Credit(entry, AccountKeys.SocialInsurancePayable).Should().Be(1000m);
        Credit(entry, AccountKeys.LoansReceivable).Should().Be(100m);
        Credit(entry, AccountKeys.EndOfServiceProvision).Should().Be(100m);
        entry.Lines.Sum(l => l.Debit).Should().Be(10700m);
        entry.Lines.Sum(l => l.Credit).Should().Be(10700m);
        entry.EntryDate.Should().Be(new DateOnly(2026, 3, 31), "قيد المسير في آخر يوم في الشهر");
    }

    [Fact]
    public async Task Payroll_accrual_posts_once()
    {
        var run = AddPayrollRun(gross: 10000m, tax: 500m, employeeInsurance: 400m, employerInsurance: 600m,
            loans: 100m, eos: 100m, net: 9000m);

        await _service.PostPayrollAccrualAsync(run.Id);
        var second = await _service.PostPayrollAccrualAsync(run.Id);

        second.Value.AlreadyPosted.Should().BeTrue();
        (await _db.JournalEntries.CountAsync(e => e.ReferenceType == nameof(PayrollRun))).Should().Be(1);
    }

    // ───────────────────── ضريبة القيمة المضافة ─────────────────────

    [Fact]
    public void Vat_on_the_base_uses_fourteen_percent()
    {
        var cases = new (decimal Basis, decimal Vat, decimal Total)[]
        {
            (1000m, 140m, 1140m),
            (87.5m, 12.25m, 99.75m),
            (123.45m, 17.28m, 140.73m),
            (0m, 0m, 0m)
        };

        foreach (var row in cases)
        {
            var result = VatCalculator.OnBase(row.Basis);

            result.RatePct.Should().Be(14m);
            result.VatAmount.Should().Be(row.Vat);
            result.Total.Should().Be(row.Total);
            result.Residual.Should().Be(0m);
        }
    }

    [Fact]
    public void Vat_inside_a_total_is_extracted_from_the_base_not_added_to_it()
    {
        var cases = new (decimal Total, decimal Basis, decimal Vat)[]
        {
            (1140m, 1000m, 140m),
            (100m, 87.72m, 12.28m),
            (570m, 500m, 70m)
        };

        foreach (var row in cases)
        {
            var result = VatCalculator.OnInclusiveTotal(row.Total);

            result.BaseAmount.Should().Be(row.Basis);
            result.VatAmount.Should().Be(row.Vat);
            result.Total.Should().Be(row.Total);
            result.Residual.Should().Be(0m, "الأساس + الضريبة = الإجمالي بالقرش");
        }
    }

    [Fact]
    public void Vat_difference_from_the_base_stays_below_one_piaster()
    {
        foreach (var basis in new[] { 1000m, 123.45m, 999.99m, 37.07m })
        {
            var result = VatCalculator.OnBase(basis);
            var theoretical = basis * 14m / 100m;

            Math.Abs(result.VatAmount - theoretical).Should().BeLessThan(VatCalculator.Piaster);
            VatCalculator.IsTaxOnBase(basis, result.VatAmount).Should().BeTrue();
            VatCalculator.IsTaxOnBase(basis, theoretical * 1.14m).Should().BeFalse();
        }
    }

    // ───────────────────────── تجهيز البيانات ─────────────────────────

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow => new(2026, 3, 31, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => new(2026, 3, 31);
    }


    /// <summary>
    /// الصفوف اللي المستندات بتشاور عليها: المخزن والصنفين والموظف وأمر التشغيل.
    /// الفيكستشر القديم كان بيكتب Id = 1 من غير ما ينشئ الصف، وده كان بيعدّي على قاعدة
    /// من غير مفاتيح أجنبية؛ بعد ما المفاتيح اتقيدت لازم الصفوف تبقى موجودة فعلًا.
    /// </summary>
    private void SeedReferencedRows()
    {
        _db.Warehouses.Add(new Warehouse { Code = "W-1", NameAr = "مخزن رئيسي" });
        _db.Items.Add(new Item { Sku = "IT-1", Name = "صنف تجريبي ١", BaseUnit = "قطعة" });
        _db.Items.Add(new Item { Sku = "IT-2", Name = "صنف تجريبي ٢", BaseUnit = "قطعة" });
        _db.Employees.Add(new Employee { Code = "E-1", FullName = "موظف تجريبي", Department = "إنتاج", JobTitle = "عامل", HireDate = new DateOnly(2026, 1, 1) });
        _db.ProductionOrders.Add(new ProductionOrder
        {
            OrderNumber = "PO-1",
            CustomerId = _customerId,
            OrderDate = new DateOnly(2026, 3, 1),
            DueDate = new DateOnly(2026, 3, 20),
            Status = "open"
        });
        _db.SaveChanges();
    }

    private void SeedChartAndYear()
    {
        var chart = new (string Key, string Code, string Name, string Type, string Side)[]
        {
            (AccountKeys.Cash, "1110", "خزينة", "asset", "debit"),
            (AccountKeys.AccountsReceivable, "1210", "عملاء", "asset", "debit"),
            (AccountKeys.Inventory, "1310", "مخزون", "asset", "debit"),
            (AccountKeys.InputVat, "1410", "ضريبة مدخلات", "asset", "debit"),
            (AccountKeys.LoansReceivable, "1230", "سلف عاملين", "asset", "debit"),
            (AccountKeys.AccountsPayable, "2110", "موردون", "liability", "credit"),
            (AccountKeys.SalariesPayable, "2150", "رواتب مستحقة", "liability", "credit"),
            (AccountKeys.IncomeTaxPayable, "2160", "ضريبة كسب العمل", "liability", "credit"),
            (AccountKeys.SocialInsurancePayable, "2170", "تأمينات مستحقة", "liability", "credit"),
            (AccountKeys.EndOfServiceProvision, "2190", "مخصص نهاية الخدمة", "liability", "credit"),
            (AccountKeys.WithholdingTax, "2195", "ضريبة خصم وإضافة", "liability", "credit"),
            (AccountKeys.CustomerAdvances, "1240", "دفعات مقدمة عملاء", "liability", "credit"),
            (AccountKeys.SalesRevenue, "4110", "مبيعات", "revenue", "credit"),
            (AccountKeys.OtherRevenue, "4120", "إيراد آخر", "revenue", "credit"),
            (AccountKeys.OutputVat, "4130", "ضريبة مخرجات", "liability", "credit"),
            (AccountKeys.CostOfGoodsSold, "5100", "تكلفة النشاط", "expense", "debit"),
            (AccountKeys.SalariesExpense, "6110", "أجور", "expense", "debit"),
            (AccountKeys.SocialInsuranceExpense, "6120", "تأمينات — حصة الشركة", "expense", "debit"),
            (AccountKeys.EndOfServiceExpense, "6130", "مصروف نهاية الخدمة", "expense", "debit"),
            (AccountKeys.RoundingDifference, "7990", "فروق تقريب", "expense", "debit")
        };

        foreach (var row in chart)
        {
            var account = new Account
            {
                Code = row.Code, Name = row.Name, AccountType = row.Type, NormalSide = row.Side, IsActive = true
            };
            _db.Accounts.Add(account);
            _db.AccountMappings.Add(new AccountMapping { MappingKey = row.Key, AccountCode = row.Code });
            _accounts[row.Key] = 0;
        }

        var year = new FiscalYear
        {
            YearCode = 2026, StartDate = new DateOnly(2026, 1, 1), EndDate = new DateOnly(2026, 12, 31),
            Status = FiscalStatus.Open
        };
        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(2026, month, 1);
            year.Periods.Add(new FiscalPeriod
            {
                PeriodNo = month,
                NameAr = start.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture),
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                Status = FiscalStatus.Open
            });
        }
        _db.FiscalYears.Add(year);

        var customer = new Customer { Code = "C-1", Name = "عميل تجريبي" };
        var supplier = new Supplier { Code = "S-1", Name = "مورد تجريبي" };
        var cashBox = new CashBox { Code = "CSH-1", Name = "خزينة رئيسية", AccountCode = "1110", BoxType = "cash" };
        _db.Customers.Add(customer);
        _db.Suppliers.Add(supplier);
        _db.CashBoxes.Add(cashBox);
        _db.SaveChanges();

        _customerId = customer.Id;
        _supplierId = supplier.Id;
        _cashBoxId = cashBox.Id;

        foreach (var key in _accounts.Keys.ToList())
            _accounts[key] = _db.Accounts.Single(a => a.Code == _db.AccountMappings.Single(m => m.MappingKey == key).AccountCode).Id;
    }

    private Invoice AddInvoice(decimal subtotal, decimal vat, decimal total,
        string status = InvoiceStatus.Issued)
    {
        var invoice = new Invoice
        {
            InvoiceNumber = "INV-2026-0001",
            CustomerId = _customerId,
            InvoiceDate = new DateOnly(2026, 3, 15),
            DueDate = new DateOnly(2026, 4, 15),
            Status = status,
            Subtotal = subtotal,
            VatRatePct = 14m,
            VatAmount = vat,
            Total = total,
            BaseTotal = total,
            CurrencyCode = CurrencyCodes.Base,
            FxRate = 1m,
            CreatedAt = new DateTime(2026, 3, 15, 10, 0, 0, DateTimeKind.Utc)
        };
        _db.Invoices.Add(invoice);
        _db.SaveChanges();
        return invoice;
    }

    private SupplierBill AddBill(decimal subtotal, decimal vat, decimal total)
    {
        var bill = new SupplierBill
        {
            BillNumber = "BILL-0001",
            SupplierId = _supplierId,
            BillDate = new DateOnly(2026, 3, 16),
            Subtotal = subtotal,
            VatAmount = vat,
            VatTreatment = "standard",
            Total = total,
            BaseTotal = total,
            CurrencyCode = CurrencyCodes.Base,
            FxRate = 1m,
            Status = "open",
            CreatedAt = new DateTime(2026, 3, 16, 10, 0, 0, DateTimeKind.Utc)
        };
        _db.SupplierBills.Add(bill);
        _db.SaveChanges();
        return bill;
    }

    private Voucher AddVoucher(string type, decimal amount, decimal allocated, decimal wht = 0m)
    {
        var voucher = new Voucher
        {
            VoucherNumber = type == "receipt" ? "RCV-0001" : "PAY-0001",
            VoucherType = type,
            CashBoxId = _cashBoxId,
            PartyType = type == "receipt" ? "customer" : "supplier",
            PartyId = type == "receipt" ? _customerId : _supplierId,
            Amount = amount,
            WhtAmount = wht,
            BaseAmount = amount,
            CurrencyCode = CurrencyCodes.Base,
            FxRate = 1m,
            VoucherDate = new DateOnly(2026, 3, 17),
            Status = "posted",
            CreatedAt = new DateTime(2026, 3, 17, 10, 0, 0, DateTimeKind.Utc)
        };
        voucher.Allocations.Add(new VoucherAllocation
        {
            TargetType = type == "receipt" ? "invoice" : "bill",
            TargetId = 1,
            Amount = allocated
        });
        _db.Vouchers.Add(voucher);
        _db.SaveChanges();
        return voucher;
    }

    private PayrollRun AddPayrollRun(decimal gross, decimal tax, decimal employeeInsurance,
        decimal employerInsurance, decimal loans, decimal eos, decimal net)
    {
        var run = new PayrollRun
        {
            Month = "2026-03",
            Status = "computed",
            GrossTotal = gross,
            TotalGross = gross,
            TotalNet = net,
            IncomeTaxTotal = tax,
            TotalTax = tax,
            TotalEmployeeInsurance = employeeInsurance,
            TotalEmployerInsurance = employerInsurance,
            SocialInsuranceTotal = employeeInsurance + employerInsurance,
            EndOfServiceTotal = eos,
            CreatedAt = new DateTime(2026, 3, 31, 8, 0, 0, DateTimeKind.Utc)
        };
        run.Lines.Add(new PayrollLine
        {
            EmployeeId = 1,
            BaseAmount = gross,
            GrossAmount = gross,
            IncomeTaxAmount = tax,
            SocialInsuranceEmployee = employeeInsurance,
            SocialInsuranceEmployer = employerInsurance,
            EmployeeInsuranceAmount = employeeInsurance,
            EmployerInsuranceAmount = employerInsurance,
            LoanDeduction = loans,
            EndOfServiceProvision = eos,
            NetPay = net
        });
        _db.PayrollRuns.Add(run);
        _db.SaveChanges();
        return run;
    }

    private decimal Debit(JournalEntry entry, string mappingKey) =>
        entry.Lines.Where(l => l.AccountId == _accounts[mappingKey]).Sum(l => l.Debit);

    private decimal Credit(JournalEntry entry, string mappingKey) =>
        entry.Lines.Where(l => l.AccountId == _accounts[mappingKey]).Sum(l => l.Credit);

    private async Task<decimal> BalanceAsync(string mappingKey) =>
        (await _db.Accounts.AsNoTracking().SingleAsync(a => a.Id == _accounts[mappingKey])).Balance;
}
