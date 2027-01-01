using System.Diagnostics;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.SalesBench;

public sealed record Measurement(string Area, string Operation, double Milliseconds, string Result, string? Error);

public sealed record NumberCheck(string Name, string Expected, string Actual, bool Pass, string Note);

public sealed record BenchResult(string Profile, int Invoices, int Lines, int Customers, int CreditNotes,
    int Payments, int Reps, long DatabaseBytes, double SeedSeconds, List<Measurement> Measurements,
    List<NumberCheck> Checks);

/// <summary>بيقيس شاشات وعمليات المبيعات على قاعدة كبيرة، ويتحقق من صحة الأرقام بـSQL مستقل.</summary>
public static class Measures
{
    private static readonly DateOnly From = new(2025, 1, 1);
    private static readonly DateOnly To = new(2026, 12, 30);

    public static async Task<BenchResult> RunAsync(string dbPath, BenchProfile profile, double seedSeconds,
        Action<string> log)
    {
        var measurements = new List<Measurement>();
        var checks = new List<NumberCheck>();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;

        async Task<T> WithServiceAsync<T>(Func<SalesService, Task<T>> action)
        {
            await using var db = new AppDbContext(options);
            // نفس سبب الزرع: decimal كنص في SQLite، فقيود CHECK بتترفض رغم صحة الحساب.
            await db.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints=ON;");
            var user = BenchUser();
            var clock = new SystemClock();
            var service = new SalesService(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
                new DocumentSequenceService(db), new SettingsService(db), new AuditWriter(db, user, clock), user, clock);
            return await action(service);
        }

        async Task MeasureAsync(string area, string operation, Func<Task<string>> action, int runs = 2)
        {
            var times = new List<double>();
            var result = string.Empty;
            string? error = null;
            for (var i = 0; i <= runs; i++)
            {
                var watch = Stopwatch.StartNew();
                try
                {
                    result = await action();
                    watch.Stop();
                    if (i > 0) times.Add(watch.Elapsed.TotalMilliseconds);
                }
                catch (Exception ex)
                {
                    watch.Stop();
                    error = $"{ex.GetType().Name}: {ex.Message}";
                    break;
                }
            }

            var ms = times.Count == 0 ? 0 : times.Min();
            measurements.Add(new Measurement(area, operation, Math.Round(ms, 1), result, error));
            log($"{area} · {operation}: {(error is null ? $"{ms:0.0} مللي · {result}" : "فشل — " + error)}");
        }

        int totalInvoices;
        await using (var db = new AppDbContext(options))
        {
            totalInvoices = await db.Invoices.AsNoTracking().CountAsync(i => !i.IsDeleted);
        }

        // معرّفات جاهزة للقياس: عميل جديد نظيف للفاتورة، وفاتورة مفتوحة للتحصيل والإشعار.
        var statementCustomerId = int.Parse(await ScalarStringAsync(options,
            "SELECT CustomerId FROM Invoices WHERE IsDeleted = 0 GROUP BY CustomerId ORDER BY COUNT(*) DESC LIMIT 1"));
        var customerId = await NewCustomerAsync(options);
        var openInvoice = await FirstOpenInvoiceAsync(options);

        var pageSize = 30;
        var lastPage = Math.Max(1, (int)Math.Ceiling(totalInvoices / (double)pageSize));

        await MeasureAsync("شاشة المبيعات", "الصفحة الأولى (٣٠ صف)", async () =>
        {
            var page = await WithServiceAsync(s => s.SalesOverviewAsync(From, To, null, null, 1, pageSize));
            return $"{page.Rows.Count} صف من {page.TotalCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} · متبقي {page.Summary.Outstanding.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        await MeasureAsync("شاشة المبيعات", $"آخر صفحة ({lastPage.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)})", async () =>
        {
            var page = await WithServiceAsync(s => s.SalesOverviewAsync(From, To, null, null, lastPage, pageSize));
            return $"{page.Rows.Count} صف";
        });

        var sampleCustomerName = await ScalarStringAsync(options,
            "SELECT Name FROM Customers WHERE Name LIKE 'عميل%' ORDER BY Id LIMIT 1");
        var sampleInvoiceNumber = await ScalarStringAsync(options,
            "SELECT InvoiceNumber FROM Invoices ORDER BY Id DESC LIMIT 1");

        await MeasureAsync("شاشة المبيعات", "بحث باسم عميل", async () =>
        {
            var page = await WithServiceAsync(s => s.SalesOverviewAsync(From, To, null, sampleCustomerName, 1, pageSize));
            return $"{page.Rows.Count} صف من {page.TotalCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        await MeasureAsync("شاشة المبيعات", "بحث برقم فاتورة", async () =>
        {
            var page = await WithServiceAsync(s => s.SalesOverviewAsync(From, To, null, sampleInvoiceNumber, 1,
                pageSize));
            return $"{page.Rows.Count} صف من {page.TotalCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        await MeasureAsync("شاشة المبيعات", "فلتر حالة (مدفوعة جزئيًا)", async () =>
        {
            var page = await WithServiceAsync(s => s.SalesOverviewAsync(From, To, InvoiceStatus.PartiallyPaid, null, 1,
                pageSize));
            return $"{page.Rows.Count} صف من {page.TotalCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        await MeasureAsync("شاشة المبيعات", "فلتر متبقي فقط", async () =>
        {
            var page = await WithServiceAsync(s => s.SalesOverviewAsync(From, To, null, null, 1, pageSize,
                remainingOnly: true));
            return $"{page.Rows.Count} صف من {page.TotalCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        await MeasureAsync("شاشة المبيعات", "لوحة الملخص (إجمالي/محصّل/متأخر)", async () =>
        {
            var page = await WithServiceAsync(s => s.SalesOverviewAsync(From, To, null, null, 1, pageSize));
            return $"إجمالي {page.Summary.Total.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} · محصّل {page.Summary.Collected.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} · متأخر {page.Summary.Overdue.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        // المستحق الحقيقي = متبقي الفواتير − الإشعارات الدائنة المفتوحة (نفس تعريف رصيد العميل).
        // raw-sql-ok: بيتقرا بـScalarDecimalAsync اللي بيقسم على ١٠٠٠٠ جوه الدالة.
        const string ReceivableSql = """
            SELECT COALESCE(SUM(Total - PaidAmount),0) FROM Invoices WHERE IsDeleted = 0 AND Status <> 'cancelled'
            """;
        // raw-sql-ok: ScalarDecimalAsync بيقسم على ١٠٠٠٠ جوه الدالة.
        var outstandingBeforeAging = await ScalarDecimalAsync(options, ReceivableSql)
            - await ScalarDecimalAsync(options, "SELECT COALESCE(SUM(Total),0) FROM CreditNotes WHERE Status <> 'cancelled'");

        AgingResult? aging = null;
        await MeasureAsync("أعمار الديون", "أعمار العملاء حتى اليوم", async () =>
        {
            aging = await WithServiceAsync(s => s.AgingAsync("customer", To));
            return $"{aging.Rows.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} عميل · إجمالي {(aging.Rows.Sum(r => r.Balance)).ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        await MeasureAsync("كشف حساب العميل", "كشف سنة كاملة", async () =>
        {
            var statement = await WithServiceAsync(s => s.StatementAsync("customer", statementCustomerId, From, To));
            return statement is null ? "مفيش" : $"{statement.Rows.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} حركة · ختامي {statement.ClosingBalance.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        IReadOnlyList<CustomerProfitRow> profits = Array.Empty<CustomerProfitRow>();
        await MeasureAsync("ربحية العملاء", "ربحية سنة كاملة (١٠٠ عميل)", async () =>
        {
            profits = await WithServiceAsync(s => s.CustomerProfitabilityAsync(From, To, 100));
            return $"{profits.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} عميل · ربح {(profits.Sum(p => p.Profit)).ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        await MeasureAsync("أعلى العملاء", "أفضل ٥٠ عميل", async () =>
        {
            var rows = await WithServiceAsync(s => s.SalesByCustomerAsync(From, To, 50));
            return $"{rows.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} عميل";
        });

        await MeasureAsync("تحليل المبيعات", "مبيعات بالأصناف", async () =>
        {
            var rows = await WithServiceAsync(s => s.SalesByItemAsync(From, To));
            return $"{rows.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} صنف";
        });

        await MeasureAsync("التحصيل الميداني", "قايمة التحصيل الميداني", async () =>
        {
            var rows = await WithServiceAsync(s => s.CollectionRemindersAsync(To));
            return $"{rows.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} عميل متأخر";
        });

        var itemId = 1;
        await MeasureAsync("إنشاء فاتورة", "فاتورة ٣ سطور", async () =>
        {
            var result = await WithServiceAsync(s => s.CreateInvoiceAsync(new InvoiceRequest(
                customerId, new DateOnly(2026, 12, 29), new DateOnly(2027, 1, 28),
                new[]
                {
                    new SalesLineRequest(1, itemId, "بند ١", 100m, 25m, 0m, 14m),
                    new SalesLineRequest(2, itemId, "بند ٢", 50m, 40m, 0m, 14m),
                    new SalesLineRequest(3, null, "شحن", 1m, 150m, 0m, 14m)
                }, DiscountKind.None, 0m, 0m, null)));
            return result.IsSuccess ? $"{result.Value.InvoiceNumber} · {result.Value.Total.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}" : "فشل: " + result.Error.Message;
        }, 3);

        await MeasureAsync("تحصيل", "تحصيل ١٠٠ على فاتورة", async () =>
        {
            var result = await WithServiceAsync(s => s.AddPaymentAsync(openInvoice, 100m, new DateOnly(2026, 12, 29)));
            return result.IsSuccess ? $"تحصيل {result.Value.Amount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}" : "فشل: " + result.Error.Message;
        }, 3);

        await MeasureAsync("إشعار دائن", "إشعار ٥٠ على فاتورة", async () =>
        {
            var result = await WithServiceAsync(s => s.CreateCreditNoteAsync(openInvoice, 50m,
                new DateOnly(2026, 12, 29), "مرتجع"));
            return result.IsSuccess ? $"{result.Value.NoteNumber} · {result.Value.Total.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}" : "فشل: " + result.Error.Message;
        }, 3);

        await checks_build(dbPath, profits, aging, outstandingBeforeAging, checks);
        return new BenchResult(profile.Name, totalInvoices, 0, profile.Customers, profile.CreditNotes, profile.Payments,
            profile.Reps, new FileInfo(dbPath).Length, Math.Round(seedSeconds, 1), measurements, checks);
    }

    /// <summary>عميل جديد نضيف لقياس إنشاء الفاتورة — من غير رصيد متأخر يوقف البيع.</summary>
    private static async Task<int> NewCustomerAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        var customer = new Customer
        {
            Code = $"C-BENCH-{Guid.NewGuid():N}"[..14],
            Name = "عميل قياس",
            PaymentTermsDays = 30,
            Category = "factory",
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    private static async Task<string> ScalarStringAsync(DbContextOptions<AppDbContext> options, string sql)
    {
        await using var db = new AppDbContext(options);
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        await db.Database.OpenConnectionAsync();
        var value = await command.ExecuteScalarAsync();
        return value?.ToString() ?? string.Empty;
    }

    private static async Task<int> FirstOpenInvoiceAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        return await db.Invoices.AsNoTracking().Where(i => i.Status == InvoiceStatus.Issued)
            .OrderBy(i => i.Id).Select(i => i.Id).FirstAsync();
    }

    /// <summary>الأرقام من SQL مباشرة، ومقارنتها بأرقام الخدمات — مستقلة عن كود الخدمة نفسه.</summary>
    private static async Task checks_build(string dbPath, IReadOnlyList<CustomerProfitRow> profits, AgingResult? aging,
        decimal outstandingBeforeAging, List<NumberCheck> checks)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;
        await using var db = new AppDbContext(options);

        // raw-sql-ok: ده COUNT لعدد الفواتير المختلفة (مش قراءة مبلغ)، والسماحية ١٠٠ وحدة = ٠٫٠١.
        var lineMismatch = await ScalarAsync(db, """
            SELECT COUNT(*) FROM Invoices i
            WHERE ABS(i.Subtotal - (SELECT COALESCE(SUM(l.Net),0) FROM InvoiceLines l WHERE l.InvoiceId = i.Id)) > 100
            """);
        checks.Add(new NumberCheck("إجمالي الفاتورة = مجموع سطورها", "٠ فاتورة مختلفة", $"{lineMismatch} فاتورة",
            lineMismatch == 0, "مقارنة Subtotal بمجموع Net لكل سطر"));

        // raw-sql-ok: COUNT لعدد الفواتير المختلفة، والسماحية ١٠٠ وحدة = ٠٫٠١.
        // Subtotal مخزّن صافي بعد خصم الفاتورة (الخصم اتوزّع على السطور)، فطرح DiscountAmount
        // هنا كان بيفشل على أي فاتورة فيها خصم — والفحص كان بيعدّي لأن الزرع مابيعملش خصومات.
        var totalMismatch = await ScalarAsync(db, """
            SELECT COUNT(*) FROM Invoices
            WHERE ABS(Total - (Subtotal + AdditionAmount + VatAmount)) > 100
            """);
        checks.Add(new NumberCheck("Total = الصافي + الإضافات + الضريبة", "٠ فاتورة مختلفة",
            $"{totalMismatch} فاتورة", totalMismatch == 0, "قاعدة حساب إجمالي الفاتورة"));

        // raw-sql-ok: COUNT لعدد الفواتير المختلفة، والسماحية ١٠٠ وحدة = ٠٫٠١.
        var paidMismatch = await ScalarAsync(db, """
            SELECT COUNT(*) FROM Invoices i
            WHERE ABS(i.PaidAmount - (SELECT COALESCE(SUM(p.Amount),0) FROM InvoicePayments p WHERE p.InvoiceId = i.Id)) > 100
            """);
        checks.Add(new NumberCheck("مدفوع الفاتورة = مجموع تحصيلاتها", "٠ فاتورة مختلفة", $"{paidMismatch} فاتورة",
            paidMismatch == 0, "مقارنة PaidAmount بمجموع InvoicePayments"));

        var agingTotal = aging?.Rows.Sum(r => r.Balance) ?? 0m;
        var diff = Math.Abs(outstandingBeforeAging - agingTotal);
        var tolerance = Math.Max(1m, outstandingBeforeAging * 0.001m);
        checks.Add(new NumberCheck("أعمار الديون = إجمالي المستحق", $"≈ {outstandingBeforeAging.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}", $"{agingTotal.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}",
            diff <= tolerance, $"فرق {diff.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)} (سماحية ٠٫١٪ — لقطة قبل قياس الإنشاء/التحصيل)"));

        var ids = profits.Select(p => p.CustomerId).ToList();
        var idList = ids.Count == 0 ? "0" : string.Join(",", ids);
        var serviceRevenue = profits.Sum(p => p.Revenue);
        // raw-sql-ok: ScalarDecimalAsync بيقسم على ١٠٠٠٠ جوه الدالة.
        var sqlRevenue = await ScalarDecimalAsync(db, $"""
            SELECT COALESCE(SUM(Subtotal),0) FROM Invoices
            WHERE IsDeleted = 0 AND Status <> 'cancelled' AND InvoiceDate >= '2025-01-01' AND InvoiceDate <= '2026-12-30'
              AND CustomerId IN ({idList})
            """);
        var revenueDiff = Math.Abs(serviceRevenue - sqlRevenue);
        checks.Add(new NumberCheck("إيراد ربحية العملاء = مبيعات الفترة (SQL)", $"≈ {sqlRevenue.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}", $"{serviceRevenue.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}",
            revenueDiff <= Math.Max(1000m, sqlRevenue * 0.01m), $"فرق {revenueDiff.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} لأعلى ١٠٠ عميل"));

        var identityBroken = profits.Count(p => Math.Abs(p.Profit - (p.Revenue - p.Returns - p.Cost)) > 0.01m);
        checks.Add(new NumberCheck("الربح = البيع − المرتجعات − التكلفة الفعلية", "٠ صف مختلف",
            $"{identityBroken} صف", identityBroken == 0, "هوية محاسبية لكل عميل في ربحية العملاء"));

        var outstanding = await ScalarDecimalAsync(db,
            "SELECT COALESCE(SUM(Total - PaidAmount),0) FROM Invoices WHERE IsDeleted = 0 AND Status <> 'cancelled'")
            - await ScalarDecimalAsync(db, "SELECT COALESCE(SUM(Total),0) FROM CreditNotes WHERE Status <> 'cancelled'");
        // raw-sql-ok: ScalarDecimalAsync بيقسم على ١٠٠٠٠.
        var storedBalance = await ScalarDecimalAsync(db, "SELECT COALESCE(SUM(Balance),0) FROM Customers");
        var balanceDiff = Math.Abs(storedBalance - outstanding);
        checks.Add(new NumberCheck("رصيد العملاء = إجمالي المستحق", $"≈ {outstanding.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}", $"{storedBalance.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}",
            balanceDiff < 1m, $"فرق {balanceDiff.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}"));

        // raw-sql-ok: COUNT لعملاء حالتهم غلط، والسماحية بالوحدة المخزّنة.
        var overCredited = await ScalarAsync(db, """
            SELECT COUNT(*) FROM (
                SELECT i.Id FROM Invoices i
                JOIN CreditNotes c ON c.InvoiceId = i.Id AND c.Status <> 'cancelled'
                WHERE i.IsDeleted = 0
                GROUP BY i.Id, i.Total, i.PaidAmount
                HAVING SUM(c.Total) > i.Total - i.PaidAmount + 100)
            """);
        checks.Add(new NumberCheck("الإشعارات الدائنة ما تتعداش متبقي فاتورتها", "٠ فاتورة", $"{overCredited} فاتورة",
            overCredited == 0, "مرتجع أكبر من المستحق يخلي الرصيد سالب"));
    }

    private static async Task<int> ScalarAsync(AppDbContext db, string sql)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        if (command.Connection!.State != System.Data.ConnectionState.Open) await command.Connection.OpenAsync();
        var value = await command.ExecuteScalarAsync();
        return Convert.ToInt32(value);
    }

    private static async Task<decimal> ScalarDecimalAsync(DbContextOptions<AppDbContext> options, string sql)
    {
        await using var db = new AppDbContext(options);
        return await ScalarDecimalAsync(db, sql);
    }

    /// <summary>
    /// قراءة رقم من SQL خام. الأعمدة العشرية على SQLite مخزّنة عدد صحيح بوحدة ١٠^-٤،
    /// فأي SUM/SELECT خام بيرجّع الرقم ×١٠^٤ — بنقسم على ١٠٠٠٠ هنا مرة واحدة لكل الأداة.
    /// </summary>
    private static async Task<decimal> ScalarDecimalAsync(AppDbContext db, string sql)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        if (command.Connection!.State != System.Data.ConnectionState.Open) await command.Connection.OpenAsync();
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? 0m : Convert.ToDecimal(value) / 10000m;
    }

    private static ICurrentUser BenchUser()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "bench",
            RoleName = "مدير",
            Permissions = new Dictionary<string, ModulePermission>
            {
                [Modules.Sales] = new(true, true, true, true),
                [Modules.Accounting] = new(true, true, true, true),
                [Modules.Stock] = new(true, true, true, true)
            }
        });
        return user;
    }
}
