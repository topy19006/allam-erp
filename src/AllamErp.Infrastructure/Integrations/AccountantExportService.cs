using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using AllamErp.Infrastructure.Reporting;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Integrations;

public sealed record AccountantExportResult(string Path, int JournalEntries, int Invoices, int Purchases, int PayrollLines,
    decimal SalesTotal, decimal VatTotal);

/// <summary>
/// بند ١٨٩ + ١٩٢: ملف شهري واحد للمحاسب الخارجي (قيود، فواتير، مشتريات، ضريبة، رواتب)
/// وبنفس الملف شجرة حسابات وقيود وأرصدة بصيغة يقبلها برنامج محاسبة تاني.
/// </summary>
public sealed class AccountantExportService
{
    private readonly IAppDbContext _db;

    public AccountantExportService(IAppDbContext db) => _db = db;

    public static string ExportFolder
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
            var folder = Path.Combine(root, "AllamERP", "accountant");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    /// <summary>mode = full (كل الحزمة) أو journal (شجرة + قيود + أرصدة فقط).</summary>
    public async Task<AccountantExportResult> ExportAsync(int year, int month, string mode = "full",
        CancellationToken cancellationToken = default)
    {
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var utcRange1 = LocalDayRange.StartUtc(from);
        var utcRange2 = LocalDayRange.EndUtcInclusive(to);

        var entries = await _db.JournalEntries.AsNoTracking()
            .Where(e => e.EntryDate >= from && e.EntryDate <= to)
            .OrderBy(e => e.EntryDate).ThenBy(e => e.EntryNumber).ToListAsync(cancellationToken);
        var entryIds = entries.Select(e => e.Id).ToList();
        var lines = await _db.JournalLines.AsNoTracking().Where(l => entryIds.Contains(l.JournalEntryId))
            .ToListAsync(cancellationToken);
        var accounts = await _db.Accounts.AsNoTracking().ToListAsync(cancellationToken);

        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.InvoiceDate >= from && i.InvoiceDate <= to)
            .OrderBy(i => i.InvoiceDate).ToListAsync(cancellationToken);
        var customers = await _db.Customers.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var bills = await _db.SupplierBills.AsNoTracking()
            .Where(b => b.BillDate >= from && b.BillDate <= to).OrderBy(b => b.BillDate).ToListAsync(cancellationToken);
        var suppliers = await _db.Suppliers.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);

        var payrollRuns = await _db.PayrollRuns.AsNoTracking()
            .Where(r => r.CreatedAt >= utcRange1 && r.CreatedAt <= utcRange2)
            .ToListAsync(cancellationToken);
        var payrollRunIds = payrollRuns.Select(r => r.Id).ToList();
        var payrollLines = await _db.PayrollLines.AsNoTracking().Where(l => payrollRunIds.Contains(l.PayrollRunId))
            .ToListAsync(cancellationToken);
        var employees = await _db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.FullName, cancellationToken);

        var path = Path.Combine(ExportFolder,
            $"محاسب-{year:0000}-{month:00}-{(mode == "journal" ? "قيود" : "كامل")}.xlsx");

        using var workbook = new XLWorkbook();
        workbook.RightToLeft = true;

        // ١) شجرة الحسابات
        var chart = workbook.Worksheets.Add("شجرة الحسابات");
        WriteHeader(chart, "الكود", "اسم الحساب", "النوع", "طبيعة الرصيد", "الحساب الأب");
        var row = 2;
        foreach (var account in accounts.OrderBy(a => a.Code))
        {
            chart.Cell(row, 1).Value = account.Code;
            chart.Cell(row, 2).Value = account.Name;
            chart.Cell(row, 3).Value = account.AccountType;
            chart.Cell(row, 4).Value = account.NormalSide;
            chart.Cell(row, 5).Value = account.ParentId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            row++;
        }

        chart.Columns(1, 5).AdjustToContents(8, 45);

        // ٢) القيود
        var journal = workbook.Worksheets.Add("القيود");
        WriteHeader(journal, "رقم القيد", "التاريخ", "الحساب", "اسم الحساب", "مدين", "دائن", "البيان", "المرجع", "نوع المرجع");
        row = 2;
        var accountsById = accounts.ToDictionary(a => a.Id);
        foreach (var entry in entries)
        {
            foreach (var line in lines.Where(l => l.JournalEntryId == entry.Id))
            {
                accountsById.TryGetValue(line.AccountId, out var account);
                journal.Cell(row, 1).Value = entry.EntryNumber;
                journal.Cell(row, 2).Value = entry.EntryDate.ToDateTime(TimeOnly.MinValue);
                journal.Cell(row, 2).Style.DateFormat.SetFormat("dd/mm/yyyy");
                journal.Cell(row, 3).Value = account?.Code ?? line.AccountId.ToString(CultureInfo.InvariantCulture);
                journal.Cell(row, 4).Value = account?.Name ?? string.Empty;
                journal.Cell(row, 5).Value = line.Debit;
                journal.Cell(row, 6).Value = line.Credit;
                journal.Cell(row, 7).Value = line.Description ?? entry.Description;
                journal.Cell(row, 8).Value = entry.ReferenceType ?? string.Empty;
                journal.Cell(row, 9).Value = entry.ReferenceId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                row++;
            }
        }

        journal.Columns(1, 9).AdjustToContents(8, 45);

        // ٣) الأرصدة (ميزان مراجعة للفترة)
        var balances = workbook.Worksheets.Add("الأرصدة");
        WriteHeader(balances, "الكود", "اسم الحساب", "مدين", "دائن", "الرصيد");
        row = 2;
        var grouped = lines.GroupBy(l => l.AccountId).Select(g => new
        {
            AccountId = g.Key,
            Debit = g.Sum(x => x.Debit),
            Credit = g.Sum(x => x.Credit)
        }).OrderBy(x => accountsById.TryGetValue(x.AccountId, out var a) ? a.Code : string.Empty);
        foreach (var balance in grouped)
        {
            accountsById.TryGetValue(balance.AccountId, out var account);
            balances.Cell(row, 1).Value = account?.Code ?? balance.AccountId.ToString(CultureInfo.InvariantCulture);
            balances.Cell(row, 2).Value = account?.Name ?? string.Empty;
            balances.Cell(row, 3).Value = balance.Debit;
            balances.Cell(row, 4).Value = balance.Credit;
            balances.Cell(row, 5).Value = balance.Debit - balance.Credit;
            row++;
        }

        balances.Columns(1, 5).AdjustToContents(8, 45);

        if (mode != "journal")
        {
            // ٤) الفواتير
            var invoiceSheet = workbook.Worksheets.Add("الفواتير");
            WriteHeader(invoiceSheet, "رقم الفاتورة", "التاريخ", "العميل", "قبل الضريبة", "الخصم", "ض.ق.م",
                "الإجمالي", "المدفوع", "الحالة");
            row = 2;
            foreach (var invoice in invoices)
            {
                invoiceSheet.Cell(row, 1).Value = invoice.InvoiceNumber;
                invoiceSheet.Cell(row, 2).Value = invoice.InvoiceDate.ToDateTime(TimeOnly.MinValue);
                invoiceSheet.Cell(row, 2).Style.DateFormat.SetFormat("dd/mm/yyyy");
                invoiceSheet.Cell(row, 3).Value = customers.GetValueOrDefault(invoice.CustomerId, "—");
                invoiceSheet.Cell(row, 4).Value = invoice.Subtotal;
                invoiceSheet.Cell(row, 5).Value = invoice.DiscountAmount;
                invoiceSheet.Cell(row, 6).Value = invoice.VatAmount;
                invoiceSheet.Cell(row, 7).Value = invoice.Total;
                invoiceSheet.Cell(row, 8).Value = invoice.PaidAmount;
                invoiceSheet.Cell(row, 9).Value = invoice.Status;
                row++;
            }

            invoiceSheet.Columns(1, 9).AdjustToContents(8, 45);

            // ٥) المشتريات
            var purchaseSheet = workbook.Worksheets.Add("المشتريات");
            WriteHeader(purchaseSheet, "رقم الفاتورة", "التاريخ", "المورد", "قبل الضريبة", "ض.ق.م", "الإجمالي", "المدفوع");
            row = 2;
            foreach (var bill in bills)
            {
                purchaseSheet.Cell(row, 1).Value = bill.BillNumber;
                purchaseSheet.Cell(row, 2).Value = bill.BillDate.ToDateTime(TimeOnly.MinValue);
                purchaseSheet.Cell(row, 2).Style.DateFormat.SetFormat("dd/mm/yyyy");
                purchaseSheet.Cell(row, 3).Value = suppliers.GetValueOrDefault(bill.SupplierId, "—");
                purchaseSheet.Cell(row, 4).Value = bill.Subtotal;
                purchaseSheet.Cell(row, 5).Value = bill.VatAmount;
                purchaseSheet.Cell(row, 6).Value = bill.Total;
                purchaseSheet.Cell(row, 7).Value = bill.PaidAmount;
                row++;
            }

            purchaseSheet.Columns(1, 7).AdjustToContents(8, 45);

            // ٦) الضريبة
            var vatSheet = workbook.Worksheets.Add("الضريبة");
            WriteHeader(vatSheet, "البند", "المبلغ");
            // الضريبة بالعملة الأساسية: إقرار ض.ق.م بالجنيه، وفاتورة بعملة أجنبية ضريبتها
            // لازم تتحول بسعر المستند — وإلا الملف اللي بيروح للمحاسب بيخلط عملات.
            var outputVat = invoices.Where(i => i.Status != "cancelled")
                .Sum(i => AllamErp.Domain.Calculators.MoneySums.ToBase(i.VatAmount, i.FxRate));
            var inputVat = bills.Sum(b => AllamErp.Domain.Calculators.MoneySums.ToBase(b.VatAmount, b.FxRate));
            vatSheet.Cell(2, 1).Value = "ض.ق.م على المبيعات (مخرجات)";
            vatSheet.Cell(2, 2).Value = outputVat;
            vatSheet.Cell(3, 1).Value = "ض.ق.م على المشتريات (مدخلات)";
            vatSheet.Cell(3, 2).Value = inputVat;
            vatSheet.Cell(4, 1).Value = "الصافي المستحق";
            vatSheet.Cell(4, 2).Value = outputVat - inputVat;
            vatSheet.Columns(1, 2).AdjustToContents(8, 50);

            // ٧) الرواتب
            var payrollSheet = workbook.Worksheets.Add("الرواتب");
            WriteHeader(payrollSheet, "الشهر", "الموظف", "الأساسي", "بالقطعة", "إضافي", "بدلات", "مكافآت",
                "خصومات", "الصافي");
            row = 2;
            foreach (var line in payrollLines)
            {
                var run = payrollRuns.FirstOrDefault(r => r.Id == line.PayrollRunId);
                payrollSheet.Cell(row, 1).Value = run?.Month ?? string.Empty;
                payrollSheet.Cell(row, 2).Value = employees.GetValueOrDefault(line.EmployeeId, "—");
                payrollSheet.Cell(row, 3).Value = line.BaseAmount;
                payrollSheet.Cell(row, 4).Value = line.PieceworkAmount;
                payrollSheet.Cell(row, 5).Value = line.OvertimeAmount;
                payrollSheet.Cell(row, 6).Value = line.AllowanceAmount;
                payrollSheet.Cell(row, 7).Value = line.BonusAmount;
                payrollSheet.Cell(row, 8).Value = line.LoanDeduction + line.AbsenceDeduction + line.OtherDeductions;
                payrollSheet.Cell(row, 9).Value = line.NetPay;
                row++;
            }

            payrollSheet.Columns(1, 9).AdjustToContents(8, 45);
        }

        workbook.SaveAs(path);

        return new AccountantExportResult(path, entries.Count, invoices.Count, bills.Count, payrollLines.Count,
            invoices.Where(i => i.Status != "cancelled")
                .Sum(i => AllamErp.Domain.Calculators.MoneySums.BaseOf(i.BaseTotal, i.Total, i.FxRate)),
            invoices.Sum(i => AllamErp.Domain.Calculators.MoneySums.ToBase(i.VatAmount, i.FxRate)));
    }

    /// <summary>ملخص PDF جاهز للإرسال مع الملف — نفس هيدر الشركة.</summary>
    public async Task<string> SummaryPdfAsync(int year, int month, ExportHeader header,
        CancellationToken cancellationToken = default)
    {
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);

        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.InvoiceDate >= from && i.InvoiceDate <= to).ToListAsync(cancellationToken);
        var bills = await _db.SupplierBills.AsNoTracking()
            .Where(b => b.BillDate >= from && b.BillDate <= to).ToListAsync(cancellationToken);
        var entries = await _db.JournalEntries.AsNoTracking()
            .Where(e => e.EntryDate >= from && e.EntryDate <= to).CountAsync(cancellationToken);

        var sections = new List<ExportSection>
        {
            new("ملخص الشهر", new[] { new ExportColumn("البند", 2f), new ExportColumn("القيمة", 1f, true) },
                new[]
                {
                    new[] { "عدد الفواتير", invoices.Count.ToString("N0", CultureInfo.InvariantCulture) },
                    new[] { "إجمالي المبيعات", invoices.Where(i => i.Status != "cancelled").Sum(i => AllamErp.Domain.Calculators.MoneySums.BaseOf(i.BaseTotal, i.Total, i.FxRate)).ToString("N2", CultureInfo.InvariantCulture) },
                    new[] { "ض.ق.م على المبيعات", invoices.Sum(i => AllamErp.Domain.Calculators.MoneySums.ToBase(i.VatAmount, i.FxRate)).ToString("N2", CultureInfo.InvariantCulture) },
                    new[] { "عدد فواتير المشتريات", bills.Count.ToString("N0", CultureInfo.InvariantCulture) },
                    new[] { "إجمالي المشتريات", bills.Sum(b => AllamErp.Domain.Calculators.MoneySums.BaseOf(b.BaseTotal, b.Total, b.FxRate)).ToString("N2", CultureInfo.InvariantCulture) },
                    new[] { "ض.ق.م على المشتريات", bills.Sum(b => AllamErp.Domain.Calculators.MoneySums.ToBase(b.VatAmount, b.FxRate)).ToString("N2", CultureInfo.InvariantCulture) },
                    new[] { "عدد القيود", entries.ToString("N0", CultureInfo.InvariantCulture) }
                }, Array.Empty<string>())
        };

        return ReportExporter.Pdf("ملف المحاسب", $"{from:dd/MM/yyyy} — {to:dd/MM/yyyy}", sections, header);
    }

    private static void WriteHeader(IXLWorksheet sheet, params string[] titles)
    {
        for (var i = 0; i < titles.Length; i++)
        {
            var cell = sheet.Cell(1, i + 1);
            cell.Value = titles[i];
            cell.Style.Font.SetBold();
            cell.Style.Fill.SetBackgroundColor(XLColor.FromHtml("#ECEFF1"));
        }

        sheet.SheetView.FreezeRows(1);
    }
}
