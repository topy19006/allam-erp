using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record ChecklistItem(string Code, string Title, bool Passed, string Detail);

public sealed record PreCloseChecklist(int PeriodId, string PeriodName, IReadOnlyList<ChecklistItem> Items)
{
    public bool CanClose => Items.All(i => i.Passed);
    public IReadOnlyList<ChecklistItem> Failures => Items.Where(i => !i.Passed).ToList();
}

/// <summary>
/// سطر رصيد افتتاحي. سطور المخزون بتحتاج الصنف والمخزن والكمية كمان —
/// القيد لوحده من غير كمية بيسيب قيمة في الحساب ومخزن فاضي.
/// </summary>
public sealed record OpeningBalanceLine(string Kind, string Name, decimal Debit, decimal Credit, string? Reference,
    int? ItemId = null, int? WarehouseId = null, decimal Qty = 0m);

public sealed record OpeningBalancePreview(IReadOnlyList<JournalLineRequest> Lines, decimal DebitTotal,
    decimal CreditTotal, IReadOnlyList<string> Errors)
{
    public bool IsBalanced => Errors.Count == 0 && RoundingPolicy.Money(DebitTotal) == RoundingPolicy.Money(CreditTotal);
}

/// <summary>
/// إقفال الفترة والسنة: قائمة تحقق قبل الإقفال، إهلاك الشهر، قيد إقفال بيصفّر الإيرادات والمصروفات
/// في الأرباح المحتجزة، وسنة جديدة بفتراتها. وأرصدة افتتاحية بقيد واحد متوازن.
/// </summary>
public sealed class PeriodCloseService
{
    private readonly IAppDbContext _db;
    private readonly JournalPostingService _posting;
    private readonly FixedAssetService _assets;
    private readonly TaxReconciliationService _tax;
    private readonly InvoiceCostingService _costing;
    private readonly SettingsService _settings;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly InventoryService _inventory;
    private readonly SensitiveActionService? _sensitive;
    private readonly IBackupGuard? _backups;

    public PeriodCloseService(IAppDbContext db, JournalPostingService posting, FixedAssetService assets,
        TaxReconciliationService tax, InvoiceCostingService costing, SettingsService settings,
        IAuditWriter audit, ICurrentUser currentUser, IClock clock, InventoryService inventory,
        SensitiveActionService? sensitive = null, IBackupGuard? backups = null)
    {
        _sensitive = sensitive;
        _backups = backups;
        _inventory = inventory;
        _db = db;
        _posting = posting;
        _assets = assets;
        _tax = tax;
        _costing = costing;
        _settings = settings;
        _audit = audit;
        _currentUser = currentUser;
        _clock = clock;
    }

    // ===== ٤٩: قائمة التحقق قبل إقفال الشهر =====

    public async Task<PreCloseChecklist> ChecklistAsync(int periodId, CancellationToken cancellationToken = default)
    {
        var period = await _db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken);
        if (period is null) return new PreCloseChecklist(periodId, "—", Array.Empty<ChecklistItem>());

        var items = new List<ChecklistItem>();

        var unbalanced = await (
            from entry in _db.JournalEntries.AsNoTracking()
            where entry.IsPosted && entry.EntryDate >= period.StartDate && entry.EntryDate <= period.EndDate
            let debit = entry.Lines.Sum(l => l.Debit)
            let credit = entry.Lines.Sum(l => l.Credit)
            where debit != credit
            select entry.EntryNumber).Take(20).ToListAsync(cancellationToken);
        items.Add(new ChecklistItem("journal.unbalanced", "قيود غير متوازنة", unbalanced.Count == 0,
            unbalanced.Count == 0 ? "كل القيود متوازنة" : string.Join("، ", unbalanced)));

        var drafts = await _db.JournalEntries.AsNoTracking()
            .CountAsync(e => !e.IsPosted && e.EntryDate >= period.StartDate && e.EntryDate <= period.EndDate,
                cancellationToken);
        items.Add(new ChecklistItem("journal.drafts", "قيود مسودة لم تُعتمد", drafts == 0,
            drafts == 0 ? "مفيش مسودات" : $"{drafts} قيد مسودة محتاج اعتماد أو حذف"));

        // فاتورة ملغية مش محتاجة ترحيل، فمش المفروض تمنع إقفال الفترة.
        var unpostedInvoices = await _db.Invoices.ActiveInvoices().AsNoTracking()
            .CountAsync(i => i.JournalEntryId == null
                             && i.InvoiceDate >= period.StartDate && i.InvoiceDate <= period.EndDate,
                cancellationToken);
        items.Add(new ChecklistItem("invoice.unposted", "فواتير بلا ترحيل", unpostedInvoices == 0,
            unpostedInvoices == 0 ? "كل الفواتير مرحّلة" : $"{unpostedInvoices} فاتورة بلا قيد"));

        var negativeStock = await _db.StockBalances.AsNoTracking()
            .CountAsync(b => b.Qty < 0m, cancellationToken);
        items.Add(new ChecklistItem("stock.negative", "مخزون سالب", negativeStock == 0,
            negativeStock == 0 ? "مفيش أرصدة سالبة" : $"{negativeStock} رصيد مخزون سالب"));

        var negativeBoxes = await _db.CashBoxes.AsNoTracking().CountAsync(b => b.Balance < 0m, cancellationToken);
        items.Add(new ChecklistItem("cash.negative", "خزنة سالبة", negativeBoxes == 0,
            negativeBoxes == 0 ? "كل الخزائن موجبة" : $"{negativeBoxes} خزنة رصيدها سالب"));

        var month = period.StartDate.ToString("yyyy-MM");
        var activeAssets = await _db.FixedAssets.AsNoTracking()
            .CountAsync(a => a.Status == "active" && a.PurchaseDate <= period.EndDate, cancellationToken);
        var depreciated = await _db.DepreciationEntries.AsNoTracking()
            .CountAsync(e => e.Month == month, cancellationToken);
        var depreciationOk = activeAssets == 0 || depreciated > 0;
        items.Add(new ChecklistItem("assets.depreciation", "إهلاك الشهر", depreciationOk,
            activeAssets == 0 ? "مفيش أصول نشطة" :
            depreciationOk ? $"اترحّل إهلاك {depreciated} أصل" : "إهلاك الشهر ماترحّلش لسه"));

        var vat = await _tax.ReconcileAsync(period.StartDate, period.EndDate, cancellationToken);
        items.Add(new ChecklistItem("vat.reconciled", "ضريبة القيمة المضافة مطابقة", vat.IsClean,
            vat.IsClean ? "الضريبة مطابقة للدفاتر"
                : $"فرق مخرجات {(vat.OutputDifference).ToString("N2", CultureInfo.InvariantCulture)} ومدخلات {(vat.InputDifference).ToString("N2", CultureInfo.InvariantCulture)} في {vat.Differences.Count} مستند"));

        var missingCost = await _costing.MissingCostInvoicesAsync(period.StartDate, period.EndDate, cancellationToken);
        items.Add(new ChecklistItem("cogs.missing", "تكلفة مبيعات غير مرحّلة", missingCost.Count == 0,
            missingCost.Count == 0 ? "كل الفواتير ليها تكلفة" : $"{missingCost.Count} فاتورة بلا تكلفة مرحّلة"));

        return new PreCloseChecklist(period.Id, period.NameAr, items);
    }

    /// <summary>تشغيل الإهلاك الناقص لفترة — بيتنادى من الإقفال وبرضه متاح لوحده.</summary>
    public async Task<Result<decimal>> RunDepreciationAsync(int periodId, CancellationToken cancellationToken = default)
    {
        var period = await _db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken);
        if (period is null) return Result.Failure<decimal>(new Error("period.missing", "الفترة غير موجودة"));

        return await _assets.DepreciateMonthAsync(period.StartDate.ToString("yyyy-MM"), cancellationToken);
    }

    /// <summary>إقفال فترة بعد قائمة التحقق — ممنوع طول ما فيه بند فاشل.</summary>
    public async Task<Result<FiscalPeriod>> CloseGuardedAsync(int periodId, bool runDepreciation = true,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<FiscalPeriod>(new Error("period.permission", "إقفال الفترة للمدير أو المحاسب"));

        var period = await _db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == periodId, cancellationToken);
        if (period is null) return Result.Failure<FiscalPeriod>(new Error("period.missing", "الفترة غير موجودة"));
        if (period.Status != FiscalStatus.Open)
            return Result.Failure<FiscalPeriod>(new Error("period.alreadyClosed", "الفترة مغلقة بالفعل"));

        if (runDepreciation)
        {
            var depreciation = await RunDepreciationAsync(periodId, cancellationToken);
            if (depreciation.IsFailure) return Result.Failure<FiscalPeriod>(depreciation.Error);
        }

        var checklist = await ChecklistAsync(periodId, cancellationToken);
        if (!checklist.CanClose)
        {
            var failures = string.Join(" | ", checklist.Failures.Select(f => $"{f.Title}: {f.Detail}"));
            return Result.Failure<FiscalPeriod>(new Error("period.checklist",
                $"مش ممكن إقفال الفترة قبل تصليح البنود دي — {failures}"));
        }

        period.Status = FiscalStatus.Closed;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("period.close", nameof(FiscalPeriod), period.Id.ToString(),
            reason: $"إقفال {period.NameAr} بعد قائمة التحقق", cancellationToken: cancellationToken);
        return Result.Success(period);
    }

    // ===== ٣٠: إقفال السنة المالية =====

    /// <summary>
    /// إقفال سنة كاملة: كل الفترات تتقفل، قيد إقفال بيحوّل صافي الربح للأرباح المحتجزة،
    /// والسنة الجديدة بتتعمل بفتراتها. الأرصدة بتترحّل طبيعي لأن الحسابات مستمرة،
    /// فمفيش قيد افتتاحي مكرر بيضاعف الأرصدة.
    /// </summary>
    public async Task<Result<JournalEntry>> CloseYearAsync(int fiscalYearId, DateOnly closingDate,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Edit))
            return Result.Failure<JournalEntry>(new Error("year.permission", "إقفال السنة للمدير أو المحاسب"));

        var year = await _db.FiscalYears.Include(y => y.Periods)
            .FirstOrDefaultAsync(y => y.Id == fiscalYearId, cancellationToken);
        if (year is null) return Result.Failure<JournalEntry>(new Error("year.missing", "السنة المالية غير موجودة"));
        if (year.Status == FiscalStatus.Closed)
            return Result.Failure<JournalEntry>(new Error("year.closed", "السنة مقفلة بالفعل"));
        if (closingDate < year.EndDate)
            return Result.Failure<JournalEntry>(new Error("year.date", "تاريخ الإقفال لازم يكون في آخر السنة المالية أو بعده"));

        var openPeriods = year.Periods.Where(p => p.Status == FiscalStatus.Open).ToList();
        foreach (var period in openPeriods)
        {
            var checklist = await ChecklistAsync(period.Id, cancellationToken);
            if (!checklist.CanClose)
            {
                var failures = string.Join(" | ", checklist.Failures.Select(f => $"{f.Title}: {f.Detail}"));
                return Result.Failure<JournalEntry>(new Error("year.checklist",
                    $"فترة {period.NameAr} فيها بنود مفتوحة — {failures}"));
            }
        }

        // إقفال السنة عملية حساسة زي إقفال الفترة: تأكيد كلمة المرور + نسخة احتياطية حديثة.
        if (_sensitive is not null)
        {
            var gate = _sensitive.Require(SensitiveActionService.YearClose);
            if (gate.IsFailure) return Result.Failure<JournalEntry>(gate.Error);
        }

        if (_backups is not null && !await _backups.HasFreshBackupAsync(AccountingService.BackupGuardHours, cancellationToken))
        {
            var last = await _backups.LastSuccessAtAsync(cancellationToken);
            return Result.Failure<JournalEntry>(new Error("year.noBackup",
                last is null
                    ? "مفيش نسخة احتياطية ناجحة لسه — اعمل نسخة من شاشة الأدوات قبل إقفال السنة"
                    : $"آخر نسخة احتياطية كانت من أكتر من {AccountingService.BackupGuardHours} ساعة ({last:dd/MM/yyyy HH:mm}) — اعمل نسخة قبل الإقفال"));
        }

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);

        // صافي كل حساب إيراد/مصروف خلال السنة من القيود المرحّلة.
        var balances = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            join account in _db.Accounts on line.AccountId equals account.Id
            where entry.IsPosted && entry.EntryDate >= year.StartDate && entry.EntryDate <= year.EndDate
                  && (account.AccountType == "revenue" || account.AccountType == "expense")
            group new { line.Debit, line.Credit } by new { account.Id, account.Code, account.Name, account.AccountType }
            into g
            select new
            {
                g.Key.Id,
                g.Key.Code,
                g.Key.Name,
                g.Key.AccountType,
                Balance = g.Sum(x => x.Debit - x.Credit)
            }).ToListAsync(cancellationToken);

        var retainedId = await _posting.ResolveAccountIdAsync(AccountKeys.RetainedEarnings, cancellationToken);
        if (retainedId is null)
            return Result.Failure<JournalEntry>(new Error("year.mapping", "ربط حساب الأرباح المحتجزة غير مكتمل"));

        var lines = new List<JournalLineRequest>();
        foreach (var account in balances.Where(b => b.Balance != 0m))
        {
            var amount = Math.Abs(RoundingPolicy.Money(account.Balance));
            if (amount == 0m) continue;

            // إيراد رصيده دائن (سالب في معادلة مدين-دائن) → بنخصمه بالمدين، والمصروف بالعكس.
            if (account.Balance < 0m)
                lines.Add(new JournalLineRequest(account.Id, amount, 0m, null, $"إقفال {account.Name}"));
            else
                lines.Add(new JournalLineRequest(account.Id, 0m, amount, null, $"إقفال {account.Name}"));
        }

        if (lines.Count == 0)
        {
            foreach (var period in openPeriods) period.Status = FiscalStatus.Closed;
            year.Status = FiscalStatus.Closed;
            await EnsureNextYearAsync(year, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            await _audit.WriteAsync("year.close", nameof(FiscalYear), year.Id.ToString(),
                newValueJson: "profit=0", reason: "إقفال السنة المالية بدون قيد إقفال — مفيش إيرادات أو مصروفات",
                cancellationToken: cancellationToken);
            // الإقفال نجح فعلًا: السنة اتقفلت والسنة الجديدة اتفتحت. مفيش قيد إقفال لأن مفيش حركة،
            // وده مش فشل — اللي بيقرأ النتيجة لازم يشوف نجاح بقيمة فاضية بدل خطأ بيوهم إن السنة لسه مفتوحة.
            return Result.Success<JournalEntry>(null!);
        }

        var debit = lines.Sum(l => l.Debit);
        var credit = lines.Sum(l => l.Credit);
        var profit = RoundingPolicy.Money(debit - credit);
        if (profit >= 0m)
            lines.Add(new JournalLineRequest(retainedId.Value, 0m, profit, null, "صافي ربح السنة"));
        else
            lines.Add(new JournalLineRequest(retainedId.Value, -profit, 0m, null, "صافي خسارة السنة"));

        var posted = await _posting.PostAsync(new PostJournalRequest(closingDate, lines, "closing",
            $"قيد إقفال السنة المالية {year.YearCode}", nameof(FiscalYear), year.Id, "إقفال السنة المالية"),
            allowClosedPeriod: true,
            cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<JournalEntry>(posted.Error);
        }

        foreach (var period in year.Periods) period.Status = FiscalStatus.Closed;
        year.Status = FiscalStatus.Closed;
        await EnsureNextYearAsync(year, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _audit.WriteAsync("year.close", nameof(FiscalYear), year.Id.ToString(),
            newValueJson: $"profit={profit}", reason: "إقفال السنة المالية", cancellationToken: cancellationToken);
        return Result.Success(posted.Value);
    }

    /// <summary>
    /// إعادة فتح سنة مقفولة. عملية مالهاش رجوع، فشروطها: صلاحية مدير، نسخة احتياطية جديدة إجبارية
    /// (لو النسخة فشلت العملية تتوقف)، قيد عكسي لكل قيد إقفال (مش حذف)، سبب مكتوب، وسجل تدقيق
    /// بالأرقام قبل وبعد. الفترات بتفضل مقفولة زي ما هي — اللي محتاج يفتح شهر يفتحه بعد كده لوحده.
    /// </summary>
    public async Task<Result<IReadOnlyList<JournalEntry>>> ReopenYearAsync(int fiscalYearId, string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<IReadOnlyList<JournalEntry>>(new Error("year.reason", "سبب إعادة فتح السنة المالية مطلوب"));

        if (!_currentUser.HasPermission(Modules.Settings, PermissionAction.Edit))
            return Result.Failure<IReadOnlyList<JournalEntry>>(new Error("year.permission",
                "إعادة فتح سنة مقفولة صلاحية مدير فقط"));

        if (_sensitive is not null)
        {
            var gate = _sensitive.Require(SensitiveActionService.YearClose);
            if (gate.IsFailure) return Result.Failure<IReadOnlyList<JournalEntry>>(gate.Error);
        }

        var year = await _db.FiscalYears.FirstOrDefaultAsync(y => y.Id == fiscalYearId, cancellationToken);
        if (year is null)
            return Result.Failure<IReadOnlyList<JournalEntry>>(new Error("year.missing", "السنة المالية غير موجودة"));
        if (!string.Equals(year.Status, FiscalStatus.Closed, StringComparison.OrdinalIgnoreCase))
            return Result.Failure<IReadOnlyList<JournalEntry>>(new Error("year.open",
                $"السنة المالية {year.YearCode} مش مقفولة — مفيش إقفال تتراجع عنه"));

        // النسخة الإجبارية: فحص «فيه نسخة حديثة» مش كفاية، لازم نسخة جديدة دلوقتي.
        if (_backups is null)
            return Result.Failure<IReadOnlyList<JournalEntry>>(new Error("year.backup",
                "إعادة فتح سنة مقفولة محتاجة نسخة احتياطية إجبارية — خدمة النسخ غير متاحة"));
        var backup = await _backups.CreateAsync("pre-year-reopen", cancellationToken);
        if (backup.IsFailure)
            return Result.Failure<IReadOnlyList<JournalEntry>>(new Error("year.backup",
                $"النسخة الاحتياطية فشلت — إعادة فتح السنة اتوقفت: {backup.Error.Message}"));

        var retainedId = await _posting.ResolveAccountIdAsync(AccountKeys.RetainedEarnings, cancellationToken);
        var retainedBefore = retainedId is null
            ? 0m
            : await _db.Accounts.Where(a => a.Id == retainedId.Value).Select(a => a.Balance)
                .FirstOrDefaultAsync(cancellationToken);

        var closings = await _db.JournalEntries.AsNoTracking()
            .Where(e => e.JournalType == "closing"
                        && e.ReferenceType == nameof(FiscalYear) && e.ReferenceId == year.Id)
            .OrderBy(e => e.Id)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var reversals = new List<JournalEntry>();
        foreach (var closingId in closings)
        {
            var alreadyReversed = await _db.JournalEntries
                .AnyAsync(e => e.ReversedEntryId == closingId, cancellationToken);
            if (alreadyReversed) continue;

            var reversed = await _posting.ReverseInClosedPeriodAsync(closingId, year.EndDate,
                $"إعادة فتح السنة المالية {year.YearCode}: {reason}", cancellationToken);
            if (reversed.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<IReadOnlyList<JournalEntry>>(new Error("year.reversal",
                    $"قيد الإقفال {closingId} مش اتلغى: {reversed.Error.Message}"));
            }
            reversals.Add(reversed.Value);
        }

        var previousStatus = year.Status;
        year.Status = FiscalStatus.Open;
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var retainedAfter = retainedId is null
            ? 0m
            : await _db.Accounts.AsNoTracking().Where(a => a.Id == retainedId.Value).Select(a => a.Balance)
                .FirstOrDefaultAsync(cancellationToken);

        await _audit.WriteAsync("year.reopen", nameof(FiscalYear), year.Id.ToString(),
            oldValueJson: $"status={previousStatus}; closingEntries={closings.Count}; retainedEarnings={retainedBefore}",
            newValueJson: $"status={year.Status}; reversedEntries={reversals.Count}; retainedEarnings={retainedAfter}; " +
                          $"backup={backup.Value}; by={_currentUser.UserName}",
            reason: reason, cancellationToken: cancellationToken);

        return Result.Success<IReadOnlyList<JournalEntry>>(reversals);
    }

    private async Task EnsureNextYearAsync(FiscalYear year, CancellationToken cancellationToken)
    {
        var nextCode = year.YearCode + 1;
        if (await _db.FiscalYears.AnyAsync(y => y.YearCode == nextCode, cancellationToken)) return;

        var next = new FiscalYear
        {
            YearCode = nextCode,
            StartDate = year.EndDate.AddDays(1),
            EndDate = year.EndDate.AddDays(1).AddYears(1).AddDays(-1),
            Status = FiscalStatus.Open
        };

        for (var month = 0; month < 12; month++)
        {
            var start = next.StartDate.AddMonths(month);
            next.Periods.Add(new FiscalPeriod
            {
                PeriodNo = month + 1,
                NameAr = start.ToString("MMMM", new System.Globalization.CultureInfo("ar-EG")),
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                Status = FiscalStatus.Open
            });
        }

        _db.FiscalYears.Add(next);
        await Task.CompletedTask;
    }

    /// <summary>أرصدة أول السنة الجديدة (أصول/التزامات/حقوق ملكية) — للمراجعة، مش قيد مكرر.</summary>
    public async Task<List<(string Code, string Name, decimal Balance)>> OpeningBalancesAsync(int fiscalYearId,
        CancellationToken cancellationToken = default)
    {
        var year = await _db.FiscalYears.AsNoTracking()
            .FirstOrDefaultAsync(y => y.Id == fiscalYearId, cancellationToken);
        if (year is null) return new List<(string, string, decimal)>();

        var rows = await (
            from line in _db.JournalLines
            join entry in _db.JournalEntries on line.JournalEntryId equals entry.Id
            join account in _db.Accounts on line.AccountId equals account.Id
            where entry.IsPosted && entry.EntryDate <= year.EndDate
                  && (account.AccountType == "asset" || account.AccountType == "liability" || account.AccountType == "equity")
            group new { line.Debit, line.Credit } by new { account.Code, account.Name } into g
            select new { g.Key.Code, g.Key.Name, Balance = g.Sum(x => x.Debit - x.Credit) }
        ).ToListAsync(cancellationToken);

        return rows.Where(r => r.Balance != 0m)
            .OrderBy(r => r.Code)
            .Select(r => (r.Code, r.Name, RoundingPolicy.Money(r.Balance)))
            .ToList();
    }

    // ===== ٣٢: أرصدة افتتاحية بقيد واحد =====

    /// <summary>
    /// معاينة الأرصدة الافتتاحية: عملاء وموردين ومخزون وخزائن وبنوك في قيد واحد.
    /// القيد لازم يتوازن — مفيش ترحيل ولا أي مبلغ تسوية تلقائي.
    /// </summary>
    public async Task<OpeningBalancePreview> PreviewOpeningAsync(IReadOnlyList<OpeningBalanceLine> lines,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<string>();
        var journalLines = new List<JournalLineRequest>();

        int? arId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable, cancellationToken);
        int? apId = await _posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable, cancellationToken);
        int? inventoryId = await _posting.ResolveAccountIdAsync(AccountKeys.Inventory, cancellationToken);
        int? cashId = await _posting.ResolveAccountIdAsync(AccountKeys.Cash, cancellationToken);
        int? bankId = await _posting.ResolveAccountIdAsync(AccountKeys.Bank, cancellationToken);

        foreach (var line in lines)
        {
            int? accountId = line.Kind.ToLowerInvariant() switch
            {
                "customer" => arId,
                "supplier" => apId,
                "stock" => inventoryId,
                "cash" => cashId,
                "bank" => bankId,
                _ => null
            };

            if (accountId is null)
            {
                errors.Add($"نوع رصيد غير معروف: {line.Kind}");
                continue;
            }

            if (line.Debit < 0m || line.Credit < 0m)
            {
                errors.Add($"{line.Name}: المبلغ لا يكون سالبًا");
                continue;
            }

            if (line.Debit == 0m && line.Credit == 0m)
            {
                errors.Add($"{line.Name}: المبلغ صفر");
                continue;
            }

            // سطر مخزون لازم يحدد الصنف والمخزن والكمية، وإلا القيد هيتعمل والمخزن يفضل فاضي.
            if (line.Kind.Equals("stock", StringComparison.OrdinalIgnoreCase))
            {
                if (line.ItemId is not > 0 || line.WarehouseId is not > 0)
                {
                    errors.Add($"{line.Name}: سطر المخزون لازم يحدد الصنف والمخزن");
                    continue;
                }

                if (line.Qty <= 0m)
                {
                    errors.Add($"{line.Name}: كمية المخزون لازم تكون أكبر من صفر");
                    continue;
                }
            }

            journalLines.Add(new JournalLineRequest(accountId.Value, RoundingPolicy.Money(line.Debit),
                RoundingPolicy.Money(line.Credit), null, $"{line.Kind}: {line.Name}"));
        }

        var debit = RoundingPolicy.Money(journalLines.Sum(l => l.Debit));
        var credit = RoundingPolicy.Money(journalLines.Sum(l => l.Credit));
        if (journalLines.Count > 0 && debit != credit)
            errors.Add($"القيد غير متوازن: مدين {(debit).ToString("N2", CultureInfo.InvariantCulture)} مقابل دائن {(credit).ToString("N2", CultureInfo.InvariantCulture)}");

        return new OpeningBalancePreview(journalLines, debit, credit, errors);
    }

    /// <summary>
    /// هل فيه قيد أرصدة افتتاحية مرحّل بالفعل؟ (بيستخدم في الشاشة وفي الحارس).
    /// الفحص مش على نوع القيد بس: قاعدة قديمة ممكن يكون فيها الافتتاحي مسجّل بنوع «manual»،
    /// فبندوّر كمان على المرجع وسبب القيد — أي واحد فيهم بيمنع ترحيل افتتاحي تاني.
    /// </summary>
    public async Task<string?> PostedOpeningEntryAsync(CancellationToken cancellationToken = default) =>
        await _db.JournalEntries.AsNoTracking()
            .Where(e => e.IsPosted && (
                e.JournalType == "opening" ||
                e.ReferenceType == "OpeningBalance" ||
                (e.Description != null && e.Description.Contains("افتتاحي")) ||
                (e.Reason != null && e.Reason.Contains("افتتاحي"))))
            .OrderBy(e => e.Id)
            .Select(e => e.EntryNumber)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Result<JournalEntry>> PostOpeningAsync(DateOnly date,
        IReadOnlyList<OpeningBalanceLine> lines, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Accounting, PermissionAction.Create))
            return Result.Failure<JournalEntry>(new Error("opening.permission", "لا تملك صلاحية ترحيل أرصدة افتتاحية"));

        // الأرصدة الافتتاحية بتترحّل مرة واحدة في عمر الشركة: ترحيل تاني بيدخّل كميات في فترة
        // ممكن تكون اتقفلت، وبيخلي المخزون والدفاتر يختلفوا. التصحيح بعد كده بتسوية مخزون أو قيد يدوي.
        var existingOpening = await PostedOpeningEntryAsync(cancellationToken);
        if (existingOpening is not null)
        {
            return Result.Failure<JournalEntry>(new Error("opening.alreadyPosted",
                $"فيه قيد أرصدة افتتاحية مرحّل بالفعل ({existingOpening}) — الأرصدة الافتتاحية بتترحّل مرة واحدة. " +
                "أي تصحيح بعد كده بتسوية مخزون أو قيد يدوي."));
        }

        var preview = await PreviewOpeningAsync(lines, cancellationToken);
        if (!preview.IsBalanced)
            return Result.Failure<JournalEntry>(new Error("opening.unbalanced",
                string.Join(" | ", preview.Errors.Count > 0 ? preview.Errors : new[] { "القيد غير متوازن" })));

        await using var transaction = await _db.BeginTransactionAsync(cancellationToken);
        var posted = await _posting.PostAsync(new PostJournalRequest(date, preview.Lines, "opening",
            "أرصدة افتتاحية", Reason: "ترحيل أرصدة افتتاحية"), cancellationToken);
        if (posted.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<JournalEntry>(posted.Error);
        }

        // أرصدة المخزون الافتتاحية بتترحّل في نفس الترانزاكشن: قيد المخزون وكمية الصنف لازم يتحركوا مع بعض،
        // وإلا الحساب يقول قيمة والمخزن يقول صفر.
        var stockLines = lines
            .Where(l => l.Kind.Equals("stock", StringComparison.OrdinalIgnoreCase) &&
                        l.ItemId is > 0 && l.WarehouseId is > 0 && l.Qty > 0m)
            .Select(l => new OpeningStockLine(l.ItemId!.Value, l.WarehouseId!.Value, l.Qty,
                l.Qty > 0m ? l.Debit / l.Qty : 0m))
            .ToList();

        if (stockLines.Count > 0)
        {
            var stock = await _inventory.PostOpeningStockAsync(date, stockLines, cancellationToken,
                insideExistingTransaction: true);
            if (stock.IsFailure)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<JournalEntry>(stock.Error);
            }

            // القيد لازم يساوي قيمة الكميات بالظبط — فرق يعني مخزون اتحرك بقيمة غير اللي في الدفاتر.
            var journalStockValue = RoundingPolicy.Money(lines
                .Where(l => l.Kind.Equals("stock", StringComparison.OrdinalIgnoreCase))
                .Sum(l => l.Debit));
            if (journalStockValue != stock.Value)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<JournalEntry>(new Error("opening.stockMismatch",
                    $"قيمة سطور المخزون في القيد {(journalStockValue).ToString("N2", CultureInfo.InvariantCulture)} ومجموع الكميات × التكلفة {(stock.Value).ToString("N2", CultureInfo.InvariantCulture)} — " +
                    "الفرق لازم يتصلّح قبل الترحيل"));
            }
        }

        await transaction.CommitAsync(cancellationToken);
        await _audit.WriteAsync("opening.post", nameof(JournalEntry), posted.Value.Id.ToString(),
            newValueJson: $"debit={preview.DebitTotal}", reason: "أرصدة افتتاحية", cancellationToken: cancellationToken);
        return Result.Success(posted.Value);
    }
}
