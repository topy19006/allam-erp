using System.Text;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.ReportsBench;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.DataIntegrityTool;

/// <summary>
/// أداة فحص تكامل البيانات: بتفتح أي قاعدة (أو تبني قاعدة اختبار من الصفر) وتشغّل الفحص الشامل،
/// وتطبع جدول بكل نوع مشكلة: عدد الحالات، الأثر المالي، وأمثلة. بترجع كود خروج ١ لو فيه
/// مشكلة خطيرة — عشان CI يمنع أي دفعة بتكسّر التكامل.
/// الاستخدام:
///   dotnet run --project tools/Allam.DataIntegrity -- clean docs/data-integrity-clean.json
///   dotnet run --project tools/Allam.DataIntegrity -- large docs/data-integrity-large.json items=20000
///   dotnet run --project tools/Allam.DataIntegrity -- generated docs/data-integrity-generated.json invoices=10000
///   dotnet run --project tools/Allam.DataIntegrity -- file "Data Source=/path/allam.db" out.json
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var mode = args.ElementAtOrDefault(0) ?? "clean";
        var target = args.ElementAtOrDefault(1) ?? "";
        var connection = mode switch
        {
            "file" => target,
            _ => $"Data Source={Path.Combine(Path.GetTempPath(), $"allam-integrity-{mode}.db")}"
        };
        var outPath = mode == "file" ? args.ElementAtOrDefault(2) : target;
        if (string.IsNullOrWhiteSpace(outPath)) outPath = Path.Combine(Path.GetTempPath(), $"data-integrity-{mode}.json");
        var items = args.Where(a => a.StartsWith("items=", StringComparison.Ordinal))
            .Select(a => int.TryParse(a[6..], out var n) ? n : 0).FirstOrDefault();
        var invoices = args.Where(a => a.StartsWith("invoices=", StringComparison.Ordinal))
            .Select(a => int.TryParse(a[9..], out var n) ? n : 0).FirstOrDefault();

        var services = new ServiceCollection();
        services.AddAllamErpInfrastructure(connection);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var dbPath = Path.Combine(Path.GetTempPath(), $"allam-integrity-{mode}.db");
        if (mode != "file")
        {
            if (File.Exists(dbPath)) File.Delete(dbPath);
            db.Database.EnsureCreated();
            // المولّد بيكتب على الاتصال الخام (SqlSeeder) — لازم الاتصال يكون مفتوح.
            db.Database.OpenConnection();
            // «نظيفة» = بيانات البذرة الرسمية بتاعة البرنامج بس (اللي بتتحط لأي عميل جديد).
            // المولّد الصناعي (Dataset) بيولّد أرقام عشوائية مش متوازنة، فمش صالح كمرجع «نظيف».
            await new DbSeeder(db, new Pbkdf2PasswordHasher(), new FixedClock()).SeedAsync();
            db.ChangeTracker.Clear();
            var datasetItems = 0;
            if (mode != "clean")
            {
                // «generated» = المولّد الصناعي بحجم حقيقي (١٠ آلاف فاتورة افتراضيًا) — بوابه
                // إن المولّد نفسه بيطلع بيانات متسقة، مش بوابة على المنتج.
                var profile = mode switch
                {
                    "large" => BenchProfile.Of("large"),
                    "generated" => BenchProfile.Of(FactorForInvoices(invoices > 0 ? invoices : 10_000)
                        .ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    _ => BenchProfile.Of("small")
                };
                var dataset = new Dataset(db, new SqlSeeder(db.Database.GetDbConnection()), profile);
                await dataset.SeedAsync();
                db.ChangeTracker.Clear();
                datasetItems = dataset.Items;
            }
            if (items > datasetItems)
            {
                try
                {
                    var extra = items - datasetItems;
                    await db.Database.ExecuteSqlRawAsync($@"
WITH RECURSIVE seq(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM seq WHERE n < {extra})
INSERT INTO Items (Id, Sku, Name, NameEn, BaseUnit, SalePrice, AvgCost, MinQty, IsActive, IsDeleted, MaterialKind, CreatedAt, RowVersion)
SELECT {datasetItems} + n, printf('ITM-X%05d', n), 'صنف إضافي ' || n, 'Extra item ' || n,
       'قطعة', 100.0, 50.0, 10.0, 1, 0, 'fabric', '2025-01-01 00:00:00', randomblob(8)
FROM seq;");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"items top-up skipped: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        var integrity = scope.ServiceProvider.GetRequiredService<DataIntegrityService>();
        var report = await integrity.FullAuditAsync(mode, CancellationToken.None);

        var text = new StringBuilder();
        text.AppendLine($"## فحص تكامل البيانات — {mode} — {report.At:dd/MM/yyyy HH:mm}");
        text.AppendLine();
        text.AppendLine($"**{report.FailedChecks} فحص فيهم مشاكل** من {report.Findings.Count} فحص · " +
                        $"إجمالي {report.TotalCases.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} حالة · أثر مالي {report.TotalImpact.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)} ج.م");
        text.AppendLine();
        text.AppendLine("| # | الفحص | الخطورة | عدد الحالات | الأثر (ج.م) | إصلاح آلي | أمثلة |");
        text.AppendLine("|---|---|---|---|---|---|---|");
        var index = 1;
        foreach (var finding in report.Findings.OrderByDescending(f => f.Count).ThenBy(f => f.Code))
        {
            var samples = finding.Samples.Count == 0 ? "" : string.Join("<br>", finding.Samples.Take(3));
            text.AppendLine($"| {index++} | {finding.Title} (`{finding.Code}`) | {finding.Severity} | " +
                            $"{finding.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} | {finding.Impact.ToString("N2", System.Globalization.CultureInfo.InvariantCulture)} | {(finding.HasFix ? "آه" : "يدوي")} | {samples} |");
        }

        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        await File.WriteAllTextAsync(outPath, json);
        var mdPath = Path.ChangeExtension(outPath, ".md");
        await File.WriteAllTextAsync(mdPath, text.ToString());
        Console.WriteLine(text.ToString());
        Console.WriteLine($"wrote {outPath} and {mdPath}");

        // داتا المولّد المفروض تبقى سليمة ١٠٠٪ — أي حالة فيها (حتى warn) معناها عيب في المولّد.
        if (mode == "generated" && report.FailedChecks > 0)
        {
            Console.WriteLine($"DANGER: داتا المولّد فيها {report.FailedChecks} فحص بمشاكل — " +
                              string.Join(", ", report.Findings.Where(f => f.Count > 0).Select(f => $"{f.Code}={f.Count}")));
            return 1;
        }

        var danger = report.Findings.Where(f => f.Count > 0 && f.Severity == "danger").ToList();
        if (danger.Count > 0)
        {
            Console.WriteLine($"DANGER: {danger.Count} فحص فيه مشاكل خطيرة — " +
                              string.Join(", ", danger.Select(f => $"{f.Code}={f.Count}")));
            return 1;
        }

        Console.WriteLine("OK: مفيش مشاكل خطيرة");
        return 0;
    }

    /// <summary>المولّد بيعمل ١٥٠٠ فاتورة لكل وحدة في المعامل — بنحوّل العدد المطلوب لمعامل.</summary>
    private static int FactorForInvoices(int invoices) => Math.Max(1, (invoices + 1499) / 1500);

    private sealed class FixedClock : IClock
    {
        public DateOnly Today => new(2026, 12, 30);
        public DateTime Now => new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);
        public DateTime UtcNow => Now;
        public string Display(DateTime value) => value.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }
}
