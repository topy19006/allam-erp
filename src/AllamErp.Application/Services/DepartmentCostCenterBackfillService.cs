using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سطر قيد قديم مرشّح للتحديث: من غير مركز تكلفة، والمستند المرتبط بيقول قسمه.</summary>
public sealed record BackfillCandidate(int JournalLineId, int JournalEntryId, DateOnly EntryDate,
    string AccountCode, string AccountName, decimal Amount, string SourceType, string? SourceNumber,
    string Department, int CostCenterId, string CostCenterName);

/// <summary>معاينة قبل أي تعديل: كام سطر، بكام، ومين الأقسام — والفرق الحالي في التسوية.</summary>
public sealed record BackfillPreview(DateOnly FromDate, DateOnly ToDate, IReadOnlyList<BackfillCandidate> Candidates,
    decimal TotalAmount, decimal DifferenceBefore, IReadOnlyList<string> ByDepartment, int UnresolvedLines)
{
    public int LinesCount => Candidates.Count;
    public bool HasWork => Candidates.Count > 0;

    /// <summary>نص جاهز للعرض قبل الضغط — بيقول بالظبط إيه اللي هيتغير.</summary>
    public string Summary =>
        HasWork
            ? $"هيتعدل {LinesCount} سطر قيد قديم بإجمالي {(TotalAmount).ToString("N2", CultureInfo.InvariantCulture)}، " +
              $"والفرق في تسوية الأقسام قبل التعديل {(DifferenceBefore).ToString("N2", CultureInfo.InvariantCulture)}."
            : "مفيش قيود قديمة محتاجة تصحيح في الفترة دي.";
}

/// <summary>نتيجة التنفيذ: اللي اتعدل والفرق قبل وبعد.</summary>
public sealed record BackfillResult(int UpdatedLines, decimal TotalAmount, decimal DifferenceBefore,
    decimal DifferenceAfter);

/// <summary>
/// أداة يدوية: بتحدّد مركز التكلفة للقيود القديمة اللي اتسجلت من غيره، من المستند المرتبط بيها
/// (فاتورة بيع / صرف خامات). بتشتغل بضغطة من المستخدم، مرة واحدة لكل دفعة، وبتحذير إنها
/// بتعدّل بيانات تاريخية. مفيش أي تعديل تلقائي.
/// </summary>
public sealed class DepartmentCostCenterBackfillService
{
    private const string AuditAction = "department.costCenterBackfill";

    private readonly IAppDbContext _db;
    private readonly DepartmentProfitService _profit;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;

    public DepartmentCostCenterBackfillService(IAppDbContext db, DepartmentProfitService profit,
        IAuditWriter audit, ICurrentUser currentUser)
    {
        _db = db;
        _profit = profit;
        _audit = audit;
        _currentUser = currentUser;
    }

    /// <summary>معاينة: بترجّع السطور المرشّحة والفرق الحالي من غير أي تعديل.</summary>
    public async Task<BackfillPreview> PreviewAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var (candidates, unresolved) = await CollectAsync(fromDate, toDate, cancellationToken);
        var difference = (await _profit.BuildAsync(fromDate, toDate, cancellationToken: cancellationToken)).Difference;
        var byDepartment = candidates
            .GroupBy(c => c.Department)
            .Select(g => $"{Departments.TitleAr(g.Key)}: {g.Count()} سطر بإجمالي {(g.Sum(x => x.Amount)).ToString("N2", CultureInfo.InvariantCulture)}")
            .ToList();

        return new BackfillPreview(fromDate, toDate, candidates, RoundingPolicy.Money(candidates.Sum(c => c.Amount)),
            difference, byDepartment, unresolved);
    }

    /// <summary>التنفيذ: بيعدّل السطور المرشّحة، وبيرجّع الفرق قبل وبعد. مأمون لو اتنادى مرتين.</summary>
    public async Task<BackfillResult> ApplyAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            throw new InvalidOperationException("مفيش صلاحية تعديل المحاسبة — الأداة بتعدّل قيود.");

        var before = (await _profit.BuildAsync(fromDate, toDate, cancellationToken: cancellationToken)).Difference;
        var (candidates, _) = await CollectAsync(fromDate, toDate, cancellationToken);
        if (candidates.Count == 0) return new BackfillResult(0, 0m, before, before);

        var ids = candidates.Select(c => c.JournalLineId).ToList();
        var lines = await _db.JournalLines.Where(l => ids.Contains(l.Id)).ToListAsync(cancellationToken);
        var byId = candidates.ToDictionary(c => c.JournalLineId);

        foreach (var line in lines)
        {
            if (line.CostCenterId is not null) continue;
            line.CostCenterId = byId[line.Id].CostCenterId;
        }

        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(AuditAction, nameof(JournalLine), null,
            newValueJson: $"lines={lines.Count};amount={RoundingPolicy.Money(candidates.Sum(c => c.Amount))};" +
                          $"from={fromDate:yyyy-MM-dd};to={toDate:yyyy-MM-dd};by={_currentUser.UserName}",
            cancellationToken: cancellationToken);

        var after = (await _profit.BuildAsync(fromDate, toDate, cancellationToken: cancellationToken)).Difference;
        return new BackfillResult(lines.Count, RoundingPolicy.Money(candidates.Sum(c => c.Amount)), before, after);
    }

    /// <summary>السطور المرشّحة: قيد من غير مركز تكلفة، حسابه إيراد أو تكلفة مبيعات، ومستنده معروف قسمه.</summary>
    private async Task<(List<BackfillCandidate> Candidates, int Unresolved)> CollectAsync(DateOnly fromDate,
        DateOnly toDate, CancellationToken cancellationToken)
    {
        var cogsCode = await _db.AccountMappings.AsNoTracking()
            .Where(m => m.MappingKey == AccountKeys.CostOfGoodsSold).Select(m => m.AccountCode)
            .FirstOrDefaultAsync(cancellationToken);

        var rows = await (
            from line in _db.JournalLines.AsNoTracking()
            join entry in _db.JournalEntries.AsNoTracking() on line.JournalEntryId equals entry.Id
            join account in _db.Accounts.AsNoTracking() on line.AccountId equals account.Id
            where line.CostCenterId == null && entry.EntryDate >= fromDate && entry.EntryDate <= toDate
                  && (account.AccountType == "revenue" || (cogsCode != null && account.Code == cogsCode))
            select new
            {
                LineId = line.Id, entry.Id, EntryId = entry.Id, entry.EntryDate, entry.ReferenceType,
                entry.ReferenceId, account.Code, account.Name, Amount = line.Debit + line.Credit
            }).ToListAsync(cancellationToken);

        if (rows.Count == 0) return (new List<BackfillCandidate>(), 0);

        var centers = await _db.CostCenters.AsNoTracking()
            .Where(c => c.IsActive && c.Department != Departments.General)
            .Select(c => new { c.Id, c.Code, c.NameAr, c.Department })
            .ToListAsync(cancellationToken);

        var invoiceIds = rows.Where(r => r.ReferenceType == nameof(Invoice) && r.ReferenceId != null)
            .Select(r => r.ReferenceId!.Value).Distinct().ToList();
        var invoices = await _db.Invoices.AsNoTracking().Include(i => i.Lines)
            .Where(i => invoiceIds.Contains(i.Id)).ToListAsync(cancellationToken);

        var issueIds = rows.Where(r => r.ReferenceType == nameof(MaterialIssue) && r.ReferenceId != null)
            .Select(r => r.ReferenceId!.Value).Distinct().ToList();
        var issues = await _db.MaterialIssues.AsNoTracking()
            .Where(i => issueIds.Contains(i.Id))
            .Select(i => new IssueRow(i.Id, i.IssueNumber, i.PrintingJobId, i.ProductionOrderId, i.DtfOrderId))
            .ToListAsync(cancellationToken);

        var jobIds = invoices.SelectMany(i => i.Lines.Select(l => l.PrintingJobId))
            .Concat(issues.Select(i => i.PrintingJobId))
            .Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        var jobs = await _db.PrintingJobs.AsNoTracking().Where(j => jobIds.Contains(j.Id))
            .Select(j => new JobRow(j.Id, j.Department)).ToListAsync(cancellationToken);

        var orderIds = invoices.SelectMany(i => i.Lines.Select(l => l.ProductionOrderId))
            .Concat(issues.Select(i => i.ProductionOrderId))
            .Where(id => id is not null && id != 0).Select(id => id!.Value).Distinct().ToList();
        var orders = await _db.ProductionOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
            .Select(o => new OrderRow(o.Id, o.Department)).ToListAsync(cancellationToken);

        var candidates = new List<BackfillCandidate>();
        var unresolved = 0;

        foreach (var row in rows)
        {
            var department = ResolveDepartment(row.ReferenceType, row.ReferenceId, invoices, issues, jobs, orders);
            if (department is null)
            {
                unresolved++;
                continue;
            }

            var center = centers.FirstOrDefault(c => c.Department == department);
            if (center is null)
            {
                unresolved++;
                continue;
            }

            var number = row.ReferenceType == nameof(Invoice)
                ? invoices.FirstOrDefault(i => i.Id == row.ReferenceId)?.InvoiceNumber
                : issues.FirstOrDefault(i => i.Id == row.ReferenceId)?.IssueNumber;

            candidates.Add(new BackfillCandidate(row.LineId, row.EntryId, row.EntryDate, row.Code, row.Name,
                RoundingPolicy.Money(row.Amount), row.ReferenceType ?? "—", number, department, center.Id,
                center.NameAr));
        }

        return (candidates, unresolved);
    }

    private sealed record IssueRow(int Id, string IssueNumber, int? PrintingJobId, int? ProductionOrderId,
        int? DtfOrderId);

    private sealed record JobRow(int Id, string Department);

    private sealed record OrderRow(int Id, string Department);

    private static string? ResolveDepartment(string? referenceType, int? referenceId,
        IReadOnlyList<Invoice> invoices, IReadOnlyList<IssueRow> issues,
        IReadOnlyList<JobRow> jobs, IReadOnlyList<OrderRow> orders)
    {
        if (referenceId is null) return null;

        int? jobId = null;
        int? orderId = null;

        if (referenceType == nameof(Invoice))
        {
            var invoice = invoices.FirstOrDefault(i => i.Id == referenceId.Value);
            if (invoice is null) return null;
            jobId = invoice.Lines.Select(l => l.PrintingJobId).FirstOrDefault(id => id is not null);
            orderId = invoice.Lines.Select(l => l.ProductionOrderId).FirstOrDefault(id => id is not null);
        }
        else if (referenceType == nameof(MaterialIssue))
        {
            var issue = issues.FirstOrDefault(i => i.Id == referenceId.Value);
            if (issue is null) return null;
            jobId = issue.PrintingJobId;
            orderId = issue.ProductionOrderId;
        }
        else
        {
            return null;
        }

        if (jobId is not null)
        {
            var department = jobs.FirstOrDefault(j => j.Id == jobId.Value)?.Department;
            if (!string.IsNullOrWhiteSpace(department)) return Departments.Normalize(department);
        }

        if (orderId is not null && orderId != 0)
        {
            var department = orders.FirstOrDefault(o => o.Id == orderId.Value)?.Department;
            if (!string.IsNullOrWhiteSpace(department)) return Departments.Normalize(department);
        }

        return null;
    }
}
