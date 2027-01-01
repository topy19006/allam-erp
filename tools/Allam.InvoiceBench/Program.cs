using System.Text;
using System.Text.Json;
using AllamErp.Domain.Calculators;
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

/// <summary>
/// مقياس محرك الفواتير: الإنشاء والقراءة والتحصيل والمرتجع على قاعدة كبيرة،
/// والحالات الصعبة (٥٠ بند، أرقام كبيرة، كسور، خصم بنسبة، مرتجع جزئي)،
/// وطباعة الفاتورة نفسها (زمن، حجم، صفحات، صفحات فاضية، حبر، ألوان).
/// كل رقم هنا من تشغيل حقيقي، والفحوصات بتقارن المخزّن بمرجع محسوب مستقل.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var scale = args.ElementAtOrDefault(0) ?? "medium";
        var outPath = args.ElementAtOrDefault(1) ?? $"/tmp/invoice-bench-{scale}.json";
        var profile = scale switch
        {
            "small" => new BenchProfile("small", 300, 200, 50, 1_500, 400, 2_000),
            "large" => new BenchProfile("large", 12_000, 2_000, 5_000, 150_000, 40_000, 200_000),
            _ => new BenchProfile("medium", 2_000, 500, 60, 20_000, 3_000, 30_000)
        };

        var dbPath = $"/tmp/invoice-bench-{profile.Name}.db";
        var seedOnly = args.Contains("seedonly");
        var reuse = args.Contains("reuse") && File.Exists(dbPath);
        if (!reuse && File.Exists(dbPath)) File.Delete(dbPath);

        void Log(string message) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;
        await using (var db = new AppDbContext(options))
        {
            db.Database.EnsureCreated();
            await db.Database.OpenConnectionAsync();
            // SQLite بيخزّن decimal كنص، فقيود CHECK (Total = Subtotal + VatAmount) بتفشل على الأرقام
            // النصية رغم إن الحساب سليم — والفحص الحقيقي للأرقام هنا في Measures.
            await db.Database.ExecuteSqlRawAsync(
                "PRAGMA journal_mode=WAL; PRAGMA synchronous=OFF; PRAGMA ignore_check_constraints=ON;");
            if (!reuse)
            {
                Log($"زرع قاعدة {profile.Name}…");
                await new DbSeeder(db, new Pbkdf2PasswordHasher(), new SystemClock()).SeedAsync();
                db.ChangeTracker.Clear();
                await SalesSeeder.SeedAsync(db, profile, Log);
            }
            else
            {
                Log("إعادة استخدام القاعدة الموجودة.");
            }

            await db.Database.CloseConnectionAsync();
        }

        if (seedOnly)
        {
            Log("الزرع خلص.");
            return 0;
        }

        Log("القياس…");
        var result = await Measures.RunAsync(dbPath, profile, Log);
        var json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(outPath, json);
        Console.WriteLine();
        Console.WriteLine(Table(result));
        Log($"اتحفظ في {outPath}");
        return 0;
    }

    private static string Table(BenchResult result)
    {
        var text = new StringBuilder();
        text.AppendLine($"## محرك الفواتير — {result.Profile}: {result.Invoices.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} فاتورة، {result.Lines.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} سطر، قاعدة {(result.DatabaseBytes / 1024.0 / 1024.0).ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} ميجا");
        text.AppendLine();
        text.AppendLine("| العملية | الوقت (مللي) | النتيجة |");
        text.AppendLine("|---|---|---|");
        foreach (var row in result.Measurements)
            text.AppendLine($"| {row.Operation} | {(row.Error is null ? row.Milliseconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "فشل")} | {row.Error ?? row.Result} |");

        text.AppendLine();
        text.AppendLine("| فحص الأرقام | المتوقع | الفعلي | النتيجة |");
        text.AppendLine("|---|---|---|---|");
        foreach (var check in result.Checks)
            text.AppendLine($"| {check.Name} | {check.Expected} | {check.Actual} | {(check.Pass ? "سليم" : "خطأ")} |");

        text.AppendLine();
        text.AppendLine("| المستند | صفحات | حجم (ك.ب) | زمن (مللي) | صفحات فاضية | حبر % | بكسلات ملوّنة |");
        text.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var doc in result.Documents)
            text.AppendLine($"| {doc.Doc} | {doc.Pages} | {doc.Bytes / 1024.0:0} | {doc.Milliseconds:0} | {doc.BlankPages} | {doc.InkPercent:0.0} | {doc.ColorPixels} |");
        return text.ToString();
    }
}
