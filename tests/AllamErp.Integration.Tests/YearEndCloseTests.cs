using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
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
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// دورة سنة مالية كاملة: حركات على مدار السنة → إقفال السنة → فتح السنة الجديدة.
/// كل بند مطلوب له فحص صريح برقم، ولو الفحص فشل الرسالة بتقول الفرق.
/// </summary>
public sealed class YearEndCloseTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-year-close-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public YearEndCloseTests(ITestOutputHelper output)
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
            // ملف مؤقت — بيتشال مع إعادة التشغيل لو اتمسك لحظة
        }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    [Fact]
    public async Task A_full_year_closes_and_the_new_year_starts_with_the_same_balance_sheet()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        // التيست بيملا ١٢ شهر حركة وبعدين يقفل السنة. أول يناير مفيش شهر عدّى، فاللوب تحت
        // بيخرج فورًا (تاريخ ١٥/١ أكبر من النهاردة) → صفر حركة → مفيش قيد إقفال → FirstAsync
        // على القيد بترمي «Sequence contains no elements». فبنقفل **السنة اللي فاتت** (سنة كاملة).
        // يناير كله بيقفل السنة اللي فاتت: أي يوم قبل ١٥ يناير، أول شهر في السنة الحالية
        // لسه مجاش، فالحركة بتطلع صفر والإقفال بيرجع نجاح من غير قيد. الحارس القديم
        // (Today.Day == 1) كان بيغطي أول يناير بس، فالتست كان بيفشل من ٢ لـ١٤ يناير كل سنة.
        var closeYear = Today.Month == 1 ? Today.Year - 1 : Today.Year;
        var year = await Db.FiscalYears.Include(y => y.Periods).FirstAsync(y => y.YearCode == closeYear);
        var posting = Service<JournalPostingService>();
        var sales = Service<SalesService>();
        var statements = Service<FinancialStatementsService>();
        var reports = Service<FinancialReportsService>();

        // عميل لكل شهر: عميل واحد بفاتورة متأخرة بيوقف البيع بسبب حد التحصيل
        var customers = Enumerable.Range(1, 12)
            .Select(i => new Customer { Code = $"C-Y{i:00}", Name = $"عميل إقفال {i}", CreatedAt = DateTime.UtcNow })
            .ToList();
        Db.Customers.AddRange(customers);
        await Db.SaveChangesAsync();

        // ١) حركة على مدار السنة: فواتير بيع في ١٢ شهر + مصروفات مدفوعة من الخزنة
        var revenueAccount = await posting.ResolveAccountIdAsync(AccountKeys.SalesRevenue);
        var cashAccount = await posting.ResolveAccountIdAsync(AccountKeys.Cash);
        var expenseAccount = await posting.ResolveAccountIdAsync(AccountKeys.OperatingExpenses);
        revenueAccount.Should().NotBeNull();
        cashAccount.Should().NotBeNull();
        expenseAccount.Should().NotBeNull();

        decimal salesTotal = 0m;
        for (var month = 1; month <= 12; month++)
        {
            var date = new DateOnly(year.YearCode, month, 15);
            if (date > Today) break;
            var invoice = await sales.CreateInvoiceAsync(new InvoiceRequest(customers[month - 1].Id, date, null,
                new[] { new SalesLineRequest(1, null, "خدمة", 1m, 1000m, 0m, 14m) },
                DiscountKind.None, 0m, 0m, null));
            invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);
            salesTotal += 1000m;

            var expense = await posting.PostAsync(new PostJournalRequest(date.AddDays(1),
                new[]
                {
                    new JournalLineRequest(expenseAccount!.Value, 300m, 0m, null, "مصروف تشغيل"),
                    new JournalLineRequest(cashAccount!.Value, 0m, 300m, null, "دفع مصروف")
                },
                "manual", "مصروف شهري", null, null, "مصروف تشغيل شهري"));
            expense.IsSuccess.Should().BeTrue(expense.IsFailure ? expense.Error.Message : string.Empty);
        }

        // تشخيص: القيود موجودة فعلًا قبل الإقفال؟ (سطر قياس، مش تغيير سلوك)
        _output.WriteLine($"DIAG year={year.YearCode} start={year.StartDate} end={year.EndDate} " +
                          $"invoices={Db.Invoices.Count()} entries={Db.JournalEntries.Count()} " +
                          $"posted={Db.JournalEntries.Count(e => e.IsPosted)} lines={Db.JournalLines.Count()} " +
                          $"linesInYear={Db.JournalLines.Count(l => l.JournalEntry!.EntryDate >= year.StartDate && l.JournalEntry.EntryDate <= year.EndDate)} " +
                          $"postedInYear={Db.JournalLines.Count(l => l.JournalEntry!.IsPosted && l.JournalEntry.EntryDate >= year.StartDate && l.JournalEntry.EntryDate <= year.EndDate)}");

        var yearEnd = year.EndDate;
        var nextYearStart = yearEnd.AddDays(1);

        // ٢) صورة الميزانية قبل الإقفال (نهاية السنة)
        var beforeClose = await statements.BalanceSheetAsync(yearEnd);
        var trialBefore = await reports.TrialBalanceAsync(year.StartDate, yearEnd);
        var revenueBefore = trialBefore.Lines.Where(l => l.AccountType == "revenue").Sum(l => l.Closing);
        var expenseBefore = trialBefore.Lines.Where(l => l.AccountType == "expense").Sum(l => l.Closing);
        var netProfit = -revenueBefore - expenseBefore;
        _output.WriteLine($"قبل الإقفال: إيراد={revenueBefore} مصروف={expenseBefore} صافي={netProfit} " +
                          $"أصول={beforeClose.TotalAssets} خصوم+ملكية={beforeClose.TotalLiabilitiesAndEquity}");

        var retained = await Db.Accounts.AsNoTracking().FirstAsync(a => a.Code == "3120");
        var retainedBefore = retained.Balance;

        // ٣) إقفال السنة (محتاج نسخة احتياطية حديثة + تأكيد كلمة المرور زي الإنتاج)
        Db.BackupLogs.Add(new BackupLog
        {
            FilePath = "year-close-test.db", TriggerType = "manual", IntegrityOk = true, At = Service<IClock>().UtcNow
        });
        await Db.SaveChangesAsync();
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.YearClose, 1, Service<IClock>().UtcNow);

        var closed = await Service<PeriodCloseService>().CloseYearAsync(year.Id, yearEnd);
        closed.IsSuccess.Should().BeTrue(closed.IsFailure ? closed.Error.Message : string.Empty);

        // ٤) صافي الربح اترحّل للأرباح المحتجزة
        var retainedAfter = await Db.Accounts.AsNoTracking().FirstAsync(a => a.Code == "3120");
        // العرف في النظام: مدين موجب / دائن سالب، فالأرباح المحتجزة بتزيد بمقدار سالب
        (retainedBefore - retainedAfter.Balance).Should().Be(netProfit,
            "قيد الإقفال لازم يحوّل صافي الربح كامل للأرباح المحتجزة");

        // قيد الإقفال نفسه: كل حساب إيراد/مصروف بيتقفل، والأرباح المحتجزة بالصافي، والقيد متوازن
        var closingEntry = await Db.JournalEntries.AsNoTracking()
            .Include(e => e.Lines)
            .Where(e => e.JournalType == "closing")
            .OrderByDescending(e => e.Id)
            .FirstAsync();
        closingEntry.Lines.Sum(l => l.Debit).Should().Be(closingEntry.Lines.Sum(l => l.Credit),
            "قيد الإقفال لازم يكون متوازن");
        closingEntry.Lines.Should().Contain(l => l.AccountId == retained!.Id && l.Credit == netProfit,
            "الأرباح المحتجزة بتتقفل دائن بصافي الربح في قيد واحد");
        _output.WriteLine($"الأرباح المحتجزة: قبل={retainedBefore} بعد={retainedAfter.Balance} صافي={netProfit}");

        // ٥) الإيراد والمصروف صفروا في بداية السنة الجديدة
        var trialAfter = await reports.TrialBalanceAsync(nextYearStart, nextYearStart.AddYears(1).AddDays(-1));
        var revenueAfter = trialAfter.Lines.Where(l => l.AccountType == "revenue").Sum(l => l.Closing);
        var expenseAfter = trialAfter.Lines.Where(l => l.AccountType == "expense").Sum(l => l.Closing);
        revenueAfter.Should().Be(0m, "حسابات الإيراد لازم تبدأ السنة الجديدة بصفر");
        expenseAfter.Should().Be(0m, "حسابات المصروف لازم تبدأ السنة الجديدة بصفر");
        _output.WriteLine($"بداية السنة الجديدة: إيراد={revenueAfter} مصروف={expenseAfter}");

        // ٦) الميزانية في بداية السنة الجديدة = نهاية القديمة
        var afterClose = await statements.BalanceSheetAsync(nextYearStart);
        afterClose.TotalAssets.Should().Be(beforeClose.TotalAssets, "الأصول في بداية السنة الجديدة = نهاية القديمة");
        afterClose.TotalLiabilitiesAndEquity.Should().Be(beforeClose.TotalLiabilitiesAndEquity,
            "الخصوم + حقوق الملكية في بداية السنة الجديدة = نهاية القديمة");
        afterClose.IsBalanced.Should().BeTrue("الميزانية لازم تفضل متوازنة بعد الإقفال");
        _output.WriteLine($"الميزانية: قبل أصول={beforeClose.TotalAssets} / بعد أصول={afterClose.TotalAssets} " +
                          $"متوازنة={afterClose.IsBalanced}");

        // ٧) مفيش قيد جديد في سنة مقفولة
        var lateEntry = await posting.PostAsync(new PostJournalRequest(yearEnd.AddDays(-10),
            new[]
            {
                new JournalLineRequest(expenseAccount!.Value, 50m, 0m, null, "قيد متأخر"),
                new JournalLineRequest(cashAccount!.Value, 0m, 50m, null, "دفع متأخر")
            },
            "manual", "قيد بعد الإقفال", null, null, "اختبار منع الترحيل في سنة مقفولة"));
        lateEntry.IsFailure.Should().BeTrue("الترحيل في سنة مقفولة لازم يترفض");
        _output.WriteLine($"قيد في سنة مقفولة: {lateEntry.Error.Code} — {lateEntry.Error.Message}");
        lateEntry.Error.Message.Should().NotBeNullOrWhiteSpace();

        // ٨) الإقفال التاني مش بيكرر القيود
        var closingEntriesBefore = await Db.JournalEntries.CountAsync(e => e.JournalType == "closing");
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.YearClose, 1, Service<IClock>().UtcNow);
        var secondClose = await Service<PeriodCloseService>().CloseYearAsync(year.Id, yearEnd);
        var closingEntriesAfter = await Db.JournalEntries.CountAsync(e => e.JournalType == "closing");
        secondClose.IsFailure.Should().BeTrue("إقفال سنة مقفولة لازم يترفض");
        closingEntriesAfter.Should().Be(closingEntriesBefore, "الإقفال التاني ممنوع يضيف قيد إقفال تاني");
        _output.WriteLine($"إقفال تاني: {secondClose.Error.Code} — قيود الإقفال {closingEntriesBefore} → {closingEntriesAfter}");

        // ٩) السنة الجديدة موجودة وفتراتها مفتوحة
        var nextYear = await Db.FiscalYears.Include(y => y.Periods).FirstOrDefaultAsync(y => y.YearCode == year.YearCode + 1);
        nextYear.Should().NotBeNull("لازم تتفتح السنة الجديدة");
        nextYear!.Periods.Should().OnlyContain(p => p.Status == FiscalStatus.Open);
        (await Db.FiscalPeriods.Where(p => p.FiscalYearId == year.Id).ToListAsync())
            .Should().OnlyContain(p => p.Status == FiscalStatus.Closed, "كل فترات السنة المقفولة بتتقفل");
    }

    [Fact]
    public async Task Reopening_a_period_inside_a_closed_year_is_refused()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var year = await Db.FiscalYears.Include(y => y.Periods).FirstAsync(y => y.YearCode == Today.Year);
        await PostExpenseAsync(year.StartDate.AddMonths(1), 100m);
        await CloseYearAsync(year);

        var periodId = await Db.FiscalPeriods.Where(p => p.FiscalYearId == year.Id)
            .OrderBy(p => p.StartDate).Select(p => p.Id).FirstAsync();
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.PeriodClose, 1, Service<IClock>().UtcNow);
        var reopen = await Service<AccountingService>().ReopenPeriodAsync(periodId, "محاولة فتح فترة في سنة مقفولة");

        reopen.IsFailure.Should().BeTrue("فتح فترة جوه سنة مقفولة بيسمح بترحيل في سنة مقفولة من غير عكس قيد الإقفال");
        reopen.Error.Code.Should().Be("period.yearClosed");
        (await Db.FiscalYears.AsNoTracking().FirstAsync(y => y.Id == year.Id)).Status.Should().Be(FiscalStatus.Closed);
        (await Db.FiscalPeriods.AsNoTracking().FirstAsync(p => p.Id == periodId)).Status.Should().Be(FiscalStatus.Closed);
        (await Db.JournalEntries.CountAsync(e => e.JournalType == "closing")).Should().Be(1);
        _output.WriteLine($"فتح فترة في سنة مقفولة: {reopen.Error.Code} — {reopen.Error.Message}");
    }

    [Fact]
    public async Task Closing_a_year_without_movement_succeeds_and_still_opens_the_next_year()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var year = await Db.FiscalYears.Include(y => y.Periods).FirstAsync(y => y.YearCode == Today.Year);
        Db.BackupLogs.Add(new BackupLog
        {
            FilePath = "year-close-test.db", TriggerType = "manual", IntegrityOk = true, At = Service<IClock>().UtcNow
        });
        await Db.SaveChangesAsync();
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.YearClose, 1, Service<IClock>().UtcNow);

        var closed = await Service<PeriodCloseService>().CloseYearAsync(year.Id, year.EndDate);

        closed.IsSuccess.Should().BeTrue("الإقفال بدون حركة بينجح: السنة بتتقفل والسنة الجديدة بتتفتح، بس من غير قيد إقفال");
        closed.Value.Should().BeNull("مفيش قيد إقفال في سنة مفيهاش إيراد ولا مصروف");
        (await Db.FiscalYears.AsNoTracking().FirstAsync(y => y.Id == year.Id)).Status.Should().Be(FiscalStatus.Closed);
        (await Db.JournalEntries.CountAsync(e => e.JournalType == "closing")).Should().Be(0);
        var nextYear = await Db.FiscalYears.Include(y => y.Periods).FirstOrDefaultAsync(y => y.YearCode == year.YearCode + 1);
        nextYear.Should().NotBeNull("السنة الجديدة لازم تتفتح حتى لو السنة القديمة مفيهاش حركة");
        nextYear!.Periods.Should().OnlyContain(p => p.Status == FiscalStatus.Open);
        _output.WriteLine("إقفال بدون حركة: نجاح، 0 قيد إقفال، السنة الجديدة اتفتحت");
    }

    [Fact]
    public async Task No_posting_path_accepts_an_entry_in_a_closed_year()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var year = await Db.FiscalYears.Include(y => y.Periods).FirstAsync(y => y.YearCode == Today.Year);
        await PostExpenseAsync(year.StartDate.AddMonths(1), 100m);
        await CloseYearAsync(year);

        var closedDay = year.StartDate.AddMonths(6);
        var posting = Service<JournalPostingService>();
        var cash = (await posting.ResolveAccountIdAsync(AccountKeys.Cash))!.Value;
        var expense = (await posting.ResolveAccountIdAsync(AccountKeys.OperatingExpenses))!.Value;

        // ١) قيد يدوي مباشر
        var direct = await posting.PostAsync(new PostJournalRequest(closedDay,
            new[]
            {
                new JournalLineRequest(expense, 10m, 0m, null, "مصروف"),
                new JournalLineRequest(cash, 0m, 10m, null, "دفع")
            }, "manual", "قيد في سنة مقفولة", null, null, "اختبار"));
        direct.IsFailure.Should().BeTrue("الترحيل المباشر في سنة مقفولة لازم يترفض");
        direct.Error.Code.Should().Be("journal.periodClosed");
        _output.WriteLine($"مسار القيد المباشر: {direct.Error.Code}");

        // ٢) مسودة قيد يدوي + اعتمادها
        var manual = Service<ManualJournalService>();
        var draft = await manual.CreateDraftAsync(closedDay, new[]
        {
            new JournalLineRequest(expense, 20m, 0m, null, "مصروف"),
            new JournalLineRequest(cash, 0m, 20m, null, "دفع")
        }, "مسودة في سنة مقفولة");
        if (draft.IsSuccess)
        {
            var approved = await manual.ApproveAsync(draft.Value.Id);
            approved.IsFailure.Should().BeTrue("اعتماد مسودة في سنة مقفولة لازم يترفض");
            _output.WriteLine($"مسار القيد اليدوي: {approved.Error.Code}");
        }
        else
        {
            _output.WriteLine($"مسار القيد اليدوي: المسودة نفسها اترفضت ({draft.Error.Code})");
        }

        // ٣) فاتورة بيع بتاريخ في السنة المقفولة
        var customer = new Customer { Code = "C-CLOSED", Name = "عميل سنة مقفولة", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();
        var invoice = await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customer.Id, closedDay, null,
            new[] { new SalesLineRequest(1, null, "خدمة", 1m, 500m, 0m, 14m) },
            DiscountKind.None, 0m, 0m, null));
        invoice.IsFailure.Should().BeTrue("فاتورة بتاريخ في سنة مقفولة لازم تترفض");
        _output.WriteLine($"مسار فاتورة البيع: {invoice.Error.Code} — {invoice.Error.Message}");

        // ٤) مصروف بتاريخ في السنة المقفولة
        var expenseResult = await Service<ExpenseService>().CreateAsync(new ExpenseRequest(
            "مصروف سنة مقفولة", "تشغيل", 30m, "none", null, null, closedDay, null, null));
        expenseResult.IsFailure.Should().BeTrue("مصروف بتاريخ في سنة مقفولة لازم يترفض");
        _output.WriteLine($"مسار المصروف: {expenseResult.Error.Code} — {expenseResult.Error.Message}");

        // ومفيش أي قيد اتسجل بعد الإقفال
        (await Db.JournalEntries.CountAsync(e => e.EntryDate == closedDay && e.JournalType != "closing")).Should().Be(0);
    }

    [Fact]
    public async Task Reopening_a_closed_year_reverses_the_closing_entry_and_the_year_closes_again_cleanly()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var year = await Db.FiscalYears.Include(y => y.Periods).FirstAsync(y => y.YearCode == Today.Year);
        await PostExpenseAsync(year.StartDate.AddMonths(1), 400m);
        await CloseYearAsync(year);

        var retainedId = (await Service<JournalPostingService>().ResolveAccountIdAsync(AccountKeys.RetainedEarnings))!.Value;
        var retainedAfterClose = (await Db.Accounts.AsNoTracking().FirstAsync(a => a.Id == retainedId)).Balance;
        retainedAfterClose.Should().Be(400m, "صافي الخسارة ٤٠٠ بتترحّل مدين على الأرباح المحتجزة");
        (await Db.JournalEntries.CountAsync(e => e.JournalType == "closing")).Should().Be(1);

        // إعادة فتح السنة: سبب إلزامي + تأكيد كلمة المرور + نسخة احتياطية إجبارية
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.YearClose, 1, Service<IClock>().UtcNow);
        var reopen = await Service<PeriodCloseService>().ReopenYearAsync(year.Id, "غلطة إقفال: مصروف اتمسح من الشهر");
        reopen.IsSuccess.Should().BeTrue(reopen.IsFailure ? reopen.Error.Message : string.Empty);
        reopen.Value.Should().HaveCount(1, "قيد إقفال واحد بيتعكس بقيد عكسي واحد");
        reopen.Value[0].JournalType.Should().Be("reversal");
        reopen.Value[0].ReversedEntryId.Should().NotBeNull("القيد العكسي مربوط بقيد الإقفال الأصلي");

        var retainedAfterReopen = (await Db.Accounts.AsNoTracking().FirstAsync(a => a.Id == retainedId)).Balance;
        retainedAfterReopen.Should().Be(0m, "الأرباح المحتجزة رجعت لحالتها قبل الإقفال");
        (await Db.FiscalYears.AsNoTracking().FirstAsync(y => y.Id == year.Id)).Status.Should().Be(FiscalStatus.Open);
        (await Db.FiscalPeriods.AsNoTracking().Where(p => p.FiscalYearId == year.Id).ToListAsync())
            .Should().OnlyContain(p => p.Status == FiscalStatus.Closed, "الفترات بتفضل زي ما هي — مش بتتفتح كلها");

        // القيد العكسي اترحّل في السنة المقفولة نفسها، والفترة لسه مقفولة
        reopen.Value[0].EntryDate.Should().Be(year.EndDate);

        // نفتح الشهر اللي محتاجينه بس، ونرحّل قيد جديد في نفس السنة
        var postingDate = year.StartDate.AddMonths(1).AddDays(2);
        var periodId = await Db.FiscalPeriods
            .Where(p => p.FiscalYearId == year.Id && p.StartDate <= postingDate && p.EndDate >= postingDate)
            .Select(p => p.Id).FirstAsync();
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.PeriodClose, 1, Service<IClock>().UtcNow);
        var periodReopen = await Service<AccountingService>().ReopenPeriodAsync(periodId, "ترحيل مصروف فايت");
        periodReopen.IsSuccess.Should().BeTrue(periodReopen.IsFailure ? periodReopen.Error.Message : string.Empty);
        await PostExpenseAsync(postingDate, 250m);

        // إقفال تاني: المفروض يقفل بالصافي الصح ومش يكرر الأثر
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.YearClose, 1, Service<IClock>().UtcNow);
        var secondClose = await Service<PeriodCloseService>().CloseYearAsync(year.Id, year.EndDate);
        secondClose.IsSuccess.Should().BeTrue(secondClose.IsFailure ? secondClose.Error.Message : string.Empty);

        var retainedFinal = (await Db.Accounts.AsNoTracking().FirstAsync(a => a.Id == retainedId)).Balance;
        retainedFinal.Should().Be(650m, "الصافي بعد القيد الجديد ٤٠٠ + ٢٥٠ = ٦٥٠، من غير تكرار");
        (await Db.JournalEntries.CountAsync(e => e.JournalType == "closing")).Should().Be(2,
            "إقفال تاني = قيد إقفال جديد واحد بس (الأول اتعكس، مش اتمسح)");
        (await Db.JournalEntries.CountAsync(e => e.JournalType == "reversal")).Should().Be(1);

        var trial = await Service<FinancialReportsService>().TrialBalanceAsync(
            year.StartDate, year.EndDate);
        trial.Lines.Where(l => l.AccountType is "revenue" or "expense").Sum(l => l.Closing).Should().Be(0m,
            "الإيراد والمصروف مقفولين صح بعد الإقفال التاني");
        _output.WriteLine($"إعادة فتح سنة: عكس {reopen.Value.Count} قيد، الأرباح المحتجزة {retainedAfterClose} → " +
                          $"{retainedAfterReopen} → {retainedFinal}");
    }

    [Fact]
    public async Task Reopening_a_year_needs_a_reason_and_a_manager()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var year = await Db.FiscalYears.FirstAsync(y => y.YearCode == Today.Year);
        await PostExpenseAsync(year.StartDate.AddMonths(1), 100m);
        await CloseYearAsync(year);

        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.YearClose, 1, Service<IClock>().UtcNow);
        var noReason = await Service<PeriodCloseService>().ReopenYearAsync(year.Id, "  ");
        noReason.IsFailure.Should().BeTrue("السبب إلزامي");
        noReason.Error.Code.Should().Be("year.reason");

        var clerk = Service<ICurrentUser>();
        clerk.SignIn(new SessionUser
        {
            UserId = 2, UserName = "clerk", FullName = "محاسب", RoleName = "محاسب",
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, false, true))
        });
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.YearClose, 2, Service<IClock>().UtcNow);
        var notManager = await Service<PeriodCloseService>().ReopenYearAsync(year.Id, "محاولة محاسب");
        notManager.IsFailure.Should().BeTrue("إعادة فتح سنة مقفولة صلاحية مدير فقط");
        notManager.Error.Code.Should().Be("year.permission");
        (await Db.FiscalYears.AsNoTracking().FirstAsync(y => y.Id == year.Id)).Status.Should().Be(FiscalStatus.Closed);
        _output.WriteLine($"سبب ناقص: {noReason.Error.Code} · محاسب: {notManager.Error.Code}");
    }

    private async Task PostExpenseAsync(DateOnly date, decimal amount)
    {
        var posting = Service<JournalPostingService>();
        var cash = await posting.ResolveAccountIdAsync(AccountKeys.Cash);
        var expense = await posting.ResolveAccountIdAsync(AccountKeys.OperatingExpenses);
        var result = await posting.PostAsync(new PostJournalRequest(date,
            new[]
            {
                new JournalLineRequest(expense!.Value, amount, 0m, null, "مصروف"),
                new JournalLineRequest(cash!.Value, 0m, amount, null, "دفع")
            }, "manual", "مصروف اختبار", null, null, "مصروف اختبار"));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
    }

    private async Task CloseYearAsync(FiscalYear year)
    {
        Db.BackupLogs.Add(new BackupLog
        {
            FilePath = "year-close-test.db", TriggerType = "manual", IntegrityOk = true, At = Service<IClock>().UtcNow
        });
        await Db.SaveChangesAsync();
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.YearClose, 1, Service<IClock>().UtcNow);
        var closed = await Service<PeriodCloseService>().CloseYearAsync(year.Id, year.EndDate);
        closed.IsSuccess.Should().BeTrue(closed.IsFailure ? closed.Error.Message : string.Empty);
    }
}
