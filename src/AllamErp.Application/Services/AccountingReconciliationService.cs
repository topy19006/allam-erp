using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record InventoryValueRow(int ItemId, string Sku, string Name, decimal Qty, decimal AvgCost, decimal Value);

public sealed record InventoryLedgerReconciliation(DateOnly AsOf, decimal StockValue, decimal LedgerValue,
    IReadOnlyList<InventoryValueRow> Rows)
{
    public decimal Difference => RoundingPolicy.Money(StockValue - LedgerValue);
    public bool IsMatched => Difference == 0m;
}

public sealed record PartyBalanceRow(string Kind, int Id, string Code, string Name, decimal BookBalance,
    decimal ComputedBalance)
{
    public decimal Difference => RoundingPolicy.Money(BookBalance - ComputedBalance);
    public bool IsMatched => Difference == 0m;
}

public sealed record LoanLedgerRow(int LoanId, int EmployeeId, string Employee, decimal Remaining,
    int? JournalEntryId, decimal DeductedInPayroll)
{
    public bool Posted => JournalEntryId is not null || DeductedInPayroll > 0m;
}

public sealed record CashFlowLine(string Source, decimal In, decimal Out);

public sealed record CashFlowReport(DateOnly FromDate, DateOnly ToDate, decimal Opening, decimal Inflow,
    decimal Outflow, decimal ActualIn, decimal ActualOut, IReadOnlyList<CashFlowLine> Lines)
{
    public decimal Closing => RoundingPolicy.Money(Opening + Inflow - Outflow);
    public decimal Net => RoundingPolicy.Money(Inflow - Outflow);
    public decimal ActualNet => RoundingPolicy.Money(ActualIn - ActualOut);
    public decimal Difference => RoundingPolicy.Money(Net - ActualNet);
    public bool IsMatched => Difference == 0m;
}

/// <summary>
/// مطابقات المحاسبة: المخزون مع الدفاتر، أرصدة الأطراف من المستندات، أرصدة السلف مع قيودها،
/// والتدفق النقدي من الحركة الفعلية مقابل الدفاتر.
/// </summary>
public sealed class AccountingReconciliationService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly IAuditWriter _audit;

    public AccountingReconciliationService(IAppDbContext db, JournalPostingService posting, IAuditWriter audit)
    {
        _db = db;
        _posting = posting;
        _audit = audit;
    }

    // ===== ٣٥: مطابقة المخزون مع الدفاتر =====

    public async Task<InventoryLedgerReconciliation> InventoryAsync(DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        var items = await _db.Items.AsNoTracking().Where(i => !i.IsDeleted)
            .Select(i => new { i.Id, i.Sku, i.Name, i.AvgCost }).ToListAsync(cancellationToken);

        // القيمة بتتجمع على مستوى صف المخزن: كل مخزن بمتوسطه هو، والصف القديم اللي متوسطه فاضي
        // بيرجع لمتوسط الصنف. قبل كده كانت الكمية بتتجمع للصنف وتتقيّم بمتوسط الصنف مرة واحدة،
        // فمخزن استلم بسعر عالي ومخزن تاني بسعر رخيص كانوا يطلعوا بنفس القيمة.
        var balances = await _db.StockBalances.AsNoTracking()
            .Select(b => new { b.ItemId, b.Qty, b.AvgCost })
            .ToListAsync(cancellationToken);

        var itemCost = items.ToDictionary(i => i.Id, i => i.AvgCost);
        var byItem = balances
            .GroupBy(b => b.ItemId)
            .ToDictionary(g => g.Key, g => new
            {
                Qty = g.Sum(x => x.Qty),
                Value = g.Sum(x => x.Qty * (x.AvgCost ?? (itemCost.TryGetValue(x.ItemId, out var cost) ? cost : 0m)))
            });

        var rows = items.Select(item =>
        {
            var aggregate = byItem.TryGetValue(item.Id, out var found) ? found : null;
            var qty = RoundingPolicy.Quantity(aggregate?.Qty ?? 0m);
            var value = RoundingPolicy.Money(aggregate?.Value ?? 0m);
            // المتوسط المعروض = قيمة الأرصدة ÷ الكمية (ولو الكمية صفر نعرض متوسط الصنف).
            var average = qty != 0m ? RoundingPolicy.Money(value / qty) : item.AvgCost;
            return new InventoryValueRow(item.Id, item.Sku, item.Name, qty, average, value);
        }).Where(r => r.Qty != 0m || r.Value != 0m).OrderBy(r => r.Sku).ToList();

        var stockValue = RoundingPolicy.Money(rows.Sum(r => r.Value));
        var inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        var ledgerValue = inventoryId is null ? 0m : await BalanceAsync(inventoryId.Value, asOf, cancellationToken);

        return new InventoryLedgerReconciliation(asOf, stockValue, ledgerValue, rows);
    }

    // ===== ٤٢: مطابقة أرصدة العملاء والموردين =====

    public async Task<List<PartyBalanceRow>> PartyBalancesAsync(CancellationToken cancellationToken = default)
    {
        var customers = await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted)
            .Select(c => new { c.Id, c.Code, c.Name, c.OpeningBalance, c.Balance }).ToListAsync(cancellationToken);

        var invoiceTotals = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != InvoiceStatus.Cancelled)
            .GroupBy(i => i.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(i => i.Total) })
            .ToListAsync(cancellationToken);

        var payments = await _db.InvoicePayments.AsNoTracking()
            .GroupBy(p => p.InvoiceId)
            .Select(g => new { InvoiceId = g.Key, Amount = g.Sum(p => p.Amount) })
            .ToListAsync(cancellationToken);

        var invoiceCustomer = await _db.Invoices.AsNoTracking()
            .Select(i => new { i.Id, i.CustomerId }).ToListAsync(cancellationToken);

        var allocations = await _db.VoucherAllocations.AsNoTracking()
            .Where(a => a.TargetType == "invoice")
            .GroupBy(a => a.TargetId)
            .Select(g => new { InvoiceId = g.Key, Amount = g.Sum(a => a.Amount) })
            .ToListAsync(cancellationToken);

        var creditNotes = await _db.CreditNotes.AsNoTracking()
            .GroupBy(c => c.CustomerId)
            .Select(g => new { CustomerId = g.Key, Total = g.Sum(c => c.Total) })
            .ToListAsync(cancellationToken);

        var rows = new List<PartyBalanceRow>();
        foreach (var customer in customers)
        {
            var invoiced = invoiceTotals.FirstOrDefault(i => i.CustomerId == customer.Id)?.Total ?? 0m;
            var paid = invoiceCustomer.Where(i => i.CustomerId == customer.Id)
                .Sum(i => payments.FirstOrDefault(p => p.InvoiceId == i.Id)?.Amount ?? 0m);
            var allocated = invoiceCustomer.Where(i => i.CustomerId == customer.Id)
                .Sum(i => allocations.FirstOrDefault(a => a.InvoiceId == i.Id)?.Amount ?? 0m);
            var credited = creditNotes.FirstOrDefault(c => c.CustomerId == customer.Id)?.Total ?? 0m;

            var computed = RoundingPolicy.Money(customer.OpeningBalance + invoiced - paid - allocated - credited);
            rows.Add(new PartyBalanceRow("customer", customer.Id, customer.Code, customer.Name, customer.Balance, computed));
        }

        var suppliers = await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted)
            .Select(s => new { s.Id, s.Code, s.Name, s.Balance }).ToListAsync(cancellationToken);

        var bills = await _db.SupplierBills.AsNoTracking()
            .GroupBy(b => b.SupplierId)
            .Select(g => new { SupplierId = g.Key, Total = g.Sum(b => b.Total) })
            .ToListAsync(cancellationToken);

        var supplierPayments = await _db.Vouchers.AsNoTracking()
            .Where(v => v.VoucherType == "payment" && v.PartyType == "supplier" && v.Status != "cancelled")
            .GroupBy(v => v.PartyId)
            .Select(g => new { SupplierId = g.Key, Total = g.Sum(v => v.Amount) })
            .ToListAsync(cancellationToken);

        foreach (var supplier in suppliers)
        {
            var billed = bills.FirstOrDefault(b => b.SupplierId == supplier.Id)?.Total ?? 0m;
            var paid = supplierPayments.FirstOrDefault(p => p.SupplierId == supplier.Id)?.Total ?? 0m;
            var computed = RoundingPolicy.Money(billed - paid);
            rows.Add(new PartyBalanceRow("supplier", supplier.Id, supplier.Code, supplier.Name, supplier.Balance, computed));
        }

        return rows;
    }

    /// <summary>
    /// إعادة حساب أرصدة الأطراف من الفواتير والدفعات. مع apply=false بيورّي الفروق بس،
    /// ومع apply=true بيصلّح الأرصدة ويسجل التغيير في السجل.
    /// </summary>
    /// <summary>
    /// التغيير «مدمّر» لو بيصفّر رصيد قايم. ده مش تغيير جزئي: معناها إن الحساب مش شايف
    /// مستندات الطرف خالص (المورد بيترصّد عند الاستلام، والمطابقة بتحسب من فواتيره)،
    /// فالكتابة بتصفّر فلوس حقيقية. تعديل جزئي كبير مش بنرفضه هنا لأن الأرصدة المخزّنة
    /// والمحسوبة لسه بإشارتين مختلفتين للأطراف — وده عيب تاني مسجّل، مش مبرر لتعطيل الإصلاح.
    /// </summary>
    private static bool IsDestructiveChange(PartyBalanceRow row) =>
        row.BookBalance != 0m && row.ComputedBalance == 0m;

    public async Task<Result<int>> RebalancePartiesAsync(bool apply, bool force = false,
        CancellationToken cancellationToken = default)
    {
        var rows = await PartyBalancesAsync(cancellationToken);
        var mismatched = rows.Where(r => !r.IsMatched).ToList();
        if (!apply || mismatched.Count == 0) return Result.Success(mismatched.Count);

        // حماية: الحساب الحالي بيقيس المورد من فواتيره، والمخزّن بيزيد عند الاستلام — فممكن
        // يطلع «محسوب = ٠» وده مش معناه إن مفيش مستحقات. الكتابة على المخزّن هنا بتصفير فلوس
        // حقيقية (٦٤٬١٧٠ ج.م في بيانات العرض). بنرفض من غير force، وبنقول الأرقام في الرسالة.
        if (!force)
        {
            var dangerous = mismatched.Where(IsDestructiveChange).ToList();
            if (dangerous.Count > 0)
            {
                var detail = string.Join(" · ", dangerous.Select(r =>
                    $"{r.Code}: المخزّن {r.BookBalance:N0} والمحسوب {r.ComputedBalance:N0}"));
                return Result.Failure<int>(new Error("reconciliation.destructive",
                    $"مرفوض — التغيير ده بيصفّر أرصدة قايمة: {detail}. " +
                    "راجع المستندات، أو استخدم force لو متأكد."));
            }
        }

        // استعلام واحد لكل نوع بدل استعلام لكل طرف — كانت بتكبر مع عدد الأطراف
        // (ورشة فيها ٣٠٠ عميل = ٣٠٠ رحلة للقاعدة في زرار واحد).
        var customerRows = mismatched.Where(r => r.Kind == "customer").ToList();
        if (customerRows.Count > 0)
        {
            var ids = customerRows.Select(r => r.Id).ToList();
            var customers = await _db.Customers.Where(c => ids.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, cancellationToken);
            foreach (var row in customerRows)
                if (customers.TryGetValue(row.Id, out var customer)) customer.Balance = row.ComputedBalance;
        }

        var supplierRows = mismatched.Where(r => r.Kind == "supplier").ToList();
        if (supplierRows.Count > 0)
        {
            var ids = supplierRows.Select(r => r.Id).ToList();
            var suppliers = await _db.Suppliers.Where(s => ids.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, cancellationToken);
            foreach (var row in supplierRows)
                if (suppliers.TryGetValue(row.Id, out var supplier)) supplier.Balance = row.ComputedBalance;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("parties.rebalance", "Party", null,
            newValueJson: $"fixed={mismatched.Count}", reason: "إعادة حساب أرصدة الأطراف من المستندات",
            cancellationToken: cancellationToken);
        return Result.Success(mismatched.Count);
    }

    // ===== ٤٣: السلف وقيودها =====

    public async Task<List<LoanLedgerRow>> LoansAsync(CancellationToken cancellationToken = default)
    {
        var loans = await (
            from loan in _db.Loans.AsNoTracking()
            join employee in _db.Employees.AsNoTracking() on loan.EmployeeId equals employee.Id
            select new { loan.Id, loan.EmployeeId, employee.FullName, loan.Remaining, loan.JournalEntryId, loan.Status }
        ).ToListAsync(cancellationToken);

        var deductions = await (
            from line in _db.PayrollLines.AsNoTracking()
            join run in _db.PayrollRuns.AsNoTracking() on line.PayrollRunId equals run.Id
            where line.LoanDeduction > 0m
            select new { line.EmployeeId, line.LoanDeduction, run.JournalEntryId }
        ).ToListAsync(cancellationToken);

        return loans.Select(loan => new LoanLedgerRow(loan.Id, loan.EmployeeId, loan.FullName, loan.Remaining,
                loan.JournalEntryId,
                RoundingPolicy.Money(deductions.Where(d => d.EmployeeId == loan.EmployeeId).Sum(d => d.LoanDeduction))))
            .ToList();
    }

    /// <summary>فرق أرصدة السلف عن حساب السلف في الدفاتر.</summary>
    public async Task<decimal> LoansDifferenceAsync(CancellationToken cancellationToken = default)
    {
        var remaining = await _db.Loans.AsNoTracking().Where(l => l.Status == "active")
            .SumAsync(l => l.Remaining, cancellationToken);
        var accountId = await _posting.ResolveAccountIdAsync(AccountKeys.LoansReceivable, cancellationToken);
        if (accountId is null) return RoundingPolicy.Money(remaining);

        var ledger = await BalanceAsync(accountId.Value, DateOnly.MaxValue, cancellationToken);
        return RoundingPolicy.Money(remaining - ledger);
    }

    // ===== ٤٥: التدفق النقدي من الحركة الفعلية =====

    public async Task<CashFlowReport> CashFlowAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var cashId = await _posting.ResolveAccountIdAsync(AccountKeys.Cash, cancellationToken);
        var bankId = await _posting.ResolveAccountIdAsync(AccountKeys.Bank, cancellationToken);
        var accountIds = new[] { cashId, bankId }.Where(id => id is not null).Select(id => id!.Value).ToList();

        decimal opening = 0m, inflow = 0m, outflow = 0m;
        var lines = new List<CashFlowLine>();

        if (accountIds.Count > 0)
        {
            opening = await (
                from line in _db.JournalLines
                join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
                where entry.IsPosted && accountIds.Contains(line.AccountId) && entry.EntryDate < fromDate
                select line.Debit - line.Credit).SumAsync(cancellationToken);

            var movements = await (
                from line in _db.JournalLines
                join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
                where entry.IsPosted && accountIds.Contains(line.AccountId)
                      && entry.EntryDate >= fromDate && entry.EntryDate <= toDate
                select new { entry.ReferenceType, entry.JournalType, line.Debit, line.Credit })
                .ToListAsync(cancellationToken);

            inflow = RoundingPolicy.Money(movements.Sum(m => m.Debit));
            outflow = RoundingPolicy.Money(movements.Sum(m => m.Credit));

            lines = movements
                .GroupBy(m => string.IsNullOrWhiteSpace(m.ReferenceType) ? m.JournalType : m.ReferenceType!)
                .Select(g => new CashFlowLine(g.Key, RoundingPolicy.Money(g.Sum(x => x.Debit)),
                    RoundingPolicy.Money(g.Sum(x => x.Credit))))
                .OrderByDescending(l => l.In).ToList();
        }

        // الحركة الفعلية من المستندات: سندات، تحصيلات فواتير، مدفوعات مصاريف، جرد خزائن.
        var actualIn = await _db.Vouchers.AsNoTracking()
            .Where(v => v.VoucherType == "receipt" && v.Status != "cancelled"
                        && v.VoucherDate >= fromDate && v.VoucherDate <= toDate)
            .SumAsync(v => v.Amount, cancellationToken);

        actualIn += await _db.InvoicePayments.AsNoTracking()
            .Where(p => p.PaymentDate >= fromDate && p.PaymentDate <= toDate)
            .SumAsync(p => p.Amount, cancellationToken);

        actualIn += await _db.CashCounts.AsNoTracking()
            .Where(c => c.CountDate >= fromDate && c.CountDate <= toDate && c.Difference > 0m)
            .SumAsync(c => c.Difference, cancellationToken);

        var actualOut = await _db.Vouchers.AsNoTracking()
            .Where(v => v.VoucherType == "payment" && v.Status != "cancelled"
                        && v.VoucherDate >= fromDate && v.VoucherDate <= toDate)
            .SumAsync(v => v.Amount, cancellationToken);

        actualOut += await _db.ExpensePayments.AsNoTracking()
            .Where(p => p.PaymentDate >= fromDate && p.PaymentDate <= toDate)
            .SumAsync(p => p.Amount, cancellationToken);

        actualOut += await _db.CashCounts.AsNoTracking()
            .Where(c => c.CountDate >= fromDate && c.CountDate <= toDate && c.Difference < 0m)
            .SumAsync(c => -c.Difference, cancellationToken);

        return new CashFlowReport(fromDate, toDate, RoundingPolicy.Money(opening), inflow, outflow,
            RoundingPolicy.Money(actualIn), RoundingPolicy.Money(actualOut), lines);
    }

    private async Task<decimal> BalanceAsync(int accountId, DateOnly asOf, CancellationToken cancellationToken)
    {
        var value = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate <= asOf
            select line.Debit - line.Credit).SumAsync(cancellationToken);
        return RoundingPolicy.Money(value);
    }
}
