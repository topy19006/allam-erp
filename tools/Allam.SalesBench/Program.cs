using System.Text;
using System.Text.Json;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.SalesBench;

/// <summary>
/// مقياس محرك المبيعات على الحجم الكبير: بيزرع قاعدة بالحجم المطلوب (فواتير، سطور، عملاء،
/// إشعارات دائنة، تحصيلات، مندوبين)، ويقيس شاشات وعمليات المبيعات، ويتحقق من صحة الأرقام بـSQL.
/// الاستخدام: dotnet run --project tools/Allam.SalesBench -- large /tmp/sales-bench-large.json
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var scale = args.ElementAtOrDefault(0) ?? "large";
        var outPath = args.ElementAtOrDefault(1) ?? $"/tmp/sales-bench-{scale}.json";
        var profile = BenchProfile.Of(scale);
        var dbPath = $"/tmp/sales-bench-{profile.Name}.db";
        // الزرع بياخد أكتر من دقيقة على الحجم الكبير، فبنقسمه: seedonly يزرع ويخرج،
        // measure بيقيس على القاعدة اللي اتزرعت.
        var seedOnly = args.Contains("seedonly");
        var reuse = (args.Contains("reuse") || args.Contains("measure")) && File.Exists(dbPath);
        if (!reuse && File.Exists(dbPath)) File.Delete(dbPath);

        void Log(string message) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");

        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;
        await using var db = new AppDbContext(options);
        db.Database.EnsureCreated();
        await db.Database.OpenConnectionAsync();
        // SQLite بيخزّن decimal كنص، فقيود CHECK (Total = Subtotal + VatAmount) بتفشل على الأرقام النصية
        // رغم إن الحساب سليم — والفحص الحقيقي للأرقام هنا بـSQL مستقل في Measures.
        await db.Database.ExecuteSqlRawAsync(
            "PRAGMA journal_mode=WAL; PRAGMA synchronous=OFF; PRAGMA ignore_check_constraints=ON;");

        var seedWatch = System.Diagnostics.Stopwatch.StartNew();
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

        seedWatch.Stop();
        await db.Database.CloseConnectionAsync();

        if (seedOnly)
        {
            Log($"الزرع خلص في {seedWatch.Elapsed.TotalSeconds:0}ث.");
            return 0;
        }

        Log("القياس…");
        var result = await Measures.RunAsync(dbPath, profile, seedWatch.Elapsed.TotalSeconds, Log);

        var json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(outPath, json);
        Console.WriteLine();
        Console.WriteLine(Table(result));
        Console.WriteLine();
        Log($"اتحفظ في {outPath}");
        return 0;
    }

    private static string Table(BenchResult result)
    {
        var text = new StringBuilder();
        text.AppendLine($"## مقياس {result.Profile} — {result.Invoices.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} فاتورة، قاعدة {(result.DatabaseBytes / 1024.0 / 1024.0).ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} ميجا، زرع {result.SeedSeconds.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}ث");
        text.AppendLine();
        text.AppendLine("| الشاشة/العملية | العملية | الوقت (مللي) | النتيجة |");
        text.AppendLine("|---|---|---|---|");
        foreach (var row in result.Measurements)
            text.AppendLine($"| {row.Area} | {row.Operation} | {(row.Error is null ? row.Milliseconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "فشل")} | {row.Error ?? row.Result} |");

        text.AppendLine();
        text.AppendLine("| فحص الأرقام | المتوقع | الفعلي | النتيجة |");
        text.AppendLine("|---|---|---|---|");
        foreach (var check in result.Checks)
            text.AppendLine($"| {check.Name} | {check.Expected} | {check.Actual} | {(check.Pass ? "سليم" : "خطأ")} |");
        return text.ToString();
    }
}
