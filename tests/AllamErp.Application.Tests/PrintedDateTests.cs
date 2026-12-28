using System.Diagnostics;
using System.Text.RegularExpressions;
using AllamErp.Infrastructure.Reporting;
using FluentAssertions;
using QuestPDF.Fluent;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// التاريخ على الورق المطبوع بيوصل لعميل ومورد، فلازم يطلع يوم/شهر/سنة — مش ISO.
/// الاختبار بيولّد PDF حقيقي، بيقرا الـtext layer (pdftotext)، وبيطابق الشكل.
/// </summary>
public sealed class PrintedDateTests
{
    private static readonly CompanyHeader Company =
        new("مطبعة علام", "بلبيس - الشرقية", "123-456-789", "01000000000");

    [Fact]
    public void A_printed_voucher_shows_the_date_as_day_month_year()
    {
        var path = Path.Combine(Path.GetTempPath(), $"voucher-date-{Guid.NewGuid():N}.pdf");
        try
        {
            var model = new VoucherPrintModel(Company, "سند صرف", "V-2026-0001", new DateOnly(2026, 12, 27),
                "مورد الاختبار", 1500m, "نقدي", "الخزينة الرئيسية", "ملاحظة",
                "المحاسب", "المدير", "المستلم");
            AdminPdfDocuments.Voucher(model).GeneratePdf(path);

            var text = PdfText(path);
            if (text is null)
            {
                // على لينكس الأداة موجودة دايمًا؛ لو مش موجودة يبقى الاختبار مش بيتحقق من حاجة.
                if (OperatingSystem.IsLinux())
                    throw new Xunit.Sdk.XunitException("pdftotext مش متاح — مش قادرين نتحقق من الـtext layer");
                return;
            }

            // للتشخيص: تقدر تطلع النص المستخرج في ملف وتقراه.
            var dump = Environment.GetEnvironmentVariable("ALLAM_PRINT_TEXT");
            if (!string.IsNullOrWhiteSpace(dump)) File.WriteAllText(dump, text);

            text.Should().MatchRegex(@"\d{2}/\d{2}/\d{4}",
                "التاريخ على السند لازم يكون يوم/شهر/سنة (٢٧/١٢/٢٠٢٦)");
            text.Should().NotMatchRegex(@"\d{4}-\d{2}-\d{2}",
                "مينفعش يطلع تاريخ ISO على ورقة بتوصل للعميل");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void No_reporting_code_formats_a_date_as_iso()
    {
        var root = FindRepositoryRoot();
        if (root is null) return;

        var folder = Path.Combine(root, "src", "AllamErp.Infrastructure", "Reporting");
        if (!Directory.Exists(folder)) return;

        // الاستثناء الوحيد: بيانات حزمة الملف (XLSX) — <dcterms:created> بيطلب ISO بحكم المواصفة،
        // وهو خاصية مستند مش تاريخ بيظهر للمستخدم. أي ISO تاني في مجلد التقارير يبقى عيب.
        var offenders = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllLines(f)
                .Where(line => line.Contains("yyyy-MM-dd", StringComparison.Ordinal))
                .Any(line => !line.Contains("dcterms:", StringComparison.Ordinal)))
            .Select(Path.GetFileName)
            .ToList();

        offenders.Should().BeEmpty("كل تاريخ مطبوع لازم يمر على UiDateFormat.Date — ISO للبيانات بس");
    }

    private static string? PdfText(string path)
    {
        try
        {
            var info = new ProcessStartInfo("pdftotext", $"-q \"{path}\" -")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            using var process = Process.Start(info);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(15000);
            return process.ExitCode == 0 ? output : null;
        }
        catch (Exception)
        {
            return null; // pdftotext مش متاح (ويندوز) — الاختبار بيسيب الفحص المصدر يغطي
        }
    }

    private static string? FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "AllamErp.Infrastructure")))
                return directory.FullName;
            directory = directory.Parent;
        }

        return null;
    }
}
