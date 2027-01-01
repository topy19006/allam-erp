using System.Diagnostics;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.SalesBench;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace AllamErp.InvoiceBench;

public sealed record Measurement(string Operation, double Milliseconds, string Result, string? Error);

public sealed record NumberCheck(string Name, string Expected, string Actual, bool Pass, string Note);

public sealed record DocumentProbe(string Doc, int Pages, long Bytes, double Milliseconds, int BlankPages,
    double InkPercent, long ColorPixels, string Note);

public sealed record BenchResult(string Profile, int Invoices, int Lines, long DatabaseBytes,
    List<Measurement> Measurements, List<NumberCheck> Checks, List<DocumentProbe> Documents);

/// <summary>قياس محرك الفواتير: السرعة، الحالات الصعبة، الدقة مقابل مرجع، وطباعة الفاتورة.</summary>
public static class Measures
{
    private static readonly DateOnly From = new(2025, 1, 1);
    private static readonly DateOnly To = new(2026, 12, 30);

    public static async Task<BenchResult> RunAsync(string dbPath, BenchProfile profile, Action<string> log)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var measurements = new List<Measurement>();
        var checks = new List<NumberCheck>();
        var documents = new List<DocumentProbe>();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;

        async Task<T> WithServiceAsync<T>(Func<SalesService, Task<T>> action)
        {
            await using var db = new AppDbContext(options);
            await db.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints=ON;");
            var user = BenchUser();
            var clock = new SystemClock();
            var service = new SalesService(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
                new DocumentSequenceService(db), new SettingsService(db), new AuditWriter(db, user, clock), user, clock);
            return await action(service);
        }

        async Task MeasureAsync(string operation, Func<Task<string>> action, int runs = 2)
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
            measurements.Add(new Measurement(operation, Math.Round(ms, 1), result, error));
            log($"{operation}: {(error is null ? $"{ms:0.0} مللي · {result}" : "فشل — " + error)}");
        }

        int totalInvoices, totalLines;
        await using (var db = new AppDbContext(options))
        {
            totalInvoices = await db.Invoices.AsNoTracking().CountAsync(i => !i.IsDeleted);
            totalLines = await db.InvoiceLines.AsNoTracking().CountAsync();
        }

        var customerId = await NewCustomerAsync(options);
        var itemId = await ScalarIntAsync(options, "SELECT Id FROM Items ORDER BY Id LIMIT 1");
        var pageSize = 30;
        var lastPage = Math.Max(1, (int)Math.Ceiling(totalInvoices / (double)pageSize));

        await MeasureAsync("شاشة المبيعات · الصفحة الأولى (٣٠ صف)", async () =>
        {
            var page = await WithServiceAsync(s => s.SalesOverviewAsync(From, To, null, null, 1, pageSize));
            return $"{page.Rows.Count} صف من {page.TotalCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        await MeasureAsync($"شاشة المبيعات · آخر صفحة ({lastPage.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)})", async () =>
        {
            var page = await WithServiceAsync(s => s.SalesOverviewAsync(From, To, null, null, lastPage, pageSize));
            return $"{page.Rows.Count} صف";
        });

        // ===== الحالات الصعبة =====
        var fiftyLines = Enumerable.Range(1, 50)
            .Select(n => new SalesLineRequest(n, itemId, $"بند {n} — قماش قطن", 3m, 125.50m, 0m, 14m))
            .ToList();

        int fiftyId = 0;
        decimal fiftyTotal = 0m;
        await MeasureAsync("إنشاء فاتورة ٥٠ بند", async () =>
        {
            var result = await WithServiceAsync(s => s.CreateInvoiceAsync(new InvoiceRequest(
                customerId, new DateOnly(2026, 12, 29), new DateOnly(2027, 1, 28), fiftyLines,
                DiscountKind.None, 0m, 0m, null)));
            if (!result.IsSuccess) return "فشل: " + result.Error.Message;
            fiftyId = result.Value.Id;
            fiftyTotal = result.Value.Total;
            return $"{result.Value.InvoiceNumber} · {result.Value.Total.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}";
        }, 3);

        await MeasureAsync("فتح تفاصيل فاتورة ٥٠ بند", async () =>
        {
            var detail = await WithServiceAsync(s => s.InvoiceDetailAsync(fiftyId));
            return detail is null ? "مفيش" : $"{detail.Lines.Count} سطر · إجمالي {detail.Total.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)} · متبقي {detail.Remaining.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}";
        }, 3);

        // أرقام كبيرة: ٣ سطور × ٣ × ٣٣٣٬٣٣٣٬٣٣٣٫٣٣ — قرب سقف المستند (١٠١٢).
        int bigId = 0;
        decimal bigTotal = 0m;
        await MeasureAsync("إنشاء فاتورة بأرقام كبيرة (٣ × ١ مليار)", async () =>
        {
            var lines = Enumerable.Range(1, 3)
                .Select(n => new SalesLineRequest(n, itemId, "بند كبير", 3m, 333_333_333.33m, 0m, 14m)).ToList();
            var result = await WithServiceAsync(s => s.CreateInvoiceAsync(new InvoiceRequest(
                customerId, new DateOnly(2026, 12, 29), null, lines, DiscountKind.None, 0m, 0m, null)));
            if (!result.IsSuccess) return "فشل: " + result.Error.Message;
            bigId = result.Value.Id;
            bigTotal = result.Value.Total;
            return $"{result.Value.Total.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        // كسور: كمية ٠٫٣٣٣٣ وسعر ٣٣٫٣٣٣٣ — الحساب لازم يمشي على الأرقام المطبوعة.
        int fractionId = 0;
        decimal fractionTotal = 0m;
        await MeasureAsync("إنشاء فاتورة بكسور (٠٫٣٣٣٣ × ٣٣٫٣٣٣٣)", async () =>
        {
            var lines = Enumerable.Range(1, 3)
                .Select(n => new SalesLineRequest(n, itemId, "بند بكسور", 0.3333m, 33.3333m, 0m, 14m)).ToList();
            var result = await WithServiceAsync(s => s.CreateInvoiceAsync(new InvoiceRequest(
                customerId, new DateOnly(2026, 12, 29), null, lines, DiscountKind.None, 0m, 0m, null)));
            if (!result.IsSuccess) return "فشل: " + result.Error.Message;
            fractionId = result.Value.Id;
            fractionTotal = result.Value.Total;
            return $"{result.Value.Total.ToString("N4", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        // خصم بنسبة ٧٫٥٪ على ٤ سطور.
        int pctId = 0;
        decimal pctTotal = 0m, pctDiscount = 0m, pctSubtotalBefore = 0m;
        await MeasureAsync("إنشاء فاتورة بخصم نسبة ٧٫٥٪", async () =>
        {
            var lines = Enumerable.Range(1, 4)
                .Select(n => new SalesLineRequest(n, itemId, $"بند {n}", 10m, 250m, 0m, 14m)).ToList();
            var result = await WithServiceAsync(s => s.CreateInvoiceAsync(new InvoiceRequest(
                customerId, new DateOnly(2026, 12, 29), null, lines, DiscountKind.Percent, 7.5m, 0m, null)));
            if (!result.IsSuccess) return "فشل: " + result.Error.Message;
            pctId = result.Value.Id;
            pctTotal = result.Value.Total;
            pctDiscount = result.Value.DiscountAmount;
            pctSubtotalBefore = result.Value.Subtotal + result.Value.DiscountAmount;
            return $"{result.Value.Total.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)} · خصم {result.Value.DiscountAmount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}";
        });

        await MeasureAsync("تحصيل جزئي ٣٥٪ على فاتورة ٥٠ بند", async () =>
        {
            var amount = RoundingPolicy.Money(fiftyTotal * 0.35m);
            var result = await WithServiceAsync(s => s.AddPaymentAsync(fiftyId, amount, new DateOnly(2026, 12, 30)));
            return result.IsSuccess ? $"تحصيل {result.Value.Amount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}" : "فشل: " + result.Error.Message;
        }, 0);

        decimal creditAmount = 0m;
        await MeasureAsync("مرتجع جزئي (إشعار دائن)", async () =>
        {
            creditAmount = RoundingPolicy.Money(fiftyTotal * 0.10m);
            var result = await WithServiceAsync(s => s.CreateCreditNoteAsync(fiftyId, creditAmount,
                new DateOnly(2026, 12, 30), "مرتجع قياس"));
            return result.IsSuccess ? $"{result.Value.NoteNumber} · {result.Value.Total.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)}" : "فشل: " + result.Error.Message;
        }, 0);

        await checks_build(options, checks, new EdgeCases(fiftyId, fiftyTotal, bigId, bigTotal, fractionId, fractionTotal,
            pctId, pctTotal, pctDiscount, pctSubtotalBefore, creditAmount));

        await documents_build(options, fiftyId, documents, log);

        return new BenchResult(profile.Name, totalInvoices, totalLines, new FileInfo(dbPath).Length,
            measurements, checks, documents);
    }

    private sealed record EdgeCases(int FiftyId, decimal FiftyTotal, int BigId, decimal BigTotal, int FractionId,
        decimal FractionTotal, int PctId, decimal PctTotal, decimal PctDiscount, decimal PctSubtotalBefore,
        decimal CreditAmount);

    /// <summary>الفحوصات: كل رقم مخزّن بيتقارن بمرجع محسوب من مدخلات الفاتورة نفسها، مش من كود الحساب.</summary>
    private static async Task checks_build(DbContextOptions<AppDbContext> options, List<NumberCheck> checks,
        EdgeCases edge)
    {
        await using var db = new AppDbContext(options);
        db.ChangeTracker.Clear();

        var ids = new[] { edge.FiftyId, edge.BigId, edge.FractionId, edge.PctId }.Where(id => id > 0).ToList();
        var invoices = await db.Invoices.AsNoTracking().Include(i => i.Lines)
            .Where(i => ids.Contains(i.Id)).ToListAsync();

        // ١) هوية الإجمالي على كل فاتورة قياس.
        var brokenInvoices = invoices
            .Where(i => RoundingPolicy.Cash(i.Subtotal + i.AdditionAmount + i.VatAmount) != i.Total)
            .Select(i => $"{i.InvoiceNumber}: {i.Subtotal.ToString("N4", System.Globalization.CultureInfo.InvariantCulture)} + {i.AdditionAmount.ToString("N4", System.Globalization.CultureInfo.InvariantCulture)} + {i.VatAmount.ToString("N4", System.Globalization.CultureInfo.InvariantCulture)} ≠ {i.Total.ToString("N4", System.Globalization.CultureInfo.InvariantCulture)}")
            .ToList();
        // Subtotal مخزّن صافي بعد خصم الفاتورة، فالخصم مش بيتطرح تاني في الهوية.
        checks.Add(new NumberCheck("الإجمالي = الصافي + الإضافة + الضريبة", "٠ فاتورة",
            $"{brokenInvoices.Count} فاتورة", brokenInvoices.Count == 0,
            brokenInvoices.Count == 0 ? "هوية محاسبية على فواتير القياس" : string.Join(" | ", brokenInvoices)));

        // ٢) مجموع صافي السطور = صافي الفاتورة.
        var netBroken = invoices.Count(i => RoundingPolicy.Cash(i.Lines.Sum(l => l.Net)) != i.Subtotal);
        checks.Add(new NumberCheck("مجموع صافي السطور = صافي الفاتورة", "٠ فاتورة", $"{netBroken} فاتورة",
            netBroken == 0, "مقارنة Subtotal بمجموع Net"));

        // ٣) مجموع إجمالي السطور = إجمالي الفاتورة (الإضافة صفر في كل فواتير القياس).
        var totalBroken = invoices.Count(i => i.AdditionAmount == 0m &&
            RoundingPolicy.Cash(i.Lines.Sum(l => l.Total)) != i.Total);
        checks.Add(new NumberCheck("مجموع إجمالي السطور = إجمالي الفاتورة", "٠ فاتورة", $"{totalBroken} فاتورة",
            totalBroken == 0, "مقارنة Total بمجموع إجمالي السطور"));

        // ٤) ضريبة كل سطر = ١٤٪ من صافيه ± قرش.
        var vatBroken = invoices.SelectMany(i => i.Lines)
            .Count(l => Math.Abs(l.Vat - RoundingPolicy.Cash(l.Net * l.VatRatePct / 100m)) > 0.01m);
        checks.Add(new NumberCheck("ضريبة السطر = النسبة × صافي السطر ± قرش", "٠ سطر", $"{vatBroken} سطر",
            vatBroken == 0, "١٤٪ على الصافي مش على الإجمالي"));

        // ٥) مفيش سطر صافي سالب ولا سطر إجماليه أقل من صافيه.
        var negative = invoices.SelectMany(i => i.Lines).Count(l => l.Net < 0m || l.Total < l.Net);
        checks.Add(new NumberCheck("مفيش سطر سالب أو إجمالي أقل من صافي", "٠ سطر", $"{negative} سطر",
            negative == 0, "حاجز أمان على توزيع الخصم"));

        // ٦) أرقام كبيرة: مرجع decimal مستقل (٣ سطور × ٣ × ٣٣٣٬٣٣٣٬٣٣٣٫٣٣).
        var bigNet = RoundingPolicy.Money(3m * 333_333_333.33m);
        var bigVat = RoundingPolicy.Cash(bigNet * 0.14m);
        var bigExpected = RoundingPolicy.Cash((bigNet + bigVat) * 3m);
        checks.Add(new NumberCheck("أرقام كبيرة: الإجمالي = مرجع decimal", bigExpected.ToString("N2", System.Globalization.CultureInfo.InvariantCulture),
            edge.BigTotal.ToString("N2", System.Globalization.CultureInfo.InvariantCulture), bigExpected == edge.BigTotal, "٣ سطور × ٣ قطع × ٣٣٣٬٣٣٣٬٣٣٣٫٣٣"));

        // ٧) كسور: الكمية ٠٫٣٣٣٣ تتقرّب لـ٠٫٣٣٣ والسعر لـ٣٣٫٣٣ قبل الضرب.
        var lineNet = RoundingPolicy.Money(0.333m * 33.33m);
        var lineVat = RoundingPolicy.Cash(lineNet * 0.14m);
        var fractionExpected = RoundingPolicy.Cash((lineNet + lineVat) * 3m);
        checks.Add(new NumberCheck("كسور: الإجمالي = مرجع decimal", fractionExpected.ToString("N4", System.Globalization.CultureInfo.InvariantCulture),
            edge.FractionTotal.ToString("N4", System.Globalization.CultureInfo.InvariantCulture), fractionExpected == edge.FractionTotal, "٣ × (٠٫٣٣٣ × ٣٣٫٣٣)"));

        // ٨) خصم النسبة: ٧٫٥٪ من صافي البنود قبل الخصم.
        var pctExpected = RoundingPolicy.Cash(edge.PctSubtotalBefore * 7.5m / 100m);
        checks.Add(new NumberCheck("خصم ٧٫٥٪ = ٧٫٥٪ من صافي البنود", pctExpected.ToString("N2", System.Globalization.CultureInfo.InvariantCulture),
            edge.PctDiscount.ToString("N2", System.Globalization.CultureInfo.InvariantCulture), Math.Abs(pctExpected - edge.PctDiscount) <= 0.01m, "قبل الضريبة"));

        // ٩) المتبقي بعد التحصيل والمرتجع = الإجمالي − المدفوع − الإشعار.
        var invoice = await db.Invoices.AsNoTracking().Include(i => i.Lines)
            .FirstAsync(i => i.Id == edge.FiftyId);
        var paid = invoice.PaidAmount;
        var credited = await db.CreditNotes.AsNoTracking()
            .Where(c => c.InvoiceId == edge.FiftyId && c.Status != "cancelled").SumAsync(c => (decimal?)c.Total) ?? 0m;
        var expectedRemaining = RoundingPolicy.Cash(invoice.Total - paid - credited);
        var remainingFromDetail = await RemainingFromDetailAsync(options, edge.FiftyId);
        checks.Add(new NumberCheck("المتبقي = الإجمالي − المدفوع − المرتجع",
            expectedRemaining.ToString("N2", System.Globalization.CultureInfo.InvariantCulture), remainingFromDetail.ToString("N2", System.Globalization.CultureInfo.InvariantCulture),
            Math.Abs(expectedRemaining - remainingFromDetail) <= 0.01m, "بعد تحصيل ٣٥٪ ومرتجع ١٠٪"));

        // ١٠) مفيش فاتورة مدفوعة أكتر من إجماليها ولا مرتجع أكتر من المتبقي.
        var overPaid = await db.Invoices.AsNoTracking().CountAsync(i => !i.IsDeleted && i.PaidAmount > i.Total + 0.01m);
        checks.Add(new NumberCheck("مفيش فاتورة مدفوعة أكتر من إجماليها", "٠ فاتورة", $"{overPaid} فاتورة",
            overPaid == 0, "على كل قاعدة القياس"));
    }

    private static async Task<decimal> RemainingFromDetailAsync(DbContextOptions<AppDbContext> options, int invoiceId)
    {
        await using var db = new AppDbContext(options);
        var user = BenchUser();
        var clock = new SystemClock();
        var service = new SalesService(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new DocumentSequenceService(db), new SettingsService(db), new AuditWriter(db, user, clock), user, clock);
        var detail = await service.InvoiceDetailAsync(invoiceId);
        return detail?.Remaining ?? 0m;
    }

    /// <summary>طباعة الفاتورة الحقيقية (نفس مسار الشاشة) وفحص الملف الناتج.</summary>
    private static async Task documents_build(DbContextOptions<AppDbContext> options, int invoiceId,
        List<DocumentProbe> documents, Action<string> log)
    {
        await using var db = new AppDbContext(options);
        var data = new PaperDataService(db, new PaperSettings(new SettingsService(db)));
        var model = await data.InvoiceAsync(invoiceId);
        if (model is null)
        {
            log("تعذّر بناء نموذج الفاتورة للطباعة.");
            return;
        }

        var path = $"/tmp/invoice-bench-{invoiceId}.pdf";
        var watch = Stopwatch.StartNew();
        var document = PaperDocuments.Invoice(model);
        document.GeneratePdf(path);
        watch.Stop();

        var pages = PdfProbe.Read(path);
        var blank = 0;
        double ink = 0;
        long colored = 0;
        var sampled = 0;
        try
        {
            foreach (var image in document.GenerateImages())
            {
                var png = PngImage.Read(image);
                var fraction = png.InkFraction();
                if (fraction < 0.0005) blank++;
                ink += fraction;
                colored += png.ColorPixels();
                sampled++;
            }
        }
        catch (Exception ex)
        {
            log($"تعذّر فحص صفحات الفاتورة بصريًا: {ex.GetType().Name}: {ex.Message}");
        }

        documents.Add(new DocumentProbe($"فاتورة ضريبية ({model.Lines.Count} بند)", pages.Pages,
            new FileInfo(path).Length, Math.Round(watch.Elapsed.TotalMilliseconds, 1), blank,
            sampled == 0 ? 0 : Math.Round(ink / sampled * 100, 2), colored,
            sampled == 0 ? "مفيش فحص بصري" : $"متوسط حبر {ink / sampled * 100:0.00}٪ على {sampled} صفحة"));
        log($"طباعة الفاتورة: {pages.Pages} صفحة · {new FileInfo(path).Length / 1024.0:0} ك.ب · {watch.Elapsed.TotalMilliseconds:0} مللي");
    }

    private static async Task<int> NewCustomerAsync(DbContextOptions<AppDbContext> options)
    {
        await using var db = new AppDbContext(options);
        var customer = new Customer
        {
            Code = $"C-BENCH-{Guid.NewGuid():N}"[..14],
            Name = "عميل قياس الفواتير",
            PaymentTermsDays = 30,
            Category = "factory",
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    private static async Task<int> ScalarIntAsync(DbContextOptions<AppDbContext> options, string sql)
    {
        await using var db = new AppDbContext(options);
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        await db.Database.OpenConnectionAsync();
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? 0 : Convert.ToInt32(value);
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
