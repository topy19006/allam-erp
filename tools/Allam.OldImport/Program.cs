using System.Globalization;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Import.OldSystem;
using AllamErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Allam.OldImport;

/// <summary>
/// أداة سطر أوامر: بتقرأ قاعدة البرنامج القديم (Electron/SQLite) وبتستورد بياناتها في قاعدة
/// النظام الجديد، وبتطلع تقرير باللي دخل واللي اترفض وليه.
///
/// مثال:
///   Allam.OldImport --old "C:\Users\me\AppData\Roaming\allam-textile-erp\data\allam.db" --dry-run
///   Allam.OldImport --old ... --new "C:\...\AllamERP\allam.db" --report "C:\temp\import"
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        var options = ParseArgs(args);
        if (options.ShowHelp)
        {
            PrintUsage();
            return 0;
        }

        if (options.Error is not null)
        {
            Console.Error.WriteLine(options.Error);
            PrintUsage();
            return 1;
        }

        var newPath = options.NewDatabasePath ?? DefaultNewDatabasePath();
        var directory = Path.GetDirectoryName(Path.GetFullPath(newPath));
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        var freshDatabase = !File.Exists(newPath);
        var connectionString = $"Data Source={newPath}";
        if (!string.IsNullOrWhiteSpace(options.NewDatabasePassword))
            connectionString += $";Password={options.NewDatabasePassword}";

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure(connectionString);
        services.AddScoped<OldSystemImportService>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (freshDatabase)
        {
            db.Database.EnsureCreated();
            scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
            Console.WriteLine($"اتعملت قاعدة جديدة: {newPath}");
        }

        var service = scope.ServiceProvider.GetRequiredService<OldSystemImportService>();
        var result = service.RunAsync(new OldSystemImportOptions
        {
            OldDatabasePath = options.OldDatabasePath!,
            OldDatabasePassphrase = options.OldDatabasePassword,
            Stages = options.Stages,
            PostOpeningEntry = options.PostOpeningEntry,
            OpeningDate = options.OpeningDate,
            DryRun = options.DryRun,
            NewDatabaseLabel = newPath
        }).GetAwaiter().GetResult();

        if (result.IsFailure)
        {
            Console.Error.WriteLine($"الاستيراد فشل: {result.Error.Message}");
            return 1;
        }

        var report = result.Value;
        Console.WriteLine();
        Console.WriteLine("المرحلة".PadLeft(2) + " | اتقرأ | اتستورد | اتعدّى | اترفض");
        foreach (var stage in report.Stages.Where(s => s.Ran))
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{stage.Title} | {stage.Read} | {stage.Imported} | {stage.Skipped} | {stage.Rejected}"));
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"الإجمالي | {report.TotalRead} | {report.TotalImported} | {report.TotalSkipped} | {report.TotalRejected}"));

        if (report.OpeningPosted)
            Console.WriteLine($"قيد افتتاحي {report.OpeningEntryNumber}: مدين {report.OpeningDebit:N2} / دائن {report.OpeningCredit:N2}");

        foreach (var warning in report.Warnings) Console.WriteLine($"تنبيه: {warning}");

        var reportFolder = options.ReportFolder ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(newPath))!, "import-reports");
        Directory.CreateDirectory(reportFolder);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var markdownPath = Path.Combine(reportFolder, $"old-import-{stamp}.md");
        var csvPath = Path.Combine(reportFolder, $"old-import-{stamp}-rejected.csv");
        File.WriteAllText(markdownPath, report.ToMarkdown());
        File.WriteAllText(csvPath, report.ToRejectedCsv());

        Console.WriteLine();
        Console.WriteLine($"التقرير: {markdownPath}");
        Console.WriteLine($"الصفوف المرفوضة: {csvPath}");
        if (report.DryRun) Console.WriteLine("وضع تجريبي: مفيش أي حاجة اتسجلت في قاعدة الجديد.");

        return report.TotalRejected > 0 ? 2 : 0;
    }

    private static string DefaultNewDatabasePath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP", "allam.db");

    private static void PrintUsage()
    {
        Console.WriteLine("""
            Allam.OldImport — استيراد بيانات البرنامج القديم إلى قاعدة ALLAM ERP الجديدة.

              --old <path>            مسار allam.db بتاع البرنامج القديم (مطلوب)
              --new <path>            مسار قاعدة البرنامج الجديد (افتراضي: %LOCALAPPDATA%\AllamERP\allam.db)
              --password <value>      كلمة سر قاعدة الجديد لو متشفرة
              --old-password <value>  مفتاح قاعدة القديم لو كانت متشفرة
              --stages <list>         مراحل محددة: accounts,warehouses,parties,items,stock,opening,orders
              --opening-date <date>   تاريخ القيد الافتتاحي yyyy-MM-dd (افتراضي: النهارده)
              --no-opening            من غير ترحيل قيد افتتاحي
              --dry-run               تشغيل تجريبي: كل حاجة بترجع (rollback)
              --report <folder>       مجلد التقرير
              --help                  المساعدة

            رموز الخروج: 0 نجاح، 1 فشل، 2 خلص وفيه صفوف مرفوضة.
            """);
    }

    private sealed record ParsedOptions
    {
        public string? OldDatabasePath { get; init; }
        public string? NewDatabasePath { get; init; }
        public string? NewDatabasePassword { get; init; }
        public string? OldDatabasePassword { get; init; }
        public List<string>? Stages { get; init; }
        public DateOnly? OpeningDate { get; init; }
        public bool PostOpeningEntry { get; init; } = true;
        public bool DryRun { get; init; }
        public string? ReportFolder { get; init; }
        public string? Error { get; init; }
        public bool ShowHelp { get; init; }
    }

    private static ParsedOptions ParseArgs(string[] args)
    {
        string? oldPath = null, newPath = null, newPassword = null, oldPassword = null, report = null;
        List<string>? stages = null;
        DateOnly? openingDate = null;
        var postOpening = true;
        var dryRun = false;

        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            string? Next() => index + 1 < args.Length ? args[++index] : null;

            switch (arg)
            {
                case "--help" or "-h" or "/?":
                    return new ParsedOptions { ShowHelp = true };
                case "--old":
                    oldPath = Next();
                    break;
                case "--new":
                    newPath = Next();
                    break;
                case "--password":
                    newPassword = Next();
                    break;
                case "--old-password":
                    oldPassword = Next();
                    break;
                case "--stages":
                    stages = (Next() ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                    break;
                case "--opening-date":
                {
                    var value = Next();
                    if (value is null || !DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out var parsedDate))
                        return new ParsedOptions { Error = "تاريخ غير مفهوم في --opening-date (المطلوب yyyy-MM-dd)" };
                    openingDate = parsedDate;
                    break;
                }
                case "--no-opening":
                    postOpening = false;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--report":
                    report = Next();
                    break;
                default:
                    return new ParsedOptions { Error = $"خيار غير معروف: {arg}" };
            }
        }

        if (string.IsNullOrWhiteSpace(oldPath))
            return new ParsedOptions { Error = "لازم تحدد مسار قاعدة النظام القديم بـ--old" };

        return new ParsedOptions
        {
            OldDatabasePath = oldPath,
            NewDatabasePath = newPath,
            NewDatabasePassword = newPassword,
            OldDatabasePassword = oldPassword,
            Stages = stages,
            OpeningDate = openingDate,
            PostOpeningEntry = postOpening,
            DryRun = dryRun,
            ReportFolder = report
        };
    }
}
