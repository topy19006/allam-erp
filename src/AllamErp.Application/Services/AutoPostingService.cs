using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>الحدث المحاسبي اللي بيتولّد منه قيد.</summary>
public enum PostingEvent
{
    SalesInvoice = 1,
    PurchaseInvoice = 2,
    ReceiptVoucher = 3,
    PaymentVoucher = 4,
    MaterialIssue = 5,
    PayrollAccrual = 6
}

/// <summary>نتيجة الترحيل: القيد اللي بقى موجود، وهل كان موجود قبل النداء ده.</summary>
public sealed record PostingOutcome(JournalEntry Entry, PostingEvent Event, int SourceId, bool AlreadyPosted);

/// <summary>
/// الترحيل التلقائي من الأحداث: كل حدث (فاتورة بيع، فاتورة شراء، سند قبض، سند صرف،
/// صرف مخزون لأمر تشغيل، استحقاق رواتب) بيتحول لقيد واحد بس مربوط بمصدره.
///
/// التكرار آمن (idempotent): لو القيد اتولد قبل كده — المستند مربوط بقيد، أو فيه قيد
/// بنفس النوع والمرجع — الخدمة بترجع القيد الموجود بـAlreadyPosted = true بدل ما ترحّل تاني.
/// فالحدث لو اتنادى مرتين (إعادة محاولة، شبكة قطعت، زرار اتضغط مرتين) بيفضل قيد واحد.
///
/// كل الترحيل بيمشي على JournalPostingService، فالتحقق من التوازن والفترة المالية والترقيم
/// وأرصدة الحسابات زي ما هي.
/// </summary>
public sealed class AutoPostingService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IClock _clock;
    private readonly SettingsService? _settings;

    public AutoPostingService(IAppDbContext db, JournalPostingService posting, IClock clock,
        SettingsService? settings = null)
    {
        _db = db;
        _posting = posting;
        _clock = clock;
        _settings = settings;
    }

    /// <summary>نوع المرجع اللي بيتكتب على القيد — هو اللي بيربط القيد بمصدره.</summary>
    public static string ReferenceTypeOf(PostingEvent postingEvent) => postingEvent switch
    {
        PostingEvent.SalesInvoice => nameof(Invoice),
        PostingEvent.PurchaseInvoice => nameof(SupplierBill),
        PostingEvent.ReceiptVoucher => nameof(Voucher),
        PostingEvent.PaymentVoucher => nameof(Voucher),
        PostingEvent.MaterialIssue => nameof(MaterialIssue),
        PostingEvent.PayrollAccrual => nameof(PayrollRun),
        _ => throw new ArgumentOutOfRangeException(nameof(postingEvent))
    };

    public Task<Result<PostingOutcome>> PostAsync(PostingEvent postingEvent, int sourceId,
        CancellationToken cancellationToken = default) => postingEvent switch
    {
        PostingEvent.SalesInvoice => PostSalesInvoiceAsync(sourceId, cancellationToken),
        PostingEvent.PurchaseInvoice => PostPurchaseInvoiceAsync(sourceId, cancellationToken),
        PostingEvent.ReceiptVoucher => PostReceiptVoucherAsync(sourceId, cancellationToken),
        PostingEvent.PaymentVoucher => PostPaymentVoucherAsync(sourceId, cancellationToken),
        PostingEvent.MaterialIssue => PostMaterialIssueAsync(sourceId, cancellationToken),
        PostingEvent.PayrollAccrual => PostPayrollAccrualAsync(sourceId, cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(postingEvent))
    };

    // ───────────────────────── فاتورة بيع ─────────────────────────
    /// <summary>مدين عميل بالإجمالي / دائن إيراد بالأساس + ضريبة مخرجات بالضريبة.</summary>
    public async Task<Result<PostingOutcome>> PostSalesInvoiceAsync(int invoiceId,
        CancellationToken cancellationToken = default)
    {
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null)
            return Fail("posting.invoice", "الفاتورة غير موجودة");
        if (invoice.IsDeleted)
            return Fail("posting.invoice", "الفاتورة محذوفة");
        if (string.Equals(invoice.Status, InvoiceStatus.Cancelled, StringComparison.OrdinalIgnoreCase))
            return Fail("posting.cancelled", "الفاتورة ملغاة — التصحيح بقيد عكسي مش بترحيل جديد");
        if (string.Equals(invoice.Status, InvoiceStatus.Draft, StringComparison.OrdinalIgnoreCase))
            return Fail("posting.draft", "الفاتورة مسودة — مفيش ترحيل قبل الإصدار");

        var existing = await FindExistingAsync(PostingEvent.SalesInvoice, invoiceId, invoice.JournalEntryId,
            cancellationToken);
        if (existing is not null)
            return Already(existing, PostingEvent.SalesInvoice, invoiceId);

        var fx = invoice.FxRate <= 0m ? 1m : invoice.FxRate;
        var total = invoice.BaseTotal != 0m ? RoundingPolicy.Money(invoice.BaseTotal)
            : RoundingPolicy.Money(invoice.Total * fx);
        var basis = RoundingPolicy.Money((invoice.Subtotal + invoice.AdditionAmount) * fx);
        var vat = RoundingPolicy.Money(total - basis);
        if (total <= 0m)
            return Fail("posting.empty", "الفاتورة بدون قيمة — مفيش قيد");
        if (vat < 0m)
            return Fail("posting.vat", $"ضريبة الفاتورة {invoice.InvoiceNumber} سالبة: الأساس {basis:0.00} أكبر من الإجمالي {total:0.00}");

        var rate = invoice.VatRatePct > 0m ? invoice.VatRatePct : await DefaultVatRateAsync(cancellationToken);
        if (!VatCalculator.IsTaxOnBase(basis, vat, rate))
            return Fail("posting.vat",
                $"ضريبة الفاتورة {invoice.InvoiceNumber} مش على الأساس: الأساس {basis:0.00} × {rate:0.##}% = " +
                $"{VatCalculator.ExpectedVat(basis, rate):0.00}، واللي هيتحسب من الإجمالي {vat:0.00}");

        var receivableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        var revenueId = await _posting.ResolveAccountIdAsync(AccountKeys.SalesRevenue, cancellationToken);
        var otherRevenueId = await _posting.ResolveAccountIdOrAsync(AccountKeys.OtherRevenue, AccountKeys.SalesRevenue,
            cancellationToken);
        var outputVatId = await _posting.ResolveAccountIdAsync(AccountKeys.OutputVat, cancellationToken);
        if (receivableId is null || revenueId is null || otherRevenueId is null || outputVatId is null)
            return Fail("posting.mapping", "ربط حسابات فاتورة البيع غير مكتمل");

        var revenue = RoundingPolicy.Money(invoice.Subtotal * fx);
        var otherRevenue = RoundingPolicy.Money(basis - revenue);

        var lines = new List<JournalLineRequest>
        {
            new(receivableId.Value, total, 0m, null, $"فاتورة {invoice.InvoiceNumber}")
        };
        if (revenue > 0m)
            lines.Add(new JournalLineRequest(revenueId.Value, 0m, revenue, null, "مبيعات"));
        if (otherRevenue > 0m)
            lines.Add(new JournalLineRequest(otherRevenueId.Value, 0m, otherRevenue, null, "إضافة على الفاتورة"));
        if (vat > 0m)
            lines.Add(new JournalLineRequest(outputVatId.Value, 0m, vat, null, "ضريبة مخرجات"));

        return await PostLinesAsync(PostingEvent.SalesInvoice, invoiceId, invoice.InvoiceDate, lines,
            $"فاتورة مبيعات {invoice.InvoiceNumber}", entryId => invoice.JournalEntryId = entryId, cancellationToken);
    }

    // ───────────────────────── فاتورة شراء ─────────────────────────
    /// <summary>مدين مخزون بالأساس + ضريبة مدخلات بالضريبة / دائن مورد بالإجمالي.</summary>
    public async Task<Result<PostingOutcome>> PostPurchaseInvoiceAsync(int billId,
        CancellationToken cancellationToken = default)
    {
        var bill = await _db.SupplierBills.FirstOrDefaultAsync(b => b.Id == billId, cancellationToken);
        if (bill is null)
            return Fail("posting.bill", "فاتورة الشراء غير موجودة");
        if (string.Equals(bill.Status, "cancelled", StringComparison.OrdinalIgnoreCase))
            return Fail("posting.cancelled", "فاتورة الشراء ملغاة — التصحيح بقيد عكسي مش بترحيل جديد");

        var existing = await FindExistingAsync(PostingEvent.PurchaseInvoice, billId, bill.JournalEntryId,
            cancellationToken);
        if (existing is not null)
            return Already(existing, PostingEvent.PurchaseInvoice, billId);

        var fx = bill.FxRate <= 0m ? 1m : bill.FxRate;
        var total = bill.BaseTotal != 0m ? RoundingPolicy.Money(bill.BaseTotal)
            : RoundingPolicy.Money(bill.Total * fx);
        var basis = RoundingPolicy.Money(bill.Subtotal * fx);
        var vat = string.Equals(bill.VatTreatment, "standard", StringComparison.OrdinalIgnoreCase)
            ? RoundingPolicy.Money(bill.VatAmount * fx)
            : 0m;
        if (total <= 0m)
            return Fail("posting.empty", "فاتورة الشراء بدون قيمة — مفيش قيد");
        if (Math.Abs(RoundingPolicy.Money(basis + vat - total)) >= VatCalculator.Piaster)
            return Fail("posting.bill",
                $"فاتورة الشراء {bill.BillNumber} مش متوازنة: أساس {basis:0.00} + ضريبة {vat:0.00} ≠ إجمالي {total:0.00}");

        var rate = await DefaultVatRateAsync(cancellationToken);
        if (vat > 0m && !VatCalculator.IsTaxOnBase(basis, vat, rate))
            return Fail("posting.vat",
                $"ضريبة فاتورة الشراء {bill.BillNumber} مش على الأساس: الأساس {basis:0.00} × {rate:0.##}% = " +
                $"{VatCalculator.ExpectedVat(basis, rate):0.00}، والمسجل {vat:0.00}");

        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        var inputVatId = await _posting.ResolveAccountIdAsync(AccountKeys.InputVat, cancellationToken);
        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
        if (inventoryId is null || inputVatId is null || payableId is null)
            return Fail("posting.mapping", "ربط حسابات فاتورة الشراء غير مكتمل");

        var lines = new List<JournalLineRequest>();
        if (basis > 0m)
            lines.Add(new JournalLineRequest(inventoryId.Value, basis, 0m, null, $"فاتورة شراء {bill.BillNumber}"));
        if (vat > 0m)
            lines.Add(new JournalLineRequest(inputVatId.Value, vat, 0m, null, "ضريبة مدخلات"));
        lines.Add(new JournalLineRequest(payableId.Value, 0m, total, null, "موردون"));

        return await PostLinesAsync(PostingEvent.PurchaseInvoice, billId, bill.BillDate, lines,
            $"فاتورة شراء {bill.BillNumber}", entryId => bill.JournalEntryId = entryId, cancellationToken);
    }

    // ───────────────────────── سند قبض ─────────────────────────
    /// <summary>مدين خزينة بالمبلغ / دائن عملاء بالمخصص + دفعة مقدمة للزيادة.</summary>
    public async Task<Result<PostingOutcome>> PostReceiptVoucherAsync(int voucherId,
        CancellationToken cancellationToken = default)
    {
        var voucher = await _db.Vouchers.Include(v => v.Allocations)
            .FirstOrDefaultAsync(v => v.Id == voucherId, cancellationToken);
        if (voucher is null)
            return Fail("posting.voucher", "السند غير موجود");
        if (string.Equals(voucher.Status, "cancelled", StringComparison.OrdinalIgnoreCase))
            return Fail("posting.cancelled", "السند ملغى — التصحيح بقيد عكسي مش بترحيل جديد");
        if (!string.Equals(voucher.VoucherType, "receipt", StringComparison.OrdinalIgnoreCase))
            return Fail("posting.voucherType", $"السند {voucher.VoucherNumber} مش سند قبض");

        var existing = await FindExistingAsync(PostingEvent.ReceiptVoucher, voucherId, voucher.JournalEntryId,
            cancellationToken);
        if (existing is not null)
            return Already(existing, PostingEvent.ReceiptVoucher, voucherId);

        var cashAccount = await CashAccountAsync(voucher.CashBoxId, cancellationToken);
        if (cashAccount is null)
            return Fail("posting.cashbox", "خزنة السند أو حسابها غير موجود");

        var receivableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        var advancesId = await _posting.ResolveAccountIdOrAsync(AccountKeys.CustomerAdvances,
            AccountKeys.AccountsReceivable, cancellationToken);
        var roundingId = await _posting.ResolveAccountIdAsync(AccountKeys.RoundingDifference, cancellationToken);
        if (receivableId is null || advancesId is null)
            return Fail("posting.mapping", "ربط حسابات سند القبض غير مكتمل");

        var fx = voucher.FxRate <= 0m ? 1m : voucher.FxRate;
        var amount = voucher.BaseAmount != 0m ? RoundingPolicy.Money(voucher.BaseAmount)
            : RoundingPolicy.Money(voucher.Amount * fx);
        if (amount <= 0m)
            return Fail("posting.empty", "السند بدون قيمة — مفيش قيد");

        var allocated = RoundingPolicy.Money(voucher.Allocations.Sum(a => a.Amount) * fx);
        if (allocated > amount) allocated = amount;
        var excess = RoundingPolicy.Money(amount - allocated);
        var cash = RoundingPolicy.Cash(amount);
        var rounding = RoundingPolicy.Money(amount - cash);

        var lines = new List<JournalLineRequest>
        {
            new(cashAccount.Id, cash, 0m, null, $"سند قبض {voucher.VoucherNumber}")
        };
        if (allocated > 0m)
            lines.Add(new JournalLineRequest(receivableId.Value, 0m, allocated, null, "تحصيل فواتير"));
        if (excess > 0m)
            lines.Add(new JournalLineRequest(advancesId.Value, 0m, excess, null, "رصيد دائن غير مخصص"));
        if (rounding != 0m && roundingId is not null)
            lines.Add(rounding > 0m
                ? new JournalLineRequest(roundingId.Value, rounding, 0m, null, "فرق تقريب تحصيل")
                : new JournalLineRequest(roundingId.Value, 0m, -rounding, null, "فرق تقريب تحصيل"));

        return await PostLinesAsync(PostingEvent.ReceiptVoucher, voucherId, voucher.VoucherDate, lines,
            $"سند قبض {voucher.VoucherNumber}", entryId => voucher.JournalEntryId = entryId, cancellationToken);
    }

    // ───────────────────────── سند صرف ─────────────────────────
    /// <summary>مدين موردون بالإجمالي / دائن خزينة بالمدفوع + ضريبة خصم وإضافة.</summary>
    public async Task<Result<PostingOutcome>> PostPaymentVoucherAsync(int voucherId,
        CancellationToken cancellationToken = default)
    {
        var voucher = await _db.Vouchers.Include(v => v.Allocations)
            .FirstOrDefaultAsync(v => v.Id == voucherId, cancellationToken);
        if (voucher is null)
            return Fail("posting.voucher", "السند غير موجود");
        if (string.Equals(voucher.Status, "cancelled", StringComparison.OrdinalIgnoreCase))
            return Fail("posting.cancelled", "السند ملغى — التصحيح بقيد عكسي مش بترحيل جديد");
        if (!string.Equals(voucher.VoucherType, "payment", StringComparison.OrdinalIgnoreCase))
            return Fail("posting.voucherType", $"السند {voucher.VoucherNumber} مش سند صرف");

        var existing = await FindExistingAsync(PostingEvent.PaymentVoucher, voucherId, voucher.JournalEntryId,
            cancellationToken);
        if (existing is not null)
            return Already(existing, PostingEvent.PaymentVoucher, voucherId);

        var cashAccount = await CashAccountAsync(voucher.CashBoxId, cancellationToken);
        if (cashAccount is null)
            return Fail("posting.cashbox", "خزنة السند أو حسابها غير موجود");

        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
        var whtId = await _posting.ResolveAccountIdAsync(AccountKeys.WithholdingTax, cancellationToken);
        var roundingId = await _posting.ResolveAccountIdAsync(AccountKeys.RoundingDifference, cancellationToken);
        if (payableId is null)
            return Fail("posting.mapping", "ربط حسابات سند الصرف غير مكتمل");

        var fx = voucher.FxRate <= 0m ? 1m : voucher.FxRate;
        var amount = voucher.BaseAmount != 0m ? RoundingPolicy.Money(voucher.BaseAmount)
            : RoundingPolicy.Money(voucher.Amount * fx);
        var wht = RoundingPolicy.Money(voucher.WhtAmount * fx);
        if (amount <= 0m)
            return Fail("posting.empty", "السند بدون قيمة — مفيش قيد");
        if (wht > amount)
            return Fail("posting.wht", "ضريبة الخصم أكبر من قيمة السند");
        if (wht > 0m && whtId is null)
            return Fail("posting.mapping", "ربط حساب ضريبة الخصم غير مكتمل");

        var paid = RoundingPolicy.Money(amount - wht);
        var cash = RoundingPolicy.Cash(paid);
        var rounding = RoundingPolicy.Money(paid - cash);

        var lines = new List<JournalLineRequest>
        {
            new(payableId.Value, amount, 0m, null, $"سداد {voucher.VoucherNumber}"),
            new(cashAccount.Id, 0m, cash, null, $"سند صرف {voucher.VoucherNumber}")
        };
        if (wht > 0m)
            lines.Add(new JournalLineRequest(whtId!.Value, 0m, wht, null, "ضريبة خصم وإضافة"));
        if (rounding != 0m && roundingId is not null)
            lines.Add(rounding > 0m
                ? new JournalLineRequest(roundingId.Value, rounding, 0m, null, "فرق تقريب سداد")
                : new JournalLineRequest(roundingId.Value, 0m, -rounding, null, "فرق تقريب سداد"));

        return await PostLinesAsync(PostingEvent.PaymentVoucher, voucherId, voucher.VoucherDate, lines,
            $"سند صرف {voucher.VoucherNumber}", entryId => voucher.JournalEntryId = entryId, cancellationToken);
    }

    // ───────────────────── صرف مخزون لأمر تشغيل ─────────────────────
    /// <summary>مدين تكلفة البضاعة المباعة (تشغيل) / دائن مخزون بتكلفة الصرف.</summary>
    public async Task<Result<PostingOutcome>> PostMaterialIssueAsync(int issueId,
        CancellationToken cancellationToken = default)
    {
        var issue = await _db.MaterialIssues.Include(i => i.Lines)
            .FirstOrDefaultAsync(i => i.Id == issueId, cancellationToken);
        if (issue is null)
            return Fail("posting.issue", "صرف المخزون غير موجود");
        if (string.Equals(issue.Status, "cancelled", StringComparison.OrdinalIgnoreCase))
            return Fail("posting.cancelled", "الصرف ملغى — التصحيح بقيد عكسي مش بترحيل جديد");

        var existing = await FindExistingAsync(PostingEvent.MaterialIssue, issueId, issue.JournalEntryId,
            cancellationToken);
        if (existing is not null)
            return Already(existing, PostingEvent.MaterialIssue, issueId);

        var cost = RoundingPolicy.Money(issue.Lines.Sum(l => l.TotalCost));
        if (cost <= 0m)
            return Fail("posting.empty", $"صرف {issue.IssueNumber} بدون تكلفة — مفيش قيد");

        var cogsId = await _posting.ResolveAccountIdAsync(AccountKeys.CostOfGoodsSold, cancellationToken);
        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        if (cogsId is null || inventoryId is null)
            return Fail("posting.mapping", "ربط حسابات صرف المخزون غير مكتمل");

        var lines = new List<JournalLineRequest>
        {
            new(cogsId.Value, cost, 0m, null, $"صرف لأمر تشغيل {issue.IssueNumber}"),
            new(inventoryId.Value, 0m, cost, null, "صرف مخزون")
        };

        return await PostLinesAsync(PostingEvent.MaterialIssue, issueId, issue.IssueDate, lines,
            $"صرف خامات {issue.IssueNumber}", entryId => issue.JournalEntryId = entryId, cancellationToken);
    }

    // ───────────────────────── استحقاق رواتب ─────────────────────────
    /// <summary>
    /// قيد المسير: مدين أجر + حصة الشركة في التأمينات + مخصص نهاية الخدمة /
    /// دائن صافي مستحق + ضريبة كسب العمل + تأمينات مستحقة + أقساط سلف + مخصص نهاية الخدمة.
    /// </summary>
    public async Task<Result<PostingOutcome>> PostPayrollAccrualAsync(int payrollRunId,
        CancellationToken cancellationToken = default)
    {
        var run = await _db.PayrollRuns.Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == payrollRunId, cancellationToken);
        if (run is null)
            return Fail("posting.payroll", "مسير الرواتب غير موجود");
        if (string.Equals(run.Status, "cancelled", StringComparison.OrdinalIgnoreCase))
            return Fail("posting.cancelled", "المسير ملغى — التصحيح بقيد عكسي مش بترحيل جديد");

        var existing = await FindExistingAsync(PostingEvent.PayrollAccrual, payrollRunId, run.JournalEntryId,
            cancellationToken);
        if (existing is not null)
            return Already(existing, PostingEvent.PayrollAccrual, payrollRunId);

        var salariesExpense = await _posting.ResolveAccountIdAsync(AccountKeys.SalariesExpense, cancellationToken);
        var payableId = await _posting.ResolveAccountIdAsync(AccountKeys.SalariesPayable, cancellationToken);
        var taxPayable = await _posting.ResolveAccountIdAsync(AccountKeys.IncomeTaxPayable, cancellationToken);
        var insurancePayable = await _posting.ResolveAccountIdAsync(AccountKeys.SocialInsurancePayable, cancellationToken);
        var insuranceExpense = await _posting.ResolveAccountIdAsync(AccountKeys.SocialInsuranceExpense, cancellationToken);
        var eosExpense = await _posting.ResolveAccountIdAsync(AccountKeys.EndOfServiceExpense, cancellationToken);
        var eosProvision = await _posting.ResolveAccountIdAsync(AccountKeys.EndOfServiceProvision, cancellationToken);
        var loansId = await _posting.ResolveAccountIdAsync(AccountKeys.LoansReceivable, cancellationToken);
        if (salariesExpense is null || payableId is null || taxPayable is null || insurancePayable is null
            || insuranceExpense is null || eosExpense is null || eosProvision is null || loansId is null)
            return Fail("posting.mapping", "ربط حسابات المسير غير مكتمل");

        var gross = RoundingPolicy.Money(run.Lines.Sum(l => l.GrossAmount));
        var absence = RoundingPolicy.Money(run.Lines.Sum(l => l.AbsenceDeduction));
        var penalties = RoundingPolicy.Money(run.Lines.Sum(l => l.OtherDeductions));
        var loans = RoundingPolicy.Money(run.Lines.Sum(l => l.LoanDeduction));
        var tax = RoundingPolicy.Money(run.Lines.Sum(l => l.IncomeTaxAmount));
        var employeeInsurance = RoundingPolicy.Money(run.Lines.Sum(l => l.SocialInsuranceEmployee));
        var employerInsurance = RoundingPolicy.Money(run.Lines.Sum(l => l.SocialInsuranceEmployer));
        var eos = RoundingPolicy.Money(run.Lines.Sum(l => l.EndOfServiceProvision));
        var net = RoundingPolicy.Money(run.Lines.Sum(l => l.NetPay));
        var salaryCost = RoundingPolicy.Money(gross - absence - penalties);

        var insuranceTotal = RoundingPolicy.Money(employeeInsurance + employerInsurance);
        var debitTotal = RoundingPolicy.Money(salaryCost + employerInsurance + eos);
        var creditTotal = RoundingPolicy.Money(net + tax + insuranceTotal + loans + eos);
        if (debitTotal <= 0m && creditTotal <= 0m)
            return Fail("posting.empty", $"مسير {run.Month} فاضي — مفيش قيد");
        if (debitTotal != creditTotal)
            return Fail("posting.payroll",
                $"مسير {run.Month} مش متوازن: مدين {debitTotal:0.00} ≠ دائن {creditTotal:0.00} — راجع صافي كل عامل");

        var lines = new List<JournalLineRequest>();
        if (salaryCost > 0m)
            lines.Add(new JournalLineRequest(salariesExpense.Value, salaryCost, 0m, null, $"مسير {run.Month}"));
        if (employerInsurance > 0m)
            lines.Add(new JournalLineRequest(insuranceExpense.Value, employerInsurance, 0m, null, "حصة الشركة في التأمينات"));
        if (eos > 0m)
            lines.Add(new JournalLineRequest(eosExpense.Value, eos, 0m, null, "مخصص مكافأة نهاية الخدمة"));
        if (net > 0m)
            lines.Add(new JournalLineRequest(payableId.Value, 0m, net, null, $"رواتب مستحقة {run.Month}"));
        if (tax > 0m)
            lines.Add(new JournalLineRequest(taxPayable.Value, 0m, tax, null, "ضريبة كسب العمل"));
        if (insuranceTotal > 0m)
            lines.Add(new JournalLineRequest(insurancePayable.Value, 0m, insuranceTotal, null, "تأمينات مستحقة"));
        if (loans > 0m)
            lines.Add(new JournalLineRequest(loansId.Value, 0m, loans, null, "خصم أقساط سلف"));
        if (eos > 0m)
            lines.Add(new JournalLineRequest(eosProvision.Value, 0m, eos, null, "مخصص نهاية الخدمة"));

        return await PostLinesAsync(PostingEvent.PayrollAccrual, payrollRunId, MonthEnd(run.Month), lines,
            $"مسير رواتب {run.Month}", entryId => run.JournalEntryId = entryId, cancellationToken);
    }

    // ───────────────────────── أدوات مشتركة ─────────────────────────

    /// <summary>
    /// القيد الموجود لنفس المصدر: الأول ربط المستند نفسه، وبعده أي قيد مرحّل بنفس النوع والمرجع
    /// (بيعالج المستندات اللي اترحّلت قبل ما الربط يتكتب). القيود العكسية مستثناة.
    /// </summary>
    private async Task<JournalEntry?> FindExistingAsync(PostingEvent postingEvent, int sourceId,
        int? linkedEntryId, CancellationToken cancellationToken)
    {
        if (linkedEntryId is { } id)
        {
            var linked = await _db.JournalEntries.Include(e => e.Lines)
                .FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
            if (linked is { IsPosted: true }) return linked;
        }

        var referenceType = ReferenceTypeOf(postingEvent);
        return await _db.JournalEntries.Include(e => e.Lines)
            .Where(e => e.ReferenceType == referenceType && e.ReferenceId == sourceId
                        && e.IsPosted && e.JournalType != "reversal")
            .OrderBy(e => e.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<Result<PostingOutcome>> PostLinesAsync(PostingEvent postingEvent, int sourceId,
        DateOnly entryDate, IReadOnlyList<JournalLineRequest> lines, string description,
        Action<int> linkSource, CancellationToken cancellationToken)
    {
        if (lines.Count < 2)
            return Fail("posting.empty", "مفيش سطور كفاية للترحيل");

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        var posted = await _posting.PostAsync(new PostJournalRequest(entryDate, lines, "system", description,
            ReferenceTypeOf(postingEvent), sourceId), cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<PostingOutcome>(posted.Error);
        }

        linkSource(posted.Value.Id);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success(new PostingOutcome(posted.Value, postingEvent, sourceId, false));
    }

    private async Task<Account?> CashAccountAsync(int cashBoxId, CancellationToken cancellationToken)
    {
        var box = await _db.CashBoxes.AsNoTracking().FirstOrDefaultAsync(b => b.Id == cashBoxId, cancellationToken);
        if (box is null) return null;
        return await _db.Accounts.FirstOrDefaultAsync(a => a.Code == box.AccountCode, cancellationToken);
    }

    private async Task<decimal> DefaultVatRateAsync(CancellationToken cancellationToken) =>
        _settings is null ? VatCalculator.DefaultRatePct : await _settings.DefaultVatRateAsync(cancellationToken);

    private DateOnly MonthEnd(string month)
    {
        if (DateTime.TryParseExact(month + "-01", "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None,
                out var parsed))
            return new DateOnly(parsed.Year, parsed.Month, DateTime.DaysInMonth(parsed.Year, parsed.Month));
        return _clock.Today;
    }

    private static Result<PostingOutcome> Fail(string code, string message) =>
        Result.Failure<PostingOutcome>(new Error(code, message));

    private static Result<PostingOutcome> Already(JournalEntry entry, PostingEvent postingEvent, int sourceId) =>
        Result.Success(new PostingOutcome(entry, postingEvent, sourceId, true));
}
